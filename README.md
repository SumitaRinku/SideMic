<div align="center">
  <img src="src/SideMic.App/Assets/SideMic.ico" width="88" height="88" alt="SideMic">
  <h1>SideMic</h1>
  <p><strong>Windows 虚拟麦克风音效台</strong></p>
  <p>将本地音效、内置浏览器、其他程序的声音与真实麦克风混入同一路虚拟麦克风。<br>在 Discord、QQ、TeamSpeak 或游戏内选择该设备，对方即可同步听到语音与播放内容。</p>
  <p>
    <a href="https://github.com/SumitaRinku/SideMic/releases/latest/download/SideMic-win-Setup.exe"><img src="https://img.shields.io/badge/%E5%AE%89%E8%A3%85%E7%89%88-Setup.exe-ea580c?style=for-the-badge" alt="下载安装版"></a>
    <a href="https://github.com/SumitaRinku/SideMic/releases/latest/download/SideMic-win-Portable.zip"><img src="https://img.shields.io/badge/%E4%BE%BF%E6%90%BA%E7%89%88-Portable.zip-334155?style=for-the-badge" alt="下载便携版"></a>
  </p>
  <p>
    <a href="https://github.com/SumitaRinku/SideMic/releases/latest"><img src="https://img.shields.io/github/v/release/SumitaRinku/SideMic?style=flat-square&label=release&color=ea580c" alt="最新版本"></a>
    <a href="https://github.com/SumitaRinku/SideMic/actions/workflows/ci.yml"><img src="https://github.com/SumitaRinku/SideMic/actions/workflows/ci.yml/badge.svg" alt="CI"></a>
    <a href="LICENSE"><img src="https://img.shields.io/github/license/SumitaRinku/SideMic?style=flat-square&color=475569" alt="许可证"></a>
    <img src="https://img.shields.io/badge/platform-Windows%2010%20%2F%2011%20x64-0078D4?style=flat-square" alt="平台要求">
  </p>
  <p>
    <a href="#核心功能">核心功能</a> ·
    <a href="#界面预览">界面预览</a> ·
    <a href="#快速开始">快速开始</a> ·
    <a href="#音频路由">音频路由</a> ·
    <a href="#系统要求">系统要求</a> ·
    <a href="#常见问题">常见问题</a> ·
    <a href="#从源码构建">从源码构建</a>
  </p>
</div>

![SideMic 主窗口：音效台、波形播放条与底部混音台](docs/screenshot-main.png)

---

## 概述

Windows 自带的「立体声混音」会转发系统中的全部音频，容易将系统提示音与队友语音回传给对方；手动通过 Voicemeeter 搭建虚拟路由则配置繁琐，每次更换设备都需要重新接线。

SideMic 将音频隔离与虚拟路由收拢为一个独立桌面应用，仅混入你显式选择的音源——音效台、内置浏览器、指定程序与真实麦克风。首次启动时通过引导向导完成虚拟声卡安装与回路校验，此后在通话软件或游戏中将输入设备指定为 `CABLE Output` 即可使用。

## 核心功能

### 音效台与音频处理

- **多格式支持与库管理**：原生支持 WAV、MP3、OGG、FLAC、M4A、AAC、WMA；配置 FFmpeg 后可扩展支持 OPUS、WEBM、MP4、MKV。支持按分类整理、收藏、按名称或热键检索、拖拽排序与批量操作。
- **非破坏性剪辑**：每个音频片段均可独立设置起止裁剪点、淡入淡出时长、增益与响度标准化，并基于 SoundTouch 进行实时变速与变调。
- **触发模式与连续播放**：支持叠加、重新开始、独占与按住播放四种触发策略；分类支持顺序或随机连续播放、循环播放，在开启淡入淡出时自动完成相邻曲目的交叉过渡。

### 四路混音与内置浏览器

- **独立四路推子**：麦克风、音效、网页、电脑四路通道各自提供音量调节与静音开关。
- **程序与系统声音**：「电脑」通道可勾选一个或多个程序，或发送除 SideMic 以外的全部电脑声音；所选程序启动、退出时自动接入与断开（Windows 11 Build 20348 及以上）。
- **按进程捕获网页音频**：内置浏览器仅捕获自身进程的音频输出（Windows 11 Build 20348 及以上），避免误收系统通知或其他应用声音。
- **麦克风链路与避让**：提供噪声门与 `-18` 至 `+18 dB` 增益调节；开启人声避让后，说话期间自动压低音效输出电平。
- **独立耳机监听**：本地监听默认仅输出音效，不回传麦克风自身声音以消除回声（也可在麦克风选项里按需开启返听）；支持开启「跟随发送音量」，直接以对方视角校准输出响度。

### 触发控制与局域网遥控

- **全局热键与分类作用域**：支持全局键盘组合键与鼠标侧键触发音效或切换分类；可启用「热键仅在当前分类生效」，让同一按键在不同分类下复用不同音效。
- **局域网手机遥控**：在设置中启用后扫码即可通过手机浏览器访问，在同一局域网内实现点播音效、切换分类、搜索、连续播放、调节发送音量与麦克风增益、输入文字转语音以及全部停止。
- **连接安全控制**：首次开启时响应 Windows 防火墙授权；每台新设备首次接入均需在桌面端手动点击「允许」，可在设置中随时屏蔽、移除已配对设备或暂停新设备接入。

### 本地文字转语音与扩展

- **内置与离线神经语音**：支持调用 Windows 系统语音，并可按需下载本地离线神经音色（Kokoro 103 种音色、AISHELL-3 174 种音色，全部在本地推理，不上传数据）。
- **语音角色与快捷上屏**：可将音色、语速与音调保存为「角色」一键切换；支持游戏内全局热键呼出输入框，发送后自动切回原窗口，亦可通过手机遥控输入发送。
- **自定义语音模型**：支持直接加载本地 `sherpa-onnx` 模型（VITS、转换后的 Piper、Kokoro）；支持接入本地 GPT-SoVITS（`api_v2.py`），选定整合包目录后自动拉起服务。请仅导入拥有合法使用授权的声音资产。
- **音效包分享与自动更新**：可将单个分类导出为 `.voxpack` 音效包用于分享（导入时自动新建分类，不包含个人热键、收藏与播放计数）；安装版支持通过 Velopack 在后台静默下载更新并在重启后生效。

## 界面预览

| | |
| --- | --- |
| ![音效编辑器](docs/screenshot-editor.png) | ![首次启动向导](docs/screenshot-onboarding.png) |
| 音效编辑：波形裁剪、淡入淡出、增益标准化与变速变调 | 首次启动向导：四步完成虚拟声卡安装、设备配置与通路测试 |

<div align="center">
  <img src="docs/screenshot-remote.png" width="280" alt="局域网手机遥控界面">
  <p>局域网手机遥控：扫码即用，支持音效触发、分类切换、音量调节与文字转语音</p>
</div>

## 快速开始

1. 下载并运行 [`SideMic-win-Setup.exe`](https://github.com/SumitaRinku/SideMic/releases/latest/download/SideMic-win-Setup.exe)。由于安装包未进行商业代码签名，Windows SmartScreen 首次拦截时请点击「更多信息」→「仍要运行」。
2. 根据首次启动向导完成虚拟声卡安装、默认麦克风与监听设备选择，并运行线路测试。
3. 在 Discord、QQ、TeamSpeak 或目标游戏设置中，将麦克风输入设备更改为 `CABLE Output`。

> [!NOTE]
> 如需免安装运行，可下载 [`SideMic-win-Portable.zip`](https://github.com/SumitaRinku/SideMic/releases/latest/download/SideMic-win-Portable.zip) 解压使用。便携版不支持自动更新；在 `SideMic.exe` 同级目录创建一个名为 `portable.flag` 的空文件，配置与音频素材将保存在程序旁的 `data/` 目录，而非 `%APPDATA%\SideMic`。

## 音频路由

```mermaid
flowchart LR
    MIC["真实麦克风"] --> GATE["噪声门 / 增益"]
    SFX["音效"] --> PROC["裁剪 · 变速变调<br/>过渡 · 音乐处理"]
    WEB["内置浏览器"] --> LOOP["按进程捕获"]
    PC["指定程序 / 全部电脑声音"] --> LOOP2["按进程捕获<br/>低延迟缓冲"]

    GATE --> SEND
    PROC --> FADER["音效音量<br/>说话时压低"] --> SEND
    LOOP --> SEND["发送总线"]
    LOOP2 --> SEND

    SEND --> CABLE["虚拟声卡"] --> APPS["通话软件 / 游戏"]

    PROC -- "默认" --> MON
    FADER -. "跟随发送音量时" .-> MON
    MON["监听"] --> HP["耳机"]
```

### 设计取舍

- **真实麦克风默认不回传至监听耳机**：默认彻底避免说话回声，个人输入音量可通过底部混音台的电平表观察；需要自听效果时，可在麦克风选项中按需开启监听。
- **网页与电脑声音不进入本地监听**：它们本身已通过扬声器输出，监听通道不再叠加，防止产生双倍重音。
- **按进程音频捕获替代全局内录**：默认只录制内置浏览器与你勾选的程序，避免系统与聊天软件声音泄漏；选择「全部声音」时会包含通话软件，对方会听到自己的回声；该特性依赖 Windows 11 Build 20348 及以上版本的系统接口。
- **WASAPI 共享模式（60 ms 缓冲，发送电脑声音时为 30 ms）**：不独占声卡硬件，保证其他桌面软件正常发声；延迟高于独占模式，适合音效播控与语音场景，不适合乐器实时监听。
- **监听通道可变长环形缓冲**：虚拟声卡与物理耳机各自拥有独立硬件时钟，长时间运行会产生时钟漂移，自适应缓冲可吸收时钟差以维持连续播放。

## 系统要求

| 项目 | 要求 |
| --- | --- |
| 操作系统 | Windows 10 / 11 x64 |
| 界面运行时 | Microsoft Edge WebView2 运行时 |
| 虚拟声卡 | 第三方虚拟声卡（默认 VB-Audio Virtual Cable，向导安装前校验官方签名） |
| 网页、程序与系统声音捕获 | Windows 11 Build 20348 及以上 |
| 界面语言 | 简体中文 / English |

### 已知限制

- 安装程序无代码签名，首次运行需手动通过 SmartScreen 确认。
- 当游戏以管理员权限运行时，SideMic 也需要以管理员权限启动才能捕获全局热键。
- 更新下载界面显示的速度基于进度增量估算，并非精确带宽测量值。

## 从 VoxDeck 迁移

SideMic 原名 VoxDeck，因项目重名更名为 SideMic，核心功能与本地数据格式保持兼容：

- **自动迁移配置**：首次启动 SideMic 时，会自动将 `%APPDATA%\VoxDeck` 中的配置、音效库与语音模型迁移至 `%APPDATA%\SideMic`，并接管开机自启项。
- **独立安装包覆盖**：由于安装包标识不同，旧版 VoxDeck 不会通过自动更新变为 SideMic，请单独安装 SideMic 后手动卸载旧版 VoxDeck。
- **资源与设备兼容**：历史导出的 `.voxpack` 音效包可直接导入，已配对的局域网遥控设备无需重新授权。
- **便携版迁移**：便携版数据保存在程序目录旁，请手动将旧版 `data/` 文件夹复制到新版 `SideMic.exe` 同级目录。

## 常见问题

**对方听不到音效**
确认通话软件或游戏中的麦克风输入设备已选为 `CABLE Output`。随后点击 SideMic 标题栏的设备状态入口，在「音频设备」中点击「测试通路」，程序会发出测试信号并校验虚拟麦克风是否正确接收。

**对方听不到我说话，或人声过小**
点击底部「麦克风」面板右上角的设置图标，确认已开启「混入真实麦克风」，并使用该通道滑块调整增益（`-18` 至 `+18 dB`）。

**内置浏览器的声音没有发送出去**
确认当前系统为 Windows 11 Build 20348 或更高版本，并检查底部混音台的「网页」通道是否处于未静音状态。

## 从源码构建

构建环境需具备 Windows 10/11、[.NET 10 SDK](https://dotnet.microsoft.com/download) 与 [Node.js 22](https://nodejs.org/) 或更高版本。

```powershell
# 开发模式：启动 Vite 开发服务器，界面修改即时生效
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1

# 仅调试前端界面：使用内置模拟数据在浏览器预览
npm --prefix src/frontend run dev

# 完整构建并执行单元测试
npm --prefix src/frontend ci
npm --prefix src/frontend run build
dotnet test .\SideMic.sln -c Release

# 生成便携版压缩包，输出至 dist/SideMic-win-x64.zip
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

### 目录结构

| 路径 | 说明 |
| --- | --- |
| `src/SideMic.App` | .NET 10 主程序（WinForms 宿主、WebView2 桥接、NAudio 音频引擎与内置服务） |
| `src/frontend` | React + TypeScript 前端界面，构建产物输出至 `src/SideMic.App/wwwroot` |
| `src/SideMic.Tests` | xUnit 单元测试套件 |
| `scripts` | 本地开发启动脚本与便携版发布脚本 |
| `.github/workflows` | CI 验证与基于 Velopack 的自动化发布工作流 |

**版本发布流程**：修改 [SideMic.App.csproj](src/SideMic.App/SideMic.App.csproj) 中的 `<Version>` 后提交，并推送对应的版本标签（例如 `git tag v1.12.0` 与 `git push origin main v1.12.0`）。[Release 工作流](.github/workflows/release.yml) 将自动通过 [Velopack](https://velopack.io) 打包并发布至 GitHub Releases；客户端直接从最新 Release 的静态下载链路读取更新清单，不依赖 GitHub API，因此不受匿名请求速率限制影响。

## 反馈与致谢

问题反馈与功能建议请提交至 [GitHub Issues](https://github.com/SumitaRinku/SideMic/issues)。

音频处理基于 [NAudio](https://github.com/naudio/NAudio) 与 [SoundTouch.Net](https://www.nuget.org/packages/SoundTouch.Net)，安装与增量更新由 [Velopack](https://velopack.io) 提供支持，界面图标来自 [Lucide](https://lucide.dev)。[VB-Audio Virtual Cable](https://vb-audio.com/Cable/) 为第三方独立软件，适用其自身的许可协议。

> **关于 VB-CABLE**：SideMic 使用的虚拟声卡 VB-CABLE 由 VB-Audio 开发，官网 [www.vb-cable.com](https://www.vb-cable.com)。VB-CABLE 是捐赠软件，如果它对你有用，欢迎[捐赠支持 VB-Audio](https://vb-audio.com/Services/licensing.htm)。
> *VB-CABLE is a donationware, all participations are welcome.*

## 许可证

本项目采用 **GPL-2.0-only** 协议开源，详见 [LICENSE](LICENSE)。Copyright (C) 2026 SumitaRinku。

**链接例外（Linking Exception）**：允许 SideMic 与 `sherpa-onnx`、`ONNX Runtime` 及其语音模型一起链接、运行与分发（相关组件仍受各自许可证约束），完整条款见 [LICENSE.EXCEPTION](LICENSE.EXCEPTION)。神经网络语音所需的推理组件与模型文件不随安装包分发，仅在用户首次选用时按需下载。
