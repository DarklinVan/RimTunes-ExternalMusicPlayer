using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using UnityEngine;
using Verse;

namespace RimTunes.ExternalPlayer
{
    /// <summary>
    /// Owns the RimTunesExternalPlayer.exe helper process and mirrors the state it reports.
    /// IPC uses named pipes: activating Windows SMTC closes the process' standard
    /// input handle, so stdin/stdout cannot be used.
    /// </summary>
    public static class SmtcBridge
    {
        static readonly object Sync = new object();
        static readonly object WriteSync = new object();
        static Process _process;
        static NamedPipeServerStream _commandPipe;
        static NamedPipeServerStream _statePipe;
        static StreamWriter _writer;
        static float _nextStartAttempt;
        static bool _announcedMissing;
        static int _generation;

        public static volatile ExternalPlayerState State = new ExternalPlayerState();

        /// <summary>Every media session Windows currently knows about, for the source switcher.</summary>
        public static volatile ExternalPlayerState[] Sessions = new ExternalPlayerState[0];
        static readonly List<ExternalPlayerState> PendingSessions = new List<ExternalPlayerState>();

        /// <summary>The app id the helper is currently following (empty = follow Windows' choice).</summary>
        public static string ActiveAppId = "";
        public static volatile string LastError = "";
        public static long StateVersion;

        static byte[] _pendingArt;
        public static Texture2D ArtTexture;
        public static long ArtVersion;

        public static bool IsWindows
        {
            get { return Application.platform == RuntimePlatform.WindowsPlayer || Application.platform == RuntimePlatform.WindowsEditor; }
        }

        public static bool Running
        {
            get
            {
                try { return _process != null && !_process.HasExited; }
                catch { return false; }
            }
        }

        public static string HelperPath
        {
            get
            {
                try
                {
                    string dir = Path.GetDirectoryName(typeof(SmtcBridge).Assembly.Location);
                    return Path.GetFullPath(Path.Combine(dir, "..", "ExternalPlayer", "RimTunesExternalPlayer.exe"));
                }
                catch
                {
                    return "RimTunesExternalPlayer.exe";
                }
            }
        }

        public static void Tick()
        {
            if (!SmtcSettings.Current.Enabled) return;
            if (!IsWindows) return;
            if (Running) return;
            if (Time.realtimeSinceStartup < _nextStartAttempt) return;
            _nextStartAttempt = Time.realtimeSinceStartup + 5f;
            Start();
        }

        public static void Start()
        {
            Stop();
            if (!IsWindows) { LastError = "not_windows"; return; }
            string exe = HelperPath;
            if (!File.Exists(exe))
            {
                if (!_announcedMissing)
                {
                    _announcedMissing = true;
                    Log.Warning("[RimTunes External Player] Helper not found: " + exe);
                }
                LastError = "helper_missing";
                return;
            }

            int generation = ++_generation;
            string id = "RimTunesExternalPlayer_" + Process.GetCurrentProcess().Id + "_" + Guid.NewGuid().ToString("N");
            string commandName = id + "_in";
            string stateName = id + "_out";

            try
            {
                var commandPipe = new NamedPipeServerStream(commandName, PipeDirection.Out, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                var statePipe = new NamedPipeServerStream(stateName, PipeDirection.In, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                _commandPipe = commandPipe;
                _statePipe = statePipe;

                var info = new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = "--in \"" + commandName + "\" --out \"" + stateName + "\"",
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(exe)
                };
                var process = new Process { StartInfo = info };
                if (!process.Start())
                {
                    LastError = "start_failed";
                    ClosePipes();
                    return;
                }
                _process = process;
                _announcedMissing = false;
                LastError = "";

                StartThread("smtc-accept-commands", () => AcceptCommands(commandPipe, generation));
                StartThread("smtc-read-state", () => ReadState(statePipe, generation));
                if (SmtcSettings.Current.VerboseLogging) Log.Message("[RimTunes External Player] Helper started: " + exe);
            }
            catch (Exception e)
            {
                LastError = "start_exception";
                Log.Warning("[RimTunes External Player] Could not start helper: " + e.Message);
                ClosePipes();
            }
        }

        static void StartThread(string name, Action body)
        {
            var thread = new Thread(() => { try { body(); } catch { } })
            {
                IsBackground = true,
                Name = name
            };
            thread.Start();
        }

        static void AcceptCommands(NamedPipeServerStream pipe, int generation)
        {
            try
            {
                pipe.WaitForConnection();
                if (generation != _generation) return;
                var writer = new StreamWriter(pipe, new UTF8Encoding(false)) { AutoFlush = true };
                lock (WriteSync) { _writer = writer; }
                writer.WriteLine("REFRESH");
                string preferred = SmtcSettings.Current.PreferredAppId;
                if (!string.IsNullOrEmpty(preferred)) writer.WriteLine("SELECT|" + preferred);
            }
            catch { }
        }

        static void ReadState(NamedPipeServerStream pipe, int generation)
        {
            try
            {
                pipe.WaitForConnection();
                if (generation != _generation) return;
                using (var reader = new StreamReader(pipe, new UTF8Encoding(false)))
                {
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        if (line.Length == 0) continue;
                        if (line.StartsWith("STATE|")) { ApplyState(line); continue; }
                        if (line.StartsWith("SESSIONS|"))
                        {
                            lock (Sync) { PendingSessions.Clear(); }
                            continue;
                        }
                        if (line.StartsWith("SESSIONEND|"))
                        {
                            var snapshot = new ExternalPlayerState[0];
                            lock (Sync)
                            {
                                snapshot = PendingSessions.ToArray();
                                PendingSessions.Clear();
                            }
                            Sessions = snapshot;
                            ActiveAppId = line.Substring("SESSIONEND|".Length);
                            continue;
                        }
                        if (line.StartsWith("SESSION|"))
                        {
                            var parsed = ParseSession(line);
                            if (parsed != null) lock (Sync) { PendingSessions.Add(parsed); }
                            continue;
                        }
                        if (line.StartsWith("ART|"))
                        {
                            try
                            {
                                var bytes = Convert.FromBase64String(line.Substring(4));
                                lock (Sync) { _pendingArt = bytes; }
                            }
                            catch { }
                            continue;
                        }
                        if (line.StartsWith("ERR|"))
                        {
                            LastError = line.Substring(4);
                            if (SmtcSettings.Current.VerboseLogging) Log.Warning("[RimTunes External Player] " + line);
                        }
                    }
                }
            }
            catch { }
            if (SmtcSettings.Current.VerboseLogging) Log.Message("[RimTunes External Player] Helper state pipe closed.");
        }

        static ExternalPlayerState ParseSession(string line)
        {
            try
            {
                // SESSION|app|status|title|artist|album|canPlay|canPause|canNext|canPrev
                var parts = line.Substring("SESSION|".Length).Split('|');
                if (parts.Length < 9) return null;
                return new ExternalPlayerState
                {
                    AppId = Unescape(parts[0]),
                    Status = parts[1],
                    Title = Unescape(parts[2]),
                    Artist = Unescape(parts[3]),
                    Album = Unescape(parts[4]),
                    CanPlay = parts[5] == "True",
                    CanPause = parts[6] == "True",
                    CanNext = parts[7] == "True",
                    CanPrev = parts[8] == "True"
                };
            }
            catch { return null; }
        }

        static string Unescape(string value)
        {
            return string.IsNullOrEmpty(value) ? "" : value.Replace('\u00a6', '|');
        }

        /// <summary>Switches the helper to a specific app (empty string = follow Windows).</summary>
        public static void Select(string appId)
        {
            appId = appId ?? "";
            var settings = SmtcSettings.Current;
            if (settings.PreferredAppId != appId)
            {
                settings.PreferredAppId = appId;
                settings.Save();
            }
            Send("SELECT|" + appId);
            if (SmtcSettings.Current.VerboseLogging)
                Log.Message("[RimTunes External Player] Selected source: " + (appId.Length == 0 ? "auto" : appId));
        }

        public static void Stop()
        {
            var process = _process;
            _process = null;
            if (process == null && _commandPipe == null && _statePipe == null) return;
            try
            {
                if (process != null && !process.HasExited)
                {
                    Send("QUIT");
                    process.WaitForExit(600);
                    if (!process.HasExited) process.Kill();
                }
            }
            catch { }
            try { if (process != null) process.Dispose(); } catch { }
            ClosePipes();
            State = new ExternalPlayerState();
            StateVersion++;
        }

        static void ClosePipes()
        {
            lock (WriteSync) { _writer = null; }
            try { if (_commandPipe != null) _commandPipe.Dispose(); } catch { }
            try { if (_statePipe != null) _statePipe.Dispose(); } catch { }
            _commandPipe = null;
            _statePipe = null;
        }

        /// <summary>Queues a command for the helper (PLAY, PAUSE, TOGGLE, NEXT, PREV, STOP).</summary>
        public static void Send(string command)
        {
            StreamWriter writer;
            lock (WriteSync) { writer = _writer; }
            if (writer == null) return;
            try
            {
                lock (WriteSync)
                {
                    writer.WriteLine(command);
                    writer.Flush();
                }
            }
            catch (Exception e)
            {
                LastError = "send_failed";
                if (SmtcSettings.Current.VerboseLogging) Log.Warning("[RimTunes External Player] Send failed: " + e.Message);
            }
        }

        static void ApplyState(string line)
        {
            var parts = line.Split('|');
            var state = new ExternalPlayerState();
            if (parts.Length >= 2) state.AppId = parts[1];
            if (parts.Length >= 3) state.Status = parts[2];
            if (parts.Length >= 4) state.Title = parts[3];
            if (parts.Length >= 5) state.Artist = parts[4];
            if (parts.Length >= 6) state.Album = parts[5];
            if (parts.Length >= 7) state.CanPlay = parts[6] == "True";
            if (parts.Length >= 8) state.CanPause = parts[7] == "True";
            if (parts.Length >= 9) state.CanNext = parts[8] == "True";
            if (parts.Length >= 10) state.CanPrev = parts[9] == "True";
            State = state;
            StateVersion++;
        }

        /// <summary>Called on the main thread every frame; decodes queued album art.</summary>
        public static void PumpMainThread()
        {
            byte[] art = null;
            lock (Sync)
            {
                if (_pendingArt != null) { art = _pendingArt; _pendingArt = null; }
            }
            if (art == null || !SmtcSettings.Current.ShowAlbumArt) return;
            try
            {
                var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (texture.LoadImage(art))
                {
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.filterMode = FilterMode.Bilinear;
                    if (ArtTexture != null) UnityEngine.Object.Destroy(ArtTexture);
                    ArtTexture = texture;
                    ArtVersion++;
                }
                else
                {
                    UnityEngine.Object.Destroy(texture);
                }
            }
            catch { }
        }

        public static void Shutdown()
        {
            Stop();
            if (ArtTexture != null) { try { UnityEngine.Object.Destroy(ArtTexture); } catch { } ArtTexture = null; }
        }
    }
}
