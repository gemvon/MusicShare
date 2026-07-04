# 🎵 MusicShare - 游戏音乐分享器

MusicShare 是一款 Windows 桌面应用，让你在玩游戏时与队友分享音乐。它通过虚拟音频设备捕获音乐播放器的音频，与你的麦克风混合后输出到游戏语音聊天中。

> **场景**：你在打 CS2/Valorant/League 时想给队友放 BGM？打开 MusicShare，队友就能在语音里听到你放的歌，同时还能听到你说话。

## ✨ 功能特性

- **无损音频捕获** — 通过 VB-CABLE 虚拟声卡驱动直通捕获，不经过 Windows 音频引擎，保证音质无损
- **实时混音** — 32-bit 浮点混音管线，音乐 + 麦克风实时混合输出
- **独立音量控制** — 音乐音量 / 麦克风音量可独立调节 (0-100%)
- **本地监听** — 可在耳机中听到混合后的效果，支持独立音量调节
- **实时波形显示** — 音乐捕获 + 混合输出双波形可视化
- **防回环保护** — 自动检测捕获/输出设备是否相同，防止音频回环
- **低延迟** — WASAPI 25ms 低延迟音频管线
- **一键安装** — 安装器自动检测并安装虚拟声卡驱动

## 📋 系统要求

| 项目 | 要求 |
|------|------|
| 操作系统 | Windows 10/11 (x64) |
| .NET Runtime | .NET 8.0 Desktop Runtime |
| 虚拟声卡 | VB-CABLE Virtual Audio Device + VBVoicemeeter VAIO (安装器自动安装) |

## 🚀 快速开始

### 1. 安装
- `执行 MusicShareSetup.exe`
- `安装过程会自动安装两个虚拟音频驱动`

### 2. 配置步骤
- `①` 打开 **Windows 声音设置** (`ms-settings:apps-volume`)，把音乐 App 的输出设备改为 **CABLE Input**
- `②` 选择音乐捕获设备（CABLE Output 录音端点）
- `③` 选择你的物理麦克风
- `④` 选择混音输出设备（VoiceMeeter）
- `⑤` 点击 **开始分享**

### 3. 游戏设置
- 在游戏的麦克风设置中，选择输入设备为 **VoiceMeeter Output**
- 队友就能听到你的音乐 + 说话了！

### 4. 使用完
- 点击 **停止后：恢复默认设备** 按钮，把音乐 App 的输出切回默认设备

## 🔧 技术架构

```
┌─────────────┐     ┌──────────────┐     ┌──────────────┐
│  音乐 App    │ ──▶ │  CABLE Input  │ ──▶ │  CABLE Output │
│ (网易云/QQ等) │     │  (播放端点)   │     │  (录音端点)   │
└─────────────┘     └──────────────┘     └──────┬───────┘
                                                 │
                                          WasapiCapture
                                                 │
                    ┌─────────────┐               ▼
                    │  物理麦克风  │──────▶ ┌───────────┐
                    │  (WaveIn)    │        │ AudioMixer │
                    └─────────────┘        │  浮点混音   │
                                           │ tanh软削波  │
                                           └─────┬─────┘
                                                 │
                                          WasapiOut
                                                 │
                                          ┌──────▼───────┐
                                          │ VoiceMeeter   │
                                          │ Input/Output  │
                                          └──────┬───────┘
                                                 │
                                          ┌──────▼───────┐
                                          │   游戏语音    │
                                          │  (队友听到)   │
                                          └──────────────┘
```

- **框架**: .NET 8.0 + WPF
- **音频引擎**: [NAudio 2.2.1](https://github.com/naudio/NAudio)
- **捕获**: WASAPI 无损捕获 → 32-bit float
- **混音**: 浮点加法 + tanh 软削波 + TPDF 抖动
- **输出**: WASAPI 25ms 低延迟

## 📁 项目结构

| 目录 | 说明 |
|------|------|
| `MusicShare.UI/` | WPF 桌面界面 |
| `MusicShare.Core/` | 音频引擎核心 (混音器、设备枚举、捕获) |
| `MusicShare.Common/` | 公共库 (配置、日志、常量) |
| `MusicPackager/` | 一键安装器 (控制台应用) |

## 🛠 从源码构建

```powershell
# 1. 安装 .NET 8.0 SDK
# https://dotnet.microsoft.com/download/dotnet/8.0

# 2. 还原依赖并构建
dotnet restore MusicShare.sln
dotnet build MusicShare.sln -c Release
```

## 📦 发布版本

预构建的安装器 (`MusicShareSetup.exe`) 和驱动包 (`bundle.zip`) 可在 [GitHub Releases](https://github.com/YOUR_USERNAME/MusicShare/releases) 页面下载。

## 🐛 故障排除

| 问题 | 解决方案 |
|------|---------|
| 驱动未显示 | 重启电脑 |
| 队友听不到音乐 | 确保游戏语音输入选的是 VoiceMeeter Output |
| 有回音/重音 | 检查捕获设备和输出设备不是同一个 |
| 提示管理员权限 | 安装器需右键「以管理员身份运行」 |
| 找不到虚拟声卡 | 重新运行 MusicShareSetup.exe 安装驱动 |

## 📄 许可证

MIT License — 详见 [LICENSE](LICENSE) 文件。
