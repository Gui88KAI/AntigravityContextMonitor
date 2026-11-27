# AntigravityContextMonitor

轻量级 Windows 悬浮监控条，用于实时查看 **Google Antigravity** 当前对话的上下文 Token 占用，并支持一键触发 `/compact` 上下文压缩。

## 核心特性

- **零第三方依赖，原生单文件编译**：纯 C# 5 + WinForms + Win32 API，仅使用 Windows 自带的 `.NET Framework 4.x (csc.exe)` 即可在 1 秒内编译为约 54 KB 的单一 `.exe`，无需安装 Visual Studio 或 .NET SDK。
- **实时秒跟当前对话**：通过 `FileSystemWatcher` 监听 `~/.gemini/antigravity/annotations/*.pbtxt` 的 `last_user_view_time`（80ms 防抖），在侧边栏切换对话时即时同步标题与 Token 计数，不会误跟后台子 Agent 对话。
- **极速冷启动 & 低资源占用**：手写零正则 `JsonLite` 解析、32KB 尾部增量读取 `transcript.jsonl`、Win32 `QueryFullProcessImageName` 句柄缓存、后台线程池异步轮询。
- **三色红绿灯预警**：
  - 🟢 `< 100K`：安全区间（默认支持防误触二次确认）
  - 🟡 `100K ~ 180K`：建议压缩
  - 🔴 `>= 180K`：高负载，建议立即 `/compact` 或新开对话
- **一键 `/compact` + 全局快捷键**：点击悬浮条上的 `/compact` 按钮或按下 `Ctrl+Alt+K`，自动定位 Antigravity 聊天输入框并输入 `/compact`（支持一键直发或手动回车，支持 3 秒坐标校准）。
- **静默跟随客户端**：默认仅在 Antigravity 窗口处于前台时自动贴靠在顶栏显示，切走自动隐藏；支持 `随 Windows 开机自启`（写入 `HKCU\...\Run` 静默驻留）或使用配套启动脚本随客户端一同启动。

## 目录结构

| 文件 | 说明 |
| --- | --- |
| `Program.cs` | 完整单文件源码（日志解析、窗口贴靠、悬浮 UI、托盘菜单、`/compact` 注入） |
| `build.ps1` | 一键编译脚本（调用系统内置 `csc.exe` 生成 `AntigravityContextMonitor.exe`） |
| `LaunchAntigravityWithMonitor.vbs` | 静默双启脚本，同时拉起监控悬浮条与 Antigravity 客户端 |

## 快速开始

### 1. 编译

在 Windows PowerShell 中执行：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

编译完成后会在当前目录生成 `AntigravityContextMonitor.exe`。

### 2. 运行

- **方式 A（推荐：开机静默待命）**：双击运行 `AntigravityContextMonitor.exe`，右键悬浮条或右下角系统托盘图标，勾选 **「随 Windows 开机自启」**。之后只要打开 Antigravity，悬浮条就会自动浮现，不需要手动启动。
- **方式 B（联动双启）**：双击 `LaunchAntigravityWithMonitor.vbs` 同时启动监控条与 Antigravity（若安装路径非常规位置，可设置环境变量 `ANTIGRAVITY_EXE` 指向你的 `Antigravity.exe`）。

> **提示**：请将本项目放在独立目录中，**不要放在 Antigravity 安装目录内**，以免客户端自动更新时清空自定义文件。

## 使用说明

- **展开/收起详情**：点击悬浮条右侧 `v` / `^` 查看当前对话名、模型名、精确 Token 数、缓存命中率、历史压缩峰值。
- **拖拽位置**：按住悬浮条空白处可自由拖动，位置按相对 Antigravity 窗口坐标自动保存；右键可一键「归位到 Antigravity 顶栏居中」。
- **输入框校准**：若不同窗口布局下自动点击输入框偏移，可在右键菜单选择 **「校准聊天输入框位置（3秒）」**，3 秒内将鼠标悬停在聊天输入框内即可完成记录。
- **命令行自检**：

```powershell
.\AntigravityContextMonitor.exe --self-test
```

输出当前活跃对话 ID、标题、实时 Token 数与轮询耗时（毫秒）。

## 配置说明（`config.json`）

首次运行或修改设置后会在程序同目录自动生成 `config.json`：

| 字段 | 默认值 | 说明 |
| --- | --- | --- |
| `MaxContextTokens` | `1000000` | 上下文窗口上限（支持右键切换 `200K / 1M / 2M`） |
| `YellowThreshold` | `100000` | 黄灯警告阈值 |
| `RedThreshold` | `180000` | 红灯警告阈值 |
| `AutoSendEnter` | `true` | 点击 `/compact` 后是否自动发送回车 |
| `ConfirmOnGreen` | `true` | 绿灯状态下是否需要点击两次确认防误触 |
| `OnlyWhenAntigravityActive` | `true` | 是否仅在 Antigravity 处于前台时显示悬浮条 |
| `PinnedConversationId` | `""` | 为空时自动跟随当前查看对话；设置后锁定指定对话 |

## 环境要求

- Windows 10 / 11 (x64)
- `.NET Framework 4.0+`（Windows 10/11 默认内置）
- Google Antigravity 桌面客户端
