using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimTunes.ExternalPlayer
{
    /// <summary>
    /// Reflection bridge to RimTunes. The mod ships without source, so every member is
    /// bound by name once at startup and missing pieces fail gracefully.
    /// </summary>
    public static class RimTunesApi
    {
        public const string ExternalPageId = "__rimtunes_external_player";

        public static bool Available { get; private set; }
        static bool _initialized;
        public static string FailureReason { get; private set; }

        public static Type ModType, SettingsType, RuntimeType, PlaybackServiceType;
        public static Type HotkeyManagerType, KeyBindingUtilType, KeyBindingType, ControlsViewType;
        public static Type OverlayViewType, PlayerType, SettingsWindowType, DialogPanelType, SongNameDisplayType;
        public static Type PlayerControlsType, SeekBarType, OverlayWidgetType, DraggableWindowType;
        public static Type MaterialIconsType, MaterialIconType, WidgetExtensionsType;
        public static Type MainWindowType, SidebarPanelType, SidebarRendererType, SongListType;
        public static Type FlexPaintType, ThemeType, WellKnownPlaylistsType, StorageLocatorType;

        static PropertyInfo _propInstance, _propRuntime, _propPlaybackService, _propState;
        static PropertyInfo _propOverlayActive, _propPosition, _propSize, _propStorage, _propPlaylists;
        static MethodInfo _methodPause, _methodResume, _methodWithTab, _methodSelectTab, _methodDrawButton, _methodAtScaled;
        static MethodInfo _methodEventMatchesBinding;
        static FieldInfo _fieldPauseHotkey, _fieldNextHotkey, _fieldPrevHotkey;
        static MethodInfo _methodOnPlaylistSelected, _methodNext, _methodPrevious;
        static PropertyInfo _propOverlayWidget, _propOverlayDragging;
        static FieldInfo _fieldScale, _fieldBackground, _fieldText, _fieldButtons, _fieldOverlayVisible, _fieldAlwaysShowControls;
        static FieldInfo _fieldTabDrawers, _fieldMainSelected, _fieldSidebarSelected, _fieldSidebarOnSelected;
        static FieldInfo _sidePlaylistManager;

        static readonly Dictionary<string, PropertyInfo> IconProperties = new Dictionary<string, PropertyInfo>();
        static readonly Dictionary<string, Texture2D> IconTextures = new Dictionary<string, Texture2D>();
        static readonly HashSet<string> MissingIcons = new HashSet<string>();

        public static string RemoteSongsPlaylistId { get; private set; } = "remote";

        public static bool ExternalPageOpen { get; set; }

        static readonly MethodInfo[] Flex =
        {
            null, null, null, null, null
        };
        public static MethodInfo FlexBg, FlexHover, FlexIcon, FlexLabel, FlexClick, FlexMuted;
        public static MethodInfo FlexBgColor, FlexBgDarkest, FlexBorder, FlexDivH;
        public static FieldInfo ThemePanelHover, ThemePanelBase, ThemeTextPrimary, ThemeTextSecondary, ThemeTextMuted;

        public static void Init()
        {
            if (_initialized) return;
            _initialized = true;
            try
            {
                ModType = AccessTools.TypeByName("RimTunes.RimTunesMod");
                SettingsType = AccessTools.TypeByName("RimTunes.Configuration.Settings");
                RuntimeType = AccessTools.TypeByName("RimTunes.Infrastructure.RimTunesRuntime");
                PlaybackServiceType = AccessTools.TypeByName("RimTunes.Playback.PlaybackService");
                OverlayViewType = AccessTools.TypeByName("RimTunes.UI.Overlay.MusicOverlayView");
                SongNameDisplayType = AccessTools.TypeByName("RimTunes.UI.Overlay.SongNameDisplay");
                PlayerControlsType = AccessTools.TypeByName("RimTunes.UI.Overlay.PlayerControlsView");
                SeekBarType = AccessTools.TypeByName("RimTunes.UI.Overlay.SeekBar");
                OverlayWidgetType = AccessTools.TypeByName("RimTunes.UI.Overlay.MusicOverlay");
                DraggableWindowType = AccessTools.TypeByName("RimTunes.UI.Overlay.DraggableWindow");
                PlayerType = AccessTools.TypeByName("RimTunes.UI.Main.Player");
                SettingsWindowType = AccessTools.TypeByName("RimTunes.UI.Settings.SettingsWindow");
                DialogPanelType = AccessTools.TypeByName("RimTunes.UI.Dialogs.RimDialogPanel");
                MaterialIconsType = AccessTools.TypeByName("RimTunes.Configuration.MaterialIcons");
                MaterialIconType = AccessTools.TypeByName("RimTunes.Configuration.MaterialIcon");
                WidgetExtensionsType = AccessTools.TypeByName("RimTunes.UI.Extensions.WidgetExtensions");
                MainWindowType = AccessTools.TypeByName("RimTunes.UI.Main.MainWindow");
                SidebarPanelType = AccessTools.TypeByName("RimTunes.UI.Sidebar.SidebarPanel");
                SidebarRendererType = AccessTools.TypeByName("RimTunes.UI.Sidebar.SidebarRenderer");
                SongListType = AccessTools.TypeByName("RimTunes.UI.Main.SongList");
                FlexPaintType = AccessTools.TypeByName("RimTunes.UI.Extensions.FlexPaint");
                ThemeType = AccessTools.TypeByName("RimTunes.UI.Main.Theme");
                WellKnownPlaylistsType = AccessTools.TypeByName("RimTunes.Domain.WellKnownPlaylists");
                StorageLocatorType = AccessTools.TypeByName("RimTunes.Storage.StorageLocator");
                HotkeyManagerType = AccessTools.TypeByName("RimTunes.Input.HotkeyManager");
                KeyBindingUtilType = AccessTools.TypeByName("RimTunes.Input.KeyBindingUtil");
                ControlsViewType = AccessTools.TypeByName("RimTunes.UI.Controls.MusicPlayerControlsView");
                KeyBindingType = AccessTools.TypeByName("RimTunes.Domain.KeyBinding");
                var gameCompType = AccessTools.TypeByName("RimTunes.GameComp_MusicManager");

                if (ModType == null || SettingsType == null || RuntimeType == null || PlaybackServiceType == null ||
                    OverlayViewType == null || PlayerType == null || SettingsWindowType == null || DialogPanelType == null ||
                    MaterialIconsType == null || MaterialIconType == null || WidgetExtensionsType == null ||
                    MainWindowType == null || SidebarPanelType == null || SidebarRendererType == null ||
                    SongListType == null || FlexPaintType == null || ThemeType == null)
                {
                    FailureReason = "RimTunes types not found";
                    return;
                }

                _propInstance = AccessTools.Property(ModType, "Instance");
                _propRuntime = AccessTools.Property(ModType, "Runtime");
                _propPlaybackService = AccessTools.Property(RuntimeType, "PlaybackService");
                _propState = AccessTools.Property(PlaybackServiceType, "State");
                if (gameCompType != null) _propOverlayActive = AccessTools.Property(gameCompType, "Active");
                _propPosition = AccessTools.Property(OverlayViewType, "Position");
                _propSize = AccessTools.Property(OverlayViewType, "Size");
                _propStorage = AccessTools.Property(RuntimeType, "Storage");
                if (StorageLocatorType != null) _propPlaylists = AccessTools.Property(StorageLocatorType, "Playlists");

                _methodPause = AccessTools.Method(PlaybackServiceType, "Pause");
                if (KeyBindingType != null && KeyBindingUtilType != null)
                    _methodEventMatchesBinding = AccessTools.Method(KeyBindingUtilType, "EventMatchesBinding",
                        new[] { typeof(Event), KeyBindingType });
                if (SettingsType != null)
                {
                    _fieldPauseHotkey = AccessTools.Field(SettingsType, "PauseHotkey");
                    _fieldNextHotkey = AccessTools.Field(SettingsType, "NextSongHotkey");
                    _fieldPrevHotkey = AccessTools.Field(SettingsType, "PreviousSongHotkey");
                }
                _methodResume = AccessTools.Method(PlaybackServiceType, "Resume");
                _methodNext = AccessTools.Method(PlaybackServiceType, "Next", new Type[0]);
                _methodPrevious = AccessTools.Method(PlaybackServiceType, "Previous", new Type[0]);
                _methodWithTab = AccessTools.Method(DialogPanelType, "WithTab", new[] { typeof(string), typeof(string), typeof(Texture2D), typeof(Action<Rect>) });
                _methodSelectTab = AccessTools.Method(DialogPanelType, "SelectTab");
                _methodDrawButton = AccessTools.Method(WidgetExtensionsType, "DrawButton", new[] { typeof(Rect), typeof(Texture2D), typeof(float) });
                _methodAtScaled = AccessTools.Method(MaterialIconType, "AtScaled", new[] { typeof(int), typeof(float) });
                _methodOnPlaylistSelected = AccessTools.Method(MainWindowType, "OnPlaylistSelected", new[] { typeof(string) });

                _fieldScale = AccessTools.Field(SettingsType, "InterfaceScale");
                _fieldBackground = AccessTools.Field(SettingsType, "BackgroundColor");
                _fieldText = AccessTools.Field(SettingsType, "TextColor");
                _fieldButtons = AccessTools.Field(SettingsType, "ButtonsColor");
                _fieldOverlayVisible = AccessTools.Field(OverlayViewType, "_isOverlayVisible");
                _fieldAlwaysShowControls = AccessTools.Field(SettingsType, "AlwaysShowControls");
                if (OverlayWidgetType != null) _propOverlayWidget = AccessTools.Property(OverlayWidgetType, "Widget");
                if (DraggableWindowType != null) _propOverlayDragging = AccessTools.Property(DraggableWindowType, "IsDragging");
                _fieldTabDrawers = AccessTools.Field(DialogPanelType, "_tabDrawers");
                _fieldMainSelected = AccessTools.Field(MainWindowType, "selectedPlaylistId");
                _fieldSidebarSelected = AccessTools.Field(SidebarPanelType, "selectedPlaylistId");
                _fieldSidebarOnSelected = AccessTools.Field(SidebarPanelType, "onPlaylistSelected");
                _sidePlaylistManager = AccessTools.Field(SidebarPanelType, "playlistManager");

                if (WellKnownPlaylistsType != null)
                {
                    var idField = AccessTools.Field(WellKnownPlaylistsType, "RemoteSongsId");
                    if (idField != null)
                    {
                        try
                        {
                            var value = idField.GetValue(null) as string;
                            if (!string.IsNullOrEmpty(value)) RemoteSongsPlaylistId = value;
                        }
                        catch { }
                    }
                }

                FlexBg = AccessTools.Method(FlexPaintType, "Bg", new[] { typeof(Rect) });
                FlexBgColor = AccessTools.Method(FlexPaintType, "Bg", new[] { typeof(Rect), typeof(Color) });
                FlexBgDarkest = AccessTools.Method(FlexPaintType, "BgDarkest", new[] { typeof(Rect) });
                FlexBorder = AccessTools.Method(FlexPaintType, "Border", new[] { typeof(Rect), typeof(Color?) });
                FlexDivH = AccessTools.Method(FlexPaintType, "DivH", new[] { typeof(Rect), typeof(Color?) });
                FlexHover = AccessTools.Method(FlexPaintType, "Hover", new[] { typeof(Rect), typeof(Color?) });
                FlexibleIcon();
                FlexLabel = AccessTools.Method(FlexPaintType, "Label", new[] { typeof(Rect), typeof(string), typeof(Color?), typeof(GameFont), typeof(TextAnchor) });
                FlexClick = AccessTools.Method(FlexPaintType, "Click", new[] { typeof(Rect) });
                FlexMuted = AccessTools.Method(FlexPaintType, "Muted", new[] { typeof(Rect), typeof(string), typeof(GameFont), typeof(TextAnchor) });

                if (ThemeType != null)
                {
                    ThemePanelHover = AccessTools.Field(ThemeType, "PanelHover");
                    ThemePanelBase = AccessTools.Field(ThemeType, "PanelBase");
                    ThemeTextPrimary = AccessTools.Field(ThemeType, "TextPrimary");
                    ThemeTextSecondary = AccessTools.Field(ThemeType, "TextSecondary");
                    ThemeTextMuted = AccessTools.Field(ThemeType, "TextMuted");
                }

                Available = _propInstance != null && _propRuntime != null && _propPlaybackService != null &&
                            _propState != null && _propOverlayActive != null && _propPosition != null &&
                            _propSize != null && _methodPause != null && _methodResume != null &&
                            _methodWithTab != null && _methodDrawButton != null && _methodAtScaled != null &&
                            _fieldScale != null && _fieldBackground != null && _fieldText != null &&
                            _fieldButtons != null && _fieldOverlayVisible != null &&
                            _methodOnPlaylistSelected != null && _fieldMainSelected != null;
                if (!Available) FailureReason = "RimTunes members missing";
            }
            catch (Exception e)
            {
                FailureReason = e.Message;
                Available = false;
            }
            InitSettingsUi();
        }

        // ----- native settings framework (RimTunes.UI.Settings) -----

        static Type _settingControlType, _checkboxControlType, _labelControlType, _buttonControlType, _customControlType;
        static Type _sectionTupleType, _sectionListType, _controlListType;
        static MethodInfo _methodDrawSections;
        static bool _settingsUiInit, _settingsUiFailed;

        /// <summary>True when RimTunes' own section/checkbox/button controls could be bound.</summary>
        public static bool SettingsUiReady { get; private set; }

        static void InitSettingsUi()
        {
            if (_settingsUiInit) return;
            _settingsUiInit = true;
            try
            {
                var layout = AccessTools.TypeByName("RimTunes.UI.Settings.SectionLayout");
                _settingControlType = AccessTools.TypeByName("RimTunes.UI.Settings.SettingControl");
                _checkboxControlType = AccessTools.TypeByName("RimTunes.UI.Settings.CheckboxControl");
                _labelControlType = AccessTools.TypeByName("RimTunes.UI.Settings.LabelControl");
                _buttonControlType = AccessTools.TypeByName("RimTunes.UI.Settings.ButtonControl");
                _customControlType = AccessTools.TypeByName("RimTunes.UI.Settings.CustomControl");
                if (layout == null || _settingControlType == null || _checkboxControlType == null ||
                    _labelControlType == null || _buttonControlType == null) return;

                _controlListType = typeof(List<>).MakeGenericType(_settingControlType);
                _sectionTupleType = typeof(ValueTuple<,>).MakeGenericType(typeof(string), _controlListType);
                _sectionListType = typeof(List<>).MakeGenericType(_sectionTupleType);

                var sectionsParameter = typeof(IReadOnlyList<>).MakeGenericType(_sectionTupleType);
                _methodDrawSections = AccessTools.Method(layout, "DrawSections",
                    new[] { typeof(Rect), typeof(Vector2).MakeByRefType(), sectionsParameter });
                if (_methodDrawSections == null) return;

                SettingsUiReady = true;
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Settings controls unavailable, using simple layout: " + e.Message);
            }
        }

        static void SettingsUiFailed(Exception e)
        {
            if (_settingsUiFailed) return;
            _settingsUiFailed = true;
            SettingsUiReady = false;
            Log.Warning("[RimTunes External Player] Could not use RimTunes settings controls: " + e.Message);
        }

        static object NewControl(Type type, params object[] arguments)
        {
            if (!SettingsUiReady || type == null) return null;
            try { return Activator.CreateInstance(type, arguments); }
            catch (Exception e) { SettingsUiFailed(e); return null; }
        }

        public static object NewLabelControl(string text)
        {
            return NewControl(_labelControlType, text ?? "");
        }

        public static object NewCheckboxControl(string label, string tooltip, Func<bool> getter, Action<bool> setter)
        {
            return NewControl(_checkboxControlType, label ?? "", tooltip ?? "", getter, setter);
        }

        public static object NewButtonControl(string label, string tooltip, Action action)
        {
            return NewControl(_buttonControlType, label ?? "", tooltip ?? "", action);
        }

        /// <summary>Draws a RimTunes-style scrollable settings page. Returns false when unavailable.</summary>
        public static bool DrawSettingSections(Rect rect, ref Vector2 scroll, List<KeyValuePair<string, List<object>>> sections)
        {
            if (!SettingsUiReady || sections == null) return false;
            try
            {
                var list = (System.Collections.IList)Activator.CreateInstance(_sectionListType);
                foreach (var section in sections)
                {
                    var controls = (System.Collections.IList)Activator.CreateInstance(_controlListType);
                    foreach (var control in section.Value)
                    {
                        if (control != null) controls.Add(control);
                    }
                    list.Add(Activator.CreateInstance(_sectionTupleType, section.Key ?? "", controls));
                }

                var arguments = new object[] { rect, scroll, list };
                _methodDrawSections.Invoke(null, arguments);
                scroll = (Vector2)arguments[1];
                return true;
            }
            catch (Exception e)
            {
                SettingsUiFailed(e);
                return false;
            }
        }

        static void FlexibleIcon()
        {
            try
            {
                foreach (var m in FlexPaintType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
                {
                    if (m.Name != "Icon") continue;
                    var pars = m.GetParameters();
                    if (pars.Length == 3) { FlexIcon = m; return; }
                }
            }
            catch { }
        }

        // ----- settings / playback -----

        static object Instance
        {
            get { try { return _propInstance == null ? null : _propInstance.GetValue(null, null); } catch { return null; } }
        }

        static object Runtime
        {
            get
            {
                var instance = Instance;
                if (instance == null) return null;
                try { return _propRuntime.GetValue(instance, null); } catch { return null; }
            }
        }

        public static object PlaybackService
        {
            get
            {
                var runtime = Runtime;
                if (runtime == null) return null;
                try { return _propPlaybackService.GetValue(runtime, null); } catch { return null; }
            }
        }

        static object Settings
        {
            get
            {
                var instance = Instance;
                if (instance == null) return null;
                try { return AccessTools.Property(ModType, "Settings").GetValue(instance, null); } catch { return null; }
            }
        }

        public static float InterfaceScale
        {
            get { var s = Settings; if (s == null) return 1f; try { return (float)_fieldScale.GetValue(s); } catch { return 1f; } }
        }

        public static Color BackgroundColor
        {
            get { var s = Settings; if (s == null) return new Color(0.1f, 0.1f, 0.1f, 0.9f); try { return (Color)_fieldBackground.GetValue(s); } catch { return Color.black; } }
        }

        public static Color TextColor
        {
            get { var s = Settings; if (s == null) return Color.white; try { return (Color)_fieldText.GetValue(s); } catch { return Color.white; } }
        }

        public static Color ButtonsColor
        {
            get { var s = Settings; if (s == null) return Color.white; try { return (Color)_fieldButtons.GetValue(s); } catch { return Color.white; } }
        }

        public static string PlaybackStateName
        {
            get
            {
                var service = PlaybackService;
                if (service == null) return "Stopped";
                try { var value = _propState.GetValue(service, null); return value == null ? "Stopped" : value.ToString(); }
                catch { return "Stopped"; }
            }
        }

        public static void Pause()
        {
            try { var service = PlaybackService; if (service != null) _methodPause.Invoke(service, null); }
            catch { }
        }

        public static void Resume()
        {
            try { var service = PlaybackService; if (service != null) _methodResume.Invoke(service, null); }
            catch { }
        }

        /// <summary>True when every piece needed to sniff RimTunes' hotkeys resolved.</summary>
        public static bool HotkeysAvailable
        {
            get
            {
                return _methodEventMatchesBinding != null &&
                       _fieldPauseHotkey != null && _fieldNextHotkey != null && _fieldPrevHotkey != null;
            }
        }

        /// <summary>
        /// Maps a RimTunes key binding to the action it belongs to, so a hotkey press can be forwarded
        /// to the external player instead of RimTunes. Returns null for bindings we do not touch.
        /// </summary>
        public static string HotkeyActionFor(object binding)
        {
            if (binding == null) return null;
            try
            {
                object settings = Settings;
                if (settings == null) return null;
                if (Equals(_fieldPauseHotkey.GetValue(settings), binding)) return "Pause";
                if (Equals(_fieldNextHotkey.GetValue(settings), binding)) return "Next";
                if (Equals(_fieldPrevHotkey.GetValue(settings), binding)) return "Prev";
            }
            catch { }
            return null;
        }

        public static bool EventMatchesBinding(Event evt, object binding)
        {
            if (evt == null || binding == null || _methodEventMatchesBinding == null) return false;
            try { return (bool)_methodEventMatchesBinding.Invoke(null, new[] { evt, binding }); }
            catch { return false; }
        }

        public static void Next()
        {
            try { var service = PlaybackService; if (service != null) _methodNext.Invoke(service, null); }
            catch { }
        }

        public static void Previous()
        {
            try { var service = PlaybackService; if (service != null) _methodPrevious.Invoke(service, null); }
            catch { }
        }

        public static bool OverlayActive
        {
            get { try { return _propOverlayActive != null && (bool)_propOverlayActive.GetValue(null, null); } catch { return false; } }
        }

        public static Vector2 OverlayPosition(object view)
        {
            try { return (Vector2)_propPosition.GetValue(view, null); } catch { return Vector2.zero; }
        }

        public static Vector2 OverlaySize(object view)
        {
            try { return (Vector2)_propSize.GetValue(view, null); } catch { return Vector2.zero; }
        }

        public static bool OverlayVisible(object view)
        {
            try { return view != null && (bool)_fieldOverlayVisible.GetValue(view); } catch { return false; }
        }

        /// <summary>The single live mini-player instance (static MusicOverlay.Widget).</summary>
        public static object OverlayWidget
        {
            get
            {
                if (_propOverlayWidget == null) return null;
                try { return _propOverlayWidget.GetValue(null, null); } catch { return null; }
            }
        }

        public static bool OverlayDragging
        {
            get
            {
                if (_propOverlayDragging == null) return false;
                try { return (bool)_propOverlayDragging.GetValue(null, null); } catch { return false; }
            }
        }

        public static bool AlwaysShowControls
        {
            get
            {
                var settings = Settings;
                if (settings == null || _fieldAlwaysShowControls == null) return false;
                try { return (bool)_fieldAlwaysShowControls.GetValue(settings); } catch { return false; }
            }
        }

        // ----- icons -----

        public static Texture2D IconTexture(string iconName, int size, float scale)
        {
            string key = iconName + "|" + size + "|" + Mathf.RoundToInt(scale * 100f);
            Texture2D cached;
            if (IconTextures.TryGetValue(key, out cached) && cached != null) return cached;
            if (MissingIcons.Contains(key)) return null;
            try
            {
                PropertyInfo property;
                if (!IconProperties.TryGetValue(iconName, out property))
                {
                    property = AccessTools.Property(MaterialIconsType, iconName);
                    IconProperties[iconName] = property;
                }
                if (property == null) { MissingIcons.Add(key); return null; }
                object icon = property.GetValue(null, null);
                var texture = (Texture2D)_methodAtScaled.Invoke(icon, new object[] { size, scale });
                if (texture == null) { MissingIcons.Add(key); return null; }
                IconTextures[key] = texture;
                return texture;
            }
            catch
            {
                MissingIcons.Add(key);
                return null;
            }
        }

        public static bool DrawIconButton(Rect rect, Texture2D texture, float iconSize)
        {
            try { return texture != null && (bool)_methodDrawButton.Invoke(null, new object[] { rect, texture, iconSize }); }
            catch { return false; }
        }

        // ----- dialogs -----

        public static object CreateSettingsWindow()
        {
            try { return Activator.CreateInstance(SettingsWindowType); }
            catch (Exception e) { Log.Warning("[RimTunes External Player] Could not create settings window: " + e.Message); return null; }
        }

        public static bool SelectTab(object panel, string tabId)
        {
            try
            {
                if (_methodSelectTab == null || panel == null) return false;
                _methodSelectTab.Invoke(panel, new object[] { tabId });
                return true;
            }
            catch { return false; }
        }

        public static bool AddTab(object panel, string tabId, string label, Texture2D icon, Action<Rect> drawer)
        {
            try
            {
                if (panel == null || _methodWithTab == null) return false;
                if (_fieldTabDrawers != null)
                {
                    var drawers = _fieldTabDrawers.GetValue(panel) as System.Collections.IDictionary;
                    if (drawers != null && drawers.Contains(tabId)) return false;
                }
                _methodWithTab.Invoke(panel, new object[] { tabId, label, icon, drawer });
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Could not add tab: " + e.Message);
                return false;
            }
        }

        // ----- main window / sidebar -----

        public static object FindMainWindow()
        {
            try
            {
                var stack = Find.WindowStack;
                if (stack == null) return null;
                foreach (var window in stack.Windows)
                {
                    if (window != null && MainWindowType.IsInstanceOfType(window)) return window;
                }
            }
            catch { }
            return null;
        }

        public static bool OpenMainWindow()
        {
            try
            {
                if (FindMainWindow() != null) return true;
                var runtime = Runtime;
                if (runtime == null || _propStorage == null || _propPlaylists == null) return false;
                var storage = _propStorage.GetValue(runtime, null);
                if (storage == null) return false;
                var playlists = _propPlaylists.GetValue(storage, null);
                if (playlists == null) return false;

                ConstructorInfo ctor = null;
                foreach (var candidate in AccessTools.GetDeclaredConstructors(MainWindowType))
                {
                    var pars = candidate.GetParameters();
                    if (pars.Length == 1 && pars[0].ParameterType.IsInstanceOfType(playlists)) { ctor = candidate; break; }
                }
                if (ctor == null) return false;
                object window = ctor.Invoke(new[] { playlists });
                if (window == null) return false;
                Find.WindowStack.Add((Window)window);
                return true;
            }
            catch (Exception e)
            {
                Log.Warning("[RimTunes External Player] Could not open main window: " + e.Message);
                return false;
            }
        }

        public static void SetExternalPageOpen(bool open)
        {
            ExternalPageOpen = open;
            if (!open) return;
            if (FindMainWindow() == null) OpenMainWindow();
        }

        public static bool SidebarRowSelected(object sidebar)
        {
            try
            {
                if (sidebar == null || _fieldSidebarSelected == null) return ExternalPageOpen;
                return (string)_fieldSidebarSelected.GetValue(sidebar) == ExternalPageId;
            }
            catch { return ExternalPageOpen; }
        }

        public static bool ClickSidebarRow(Rect rect)
        {
            try { return FlexClick != null && (bool)FlexClick.Invoke(null, new object[] { rect }); }
            catch { return false; }
        }

        public static void PaintPanelHover(Rect rect)
        {
            try { if (FlexHover != null) FlexHover.Invoke(null, new[] { (object)rect, (object)(Color?)GetThemeColor(ThemePanelHover, new Color(0.2f, 0.2f, 0.2f)) }); }
            catch { }
        }

        public static void PaintRowBg(Rect rect, Color color)
        {
            try
            {
                if (FlexBgColor != null) FlexBgColor.Invoke(null, new object[] { rect, color });
                else Widgets.DrawBoxSolid(rect, color);
            }
            catch { try { Widgets.DrawBoxSolid(rect, color); } catch { } }
        }

        public static void PaintCard(Rect rect, Color fill, Color border)
        {
            PaintRowBg(rect, fill);
            try
            {
                if (FlexBorder != null) FlexBorder.Invoke(null, new[] { (object)rect, (object)(Color?)border });
            }
            catch { }
        }

        public static void PaintDivider(Rect rect, Color color)
        {
            try
            {
                if (FlexDivH != null) FlexDivH.Invoke(null, new[] { (object)rect, (object)(Color?)color });
                else Widgets.DrawBoxSolid(rect, color);
            }
            catch { }
        }

        public static void PaintIcon(Rect rect, Texture2D texture, Color color)
        {
            try { if (FlexIcon != null && texture != null) FlexIcon.Invoke(null, new[] { (object)rect, texture, (object)color }); } catch { }
        }

        public static Color GetThemeColor(FieldInfo field, Color fallback)
        {
            try { return field == null ? fallback : (Color)field.GetValue(null); } catch { return fallback; }
        }

        public static object SidebarFromMainWindow(object mainWindow)
        {
            try { return AccessTools.Field(MainWindowType, "sidebar").GetValue(mainWindow); } catch { return null; }
        }
    }
}
