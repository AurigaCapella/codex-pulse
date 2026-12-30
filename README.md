# Codex Taffrail

Windows x64 上的 Codex 桌面端会话指标栏。它通过 Windows UI Automation 定位聊天输入框，在底部按钮之间显示一行数据。无需修改 Codex 客户端，也无需 API Key。

## 使用

从源码构建后运行 `CodexTaffrail.exe`。指标栏与浏览器面板打包在同一个 Native AOT 程序中，无需 Python。旧版 Codex Pulse 的 Windows 发布包 不含新面板。请先退出旧版，避免同时显示两条指标栏。

- 展开详情后点击「打开用量面板」，或运行 `CodexTaffrail.exe --dashboard` 直接打开。即使 Codex 窗口未打开，也能用命令行入口查看统计。
- 左键单击指标栏打开详情。再点一次或移开鼠标即可收起。
- 右键隐藏指标栏。再次运行同一个 EXE 即可恢复。
- 切换到其他应用时自动隐藏。若希望登录时启动，可将程序快捷方式放入 Windows 的 `shell:startup` 文件夹。
- 要彻底退出，可在任务管理器中结束 `CodexTaffrail.exe`。

## 指标

| 指标 | 统计范围 |
| --- | --- |
| 上下文 | 最近请求占模型上下文窗口的比例 |
| 会话总 Token | 当前会话累计用量，包含缓存命中的输入，点击查看精确值 |
| 缓存命中率 | 累计缓存读取量除以累计输入量 |
| 有效 TPS | 输出 Token 除以输出时间，可能包含工具等待 |
| 首字时间 | 从请求开始到首个 Token 的时间，≈ 表示按首段文本时间估算 |

详情卡片显示最近一轮的模型、输入、输出、推理、缓存、请求次数和时长。单轮可包含多次请求，因此累计输入可能超过上下文窗口。累计用量不能直接换算为账单。

## 数据与兼容性

本地只读访问 `CODEX_HOME`（默认用户目录下的 `.codex`）中的会话索引、日志及可选模型追踪文件。程序启动后自动扫描 sessions 和 archived_sessions 中的 rollout-*.jsonl，每轮结束 30 秒后复查。在内存中复用长度和修改时间未变的文件。首次扫描大型历史目录可能需要较长时间。

点击打开面板后才会启动仅监听 127.0.0.1 的随机端口服务，退出程序后停止。链接包含本次进程专用的随机路径，请勿分享。页面只获取时间、模型、用量和诊断计数，无提示词、路径或会话 ID。无云端上传和同步。右键隐藏不会停止统计。

## 跨会话统计

- 支持滚动 24 小时、最近七个自然日（含今天）、指定日期和含首尾日的区间。卡片使用系统时区，面板可切换时区并导出 JSON。
- 按事件时间分日，先读取窗口前的累计基线。优先按 response_id 和请求明细计量，合并相邻相同累计快照。缺少 ID 及完整累计值时，同轮、用量相同且相差不超过五秒的两路事件近似配对。计数回退时优先采用当次量，历史缺口可能导致低估。
- 按响应模型、轮次、会话设置回退，缺失时归入 unknown。缓存读取属于输入，推理量和缓存写入单独展示，不能把各列相加。日志统计不代表官方订阅额度。
- 可选命令行脚本为 `pwsh -File tools/Get-PulseUsage.ps1 -Last7d` 或 `python tools/pulse_usage.py --last7d`。运行 `pwsh -NoProfile -File tests/Test-Pulse.ps1` 检查 C# 编译与合成数据。另有 `python -B tests/test_usage.py` 和 `node tests/dashboard.mjs`。

当前适配 Windows 商店版 Codex 的窗口结构。没有可识别的聊天输入框、标题重名或空间不足时，指标栏可能隐藏。客户端更新可能影响定位和日志解析。此项目为非官方工具。

## 从源码构建

`source/Journal.cs` 增量读取日志，`source/NativeDock.cs` 格式化数值，`source/view.cpp` 实现窗口跟随和 GDI+ 绘制。

在 Windows x64 上使用 PowerShell 7.6、.NET 10 运行库和脚本指定的工具目录。脚本使用 PowerShell 随附的 Roslyn，不会自动下载依赖。

~~~powershell
pwsh -NoProfile -File ./source/Build.ps1 -ToolsRoot <工具目录>
~~~

所需的解包目录见 `source/Build.ps1` 开头。对应依赖如下。

- NuGet 包 `runtime.win-x64.microsoft.dotnet.ilcompiler` 与 `microsoft.dotnet.ilcompiler` 10.0.7，按包名解压。
- `Microsoft.NETCore.App.Runtime.NativeAOT.win-x64` 10.0.7 解压到 `native`。
- `Microsoft.Windows.SDK.CPP` 与 `Microsoft.Windows.SDK.CPP.x64` 10.0.26100.3916，按包名解压。
- MSVC 14.44.35207 的 CRT.Headers、CRT.x64.Desktop、CRT.x64.Store、Tools.HostX64.TargetX64 基础组件及英文资源。工具包使用 Visual Studio 17.14 的目录布局。

输出为 `source/CodexTaffrail.exe`。第三方组件声明见 `notices/`。
