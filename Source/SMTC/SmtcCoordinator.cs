using System;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimTunes.ExternalPlayer
{
    [StaticConstructorOnStartup]
    public static class SmtcBootstrap
    {
        static SmtcBootstrap()
        {
            try
            {
                RimTunesApi.Init();
                if (!RimTunesApi.Available)
                {
                    Log.Warning("[RimTunes External Player] RimTunes API not found (" + RimTunesApi.FailureReason + "); external player disabled.");
                    return;
                }

                var harmony = new Harmony("RimTunes.ExternalPlayer");
                Patch(harmony, AccessTools.TypeByName("Verse.Root_Play"), "Update", nameof(SmtcPatches.RootPlayUpdate));
                Patch(harmony, RimTunesApi.SongNameDisplayType, "Draw", null, null, nameof(SmtcPatches.OverlaySongNamePrefix));
                Patch(harmony, RimTunesApi.PlayerControlsType, "Draw", null, null, nameof(SmtcPatches.OverlayControlsPrefix));
                Patch(harmony, RimTunesApi.DraggableWindowType, "HandleDragging", null, null, nameof(SmtcPatches.OverlayDraggingPrefix));
                Patch(harmony, RimTunesApi.SeekBarType, "Draw", null, null, nameof(SmtcPatches.OverlaySeekBarPrefix));
                Patch(harmony, RimTunesApi.OverlayViewType, "Draw", nameof(SmtcPatches.OverlayPostfix));
                Patch(harmony, RimTunesApi.DialogPanelType, "WithTab", nameof(SmtcPatches.WithTabPostfix),
                    new[] { typeof(string), typeof(string), typeof(Texture2D), typeof(Action<Rect>) });
                Patch(harmony, RimTunesApi.SidebarPanelType, "Draw", nameof(SmtcPatches.SidebarPostfix), null, nameof(SmtcPatches.SidebarPrefix));
                Patch(harmony, RimTunesApi.SidebarRendererType, "DrawLibrary", nameof(SmtcPatches.SidebarRowClicked));
                Patch(harmony, RimTunesApi.SidebarRendererType, "DrawPlaylistButton", nameof(SmtcPatches.PlaylistButtonPostfix));
                Patch(harmony, RimTunesApi.SongListType, "Draw", null, null, nameof(SmtcPatches.SongListPrefix));
                Patch(harmony, RimTunesApi.MainWindowType, "OnPlaylistSelected", nameof(SmtcPatches.PlaylistSelectedPostfix));
                Patch(harmony, RimTunesApi.MainWindowType, "PreClose", nameof(SmtcPatches.MainWindowClosedPostfix));
                Patch(harmony, AccessTools.TypeByName("RimWorld.MusicManagerEntry"), "MusicManagerEntryUpdate", nameof(SmtcPatches.MenuMusicPostfix));
                Patch(harmony, RimTunesApi.HotkeyManagerType, "TryExecute", null,
                    new[] { typeof(Event), RimTunesApi.KeyBindingType, typeof(Action) }, nameof(SmtcPatches.HotkeyPrefix));
                Patch(harmony, RimTunesApi.PlaybackServiceType, "Play", null,
                    new[] { AccessTools.TypeByName("Verse.SongDef") }, nameof(SmtcPatches.ManualActionPrefix));
                Patch(harmony, RimTunesApi.PlaybackServiceType, "Resume", null, null, nameof(SmtcPatches.ManualActionPrefix));
                Patch(harmony, RimTunesApi.PlaybackServiceType, "Next", null, null, nameof(SmtcPatches.ManualActionPrefix));
                Patch(harmony, RimTunesApi.PlaybackServiceType, "Previous", null, null, nameof(SmtcPatches.ManualActionPrefix));
                Patch(harmony, RimTunesApi.ControlsViewType, "DrawControlButton", nameof(SmtcPatches.ControlButtonPostfix),
                    new[] { typeof(Rect), typeof(Texture2D) });

                Application.quitting += SmtcBridge.Shutdown;
                SmtcSystem.EnsureStarted();
                Log.Message("[RimTunes External Player] v" + ModVersion +
                            " loaded, " + AppliedPatches + " patches applied (hotkeys: " +
                            (RimTunesApi.HotkeysAvailable ? "on" : "unavailable") + ").");
            }
            catch (Exception e)
            {
                Log.Error("[RimTunes External Player] Failed to initialise: " + e);
            }
        }

        // Read from this mod's own About.xml instead of a hand-maintained constant, so the
        // startup log can never drift from the published build again.
        public static readonly string ModVersion = ResolveModVersion();
        public const string PackageId = "darklinvan.rimtunes.externalmusicplayer";

        static int AppliedPatches;

        static string ResolveModVersion()
        {
            try
            {
                var mods = LoadedModManager.RunningModsListForReading;
                for (int i = 0; i < mods.Count; i++)
                {
                    ModContentPack pack = mods[i];
                    if (pack == null || !string.Equals(pack.PackageId, PackageId, StringComparison.OrdinalIgnoreCase))
                        continue;
                    ModMetaData meta = pack.ModMetaData;
                    if (meta != null && !meta.ModVersion.NullOrEmpty())
                        return meta.ModVersion;
                }
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Could not read mod version: " + e.Message);
            }
            return "unknown";
        }

        static void Patch(Harmony harmony, Type type, string method, string postfixName, Type[] args = null, string prefixName = null)
        {
            try
            {
            if (type == null)
            {
                Log.Warning("[RimTunes External Player] Patch type missing for " + method);
                return;
            }
            var target = args == null ? AccessTools.Method(type, method) : AccessTools.Method(type, method, args);
            if (target == null)
            {
                Log.Warning("[RimTunes External Player] Patch target missing: " + type.Name + "." + method);
                return;
            }
            harmony.Patch(target,
                prefix: prefixName == null ? null : new HarmonyMethod(typeof(SmtcPatches).GetMethod(prefixName)),
                postfix: postfixName == null ? null : new HarmonyMethod(typeof(SmtcPatches).GetMethod(postfixName)));
                AppliedPatches++;
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Could not patch " + method + ": " + e.Message);
            }
        }
    }

    public static class SmtcPatches
    {
        static Rect _sidebarRowRect;

        public static void RootPlayUpdate()
        {
            try { SmtcSystem.Tick(); }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
        }

        /// <summary>
        /// Swaps the text the stock mini-player draws while an external app is playing. The rest of the widget
        /// (background, hover controls, seek bar, dragging, double click) is left to RimTunes itself.
        /// </summary>
        public static bool OverlaySongNamePrefix(ref string __1, ref float __2, ref string __4, ref string __5)
        {
            try
            {
                if (!SmtcUI.ShouldReplaceOverlayText()) return true;
                string text = SmtcUI.ExternalOverlayText();
                if (string.IsNullOrEmpty(text)) return true;
                __1 = text;
                __2 = 0f;
                // Drop the optional "next song / silence countdown" rich text so both layers show the same string.
                __4 = null;
                __5 = null;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
            return true;
        }

        /// <summary>
        /// RimTunes' music hotkeys act on whichever player currently owns the audio: while an
        /// external session exists they are forwarded to that app instead of reaching RimTunes.
        /// </summary>
        public static bool HotkeyPrefix(Event __0, object __1)
        {
            try
            {
                if (!SmtcUI.ExternalSessionActive()) return true;
                if (__0 == null || __1 == null) return true;
                if (!RimTunesApi.EventMatchesBinding(__0, __1)) return true;

                string action = RimTunesApi.HotkeyActionFor(__1);
                if (action == null) return true;

                if (action == "Pause") SmtcBridge.Send("TOGGLE");
                else if (action == "Next") SmtcBridge.Send("NEXT");
                else SmtcBridge.Send("PREV");

                __0.Use();
                return false;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); return true; }
        }

        /// <summary>
        /// Runs before every way RimTunes can start or change its own playback. Only calls that come
        /// from RimTunes' own UI count as the user asking for the internal player — anything RimTunes
        /// does by itself (focus regain, silence skipping, auto advance) is ignored and stays held.
        /// </summary>
        /// <summary>
        /// Belt and braces for the stack check: a click on one of RimTunes' own transport buttons
        /// always means the user wants the internal player.
        /// </summary>
        public static void ControlButtonPostfix(ref bool __result)
        {
            try
            {
                if (!__result) return;
                if (!SmtcUI.ExternalSessionActive()) return;
                SmtcSystem.NoteManualInternal();
            }
            catch { }
        }

        public static bool ManualActionPrefix()
        {
            try
            {
                if (!SmtcUI.ExternalSessionActive()) return true;
                if (!SmtcSystem.IsUserInitiated()) return true;
                SmtcSystem.NoteManualInternal();
            }
            catch { }
            return true;
        }

        public static bool OverlayControlsPrefix()
        {
            // The stock row is drawn inside a GUI group, which does not receive mouse coordinates in this
            // build; it is rebuilt in screen space from OverlayPostfix instead.
            return false;
        }

        public static bool OverlayDraggingPrefix(Rect __0)
        {
            try
            {
                if (SmtcUI.ShouldSkipOverlayDragging(__0)) return false;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
            return true;
        }

        public static bool OverlaySeekBarPrefix(Rect __0)
        {
            try
            {
                if (!SmtcUI.ShouldReplaceOverlayText()) return true;
                SmtcUI.DrawExternalProgressBar(__0);
                return false;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); return true; }
        }

        public static void OverlayPostfix(object __instance)
        {
            try
            {
                SmtcUI.DrawOverlayNameWhenIdle(__instance);
                SmtcUI.DrawOverlayControls(__instance);
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
        }

        public static void MenuMusicPostfix()
        {
            try { SmtcSystem.MuteMenuMusic(); }
            catch { }
        }

        public static void WithTabPostfix(object __instance, string __0)
        {
            try
            {
                if (!RimTunesApi.SettingsWindowType.IsInstanceOfType(__instance)) return;
                if (__0 != "AboutAdvanced") return;
                RimTunesApi.AddTab(__instance, "externalplayer", SmtcUI.Loc("RimTunesExternalPlayer_TabLabel"),
                    RimTunesApi.IconTexture("LibraryMusic", 24, 1f), SmtcUI.DrawSettingsTab);
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
        }

        // Reserve 44 px at the bottom of the sidebar so the extra tab never overlaps the list.
        public static void SidebarPrefix(ref Rect __0)
        {
            try
            {
                if (!SmtcSettings.Current.Enabled) return;
                float height = 44f;
                if (__0.height < height * 3f) return;
                _sidebarRowRect = new Rect(__0.x, __0.yMax - height, __0.width, height);
                __0.height -= height;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
        }

        public static void SidebarPostfix()
        {
            try
            {
                if (!SmtcSettings.Current.Enabled) return;
                if (_sidebarRowRect.width <= 1f) return;
                SmtcUI.DrawSidebarEntry(_sidebarRowRect);
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
        }

        public static void SidebarRowClicked(ref bool __result)
        {
            try
            {
                if (__result) RimTunesApi.ExternalPageOpen = false;
            }
            catch { }
        }

        public static void PlaylistButtonPostfix(ref bool __result)
        {
            try
            {
                if (__result) RimTunesApi.ExternalPageOpen = false;
            }
            catch { }
        }

        public static void MainWindowClosedPostfix()
        {
            try { RimTunesApi.ExternalPageOpen = false; }
            catch { }
        }

        public static void PlaylistSelectedPostfix(string __0)
        {
            try
            {
                if (__0 != RimTunesApi.ExternalPageId) RimTunesApi.ExternalPageOpen = false;
            }
            catch { }
        }

        public static bool SongListPrefix(Rect __0)
        {
            try
            {
                if (SmtcUI.DrawPage(__0)) return false;
            }
            catch (Exception e) { SmtcUI.ReportDrawError(e); }
            return true;
        }
    }
}
