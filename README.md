<div align="center">

<img src="src/VoxDeck.App/Assets/VoxDeck.ico" width="88" alt="VoxDeck" />

# VoxDeck

**Windows 虚拟麦克风音效台**：在语音通话里播放音效和网页音乐，同时不打断你自己的麦克风。

[![Release](https://img.shields.io/github/v/release/SumitaRinku/VoxDeck?style=flat-square&color=F2702A)](https://github.com/SumitaRinku/VoxDeck/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/SumitaRinku/VoxDeck/ci.yml?branch=main&style=flat-square&label=CI)](https://github.com/SumitaRinku/VoxDeck/actions/workflows/ci.yml)
[![Downloads](https://img.shields.io/github/downloads/SumitaRinku/VoxDeck/total?style=flat-square)](https://github.com/SumitaRinku/VoxDeck/releases)
![Platform](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4?style=flat-square&logo=windows)
![.NET](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet)
![React](https://img.shields.io/badge/React-19-61DAFB?style=flat-square&logo=react&logoColor=black)
[![License](https://img.shields.io/badge/license-GPL--2.0-blue?style=flat-square)](LICENSE)

[下载](#-安装) · [功能](#-功能) · [工作原理](#-工作原理) · [常见问题](#-常见问题) · [开发](#-开发) · [许可证](#-许可证)

</div>

---

## ✨ 功能

<table>
<tr>
<td width="50%" valign="top">

### 🎛️ 音效台
- 拖拽导入 `WAV` `MP3` `OGG` `FLAC` `M4A` `AAC` `WMA`；装有 FFmpeg 时还支持 `OPUS` `WEBM` `MP4` `MKV`
- 分类（可改名）、收藏、按名称或热键搜索，按添加时间 / 名称 / 播放次数 / 时长排序
- 四种触发方式：**叠加**、**重新开始**、**独占**、**按住播放**，可单独开启循环
- 波形上拖动裁剪起止点，支持淡入淡出、增益、响度标准化、0.5×–2× 变速和 ±12 半音变调
- 正在播放的音效可在底栏波形上点击跳转

</td>
<td width="50%" valign="top">

### 🎚️ 实时混音
- 麦克风、音效、网页三路分别调音量、一键静音，各有电平表
- 麦克风噪声门、说话时自动压低音效
- 音效之间的淡入 / 淡出 / 交叉淡化过渡
- 音乐处理预设：语音优化、柔和背景、清晰明亮或自定义
- 耳机监听可选择跟随发送音量，戴着耳机就能判断对方听到的大小

</td>
</tr>
<tr>
<td valign="top">

### 🌐 内置浏览器
- 在主窗口里直接打开 Bilibili、YouTube 等网页
- 只把浏览器的声音混进虚拟麦克风，不会录到系统里其他程序的声音
- 浏览器音量单独可调，可随时关闭混入

</td>
<td valign="top">

### ⌨️ 全局热键与桌面体验
- 全屏游戏里也能触发的全局热键，支持鼠标侧键，不吞掉游戏按键
- 首次启动的设置向导：检测或一键安装虚拟声卡、测试麦克风、验证通路
- 深色 / 浅色主题、中英文界面、托盘常驻、开机自启
- 完整配置与素材备份为 `.zip`，随时恢复
- 安装版在后台自动下载更新，显示进度和速度，重启即完成

</td>
</tr>
</table>

## 📦 安装

1. 到 [**Releases**](https://github.com/SumitaRinku/VoxDeck/releases/latest) 下载 `VoxDeck-win-Setup.exe` 并运行。安装到当前用户目录，不需要管理员权限。
2. 首次启动按向导操作。没有虚拟声卡时，向导可以一键下载并安装 [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)（安装前会校验官方数字签名）。
3. 在 Discord、QQ、TeamSpeak 或游戏里，把**麦克风**选成 `CABLE Output (VB-Audio Virtual Cable)`。

> [!NOTE]
> 安装程序暂未做代码签名，SmartScreen 可能提示「已保护你的电脑」，点 **更多信息 → 仍要运行** 即可。

不想安装？下载 `VoxDeck-win-Portable.zip` 解压即用（便携版不会自动更新）。在 `VoxDeck.exe` 旁放一个空的 `portable.flag` 文件，配置和素材会保存在程序旁的 `data/` 文件夹，而不是 `%APPDATA%\VoxDeck`。

### 系统要求

| | |
|---|---|
| 系统 | Windows 10 / 11 x64 |
| 虚拟声卡 | VB-Audio Virtual Cable、Voicemeeter 等任意一款 |
| 网页混音 | Windows 11（Build 20348 及以上），需要按进程捕获音频 |
| WebView2 | Windows 10 / 11 一般已自带 |

## 🔊 工作原理

VoxDeck 同时输出两路声音：**发给虚拟麦克风的**（对方听到）和**发给耳机的**（只有你听到）。你的真实麦克风只进前一路，所以耳机里不会听到自己的回声。

```mermaid
flowchart LR
    MIC["🎤 真实麦克风"] --> GATE["噪声门 / 增益"]
    SFX["🎵 音效"] --> PROC["裁剪 · 变速变调<br/>过渡 · 音乐处理"]
    WEB["🌐 内置浏览器"] --> LOOP["进程音频捕获"]

    GATE --> SEND
    PROC --> FADER["音效音量<br/>说话时压低"] --> SEND
    LOOP --> SEND["发送总线<br/>软限幅"]

    SEND --> CABLE["虚拟声卡"] --> APPS["Discord · QQ · 游戏"]

    PROC -- "默认：音量调节前" --> MON
    FADER -. "跟随发送音量时" .-> MON
    MON["监听总线"] --> HP["🎧 耳机"]
```

- 音频统一以 48 kHz 立体声处理，WASAPI 共享模式输出。
- 输出设备之间的时钟漂移由自适应环形缓冲补偿，长时间挂着也不会越来越延迟。
- 浏览器声音本来就会从扬声器播放，所以不再送进耳机监听。

## ❓ 常见问题

<details>
<summary><b>对方听不到音效</b></summary>

确认通话软件的麦克风选的是 `CABLE Output`，并且 VoxDeck 标题栏显示已连接虚拟麦克风。点标题栏的设备状态打开「音频设备」，点「测试通路」检查声音能否送达。

</details>

<details>
<summary><b>对方听到我的声音有回声或很小</b></summary>

确认底栏「麦克风」那一路的设置里打开了「混入真实麦克风」，然后拖动这一路的滑块调整增益（−18 到 +18 dB）。耳机里听不到自己的声音是正常的：真实麦克风只发给对方，不进耳机监听。

</details>

<details>
<summary><b>网页混音没有声音</b></summary>

网页混音需要 Windows 11（Build 20348 及以上）。确认底栏「网页」那一路没有被静音，并且浏览器已在 VoxDeck 里打开。

</details>

<details>
<summary><b>热键在游戏里不生效</b></summary>

如果游戏以管理员身份运行，VoxDeck 也需要以管理员身份运行，Windows 才会把按键传给它。

</details>

## 🛠️ 开发

### 技术栈

| 部分 | 使用 |
|---|---|
| 桌面外壳 | .NET 10 · WinForms · WebView2 |
| 音频 | NAudio（WASAPI）· NAudio.Vorbis · SoundTouch.Net · Media Foundation |
| 界面 | React 19 · TypeScript · Vite · Tailwind CSS v4 · zustand |
| 安装与更新 | Velopack · GitHub Actions · GitHub Releases |

### 目录

```text
src/
├─ VoxDeck.App/        .NET 程序：音频引擎、设备、热键、内置浏览器、更新
│  ├─ Audio/           混音总线、播放声部、噪声门、进程音频捕获
│  ├─ Bridge/          前端与原生之间的消息桥
│  ├─ Browser/         内嵌 WebView2 浏览器
│  └─ SystemIntegration/  配置、托盘、开机启动、驱动安装、自动更新
├─ VoxDeck.Tests/      xUnit 测试
└─ frontend/           React 界面，构建到 VoxDeck.App/wwwroot
scripts/               dev.ps1（开发运行）· publish.ps1（便携包）
```

### 环境

- Windows 10 / 11 x64
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Node.js 22+](https://nodejs.org/)

### 常用命令

```powershell
# 开发：启动 Vite 并让程序加载 http://localhost:5173，前端改动即时生效
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1

# 只改界面时，可以单独在浏览器里预览（使用模拟数据）
npm --prefix src/frontend run dev

# 构建前端 + 程序，运行测试
npm --prefix src/frontend ci
npm --prefix src/frontend run build
dotnet test .\VoxDeck.sln -c Release

# 无界面自检（检查设备枚举和音频引擎）
dotnet .\src\VoxDeck.App\bin\Release\net10.0-windows\VoxDeck.dll --self-test

# 打包便携版到 dist/VoxDeck-win-x64.zip
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

### 发布新版本

1. 修改 `src/VoxDeck.App/VoxDeck.App.csproj` 里的 `<Version>`。
2. 提交后推送同版本号的标签：

```powershell
git tag v1.6.0
git push origin main v1.6.0
```

[Release 工作流](.github/workflows/release.yml) 会构建程序，用 Velopack 打出安装包、便携包和增量更新包，并发布到 GitHub Releases。已安装的客户端从最新 Release 的下载链接读取更新信息，不经过 GitHub API，因此不受匿名访问频率限制。

## 🙏 致谢

- [NAudio](https://github.com/naudio/NAudio)、[SoundTouch.Net](https://www.nuget.org/packages/SoundTouch.Net)：音频处理
- [Velopack](https://velopack.io)：安装与自动更新
- [VB-Audio Virtual Cable](https://vb-audio.com/Cable/)：虚拟声卡（独立软件，请遵守其授权条款）
- [Lucide](https://lucide.dev)：图标

## 📄 许可证

VoxDeck 以 [GNU 通用公共许可证第 2 版（GPL-2.0-only）](LICENSE) 发布。

你可以自由使用、修改和再分发本程序；分发修改版或基于它的作品时，须同样以 GPL-2.0 公开源代码并保留版权与许可声明。本程序不提供任何担保，详见 [LICENSE](LICENSE)。

```text
VoxDeck — Windows 虚拟麦克风音效台
Copyright (C) 2026 VoxDeck contributors

This program is free software; you can redistribute it and/or modify
it under the terms of the GNU General Public License version 2 as
published by the Free Software Foundation.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.
```
