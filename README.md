# SideMic

SideMic 是一个 Windows 音效台。它把音效和网页里的声音混进一个虚拟麦克风，你在 Discord、QQ、TeamSpeak 或游戏里选这个麦克风，对方就能同时听到你说话和你放的声音。

写它是因为 Windows 自己做不好这件事：「立体声混音」会把系统里所有声音都送出去，包括通知音和你耳机里对方的声音；而手动用 Voicemeeter 接线，每换一台电脑都要重新配一遍。SideMic 只发送你选的声音，并在首次启动时帮你装好虚拟声卡、测通线路。

下载：[最新版本](https://github.com/SumitaRinku/SideMic/releases/latest)，运行 `SideMic-win-Setup.exe`。

## 从 VoxDeck 改名的

SideMic 原名 VoxDeck，因为和另一款工具重名而改名，程序本身没有变。

- 第一次启动 SideMic 时，`%APPDATA%\VoxDeck` 里的设置、音效库和语音模型会自动搬到 `%APPDATA%\SideMic`，开机自启项也会一并接管。
- 已安装的 VoxDeck 不会自动变成 SideMic（两者的安装包标识不同），需要单独安装 SideMic，之后可以把 VoxDeck 卸载掉。
- 旧的 `.voxpack` 音效包照常能导入，已配对的手机也不用重新允许。
- 便携版的数据在程序旁边而不是 `%APPDATA%`，需要手动把旧版的 `data/` 文件夹复制到新版旁边。

## 能做什么

- 导入音效（WAV、MP3、OGG、FLAC、M4A、AAC、WMA；装了 FFmpeg 还支持 OPUS、WEBM、MP4、MKV），按分类整理，用全局热键或鼠标侧键触发。
- 每个音效可以裁剪起止点、加淡入淡出、调增益、变速变调，选择叠加、重新开始、独占或按住播放。
- 在主窗口里打开网页（Bilibili、YouTube 之类），只把这个浏览器的声音混进麦克风。
- 麦克风、音效、网页三路分别调音量和静音；麦克风有噪声门，你说话时可以自动压低音效。
- 耳机里能听到自己放的音效，但听不到自己的麦克风；也可以让耳机音量跟随发送音量，直接判断对方听到有多大。
- 一个分类可以连续播放：顺序或随机、循环，开了淡入淡出时相邻两首交叉过渡。
- 用热键切换分类；可以让音效热键只在当前分类生效，同一个键在不同分类放不同的音。
- 手机遥控：在设置里打开后用手机扫码，同一局域网内就能点音效、切分类、搜索、连续播放、调发送音量和麦克风增益、全部停止。第一次打开时 Windows 防火墙会询问，需要允许。每台新手机第一次连接要在电脑上点「允许」，之后可以在设置里屏蔽或移除，也能暂停新设备连接。
- 文字转语音：不方便说话时打字，对方从麦克风里听到。可以用 Windows 自带语音，也可以下载神经网络音色（Kokoro 103 个、AISHELL-3 174 个，在本机运行、不联网）。音色、语速、音调能存成"角色"一键切换；游戏里按热键打字，发送后自动切回游戏；手机遥控也能打字。
- 导入自己的语音模型：sherpa-onnx 格式（VITS、转换后的 Piper、Kokoro）直接在 SideMic 里运行；GPT-SoVITS 模型通过你电脑上的 GPT-SoVITS（api_v2.py）合成，选了整合包文件夹就能自动启动。只导入你有权使用的声音。
- 把一个分类导出成 .voxpack 音效包分享给别人，导入时会新建分类；热键、收藏和播放次数不会带过去。
- 安装版会在后台下载更新，重启后生效。

## 声音怎么走

```mermaid
flowchart LR
    MIC["真实麦克风"] --> GATE["噪声门 / 增益"]
    SFX["音效"] --> PROC["裁剪 · 变速变调<br/>过渡 · 音乐处理"]
    WEB["内置浏览器"] --> LOOP["按进程捕获"]

    GATE --> SEND
    PROC --> FADER["音效音量<br/>说话时压低"] --> SEND
    LOOP --> SEND["发送总线"]

    SEND --> CABLE["虚拟声卡"] --> APPS["通话软件 / 游戏"]

    PROC -- "默认" --> MON
    FADER -. "跟随发送音量时" .-> MON
    MON["监听"] --> HP["耳机"]
```

几处取舍：

- 真实麦克风不进耳机。这样不会听到自己的回声，代价是你没法在耳机里确认自己的音量，只能看底栏的电平条。
- 浏览器声音不进耳机，因为网页本来就会从你的默认扬声器播放，再进一次会听到两遍。
- 网页用 Windows 的按进程音频捕获，而不是录整个系统，所以别的程序的声音不会被发出去。代价是这个功能需要 Windows 11（Build 20348 及以上）。
- 输出用 WASAPI 共享模式、60 ms 缓冲，不独占声卡，其他程序照常出声。代价是延迟比独占模式高，用来放音效没问题，但不适合实时监听乐器。
- 虚拟声卡和耳机是两个独立时钟，长时间运行会慢慢错开。耳机这一路用可变长度的缓冲吸收差异，挂一晚上也不会越来越延迟。

## 已知限制

- 只支持 Windows 10 / 11 x64。
- 需要第三方虚拟声卡，默认是 VB-Audio Virtual Cable（向导可以帮你装，装之前会校验它的官方签名）。
- 安装程序没有代码签名，SmartScreen 会拦一次，点「更多信息 → 仍要运行」。
- 游戏以管理员身份运行时，SideMic 也要以管理员身份运行，热键才收得到。
- 更新下载显示的速度是按进度推算的，不是精确测量值。
- 界面只有中文和英文。

## 常见问题

**对方听不到音效。** 确认通话软件里的麦克风选的是 `CABLE Output`。然后点 SideMic 标题栏的设备状态，在「音频设备」里点「测试通路」，它会发一段提示音并检查虚拟麦克风有没有收到。

**对方听不到我说话，或者声音很小。** 点底栏「麦克风」右上角的设置，确认「混入真实麦克风」是开的，再用这一路的滑块调增益（−18 到 +18 dB）。

**网页的声音没发出去。** 看系统版本是不是 Windows 11 Build 20348 以上，以及底栏「网页」这一路有没有被静音。

**不想装，能直接用吗？** 下载 `SideMic-win-Portable.zip` 解压即可，但便携版不会自动更新。在 `SideMic.exe` 旁边放一个空文件 `portable.flag`，配置和素材就存在程序旁边的 `data/` 里，而不是 `%APPDATA%\SideMic`。

## 构建

需要 Windows、[.NET 10 SDK](https://dotnet.microsoft.com/download) 和 [Node.js 22](https://nodejs.org/) 以上。

```powershell
# 开发：启动 Vite，程序从 http://localhost:5173 加载界面，改前端即时生效
powershell -ExecutionPolicy Bypass -File .\scripts\dev.ps1

# 只改界面时，可以只开前端，在浏览器里用模拟数据预览
npm --prefix src/frontend run dev

# 完整构建并跑测试
npm --prefix src/frontend ci
npm --prefix src/frontend run build
dotnet test .\SideMic.sln -c Release

# 便携包，输出到 dist/SideMic-win-x64.zip
powershell -ExecutionPolicy Bypass -File .\scripts\publish.ps1
```

代码结构：`src/SideMic.App` 是 .NET 程序（WinForms 外壳、WebView2、NAudio 音频引擎），`src/frontend` 是 React 界面，构建结果放进 `SideMic.App/wwwroot`，`src/SideMic.Tests` 是 xUnit 测试。

发新版本：改 `src/SideMic.App/SideMic.App.csproj` 里的 `<Version>`，提交后推送同名标签，比如 `git tag v1.6.0` 再 `git push origin main v1.6.0`。[Release 工作流](.github/workflows/release.yml) 会用 [Velopack](https://velopack.io) 打包并发布到 GitHub Releases。客户端从最新 Release 的下载链接读取更新信息，不调用 GitHub API，所以不受匿名请求的频率限制。

## 致谢

音频处理用了 [NAudio](https://github.com/naudio/NAudio) 和 [SoundTouch.Net](https://www.nuget.org/packages/SoundTouch.Net)，安装和更新用了 [Velopack](https://velopack.io)，图标来自 [Lucide](https://lucide.dev)。[VB-Audio Virtual Cable](https://vb-audio.com/Cable/) 是独立软件，有自己的授权条款。

## 许可证

GPL-2.0-only，见 [LICENSE](LICENSE)。Copyright (C) 2026 SumitaRinku。

附加例外：允许 SideMic 与 sherpa-onnx、ONNX Runtime 及其语音模型一起链接、运行和分发（这些组件本身按各自的协议），见 [LICENSE.EXCEPTION](LICENSE.EXCEPTION)。神经网络语音用到的这些组件不随安装包分发，在你第一次选用时才下载。
