# Codex Pulse

Windows x64 上的 Codex 桌面端会话指标栏。它通过 Windows UI Automation 定位聊天输入框，在底部按钮之间显示一行数据。无需修改 Codex 客户端，也无需 API Key。

## 使用

下载 [Windows x64 发布包](https://github.com/AurigaCapella/codex-pulse/releases/latest/download/CodexDock-win-x64.zip)，解压后双击 `CodexDock.exe`。程序已通过 Native AOT 编译，无需另装 .NET SDK。当前版本未签名。

- 左键单击指标栏打开详情。再点一次或移开鼠标即可收起。
- 右键隐藏指标栏。再次运行同一个 EXE 即可恢复。
- 切换到其他应用时自动隐藏。若希望登录时启动，可将程序快捷方式放入 Windows 的 `shell:startup` 文件夹。
- 要彻底退出，可在任务管理器中结束 `CodexDock.exe`。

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

本地只读访问 `CODEX_HOME`（默认用户目录下的 `.codex`）中的会话索引、日志及可选模型追踪文件。程序不上传聊天内容，也不启动本地网络服务。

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

输出为 `source/CodexDock.exe`。第三方组件声明见 `notices/`。

