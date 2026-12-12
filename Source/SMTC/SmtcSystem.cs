using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimTunes.ExternalPlayer
{
    /// <summary>
    /// Frame tick + audio hand-off. Driven by a Harmony postfix on Verse.Root_Play.Update
    /// so it works regardless of whether RimWorld instantiates extra GameComponents.
    /// </summary>
    public static class SmtcSystem
    {
        static float _nextTick;
        static bool _rimPausedByUs;
        static bool _manualOverride;
        static bool _lastExternalPlaying;
        static string _trackedAppId;
        static float _sessionLostAt = -1f;
        static float _lastPauseAttempt = -10f;
        static float _suppressUntil;
        static float _pauseWindowStart;
        static float _holdDisabledUntil;
        static int _pauseBurst;
        static bool _started;
        static FieldInfo _sourceField;

        public static void EnsureStarted()
        {
            if (_started) return;
            _started = true;
            try
            {
                if (!SmtcSettings.Current.Enabled || !SmtcBridge.IsWindows) return;
                SmtcBridge.Start();
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] start failed: " + e.Message);
            }
        }

        public static void Tick()
        {
            float now = Time.realtimeSinceStartup;
            if (now < _nextTick) return;
            _nextTick = now + 0.2f;

            EnsureStarted();
            if (!SmtcSettings.Current.Enabled) return;
            SmtcBridge.Tick();
            SmtcBridge.PumpMainThread();
            if (RimTunesApi.Available) Coordinate(now);
        }

        /// <summary>Mute RimWorld's main-menu music while an external player is audible.</summary>
        public static void MuteMenuMusic()
        {
            if (!ShouldMute()) return;
            try { SetAudioVolume(Find.MusicManagerEntry); }
            catch { }
        }

        static bool ShouldMute()
        {
            var settings = SmtcSettings.Current;
            if (!settings.Enabled) return false;
            var state = SmtcBridge.State;
            return state.IsPlaying || (state.HasSession && _rimPausedByUs);
        }

        static void SetAudioVolume(object manager)
        {
            if (manager == null) return;
            if (_sourceField == null || _sourceField.DeclaringType != manager.GetType())
                _sourceField = AccessTools.Field(manager.GetType(), "audioSource");
            var source = _sourceField == null ? null : _sourceField.GetValue(manager) as AudioSource;
            if (source != null) source.volume = 0f;
        }

        /// <summary>
        /// True while an external player is still there. The media session is the primary signal,
        /// but a paused app can drop it (or the helper can miss a poll), so the last seen app is
        /// remembered: while that process is alive, or for a short grace period, the player still
        /// counts as present. Only a real shutdown releases it.
        /// </summary>
        /// <summary>
        /// True once the user took the audio back by starting RimTunes themselves. While it is set the
        /// external player no longer owns the mini-player or the hotkeys, until it starts playing again
        /// by itself (that clears the flag).
        /// </summary>
        public static bool ManualInternalActive
        {
            get { return _manualOverride; }
        }

        public static bool ExternalPresent
        {
            get
            {
                if (!SmtcSettings.Current.Enabled) return false;
                var state = SmtcBridge.State;
                if (state.HasSession)
                {
                    _trackedAppId = state.AppId;
                    _sessionLostAt = -1f;
                    return true;
                }
                if (string.IsNullOrEmpty(_trackedAppId)) return false;
                if (_sessionLostAt < 0f) _sessionLostAt = Time.realtimeSinceStartup;
                if (AppProcessAlive(_trackedAppId)) return true;
                return Time.realtimeSinceStartup - _sessionLostAt < GraceAfterSessionLoss;
            }
        }

        const float GraceAfterSessionLoss = 4f;

        public static void ForgetExternal()
        {
            _trackedAppId = null;
            _sessionLostAt = -1f;
        }

        static bool AppProcessAlive(string appId)
        {
            try
            {
                string name = appId;
                int bang = name.IndexOf('!');
                if (bang >= 0) name = name.Substring(0, bang);
                name = Path.GetFileNameWithoutExtension(name);
                if (string.IsNullOrEmpty(name)) return false;
                return Process.GetProcessesByName(name).Length > 0;
            }
            catch { return false; }
        }

        /// <summary>
        /// An external player holds the audio for as long as it is still around: when it starts
        /// playing, RimTunes is paused and kept paused. Pausing the external track does not hand the
        /// audio back, and anything RimTunes does on its own (focus regain, silence skip, auto
        /// advance) is undone on the next tick. The audio only moves back when the user explicitly
        /// plays something in RimTunes' own UI, or when the external app is really gone; a fresh
        /// external start then takes it back.
        /// </summary>
        static void Coordinate(float now)
        {
            var external = SmtcBridge.State;
            string stateName = RimTunesApi.PlaybackStateName;
            bool rimTunesPlaying = stateName == "Playing" || stateName == "Fading";
            bool externalPlaying = external.IsPlaying;
            bool externalPresent = ExternalPresent;

            if (externalPlaying && !_lastExternalPlaying)
            {
                if (_manualOverride) LogDecision("External player restarted: taking the audio back");
                _manualOverride = false;
            }
            _lastExternalPlaying = externalPlaying;

            bool holdAllowed = now >= _holdDisabledUntil;

            if (externalPlaying)
            {
                if (_manualOverride || !holdAllowed) return;
                if (rimTunesPlaying && now - _lastPauseAttempt > 0.3f)
                {
                    _lastPauseAttempt = now;
                    RimTunesApi.Pause();
                    _rimPausedByUs = true;
                    _suppressUntil = now + 1.5f;
                    RegisterPause(now);
                    LogDecision("External player playing: paused RimTunes");
                }
                return;
            }

            // Paused, but the app is still around: RimTunes stays quiet.
            if (externalPresent)
            {
                if (holdAllowed && !_manualOverride && _rimPausedByUs && rimTunesPlaying && now - _lastPauseAttempt > 0.3f)
                {
                    _lastPauseAttempt = now;
                    RimTunesApi.Pause();
                    _suppressUntil = now + 1.5f;
                    RegisterPause(now);
                    LogDecision("External session still open: kept RimTunes paused");
                }
                return;
            }

            // Really gone: give the audio back, but only if we are the ones who took it.
            if (_rimPausedByUs && now > _suppressUntil)
            {
                RimTunesApi.Resume();
                _rimPausedByUs = false;
                _manualOverride = false;
                _suppressUntil = now + 1.5f;
                _trackedAppId = null;
                LogDecision("External player gone: resumed RimTunes");
            }
        }

        /// <summary>
        /// Called when the user explicitly asks RimTunes to play or to change track through RimTunes'
        /// own UI. That is the only thing that takes the audio away from an external player.
        /// </summary>
        public static void NoteManualInternal()
        {
            if (!SmtcSettings.Current.Enabled) return;
            var external = SmtcBridge.State;
            if (!external.HasSession) return;
            _manualOverride = true;
            _rimPausedByUs = false;
            if (SmtcSettings.Current.VerboseLogging) Log.Message("[RimTunes External Player] Manual action accepted from " + Caller());
            _sessionLostAt = -1f;
            _suppressUntil = Time.realtimeSinceStartup + 1.0f;
            if (external.IsPlaying)
            {
                SmtcBridge.Send("PAUSE");
                LogDecision("Manual RimTunes playback: paused the external player");
            }
            else
            {
                LogDecision("Manual RimTunes playback: audio handed back");
            }
        }

        /// <summary>
        /// True when the call that triggered this came from RimTunes' own UI (a click) rather than from
        /// RimTunes resuming audio by itself (focus regain, silence skipping, auto advance).
        /// </summary>
        /// <summary>
        /// True when the call came from RimTunes' own UI (a click), false when RimTunes resumed
        /// itself. The first frames belong to our own prefix and to the reflection call that
        /// forwarded it, so they are skipped rather than treated as "not user initiated".
        /// </summary>
        public static bool IsUserInitiated()
        {
            try
            {
                var trace = new StackTrace(1, false);
                for (int i = 0; i < trace.FrameCount && i < 12; i++)
                {
                    var frame = trace.GetFrame(i);
                    var method = frame == null ? null : frame.GetMethod();
                    if (method == null) continue;
                    string owner = method.DeclaringType == null ? "" : method.DeclaringType.FullName;
                    if (owner.Length == 0) continue;

                    if (owner.StartsWith("RimTunes.ExternalPlayer")) continue;    // our prefix + helpers
                    if (owner.StartsWith("System.Reflection") ||
                        owner.StartsWith("System.RuntimeMethodHandle") ||
                        owner.StartsWith("System.Diagnostics")) continue;
                    if (owner == "RimTunes.Playback.PlaybackService") continue;    // the patched frame

                    if (owner == "RimTunes.Infrastructure.RimTunesHost") return false;
                    if (owner.StartsWith("RimTunes.Audio")) return false;          // silence / fade handling
                    if (owner.StartsWith("RimTunes.UI")) return true;              // a real click
                    return false;
                }
            }
            catch { }
            return false;
        }

        static string Caller()
        {
            try
            {
                var trace = new StackTrace(2, false);
                for (int i = 0; i < trace.FrameCount && i < 12; i++)
                {
                    var frame = trace.GetFrame(i);
                    if (frame == null) continue;
                    string owner = frame.GetMethod() == null || frame.GetMethod().DeclaringType == null
                        ? "" : frame.GetMethod().DeclaringType.FullName;
                    if (owner.StartsWith("RimTunes.ExternalPlayer") || owner.StartsWith("System.")) continue;
                    return owner + "." + frame.GetMethod().Name;
                }
            }
            catch { }
            return "?";
        }

        /// <summary>
        /// Safety net: if RimTunes keeps coming back and has to be paused over and over, assume the
        /// user is fighting us (or a manual action we failed to recognise) and stand down for a while
        /// instead of locking the internal player out.
        /// </summary>
        static void RegisterPause(float now)
        {
            if (now - _pauseWindowStart > 10f)
            {
                _pauseWindowStart = now;
                _pauseBurst = 0;
            }
            _pauseBurst++;
            if (_pauseBurst < 6) return;
            _pauseBurst = 0;
            _holdDisabledUntil = now + 30f;
            Log.Warning("[RimTunes External Player] RimTunes kept restarting; pausing stopped for 30s so it stays usable.");
        }

        static void LogDecision(string message)
        {
            // State changes are rare and explain every hand-off, so they always go to the log.
            Log.Message("[RimTunes External Player] " + message + ".");
        }
    }
}
