<p align="center">
  <img src="About/Preview.png" alt="RimTunes Companion - 外部音乐播放器" />
</p>

<h1 align="center">🎵 RimTunes Companion - 外部音乐播放器</h1>

<p align="center">
  <a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3854363862">
    <img src="https://img.shields.io/badge/Steam%20Workshop-3854363862-1b2838.svg" alt="Steam Workshop" />
  </a>
  <a href="https://github.com/DarklinVan/RimTunes-ExternalMusicPlayer">
    <img src="https://img.shields.io/badge/GitHub-source-181717.svg" alt="Source on GitHub" />
  </a>
  <img src="https://img.shields.io/badge/Version-1.1.5-brightgreen.svg" alt="Version 1.1.5" />
  <img src="https://img.shields.io/badge/RimWorld-1.7-purple.svg" alt="RimWorld 1.7" />
  <img src="https://img.shields.io/badge/Windows-10%2F11-0078D4.svg" alt="Windows 10/11" />
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="MIT License" />
  </a>
</p>

<p align="center">
  <strong>游戏归游戏，歌归歌。</strong>
</p>

<p align="center">
  RimTunes 的附属模组。认出 Windows 上正在放歌的软件，把歌名、歌手、封面接进 RimTunes，暂停和切歌也能直接点。

  非官方，与 RimTunes 作者 DepsCian 无关。
</p>

<p align="center">
  创意工坊：<a href="https://steamcommunity.com/sharedfiles/filedetails/?id=3854363862">3854363862</a> · 源码：<a href="https://github.com/DarklinVan/RimTunes-ExternalMusicPlayer">GitHub</a>
</p>

## 为什么整这个

起因很简单：我用网易云听歌，游戏里的 BGM 跟它混在一起会很吵，但是 alt+tab 切出去换首歌再切回来，alt 键还容易卡住，把游戏内音乐整个关掉吧，又可惜，有时候还是想听听原版和 mod 里的歌。

所以做了这么个东西：让 RimTunes 直接认出 Windows 上正在放歌的软件（跟 Win+G 那个媒体浮层是同一套接口），歌名、歌手、封面都接进 RimTunes 自己的界面，暂停、上一首、下一首也能直接点。

## 谁在放谁说话

- **网易云一响** — RimTunes 停；这时候你把网易云暂停，RimTunes 也不会自己蹦出来
- **想听游戏里的歌了** — 就在 RimTunes 里点播放，音频还回来，网易云那边会暂停
- **网易云关掉** — 音频自动还给 RimTunes；它再放起来，又归它

不用手动开关，也不用记着先关哪个。

## 跟着规则走的地方

| 位置 | 外部在放的时候 |
| --- | --- |
| 悬浮迷你播放器 | 显示「歌名 - 歌手」，三个键控制外部播放器；外部关掉了才换回 RimTunes 自己的歌 |
| 快捷键 | 暂停 / 上一首 / 下一首直接操作外部播放器，不会误切到内部 |
| 外部播放器页 | 封面、曲名、歌手、播放状态，底下能切音源 |

## 截图

<p align="center">
  <img src="Screenshots/SC_1.png" alt="在游戏里开着外部播放器页" width="820" />
</p>

<p align="center">
  <img src="Screenshots/SC_2.png" alt="外部播放器页" width="602" />
</p>

## 多个播放器

后台同时开着网易云和 QQ 音乐也没事。外部播放器页最下面一排就是当前所有在线的音源，点哪个切哪个，选过的会记住，下次进游戏还是它。那个软件关掉了会自动让给别的，重新打开又切回去。

## 支持的播放器

网易云音乐、QQ 音乐、酷狗音乐都认，其他会出现在 Windows 媒体浮层里的播放器也认（Spotify、foobar2000、MusicBee……）。

不注册媒体会话的播放器抓不到，这个只能这样。

## 语言

界面文本跟着游戏语言走，目前有简体中文、繁體中文、English、Русский、日本語。

## 安装

需要这几样一起启用：

- **RimWorld 1.7**
- **RimTunes**（前置，必须排在前面加载，MIT License, Copyright DepsCian）
- **Harmony**
- **Windows 10/11**，非 Windows 系统上模组会自己停掉，不报错

把文件夹整个扔进 `RimWorld/Mods/`，模组列表里勾上就行，`loadAfter` 已经写好了。

## 已知限制

- 只有出现在 Windows 媒体浮层里的播放器才能被识别和控制
- SMTC 不给时间轴，所以外部歌曲没有进度条，也没有拖进度
- 外部播放器在线期间音频归它，想拿回来就在 RimTunes 里点一下播放

## 从源码构建

```bash
bash Source/build.sh                 # 编译，并部署到 Steam 的 Mods 目录
SKIP_DEPLOY=1 bash Source/build.sh   # 只编译
```

需要 .NET 10 SDK、Windows 10 SDK 和 .NET Framework 4.7.2 参考程序集。实现细节在 [Source/README.md](Source/README.md)。

## AI 使用声明

代码和界面文案是人工智能大肥鱼写的，需求，测试和发布是能工智人来的，源码跟模组一起以 MIT 许可公开。

## 许可证

MIT，Copyright 2026 DarklinVan。完整文本见 [LICENSE](LICENSE)。

本模组是 RimTunes 的民间附属模组，与 RimTunes 的作者 DepsCian 没有隶属关系。
本项目不包含 RimTunes 的任何代码、美术或其他资源，只把它作为运行时前置。

网易云音乐、QQ 音乐、酷狗音乐、Spotify 等名称仅用于说明兼容性，商标归各自所有者。

---

> Portions of the materials used to create this content/mod are trademarks and/or
> copyrighted works of Ludeon Studios Inc. All rights reserved by Ludeon.
> This content/mod is not official and is not endorsed by Ludeon.