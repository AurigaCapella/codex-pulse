# Codex Taffrail

Windows x64 上的 Codex 用量指标栏和本地仪表盘。它跟随当前会话，在输入框旁显示上下文、累计 Token、缓存命中率、生成速度和首字延迟。双击指标栏即可查看跨会话用量趋势与模型明细。

**[下载 Windows x64 版](https://github.com/AurigaCapella/codex-pulse/releases/latest/download/CodexTaffrail-win-x64.zip)** · [发布记录](https://github.com/AurigaCapella/codex-pulse/releases)

## 开始使用

1. 解压发布包，双击 `CodexTaffrail.exe`。无需 API Key、Python 或 .NET SDK。程序未签名。
2. 切到 Windows 商店版 Codex 的聊天页面。输入框底部有足够空位时会出现指标栏。
3. 单击查看本轮明细，双击打开仪表盘。也可直接运行 `Dashboard.cmd` 或 `CodexTaffrail.exe --dashboard`，无需先打开聊天。

| 操作 | 效果 |
| --- | --- |
| 单击指标栏 | 展开或收起本轮详情，移开鼠标也会收起 |
| 双击指标栏 | 在默认浏览器打开本地面板 |
| 右键指标栏 | 暂时隐藏，后台统计继续运行 |
| 再次运行程序 | 唤醒已有实例并重新定位 |
| 在任务管理器结束 CodexTaffrail.exe | 停止统计和本地面板服务 |

从 Codex Pulse 升级时，请先退出 `CodexDock.exe`，停用指向旧程序的登录快捷方式或计划任务，避免两条指标栏同时出现。更新 Taffrail 前请退出正在运行的旧版本。历史统计会从本机现有日志重算，无需修改或清理日志。

### 可选启动方式

- 登录时运行：把 EXE 的快捷方式放入 Windows 的 `shell:startup` 文件夹。
- 跟随 Codex 启动：先把解压目录放在固定位置，再用 PowerShell 执行 `./Install-Trigger.ps1`。它为当前用户创建以 `Codex Taffrail - Launch` 开头的 Windows 计划任务，需要系统记录对应的 AppModel-Runtime 事件 201。可以在任务计划程序中移除。
- 快速打开面板：给 `Dashboard.cmd` 创建快捷方式，或为 EXE 的快捷方式添加 `--dashboard` 参数。

## 怎么读这些数字

| 项目 | 含义 |
| --- | --- |
| 上下文 | 最近一次请求占模型上下文窗口的比例 |
| 会话总 Token | 当前会话的累计计数。包含缓存命中的输入，卡片里有精确值 |
| 缓存命中率 | 累计缓存读取量 ÷ 累计输入量 |
| 有效 TPS | 输出 Token ÷ 输出时间，可能包括工具等待 |
| 首字时间 | 首个 Token 的延迟。≈ 表示根据首段文字时间估算 |

一轮对话可能包含多次请求。输入可能反复带上历史上下文，累计 Token 可能远高于当前上下文窗口。缓存读取已包含在输入里，推理和缓存写入也不应重复相加。**本地统计不代表官方订阅额度或账单。**

仪表盘支持过去 24 小时、最近七个自然日、指定日期及自定义区间，可切换时区、按模型或日期查看并导出 JSON。卡片使用系统时区。查看历史日期时请确认时区一致。

### v1.1.0 的统计修正

- 保留日志第一次声明的会话身份，避免子会话继承的父元数据把不同计数器混在一起。子会话开始前的继承快照不算新增请求。
- 优先使用响应 ID 去重。同一轮中缺少 ID 的快照可按完整用量字段与请求明细一对一配对，即使写入延迟或累计值不同。字段不完整时仍使用受限的近时匹配。
- 累计值跳变超过已知单次量时，只计能归属的当次量，缺口记入诊断。缺少明细、日志残缺或多次请求用量完全相同时，仍可能有估算误差。

## 性能与隐私

冷启动扫描 `CODEX_HOME`（默认用户目录的 `.codex`）下的 sessions 和 archived_sessions。之后每轮扫描结束约 30 秒再检查。未变化的文件复用结果，追加时核对边界并续读完整行，截断或检测到替换时重建对应文件的统计。保留了长度、时间戳和边界内容的原位修改可能无法检测。

已归一化的统计记录压缩后写入进程独占、退出即删的临时文件，包含时间、模型、计数和去重标识，不保存聊天正文。面板按需启动，只在本机回环地址监听随机端口。页面接收时间、模型、用量和诊断计数。请勿分享本地面板链接。切到后台的标签页暂停轮询。

在一台 Windows x64 电脑上，增量优化前后的 105 秒对照测试中，第 31～105 秒的平均工作集从 132.53 MiB 降至 29.85 MiB。另测打开面板时约 41 MiB，不含浏览器。数值来自本次统计修正前的优化构建，仅供参考，不是内存上限。

本项目为非官方工具。窗口定位依赖客户端可访问性结构。标题重名、输入框过窄或日志格式变化可能影响显示。

## 命令行和测试

~~~powershell
pwsh -File tools/Get-PulseUsage.ps1 -Last7d
python tools/pulse_usage.py --last7d
pwsh -NoProfile -File tests/Test-Pulse.ps1
pwsh -NoProfile -File tests/Test-Incremental.ps1
python -B tests/test_usage.py
node tests/dashboard.mjs
~~~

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
