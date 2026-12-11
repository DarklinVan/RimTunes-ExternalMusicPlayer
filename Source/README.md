# RimTunes - External Player — technical notes

This add-on mod adds an *external player* layer to RimTunes: it reads whatever music app is
registered with the Windows media controls (网易云音乐 / QQ 音乐 / 酷狗 / Spotify / …) and
shows and controls that track inside RimTunes' own UI.

## What it does

- Detects the active Windows media session (`Windows.Media.Control`, the same source as the
  Windows 10/11 media flyout): app, title, artist, album, cover art, play state.
- **Mini player takeover**: the stock RimTunes mini-player keeps drawing itself — background,
  hover animation, dragging and double click all stay native — and only its contents are
  switched while an external track is playing:
  - takeover is keyed on the media session, not on "is playing", so pausing the external
    app does not flip the widget back to RimTunes' own song;
  - the song label becomes `Title - Artist` (a Harmony prefix on
    `RimTunes.UI.Overlay.SongNameDisplay.Draw`, progress forced to 0 so the karaoke tint
    does not eat the text; it still marquee-scrolls when too long);
  - the ⏮ ⏯ ⏭ row is rebuilt in screen space for both players
    (`PlayerControlsView.Draw` is suppressed and the row is drawn from the
    `MusicOverlayView.Draw` postfix): it drives the external app while an external
    track plays, and RimTunes' own `Previous` / `Pause` / `Resume` / `Next` otherwise.
    The stock row lives inside a `GUI.BeginGroup`, and in the Waylith/UnityStubs
    runtime mouse coordinates are not translated inside groups, so the vanilla
    buttons never received clicks at all;
  - the seek bar becomes an inert empty track at position 0 (`SeekBar.Draw` prefix), so it
    neither follows RimTunes' audio position nor accepts dragging.
  As soon as the external app stops playing, all three patches stop interfering and the
  widget is exactly RimTunes' own again, with its seek bar animating back to the real
  RimTunes position.
- **新标签页「外部播放器」**: a new entry pinned at the bottom of the main window sidebar
  opens a full external-player page (art, title, artist, app, ⏮ ⏯ ⏭).
- **External-player audio hand-off** (fixed policy, no options): the external app owns the
  audio for as long as it keeps a media session. When it starts playing, RimTunes is paused
  and stays paused even if the external track is paused — the session itself is what holds
  the audio. RimTunes is released only when the player deregisters its session (app closed)
  or when the user starts RimTunes playback manually; if the external player starts playing
  again it takes the audio back. The main-menu music (`RimWorld.MusicManagerEntry`) is muted
  through its own AudioSource while an external session holds the audio.
  `MusicManagerPlay.audioSource` is deliberately left alone because RimTunes itself plays
  through that source.
- Also adds an **External Player** tab to RimTunes' settings window (status, toggles,
  restart bridge). The page is built from RimTunes' own `SettingControl` objects
  (`LabelControl` / `CheckboxControl` / `ButtonControl`) and drawn by
  `SectionLayout.DrawSections`, so section headers, hover rows and checkboxes look
  identical to the built-in tabs; a plain layout is used only if those members are
  missing.

## Architecture

The add-on is its own mod: it loads alongside RimTunes and patches it. The original
`RimTunes.dll` is untouched (it is distributed without source).

```
About/About.xml                              mod metadata (packageId, dependencies, 1.7)
1.7/Assemblies/RimTunes.ExternalPlayer.dll   in-game assembly (net10.0, matches the game runtime)
1.7/ExternalPlayer/RimTunesExternalPlayer.exe  helper process (net472) that talks to WinRT/SMTC
Languages/{ChineseSimplified,ChineseTraditional,English,Russian,Japanese}/Keyed/  UI text
Source/                                      C# sources + build script
```

Why a helper process: RimWorld 1.7 runs on .NET 10, where the classic .NET Framework
WinRT projection (`System.Runtime.WindowsRuntime`) is not available, so
`Windows.Media.Control` cannot be called in-process. The helper is a plain .NET Framework
console app compiled against the Windows SDK `Windows.winmd`.

IPC uses **named pipes**, not stdin/stdout: activating SMTC closes the process' standard
input handle (verified on Windows 11 26100), so the game starts the helper with
`--in <pipe> --out <pipe>` and communicates over two named pipes.

`RimTunes.ExternalPlayer.dll` binds to RimTunes' public API through reflection (`RimTunesApi`),
so it degrades gracefully when upstream members change or disappear: if RimTunes is missing
or too different, the mod logs one warning and stays inert instead of throwing.

### Ticking and hand-off

A Harmony postfix on `Verse.Root_Play.Update` drives `SmtcSystem.Tick()` (throttled to
5 Hz). It keeps the helper alive, decodes album art on the main thread and runs the
hand-off logic. `SmtcSystem.Coordinate` runs every tick:

| condition | action |
|---|---|
| external playing, RimTunes playing | pause RimTunes (`_rimPausedByUs = true`) |
| external paused/muted but session alive, `_rimPausedByUs`, RimTunes playing | pause it again (hold) |
| RimTunes starts playing while `_rimPausedByUs` | release: `_rimPausedByUs = false` (manual override) |
| session gone (app closed), `_rimPausedByUs` | resume RimTunes |

The state that matters is `State.HasSession`, not `IsPlaying`: pausing 网易云 does not
count as the app going away, so the built-in player stays quiet until the user asks for it
or the session disappears. The hold is re-applied every tick, so anything RimTunes does on
its own (focus regain, silence skip, auto advance) cannot take the audio back. A 1.5 s
suppression window prevents feedback loops.

### Manual hand-back

Only calls that come from RimTunes' own UI release the audio. `PlaybackService.Play`,
`Resume`, `Next` and `Previous` are prefixed, and `SmtcSystem.IsUserInitiated()` walks the
stack: a frame owned by `RimTunes.UI.*` means a click, while `RimTunesHost` / `RimTunes.Audio`
means RimTunes resumed itself and must stay held. The mini-player buttons call
`NoteManualInternal()` directly.

Each of them calls `SmtcSystem.NoteManualInternal()`, which pauses the external app when it
is playing and marks the hand-back. A fresh external start clears the mark and takes the
audio back.

### Hotkeys

`RimTunes.Input.HotkeyManager.TryExecute(Event, KeyBinding, Action)` is prefixed: when an
external session exists and the binding matches `PauseHotkey`, `NextSongHotkey` or
`PreviousSongHotkey`, the key is forwarded to the external app (`TOGGLE` / `NEXT` / `PREV`)
and the original call is skipped, so RimTunes' own handler never fires. Other hotkeys
(interface, overlay) are untouched.

## Protocol (helper ⇄ mod)

```
mod → helper   PLAY PAUSE TOGGLE NEXT PREV STOP REFRESH QUIT
               SELECT|<appId>            (empty appId = follow Windows' own choice)
helper → mod   READY
               STATE|appId|status|title|artist|album|canPlay|canPause|canNext|canPrev
               ART|<base64 jpeg/png>
               SESSIONS|<count>          begins the source list
               SESSION|app|status|title|artist|album|canPlay|canPause|canNext|canPrev
               SESSIONEND|<appId currently followed>
               ERR|<where>|<message>
```

The `SESSION*` block is emitted at most every 1.5 s (reading media properties for every
registered app is expensive), while `STATE` still follows the 400 ms poll. The mod keeps
the list in `SmtcBridge.Sessions` and renders it as the source switcher; picking a pill
calls `SmtcBridge.Select(appId)`, which persists `preferredAppId` and sends `SELECT|`.

Fields escape `|` as `¦` and strip newlines. State is polled every 400 ms and pushed only
when it changes.

## Build & deploy

Requirements: Windows, .NET SDK 10, .NET Framework 4.7.2 reference assemblies
(Visual Studio or Build Tools), Windows 10/11 SDK `Windows.winmd`, RimWorld 1.7 installed,
Harmony for 1.7.

```bash
bash Source/build.sh
```

The script compiles both artifacts, copies them into the mod folder and then **deploys the
whole mod into `%RimWorld%/Mods/RimTunesExternalMusicPlayer`** (`DEPLOY_DIR` defaults to
`D:/SteamLibrary/steamapps/common/RimWorld/Mods/RimTunesExternalMusicPlayer`). Useful switches:

```bash
SKIP_DEPLOY=1 bash Source/build.sh        # build only
DEPLOY_DIR="D:/Other/Mods/RimTunesExternalMusicPlayer" bash Source/build.sh
```

Restart RimWorld after a build: the game loads mod assemblies only at startup. Because the
add-on patches RimTunes, it must be enabled *after* RimTunes in the mod list (the
`loadAfter` entry in `About/About.xml` handles this).

## Test checklist

1. Start 网易云音乐 (or any app that appears in the Windows media flyout) and play a song.
2. Launch RimWorld with RimTunes and this add-on enabled — the bridge starts automatically
   at startup.
3. The floating mini-player switches to the external track while it is playing.
4. Bottom of the main window sidebar: **外部播放器** entry opens the external page with
   ⏮ ⏯ ⏭ controls.
5. Play external music — RimTunes pauses. Pause the external app: RimTunes stays paused.
   Press play in RimTunes: it keeps playing. Play the external app again: RimTunes pauses
   again. Close the external app: RimTunes resumes.
6. RimTunes settings → **外部播放器** tab shows live status, the general options and the restart button.

Settings persist to `RimWorld/Config/RimTunesExternalPlayer.cfg`.

## Localisation

Every user-facing string goes through `"key".Translate()`, so the UI follows the game
language. Shipped: 简体中文, 繁體中文, English, Русский, 日本語 — 35 keys each, all files
key-for-key identical. `About/About.xml` is intentionally Chinese-only.

## AI development statement

The code and the UI text of this mod were produced by an AI coding assistant under the
author's direction; the author owns the requirements, testing and the
actual release. The source ships with the mod under the MIT licence and review or patches
are welcome.

## Limitations

- Windows only; other platforms show the tab with a "requires Windows" note.
- Only apps that expose a Windows media session can be detected/controlled. An app that
  never appears in the Windows media flyout cannot be reached this way.
- Seek/timeline control is not exposed (most Chinese players do not report a timeline
  through SMTC); play/pause/next/previous are supported.
- RimTunes' Material icon atlas only ships a subset of icons (and per-size sets differ),
  so the feature uses only `library_music`, `audio_file`, `skip_previous`, `skip_next`,
  `play_arrow`, `pause` and `settings` from the 24px set; missing icon lookups are cached
  so they cannot spam the log, and a missing icon is drawn as a placeholder instead of an
  invisible click target.
- The sidebar entry is pinned to the bottom of the sidebar (44 px reserved from its layout)
  because the sidebar's flex layout is internal; it is not inserted directly under 我的歌曲.