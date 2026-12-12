using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimTunes.ExternalPlayer
{
    /// <summary>All external player drawing: mini-player takeover, sidebar tab page and settings tab.</summary>
    public static class SmtcUI
    {
        static Vector2 _settingsScroll;
        static bool _reportedDrawError;
        static Rect _sidebarRowRect;
        static readonly HashSet<string> MissingOverlayIcons = new HashSet<string>();

        public static string Loc(string key)
        {
            try { return key.Translate().ToString(); }
            catch { return key; }
        }

        public static string AppDisplayName(string appId)
        {
            if (string.IsNullOrEmpty(appId)) return Loc("RimTunesExternalPlayer_UnknownApp");
            string lower = appId.ToLowerInvariant();
            if (lower.Contains("cloudmusic")) return "网易云音乐";
            if (lower.Contains("qqmusic")) return "QQ音乐";
            if (lower.Contains("kugou")) return "酷狗音乐";
            if (lower.Contains("kuwo")) return "酷我音乐";
            if (lower.Contains("spotify")) return "Spotify";
            if (lower.Contains("foobar")) return "foobar2000";
            if (lower.Contains("musicbee")) return "MusicBee";
            string name = appId;
            int slash = name.LastIndexOfAny(new[] { '\\', '/' });
            if (slash >= 0 && slash + 1 < name.Length) name = name.Substring(slash + 1);
            if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
            return name;
        }

        public static string StatusText(string status)
        {
            switch (status)
            {
                case "Playing": return Loc("RimTunesExternalPlayer_StatusPlaying");
                case "Paused": return Loc("RimTunesExternalPlayer_StatusPaused");
                case "Stopped": return Loc("RimTunesExternalPlayer_StatusStopped");
                case "Changing": return Loc("RimTunesExternalPlayer_StatusChanging");
                default: return Loc("RimTunesExternalPlayer_StatusClosed");
            }
        }

        public static void ReportDrawError(Exception e)
        {
            if (_reportedDrawError) return;
            _reportedDrawError = true;
            Log.Warning("[RimTunes External Player] UI error: " + e);
        }

        public static void OpenExternalPage()
        {
            RimTunesApi.SetExternalPageOpen(true);
        }

        // ---------------------------------------------------------------- mini player

        /// <summary>
        /// True while an external player owns the audio: it has a session registered with Windows and
        /// the feature is on. Hotkeys and manual clicks are routed by this, not by "is playing", so a
        /// paused-but-open player keeps the controls.
        /// </summary>
        public static bool ExternalSessionActive()
        {
            if (!SmtcBridge.IsWindows) return false;
            if (SmtcSystem.ManualInternalActive) return false;
            return SmtcSystem.ExternalPresent;
        }

        /// <summary>
        /// True while the stock mini-player should show the external track's name instead of RimTunes' own.
        /// The widget itself keeps drawing normally (background, controls on hover, seek bar, drag, double click).
        /// </summary>
        public static bool ShouldReplaceOverlayText()
        {
            var settings = SmtcSettings.Current;
            if (!settings.Enabled || !settings.ShowInOverlay) return false;
            // Keyed on the session, not on "is playing": pausing 网易云 must not flip the widget
            // back to RimTunes' own song — the external player still owns the widget until it is gone.
            if (!SmtcSystem.ExternalPresent) return false;
            if (!SmtcBridge.State.HasSession) return false;
            // The user pressed play in RimTunes: the widget goes back to the internal player until
            // the external app starts playing again on its own.
            if (SmtcSystem.ManualInternalActive) return false;
            return RimTunesApi.OverlayActive;
        }

        /// <summary>
        /// Draws the mini-player's ⏮ ⏯ ⏭ row in screen coordinates, for internal *and* external playback.
        /// The stock row lives inside a GUI group whose mouse coordinates are not translated in this
        /// UnityStubs build, so its buttons silently ignore clicks; the row is suppressed and rebuilt here.
        /// </summary>
        public static void DrawOverlayControls(object view)
        {
            if (!RimTunesApi.Available) return;
            if (!RimTunesApi.OverlayActive || !RimTunesApi.OverlayVisible(view)) return;

            float scale = RimTunesApi.InterfaceScale;
            var rect = OverlayRect(view);
            if (rect.width <= 1f || rect.height <= 1f) return;

            Rect inner = rect.ContractedBy(6f * scale);
            float rowHeight = 24f * scale;
            if (inner.height < rowHeight * 1.5f) return;

            bool rimIdle = RimTunesApi.PlaybackStateName == "Stopped";
            if (!rimIdle && !RimTunesApi.AlwaysShowControls && !Mouse.IsOver(rect)) return;

            float rowY = rimIdle ? inner.y : inner.y + rowHeight;
            var row = new Rect(inner.x, rowY, inner.width, rowHeight);
            float slot = row.width * 0.2f;
            if (slot < 8f) return;
            float iconSize = Mathf.Min(slot, row.height);

            bool externalMode = ShouldReplaceOverlayText();
            var external = SmtcBridge.State;
            string rimState = RimTunesApi.PlaybackStateName;
            bool playing = externalMode ? external.IsPlaying : rimState == "Playing";

            var prevRect = new Rect(row.xMax - slot * 4f, row.y, slot, row.height);
            var playRect = new Rect(row.xMax - slot * 3f, row.y, slot, row.height);
            var nextRect = new Rect(row.xMax - slot * 2f, row.y, slot, row.height);

            Color oldColor = GUI.color;
            GUI.color = RimTunesApi.ButtonsColor;
            try
            {
                if (OverlayIconButton(prevRect, "SkipPrevious", scale, iconSize,
                        Loc(externalMode ? "RimTunesExternalPlayer_TipPrev" : "RimTunesExternalPlayer_TipRimPrev")))
                {
                    if (externalMode) SmtcBridge.Send("PREV");
                    else { SmtcSystem.NoteManualInternal(); RimTunesApi.Previous(); }
                }

                if (OverlayIconButton(playRect, playing ? "Pause" : "PlayArrow", scale, iconSize,
                        Loc(externalMode
                            ? (playing ? "RimTunesExternalPlayer_TipPause" : "RimTunesExternalPlayer_TipPlay")
                            : (playing ? "RimTunesExternalPlayer_TipRimPause" : "RimTunesExternalPlayer_TipRimPlay"))))
                {
                    if (externalMode) SmtcBridge.Send("TOGGLE");
                    else if (playing) RimTunesApi.Pause();
                    else { SmtcSystem.NoteManualInternal(); RimTunesApi.Resume(); }
                }

                if (OverlayIconButton(nextRect, "SkipNext", scale, iconSize,
                        Loc(externalMode ? "RimTunesExternalPlayer_TipNext" : "RimTunesExternalPlayer_TipRimNext")))
                {
                    if (externalMode) SmtcBridge.Send("NEXT");
                    else { SmtcSystem.NoteManualInternal(); RimTunesApi.Next(); }
                }
            }
            finally { GUI.color = oldColor; }
        }

        /// <summary>Draws one icon and reports a click using raw screen coordinates.</summary>
        static bool OverlayIconButton(Rect rect, string iconName, float scale, float iconSize, string tip)
        {
            var icon = RimTunesApi.IconTexture(iconName, 24, scale);
            if (icon != null)
            {
                var iconRect = new Rect(rect.center.x - iconSize * 0.5f, rect.center.y - iconSize * 0.5f, iconSize, iconSize);
                GUI.DrawTexture(iconRect, icon);
            }
            else
            {
                // Never leave an invisible click target behind if the icon atlas lacks the sprite.
                if (MissingOverlayIcons.Add(iconName))
                    Log.Warning("[RimTunes External Player] Material icon not found: " + iconName);
                var placeholder = new Rect(rect.center.x - iconSize * 0.25f, rect.center.y - iconSize * 0.25f, iconSize * 0.5f, iconSize * 0.5f);
                Widgets.DrawBoxSolid(placeholder, new Color(1f, 1f, 1f, 0.5f));
            }

            var current = Event.current;
            if (current == null) return false;
            if (!rect.Contains(current.mousePosition)) return false;

            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(rect, new TipSignal(tip, rect.GetHashCode()));
            if (current.type == EventType.MouseDown && current.button == 0)
            {
                current.Use();
                return true;
            }
            return false;
        }

        /// <summary>
        /// The rebuilt button row owns the mouse press, so RimTunes' own drag handling must not swallow
        /// the MouseDown event first.
        /// </summary>
        public static bool ShouldSkipOverlayDragging(Rect overlayRect)
        {
            if (!RimTunesApi.Available) return false;
            if (RimTunesApi.OverlayDragging) return false;

            var current = Event.current;
            if (current == null) return false;

            float scale = RimTunesApi.InterfaceScale;
            Rect inner = overlayRect.ContractedBy(6f * scale);
            float rowHeight = 24f * scale;
            if (inner.height < rowHeight * 1.5f) return false;

            bool rimIdle = RimTunesApi.PlaybackStateName == "Stopped";
            float rowY = rimIdle ? inner.y : inner.y + rowHeight;
            var row = new Rect(inner.x, rowY, inner.width, rowHeight);
            if (!row.Contains(current.mousePosition)) return false;
            return rimIdle || RimTunesApi.AlwaysShowControls || Mouse.IsOver(overlayRect);
        }

        static Rect OverlayRect(object view)
        {
            float scale = RimTunesApi.InterfaceScale;
            Vector2 pos = RimTunesApi.OverlayPosition(view);
            Vector2 size = RimTunesApi.OverlaySize(view);
            return new Rect(pos.x, pos.y, size.x * scale, size.y * scale);
        }

        /// <summary>
        /// Draws the stock seek bar as an empty track while the external app owns the widget: it no longer
        /// follows RimTunes' audio position and cannot be dragged, so it simply stays at zero.
        /// </summary>
        public static bool DrawExternalProgressBar(Rect rect)
        {
            if (!ShouldReplaceOverlayText()) return false;
            float scale = RimTunesApi.InterfaceScale;
            float height = Mathf.Min(20f * scale, rect.height);
            if (height < 1f) return true;

            var bar = new Rect(rect.x, rect.y + (rect.height - height) * 0.5f, rect.width, height);
            Color oldColor = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.5f);
            GUI.DrawTexture(bar, BaseContent.WhiteTex);
            GUI.color = oldColor;
            return true;
        }

        /// <summary>Text shown in the stock mini-player: "Title - Artist".</summary>
        public static string ExternalOverlayText()
        {
            var state = SmtcBridge.State;
            string title = string.IsNullOrEmpty(state.Title) ? Loc("RimTunesExternalPlayer_UnknownTrack") : state.Title;
            if (string.IsNullOrEmpty(state.Artist)) return title;
            return title + " - " + state.Artist;
        }

        /// <summary>
        /// Only needed while RimTunes has no song at all: the stock widget then draws nothing but its buttons,
        /// so the external name is put in the free lower half of the widget.
        /// </summary>
        public static void DrawOverlayNameWhenIdle(object view)
        {
            if (!ShouldReplaceOverlayText()) return;
            if (!RimTunesApi.OverlayVisible(view)) return;
            if (RimTunesApi.PlaybackStateName != "Stopped") return;

            float scale = RimTunesApi.InterfaceScale;
            Vector2 pos = RimTunesApi.OverlayPosition(view);
            Vector2 size = RimTunesApi.OverlaySize(view);
            var rect = new Rect(pos.x, pos.y, size.x * scale, size.y * scale);
            if (rect.width <= 1f || rect.height <= 1f) return;

            Rect inner = rect.ContractedBy(6f * scale);
            if (inner.width < 20f || inner.height < 24f) return;
            var textRect = new Rect(inner.x, inner.y + inner.height * 0.5f, inner.width, inner.height * 0.5f);
            DrawOverlayText(textRect, scale, ExternalOverlayText());
        }

        /// <summary>Same text style as RimTunes.UI.Overlay.SongNameDisplay (Small font scaled, left aligned).</summary>
        static void DrawOverlayText(Rect rect, float scale, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            GUIStyle label = GUI.skin.label;
            int savedSize = label.fontSize;
            TextAnchor savedAnchor = Text.Anchor;
            GameFont savedFont = Text.Font;
            Color oldColor = GUI.color;
            try
            {
                Text.Font = GameFont.Small;
                label.fontSize = Mathf.RoundToInt(label.fontSize * scale);
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = RimTunesApi.TextColor;
                Widgets.Label(rect, Text.ClampTextWithEllipsis(rect, text));
            }
            finally
            {
                label.fontSize = savedSize;
                Text.Anchor = savedAnchor;
                Text.Font = savedFont;
                GUI.color = oldColor;
            }
        }

        // ---------------------------------------------------------------- sidebar tab

        public static void DrawSidebarEntry(Rect rect)
        {
            if (!SmtcSettings.Current.Enabled) return;
            _sidebarRowRect = rect;
            try
            {
                if (Mouse.IsOver(rect)) RimTunesApi.PaintPanelHover(rect);
                var icon = RimTunesApi.IconTexture("AudioFile", 24, 1f);
                var iconRect = new Rect(rect.x + 8f, rect.y + (rect.height - 18f) * 0.5f, 18f, 18f);
                RimTunesApi.PaintIcon(iconRect, icon, RimTunesApi.TextColor);

                var labelRect = new Rect(rect.x + 34f, rect.y, rect.width - 42f, rect.height);
                TextAnchor savedAnchor = Text.Anchor;
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleLeft;
                Color oldColor = GUI.color;
                GUI.color = RimTunesApi.ExternalPageOpen ? RimTunesApi.TextColor : new Color(RimTunesApi.TextColor.r, RimTunesApi.TextColor.g, RimTunesApi.TextColor.b, 0.85f);
                Widgets.Label(labelRect, Loc("RimTunesExternalPlayer_TabLabel"));
                GUI.color = oldColor;
                Text.Anchor = savedAnchor;
                Text.Font = GameFont.Small;

                string dot = SmtcBridge.State.IsPlaying ? "●" : "";
                if (dot.Length > 0)
                {
                    var dotRect = new Rect(rect.xMax - 24f, rect.y, 18f, rect.height);
                    Text.Anchor = TextAnchor.MiddleCenter;
                    Widgets.Label(dotRect, dot);
                    Text.Anchor = savedAnchor;
                }

                if (RimTunesApi.ClickSidebarRow(rect))
                {
                    RimTunesApi.ExternalPageOpen = true;
                    OpenExternalPage();
                }
            }
            catch (Exception e) { ReportDrawError(e); }
        }

        // ---------------------------------------------------------------- main window page

        public static bool DrawPage(Rect rect)
        {
            if (!RimTunesApi.ExternalPageOpen) return false;
            try
            {
                float scale = RimTunesApi.InterfaceScale;
                var state = SmtcBridge.State;
                var sessions = SmtcBridge.Sessions;
                if (sessions == null || sessions.Length == 0)
                    sessions = state.HasSession ? new[] { state } : new ExternalPlayerState[0];

                var pageBg = RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelBase, new Color(0.13f, 0.13f, 0.15f));
                var cardBg = RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelHover, new Color(0.22f, 0.22f, 0.22f));
                var border = Lerp(pageBg, Color.white, 0.10f);
                var primary = RimTunesApi.GetThemeColor(RimTunesApi.ThemeTextPrimary, Color.white);
                var secondary = RimTunesApi.GetThemeColor(RimTunesApi.ThemeTextSecondary, new Color(0.85f, 0.85f, 0.85f));
                var muted = RimTunesApi.GetThemeColor(RimTunesApi.ThemeTextMuted, new Color(0.62f, 0.62f, 0.65f));

                Widgets.DrawBoxSolid(rect, pageBg);
                Rect inner = rect.ContractedBy(20f * scale);
                if (inner.width < 60f || inner.height < 60f) return true;

                if (sessions.Length == 0)
                {
                    DrawEmptyState(inner, primary, secondary, muted, scale);
                    return true;
                }

                // ---------------------------------------------------------------- header
                float headerH = 34f * scale;
                var headerRect = new Rect(inner.x, inner.y, inner.width, headerH);
                DrawAppChrome(headerRect, state, primary, muted, scale);

                // ---------------------------------------------------------------- body
                float footerH = (20f + 6f + 1f + 8f + 38f + 4f) * scale;
                float bodyY = headerRect.yMax + 14f * scale;
                float bodyH = (inner.yMax - footerH - 6f * scale) - bodyY;
                if (bodyH < 60f * scale)
                {
                    // very small panel: keep the header and the switcher usable
                    var thinFooter = new Rect(inner.x, inner.yMax - footerH, inner.width, footerH);
                    DrawSourceSwitcher(thinFooter, sessions, state, primary, muted, border, scale);
                    return true;
                }
                var body = new Rect(inner.x, bodyY, inner.width, bodyH);

                // One centred column: artwork, then the track information, then the transport row.
                float button = Mathf.Clamp(bodyH * 0.16f, 24f * scale, 52f * scale);
                float artMax = Mathf.Min(260f * scale, body.width * 0.62f);
                float artFloor = Mathf.Min(artMax, 24f * scale);

                float titleMax = 62f * scale;
                float titleMin = 24f * scale;
                float artistH = 26f * scale;
                float albumH = 22f * scale;
                float lead = 2f * scale;
                float gapArt = 18f * scale;
                float gapTransport = 22f * scale;

                bool hasArtist = !string.IsNullOrEmpty(state.Artist);
                bool hasAlbum = !string.IsNullOrEmpty(state.Album);

                float artSize = Mathf.Min(artMax, Mathf.Max(artFloor, bodyH * 0.42f));
                float titleH = titleMax;
                float artGap = gapArt;
                float transGap = gapTransport;
                float artTiny = Mathf.Min(artMax, 56f * scale);

                // Relax in the order that keeps the artwork as large as possible: squeeze the gaps,
                // drop the album, shrink the title, drop the artist, and only then shrink the artwork.
                int guard = 0;
                while (guard++ < 96)
                {
                    float need = (artSize > 0f ? artSize + artGap : 0f) + titleH
                                 + (hasArtist ? lead + artistH : 0f)
                                 + (hasAlbum ? lead + albumH : 0f)
                                 + transGap + button;
                    if (need <= bodyH) break;

                    if (artGap > 8f * scale) artGap = Mathf.Max(8f * scale, artGap - 2f * scale);
                    else if (transGap > 8f * scale) transGap = Mathf.Max(8f * scale, transGap - 2f * scale);
                    else if (hasAlbum) hasAlbum = false;
                    else if (titleH > titleMin) titleH = Mathf.Max(titleMin, titleH - 4f * scale);
                    else if (hasArtist) hasArtist = false;
                    else if (artSize > artTiny) artSize = Mathf.Max(artTiny, artSize - 8f * scale);
                    else if (artSize > 0f) artSize = 0f;
                    else break;
                }

                float infoH = titleH + (hasArtist ? lead + artistH : 0f) + (hasAlbum ? lead + albumH : 0f);
                float stackH = (artSize > 0f ? artSize + artGap : 0f) + infoH + transGap + button;
                float stackTop = body.y + Mathf.Max(0f, (bodyH - stackH) * 0.5f);
                float columnW = Mathf.Min(body.width, Mathf.Max(artSize, Mathf.Min(body.width, 560f * scale)));

                float infoTop = stackTop;
                if (artSize > 0f)
                {
                    var artRect = new Rect(body.center.x - artSize * 0.5f, stackTop, artSize, artSize);
                    RimTunesApi.PaintCard(artRect, cardBg, border);
                    DrawArtArtwork(artRect.ContractedBy(1f), scale);
                    infoTop = artRect.yMax + artGap;
                }

                var infoRect = new Rect(body.center.x - columnW * 0.5f, infoTop, columnW, infoH);
                DrawTrackInfo(infoRect, state, primary, secondary, muted, scale,
                    titleH, artistH, albumH, lead, hasArtist, hasAlbum);

                var transportRect = new Rect(body.x, infoRect.yMax + transGap, body.width, button);
                DrawTransport(transportRect, state, button, scale);

                // ---------------------------------------------------------------- sources
                var footerRect = new Rect(inner.x, inner.yMax - footerH, inner.width, footerH);
                DrawSourceSwitcher(footerRect, sessions, state, primary, muted, border, scale);

                return true;
            }
            catch (Exception e)
            {
                ReportDrawError(e);
                return false;
            }
        }

        static Color WithAlpha(Color color, float alpha)
        {
            color.a = alpha;
            return color;
        }

        static Color Lerp(Color a, Color b, float t)
        {
            return new Color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t,
                             a.a + (b.a - a.a) * t);
        }

        static void DrawAppChrome(Rect rect, ExternalPlayerState state, Color primary, Color muted, float scale)
        {
            // app chip
            string app = AppDisplayName(state.AppId);
            Text.Font = GameFont.Tiny;
            float chipW = Mathf.Min(rect.width * 0.5f, Text.CalcSize(app).x + 46f * scale);
            var chip = new Rect(rect.x, rect.y, chipW, rect.height);

            var chipBg = RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelBase, new Color(0.16f, 0.16f, 0.18f));
            RimTunesApi.PaintRowBg(chip, chipBg);

            var dot = new Rect(chip.x + 12f * scale, chip.center.y - 4f * scale, 8f * scale, 8f * scale);
            Widgets.DrawBoxSolid(dot, state.IsPlaying ? new Color(0.45f, 0.85f, 0.5f) : muted);

            var dotOuter = dot.ExpandedBy(3f * scale);
            RimTunesApi.PaintRowBg(dotOuter, new Color(0f, 0f, 0f, 0f));

            Text.Font = GameFont.Tiny;
            Color old = GUI.color;
            GUI.color = primary;
            Widgets.Label(new Rect(chip.x + 26f * scale, chip.y, chip.width - 30f * scale, chip.height), app);
            GUI.color = old;

            // status text
            Text.Font = GameFont.Tiny;
            GUI.color = muted;
            var statusRect = new Rect(chip.xMax + 12f * scale, rect.y, Mathf.Max(60f, rect.width - chip.width - 60f * scale), rect.height);
            Widgets.Label(statusRect, StatusText(state.Status));
            GUI.color = old;

            // settings button, right aligned
            var settingsRect = new Rect(rect.xMax - rect.height, rect.y, rect.height, rect.height);
            RimTunesApi.PaintPanelHover(settingsRect);
            if (PageIconButton(settingsRect, "Settings", RimTunesApi.ButtonsColor, Loc("RimTunesExternalPlayer_TipSettings")))
                OpenSettings();
        }

        /// <summary>Title / artist / album, centred horizontally, stacked from the top of the rect.</summary>
        static void DrawTrackInfo(Rect rect, ExternalPlayerState state, Color primary, Color secondary, Color muted,
            float scale, float titleH, float artistH, float albumH, float lead, bool hasArtist, bool hasAlbum)
        {
            Color old = GUI.color;
            TextAnchor oldAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;

            Text.Font = GameFont.Medium;
            string title = string.IsNullOrEmpty(state.Title) ? Loc("RimTunesExternalPlayer_UnknownTrack") : state.Title;
            var titleRect = new Rect(rect.x, rect.y, rect.width, titleH);
            GUI.color = primary;
            Widgets.Label(titleRect, Text.ClampTextWithEllipsis(titleRect, title));
            GUI.color = old;

            float y = titleRect.yMax + lead;

            if (hasArtist)
            {
                Text.Font = GameFont.Small;
                GUI.color = secondary;
                var artistRect = new Rect(rect.x, y, rect.width, artistH);
                Widgets.Label(artistRect, Text.ClampTextWithEllipsis(artistRect, state.Artist));
                GUI.color = old;
                y = artistRect.yMax + lead;
            }

            if (hasAlbum)
            {
                Text.Font = GameFont.Tiny;
                GUI.color = muted;
                var albumRect = new Rect(rect.x, y, rect.width, albumH);
                Widgets.Label(albumRect, Text.ClampTextWithEllipsis(albumRect, state.Album));
                GUI.color = old;
            }

            Text.Anchor = oldAnchor;
            Text.Font = GameFont.Small;
        }

        /// <summary>Previous / play-pause / next, centred horizontally under the track information.</summary>
        static void DrawTransport(Rect area, ExternalPlayerState state, float button, float scale)
        {
            float gap = button * 0.30f;
            float rowW = button * 3f + gap * 2f;
            float x = area.center.x - rowW * 0.5f;
            float y = area.y;

            var prevRect = new Rect(x, y, button, button);
            var playRect = new Rect(x + button + gap, y, button, button);
            var nextRect = new Rect(x + (button + gap) * 2f, y, button, button);

            Color buttons = RimTunesApi.ButtonsColor;
            RimTunesApi.PaintPanelHover(playRect.ExpandedBy(2f * scale));

            TextAnchor oldAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;

            if (PageIconButton(prevRect, "SkipPrevious", state.CanPrev ? buttons : WithAlpha(buttons, 0.35f),
                    Loc("RimTunesExternalPlayer_TipPrev")))
                SmtcBridge.Send("PREV");

            if (PageIconButton(playRect, state.IsPlaying ? "Pause" : "PlayArrow", buttons,
                    state.IsPlaying ? Loc("RimTunesExternalPlayer_TipPause") : Loc("RimTunesExternalPlayer_TipPlay")))
                SmtcBridge.Send(state.IsPlaying ? "PAUSE" : "PLAY");

            if (PageIconButton(nextRect, "SkipNext", state.CanNext ? buttons : WithAlpha(buttons, 0.35f),
                    Loc("RimTunesExternalPlayer_TipNext")))
                SmtcBridge.Send("NEXT");

            Text.Anchor = oldAnchor;
        }

        static void DrawSourceSwitcher(Rect rect, ExternalPlayerState[] sessions, ExternalPlayerState current,
                                       Color primary, Color muted, Color border, float scale)
        {
            Text.Font = GameFont.Tiny;
            Color old = GUI.color;

            float captionH = 20f * scale;
            GUI.color = muted;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, captionH), Loc("RimTunesExternalPlayer_Sources"));
            GUI.color = old;

            float dividerY = rect.y + captionH + 6f * scale;
            RimTunesApi.PaintDivider(new Rect(rect.x, dividerY, rect.width, 1f), border);

            float pillH = Mathf.Min(38f * scale, Mathf.Max(20f * scale, rect.yMax - (dividerY + 8f * scale)));
            float x = rect.x;
            float y = dividerY + 8f * scale;
            float maxX = rect.xMax;

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;

            for (int i = 0; i < sessions.Length; i++)
            {
                var session = sessions[i];
                if (session == null) continue;

                string name = AppDisplayName(session.AppId);
                float width = Text.CalcSize(name).x + 58f * scale;
                if (x + width > maxX)
                {
                    // no room left: the rest of the list is reachable through the settings tab
                    break;
                }

                var pill = new Rect(x, y, width, pillH);
                bool active = string.Equals(session.AppId, current.AppId, StringComparison.OrdinalIgnoreCase);

                var fill = active
                    ? RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelHover, new Color(0.24f, 0.24f, 0.26f))
                    : RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelBase, new Color(0.16f, 0.16f, 0.18f));
                RimTunesApi.PaintCard(pill, fill, active ? WithAlpha(RimTunesApi.ButtonsColor, 0.55f) : WithAlpha(border, 0.5f));

                var dot = new Rect(pill.x + 12f * scale, pill.center.y - 3.5f * scale, 7f * scale, 7f * scale);
                Widgets.DrawBoxSolid(dot, session.IsPlaying ? new Color(0.45f, 0.85f, 0.5f) : muted);

                Text.Font = GameFont.Tiny;
                GUI.color = active ? primary : muted;
                Widgets.Label(new Rect(pill.x + 24f * scale, pill.y, pill.width - 30f * scale, pill.height), name);
                GUI.color = old;

                if (Widgets.ButtonInvisible(pill))
                {
                    bool switched = !active;
                    SmtcBridge.Select(session.AppId);
                    if (switched) TooltipHandler.TipRegion(pill, new TipSignal(Loc("RimTunesExternalPlayer_TipSwitchSource"), pill.GetHashCode()));
                }
                else
                {
                    TooltipHandler.TipRegion(pill, new TipSignal(Loc("RimTunesExternalPlayer_TipSwitchSource"), pill.GetHashCode()));
                }

                x += width + 10f * scale;
            }

            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;
        }

        static void DrawEmptyState(Rect inner, Color primary, Color secondary, Color muted, float scale)
        {
            var card = new Rect(inner.x, inner.y, inner.width, Mathf.Min(inner.height, 330f * scale));
            var cardBg = RimTunesApi.GetThemeColor(RimTunesApi.ThemePanelHover, new Color(0.2f, 0.2f, 0.22f));
            RimTunesApi.PaintCard(card, cardBg, Lerp(cardBg, Color.white, 0.08f));

            var icon = RimTunesApi.IconTexture("LibraryMusic", 24, 1f);
            float iconSize = 64f * scale;
            var iconRect = new Rect(card.center.x - iconSize * 0.5f, card.y + 26f * scale, iconSize, iconSize);
            Color old = GUI.color;
            GUI.color = WithAlpha(primary, 0.85f);
            if (icon != null) GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, true);
            else Widgets.DrawBoxSolid(iconRect, WithAlpha(primary, 0.2f));
            GUI.color = old;

            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperCenter;
            GUI.color = primary;
            Widgets.Label(new Rect(card.x, iconRect.yMax + 8f * scale, card.width, 34f * scale),
                          Loc("RimTunesExternalPlayer_PageEmptyTitle"));
            GUI.color = old;

            Text.Font = GameFont.Small;
            GUI.color = secondary;
            var bodyRect = new Rect(card.x + 30f * scale, iconRect.yMax + 44f * scale,
                                    card.width - 60f * scale, 56f * scale);
            Widgets.Label(bodyRect, Loc("RimTunesExternalPlayer_PageEmptyBody"));
            GUI.color = old;

            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font = GameFont.Small;

            var button = new Rect(card.center.x - 90f * scale, bodyRect.yMax + 10f * scale, 180f * scale, 30f * scale);
            if (Widgets.ButtonText(button, Loc("RimTunesExternalPlayer_OpenSettings"))) OpenSettings();
        }

        static bool PageIconButton(Rect rect, string iconName, Color tint, string tip)
        {
            Color oldColor = GUI.color;
            bool clicked;
            try
            {
                GUI.color = tint;
                clicked = RimTunesApi.DrawIconButton(rect, RimTunesApi.IconTexture(iconName, 24, 1f), Mathf.Min(rect.width, rect.height) * 0.8f);
            }
            finally { GUI.color = oldColor; }
            if (!string.IsNullOrEmpty(tip)) TooltipHandler.TipRegion(rect, new TipSignal(tip, rect.GetHashCode()));
            return clicked;
        }

        static void DrawArtArtwork(Rect rect, float scale)
        {
            DrawArt(rect, scale);
        }

        static void DrawArt(Rect rect, float scale)
        {
            if (SmtcSettings.Current.ShowAlbumArt && SmtcBridge.ArtTexture != null)
            {
                GUI.DrawTexture(rect, SmtcBridge.ArtTexture, ScaleMode.ScaleAndCrop, true);
                return;
            }
            Color oldColor = GUI.color;
            GUI.color = new Color(1f, 1f, 1f, 0.10f);
            Widgets.DrawBoxSolid(rect, GUI.color);
            GUI.color = oldColor;
            var icon = RimTunesApi.IconTexture("AudioFile", 24, 1f);
            if (icon != null)
            {
                var iconRect = new Rect(rect.center.x - rect.height * 0.18f, rect.center.y - rect.height * 0.18f, rect.height * 0.36f, rect.height * 0.36f);
                GUI.color = RimTunesApi.TextColor;
                GUI.DrawTexture(iconRect, icon, ScaleMode.ScaleToFit, true);
                GUI.color = oldColor;
            }
        }

        // ---------------------------------------------------------------- settings tab

        public static void DrawSettingsTab(Rect rect)
        {
            try
            {
                var sections = BuildSettingsSections();
                if (sections != null && RimTunesApi.DrawSettingSections(rect, ref _settingsScroll, sections)) return;
                DrawSettingsTabFallback(rect);
            }
            catch (Exception e)
            {
                ReportDrawError(e);
            }
        }

        /// <summary>
        /// Builds the page out of RimTunes' own SettingControl objects, so it renders exactly like the
        /// built-in settings tabs (section headers, hover rows, checkboxes, buttons).
        /// </summary>
        static List<KeyValuePair<string, List<object>>> BuildSettingsSections()
        {
            if (!RimTunesApi.SettingsUiReady) return null;
            var s = SmtcSettings.Current;

            var status = new List<object>
            {
                RimTunesApi.NewLabelControl(StatusLine()),
                RimTunesApi.NewButtonControl(Loc("RimTunesExternalPlayer_Restart"), Loc("RimTunesExternalPlayer_RestartDesc"), () =>
                {
                    SmtcBridge.Stop();
                    SmtcBridge.Start();
                })
            };

            var general = new List<object>
            {
                RimTunesApi.NewCheckboxControl(Loc("RimTunesExternalPlayer_Enable"), Loc("RimTunesExternalPlayer_EnableDesc"),
                    () => s.Enabled, value =>
                    {
                        s.Enabled = value;
                        s.Save();
                        if (value) SmtcBridge.Start();
                        else SmtcBridge.Stop();
                    }),
                RimTunesApi.NewCheckboxControl(Loc("RimTunesExternalPlayer_ShowOverlay"), Loc("RimTunesExternalPlayer_ShowOverlayDesc"),
                    () => s.ShowInOverlay, value => { s.ShowInOverlay = value; s.Save(); }),
                RimTunesApi.NewCheckboxControl(Loc("RimTunesExternalPlayer_ShowArt"), Loc("RimTunesExternalPlayer_ShowArtDesc"),
                    () => s.ShowAlbumArt, value => { s.ShowAlbumArt = value; s.Save(); }),
                RimTunesApi.NewCheckboxControl(Loc("RimTunesExternalPlayer_Verbose"), Loc("RimTunesExternalPlayer_VerboseDesc"),
                    () => s.VerboseLogging, value => { s.VerboseLogging = value; s.Save(); })
            };

            var result = new List<KeyValuePair<string, List<object>>>();
            AddSection(result, Loc("RimTunesExternalPlayer_SectionStatus"), status);
            AddSection(result, Loc("RimTunesExternalPlayer_SectionGeneral"), general);
            return result;
        }

        static void AddSection(List<KeyValuePair<string, List<object>>> sections, string title, List<object> controls)
        {
            controls.RemoveAll(control => control == null);
            if (controls.Count == 0) return;
            sections.Add(new KeyValuePair<string, List<object>>(title, controls));
        }

        /// <summary>Plain layout used only if RimTunes' settings framework cannot be reflected.</summary>
        static void DrawSettingsTabFallback(Rect rect)
        {
            var s = SmtcSettings.Current;
            float width = rect.width - 20f;
            var content = new Rect(0f, 0f, width, 560f);
            Widgets.BeginScrollView(rect, ref _settingsScroll, content);

            float y = 0f;
            y = Section(content.x, y, width, Loc("RimTunesExternalPlayer_SectionStatus"));
            y = Label(content.x, y, width, StatusLine());
            y = Button(content.x, y, width, Loc("RimTunesExternalPlayer_Restart"), () =>
            {
                SmtcBridge.Stop();
                SmtcBridge.Start();
            });

            y += 6f;
            y = Section(content.x, y, width, Loc("RimTunesExternalPlayer_SectionGeneral"));
            y = Checkbox(content.x, y, width, "RimTunesExternalPlayer_Enable", "RimTunesExternalPlayer_EnableDesc", () => s.Enabled, value =>
            {
                s.Enabled = value;
                s.Save();
                if (value) SmtcBridge.Start();
                else SmtcBridge.Stop();
            });
            y = Checkbox(content.x, y, width, "RimTunesExternalPlayer_ShowOverlay", "RimTunesExternalPlayer_ShowOverlayDesc", () => s.ShowInOverlay, value => { s.ShowInOverlay = value; s.Save(); });
            y = Checkbox(content.x, y, width, "RimTunesExternalPlayer_ShowArt", "RimTunesExternalPlayer_ShowArtDesc", () => s.ShowAlbumArt, value => { s.ShowAlbumArt = value; s.Save(); });
            y = Checkbox(content.x, y, width, "RimTunesExternalPlayer_Verbose", "RimTunesExternalPlayer_VerboseDesc", () => s.VerboseLogging, value => { s.VerboseLogging = value; s.Save(); });

            content.height = Mathf.Max(y + 20f, rect.height);
            Widgets.EndScrollView();
        }

        static string StatusLine()
        {
            var state = SmtcBridge.State;
            if (!SmtcBridge.IsWindows) return Loc("RimTunesExternalPlayer_NotWindows");
            if (!SmtcBridge.Running)
            {
                string extra = string.IsNullOrEmpty(SmtcBridge.LastError) ? "" : " (" + SmtcBridge.LastError + ")";
                return Loc("RimTunesExternalPlayer_HelperNotRunning") + extra;
            }
            if (!state.HasSession) return Loc("RimTunesExternalPlayer_NoSession");
            string artist = string.IsNullOrEmpty(state.Artist) ? "" : " — " + state.Artist;
            return AppDisplayName(state.AppId) + " · " + state.Title + artist + "  [" + StatusText(state.Status) + "]";
        }

        public static void OpenSettings()
        {
            try
            {
                object window = RimTunesApi.CreateSettingsWindow();
                if (window == null) return;
                Find.WindowStack.Add((Window)window);
                RimTunesApi.SelectTab(window, "externalplayer");
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Could not open RimTunes settings: " + e.Message);
            }
        }

        static float Section(float x, float y, float width, string title)
        {
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(x, y, width, 28f), title);
            Text.Font = GameFont.Small;
            return y + 30f;
        }

        static float Label(float x, float y, float width, string text)
        {
            var rect = new Rect(x, y, width, Mathf.Max(24f, Text.CalcHeight(text, width)));
            Widgets.Label(rect, text);
            return y + rect.height + 4f;
        }

        static float Button(float x, float y, float width, string label, Action action)
        {
            var rect = new Rect(x, y, Mathf.Min(width, 260f), 26f);
            if (Widgets.ButtonText(rect, label)) action();
            return y + 32f;
        }

        static float Checkbox(float x, float y, float width, string key, string tipKey, Func<bool> get, Action<bool> set)
        {
            var rect = new Rect(x, y, width, 24f);
            bool value = get();
            bool before = value;
            Widgets.CheckboxLabeled(rect, Loc(key), ref value);
            if (value != before) set(value);
            TooltipHandler.TipRegion(rect, new TipSignal(Loc(tipKey), rect.GetHashCode()));
            return y + 28f;
        }
    }
}
