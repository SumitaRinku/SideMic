# VoxDeck — 现代 Windows 虚拟麦克风音效台与实时混音器

**VoxDeck** 是一款基于 **.NET 10 (C# + NAudio WASAPI + SoundTouch.Net + WebView2)** 与 **React 19 + TypeScript + Tailwind CSS v4** 构建的现代桌面级音效板与虚拟麦克风混音软件。

它允许您在保持真实麦克风清晰通话的同时，将任意自定义音频实时混音输出到特定虚拟麦克风设备（如 **VB-Audio Virtual Cable**、**Voicemeeter** 等），并支持本地耳机无回声监听、可视化波形无损裁剪、全屏游戏内不吞键全局热键以及面向任意新装机用户的**一键虚拟声卡安装与通路诊断**。

## 下载安装

到 [Releases](https://github.com/SumitaRinku/VoxDeck/releases/latest) 下载 `VoxDeck-win-Setup.exe` 运行即可，安装到当前用户目录，无需管理员权限。安装版会在后台检查新版本并自动下载，下载完成后点击标题栏的「更新到 x.y.z」重启即完成更新。

> 安装程序暂未做代码签名，首次运行时 Windows SmartScreen 可能提示「已保护你的电脑」，点「更多信息 → 仍要运行」即可。

---

## 核心特性

### 1. 开箱即用的外部客户端兼容设计
- **单文件便携绿色分发**：通过 `scripts/publish.ps1` 构建仅包含单个 `VoxDeck.exe` 的独立绿色版（内嵌前端资源、原生依赖与 .NET 10 运行时），目录极其清爽，无需任何额外文件。
- **初次配置向导**：首次启动自动进入 3 步向导（虚拟声卡检测/一键安装、真实麦电平测试与耳机试听、一键环回验证与示范音效生成）。
- **原生免依赖解码**：内置支持 `WAV`、`OGG`、`MP3`、`M4A`、`AAC`、`FLAC`、`WMA`（通过 Windows Media Foundation 与 NAudio.Vorbis），无需 FFmpeg；检测到本机或 `tools/ffmpeg.exe` 时自动解锁 `OPUS` / `WEBM` / `MP4` / `MKV` 视频提音。
- **一键签名校验安装 VB-Cable**：内置 `VirtualDriverInstaller`，自动抓取 VB-Audio 官网最新版驱动链接、校验 Windows Authenticode 官方数字签名后静默安装，并支持离线本地 ZIP 安装。
- **多驱动智能配对与中文端名兼容**：自动按底层适配器接口配对渲染端与采集端（例如自动将 `CABLE Output (VB-Audio Virtual Cable)` 配对至 2 声道 `扬声器 (VB-Audio Virtual Cable)`，智能避开 16 Ch 多声道端，完美适配 7.1 游戏耳机）。
- **音频健康检查 & 一键环回测试**：自动检测端点静音或低音量并一键修复；点击「一键测试虚拟麦克风通路」即可发送提示音并检测虚拟麦克风实际拾音信号。

### 2. 双总线实时音频引擎与可视化裁剪
- **双总线无回声混音**：真实物理麦克风仅送入虚拟麦克风输出总线，本地耳机仅监听音效（与私有本地试听），彻底告别自身回声。
- **实时音频处理**：物理麦克风噪声门（4 dB 迟滞防颤动）、说话时自动闪避音效（Auto-Ducking）、漂移补偿环形缓冲（长时间挂机零延迟累积）、软削波保护。
- **非破坏性音效编辑**：240 点高精波形展示、可拖拽起止裁剪、淡入/淡出包络、增益调整、**一键 RMS 响度标准化**、0.5x–2.0x 变速、±12 半音变调。
- **4 种触发模式**：叠加（Overlap）、重头（Restart）、独占（Exclusive）、按住播放（Hold-to-Play）+ 循环开关。

### 3. 游戏级全局热键与桌面体验
- **不吞键低级钩子**：基于 Win32 `WH_KEYBOARD_LL` 与 `WH_MOUSE_LL`（支持鼠标侧键 `MouseX1`/`MouseX2`），游戏中绝不吞掉正常按键。
- **现代 Studio UI**：无边框自定义标题栏、深色/浅色主题、中/英双语即时切换、原生文件拖拽导入、系统托盘驻留、开机自启与 `.zip` 完整配置备份恢复。

---

## 架构概览

```text
物理麦克风 ──► WasapiCapture ─► 48kHz重采样 ─► 噪声门 ─┐
                                                       ├──► 虚拟麦混音总线 ─► 软限幅 ─► 虚拟声卡渲染端 ─► 虚拟麦克风 (Discord/QQ/游戏)
自定义音效 ─► 解码/缓存 ─► 裁剪/淡入淡出/变速变调 ─────┤
                                                       └──► 本地监听总线 (+ 仅本地试听) ─► 耳机 (无自身麦克风回声)
```

---

## 开发与打包指南

### 环境要求
- Windows 10 / 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/)
- [Node.js 20+](https://nodejs.org/)
- Microsoft Edge WebView2 Runtime（Windows 10/11 通常已预装）

### 本地开发运行
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1
```

### 运行单元测试与无头自检
```powershell
dotnet test .\VoxDeck.sln -c Release
dotnet build .\VoxDeck.sln -c Release
dotnet .\src\VoxDeck.App\bin\Release\net10.0-windows\VoxDeck.dll --self-test
```

### 打包便携绿色版 (`dist/VoxDeck-win-x64.zip`)
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

### 发布新版本（安装包 + 自动更新）

推送 `v主.次.修订` 格式的标签即可，GitHub Actions（`.github/workflows/release.yml`）会构建前端与程序、用 [Velopack](https://velopack.io) 打包安装程序和增量更新包，并发布到 GitHub Releases：

```powershell
git tag v1.4.1
git push origin v1.4.1
```

已安装的客户端会从 Releases 自动获取更新。便携绿色版不会自动更新。

> 提示：在 `VoxDeck.exe` 同级目录创建一个空的 `portable.flag` 文件，即可将配置与素材库保存在程序同级 `data/` 目录中（默认为 `%APPDATA%\VoxDeck`）。
