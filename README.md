# dsh-visualstudio-using

[![npm](https://img.shields.io/npm/v/dsh-visualstudio-using.svg)](https://www.npmjs.com/package/dsh-visualstudio-using) [![license](https://img.shields.io/npm/l/dsh-visualstudio-using.svg)](LICENSE)

让 AI 直接操作本机 Visual Studio 的调试器：启动、暂停、单步、断点、局部变量、调用栈、输出面板、CPU／内存指标，以及一个能自己循环命中断点并出报告的自动调试器。

A DeepSeekRuntime (DSH) plugin that drives the Visual Studio debugger over EnvDTE COM — no VSIX, no NuGet, no admin rights.

- 不需要装 VS 扩展：插件自带一个 C# 的 STA 宿主，首次调用时用系统自带的 csc 现场编译。
- 不需要联网、不需要 API Key：全部能力都走本机 COM 与系统计数器。
- 不只是读状态：可以真的启动调试、停住、单步、读变量、读栈、读输出、按规则自动跑。

## 环境要求

| 项 | 要求 |
| --- | --- |
| 系统 | Windows 10 / 11，x64 |
| IDE | Visual Studio 2017／2019／2022／2026 任一版本（社区版即可） |
| 运行时 | .NET Framework 4.8（Win10 起系统内置，无需安装 .NET SDK） |
| 宿主 | DeepSeekRuntime（DSH）>= 0.2.0，Node >= 20 |

没装 Visual Studio 的机器上也能用：指标类工具（`vs_metrics`／`vs_profile`）走系统级采样，不依赖 IDE；调试类工具会如实返回 `VS_NOT_INSTALLED`。

## 安装

从 npm 安装（推荐）：

```powershell
dsh plugin add dsh-visualstudio-using
```

或从 [Releases](https://github.com/AGE-1000/dsh-visualstudio-using/releases/latest) 下载 `dsh-visualstudio-using-0.1.0.tgz` 后离线安装：

```powershell
dsh plugin add dsh-visualstudio-using-0.1.0.tgz
```

从源码安装：

```powershell
git clone https://github.com/AGE-1000/dsh-visualstudio-using.git
cd dsh-visualstudio-using
pnpm pack --pack-destination .pack
dsh plugin add .pack/dsh-visualstudio-using-0.1.0.tgz
```

首次调用任意工具时，插件会自动编译 C# 宿主（约 10-30 秒，只发生一次）。编译失败会退到 PowerShell 兜底桥，并在结果里标明能力受限。

可选配置（cordis.patch.yml）：

```yaml
config:
  helperPath: ''        # 自定义宿主 exe 路径；留空用插件内 helper/bin
  requestTimeoutMs: 30000
```

## 快速开始

一次典型会话：

```text
vs_capabilities                       # 这台机器能干什么（先跑这个）
vs_status                             # 有哪些 VS 实例
vs_connect solutionPath=...           # 选定实例
vs_solution action=build              # 构建
vs_breakpoints action=add file=... line=42 condition="i == 3"
vs_debug action=start                 # 启动调试
vs_debug action=state                 # → mode=break
vs_stack  maxFrames=10
vs_locals depth=2
vs_evaluate expressions=["i","total"]
vs_step kind=over
vs_output pane=Debug
vs_metrics processName=App samples=6
vs_debug action=detach                # 只分离，不杀进程
```

想一次跑完一轮排查，用 `vs_auto_debug`：它自己启动调试、循环等断点、每次命中抓快照（栈 + 局部变量 + 监视表达式 + 输出增量），到最后或超时收敛，输出报告与 JSONL 轨迹。

## 工具一览（18 个）

| 工具 | 作用 |
| --- | --- |
| `vs_capabilities` | VS／EnvDTE／宿主／性能来源／权限探测 |
| `vs_status` | 实例列表（PID、版本、解决方案、调试模式） |
| `vs_connect` | 按 instanceId／pid／solutionPath 选择实例，可选自动启动 VS |
| `vs_solution` | open／close／build／clean／setStartupProject／listProjects |
| `vs_debug` | start／continue／break／stop／detach／restart／state |
| `vs_step` | into／over／out／runToCursor／setNextStatement |
| `vs_breakpoints` | list／add／remove／enable／disable／clear，支持条件与命中次数 |
| `vs_stack` | 调用栈帧、当前位置、按线程查看 |
| `vs_locals` | 局部变量与参数，树形展开（深度与条数可控） |
| `vs_evaluate` | 表达式求值（默认关闭自动展开，带超时） |
| `vs_output` | Debug／Build／General／Tests 面板增量读取 |
| `vs_metrics` | CPU／内存／句柄／线程采样（OS 级，任意进程） |
| `vs_profile` | dotnet-trace 采样剖析；没有工具链时明确降级为 OS 采样 |
| `vs_auto_debug` | 自动调试循环 + 报告 + JSONL 轨迹 |
| `vs_gpu` | GPU 利用率（按引擎）与显存，任意进程可用 |
| `vs_hotspots` | 函数级 CPU 归因（调试器栈采样） |
| `vs_frame_report` | 同窗口 CPU/GPU 采集，判定 CPU-bound 还是 GPU-bound |
| `vs_profiler` | 驱动 VS 性能探查器：open / start / stop / status / list |



## 性能探查器（vs_profiler）

VS 的性能探查器（Diagnostics Hub）没有命令行入口，插件用 DTE 命令驱动它：

- `vs_profiler action=open` —— 打开探查器页面，页面上可勾选 CPU 使用率 / GPU 使用情况 / 内存使用率 / 事件查看器 / 文件 IO。
- `vs_profiler action=start` —— 启动一次采集（沿用页面上次勾选；若没选过，先 `open` 再勾）。
- `vs_profiler action=stop` —— 停止并返回会话文件与采样数据目录。
- `vs_profiler action=status|list` —— 采集状态与历史会话。

产物：会话文件在 `%TEMP%\dh\<会话名>.diagsession`，真实采样数据在同目录的 `Report.<guid>` 里；用 VS 打开该会话即可看 CPU 火焰图、GPU 引擎时间线与内存曲线。

一个必须知道的实现细节：`Debug.StartPerformanceAnalysis` 经常返回 E_FAIL 或 RPC_E_CALL_REJECTED，但采集其实已经起来了。所以工具不拿命令返回值判成败，而是看「`%TEMP%\dh` 下是否有会话文件在启动之后被写过」，并带 3 次重试与 `Relatch` 回退。

## 诊断：谁在吃 CPU / GPU

排查掉帧，先量再改：

1. `vs_frame_report` 跑 8 秒：同时采 CPU 与 GPU，直接给结论——GPU 满载就去看 DrawCall/着色器，CPU 高就继续往下挖。
2. `vs_gpu` 看是哪个引擎在吃：3d / copy / videodecode / videoencode，以及专用显存是否逼近上限。
3. `vs_metrics` / `metrics.threads` 看是哪个线程在烧 CPU（主线程、渲染线程、GC 线程）。
4. `vs_hotspots` 抓函数级归因：反复中断并读调用栈，统计栈顶函数占比。

关于 `vs_hotspots` 的两个诚实说明：

- 它是**栈采样**，不是插桩：百分比是「该函数出现在栈顶的采样比例」，不是精确耗时；采样次数越多越稳。
- 采样会让被调试进程反复暂停，帧率会明显下降。这是 profiling 手段，测完记得 `vs_debug(action=stop)`。

本机没有 dotnet-trace 时，.NET 的性能剖析走不了 `vs_profile`，但 `vs_hotspots` 的调试器采样路径依然可用——它对 .NET 和原生进程都有效。

## 工作原理

```text
DSH (Node)
  lib/index.js            注册 18 个工具，附带一段静态提示词
    lib/bridge/client.js  单例子进程 · NDJSON 帧 · 超时/取消/崩溃重启
      VsBridge.exe        C# net48 [STAThread]，消息泵，串行执行 COM
        EnvDTE / ROT  <-> Visual Studio（独立进程）
指标：宿主内 Process 采样，与 VS 无关
```

协议是一行一个 JSON 帧，便于人工排查：

```json
{"id":3,"op":"debug.step","args":{"kind":"over"}}
{"id":3,"ok":true,"data":{"mode":"break","function":"App.Program.Main","line":43}}
{"event":"autodebug.done","data":{"sessionId":"ad-...","breaks":5}}
```

## 能力与降级

| 场景 | 行为 |
| --- | --- |
| 没装 VS | 调试类工具返回 `VS_NOT_INSTALLED`；指标类照常可用 |
| VS 没启动 | `VS_NOT_RUNNING`；可传 `launch:true` 让插件拉起 IDE |
| 多个实例 | 全部列出；未指定时报 `AMBIGUOUS_INSTANCE` 并给候选，不猜 |
| 权限级别不一致 | `E_ACCESSDENIED` → `ELEVATION_MISMATCH`，提示对齐权限 |
| 跨机器 | 不支持（DCOM 默认阻断）→ `REMOTE_UNSUPPORTED` |
| 没有 dotnet-trace | `vs_profile` 返回 `degraded:true`，说明已退到 OS 采样 |
| 宿主编译失败 | 退到 PowerShell 兜底桥，只保留握手／能力／状态／指标 |

## 已知限制

1. **DSH 必须与 Visual Studio 同机、同登录会话**：ROT 与 DCOM 都不跨会话，这是 COM 自动化的边界，不是实现取舍。
2. **读不到 VS「诊断工具」窗口里的数字**：那是 WPF 内部视图，没有公开自动化面。CPU／内存走系统采样或 dotnet-counters。
3. **手工拼的最小化 .NET Framework 工程可能起不了调试**：能被 VS 构建，但 `Debugger.Go` 可能返回 `0x89711007`（此时无法执行方法）。用 VS 自己新建的工程、或 SDK 风格工程没有这个问题；遇到时工具会返回 `DEBUG_START_FAILED` 并给排查方向。
4. **Debug 输出面板是延迟创建的**：断点处若还没有任何调试输出，面板可能不存在，此时 `vs_output` 会退到「常规/General」并标 `fallback:true`。
5. **表达式求值会执行属性 getter**，有副作用；默认关闭自动展开并限时 1000ms。
6. **宿主是单进程串行的**：一次只服务一个请求；批量操作请用 `vs_auto_debug`，不要并发调用。

## 故障排查

| 现象 | 处理 |
| --- | --- |
| `HELPER_BUILD_FAILED` | 确认装了 Visual Studio（提供 EnvDTE 与 Microsoft.VisualStudio.Interop），并存在 \%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe；结果里的 details 有 csc 原文 |
| `ELEVATION_MISMATCH` | 让 DSH 与 VS 处于同一权限级别（同为管理员或同为普通用户） |
| `DEBUG_START_FAILED` | 先用 `vs_solution action=setStartupProject` 指定启动项目；确认 VS 里没有未处理的模态对话框；避免使用手工拼的最小 FX 工程 |
| `NOT_BREAKING` | 先 `vs_debug action=break`，或设断点后运行到断点 |
| `AMBIGUOUS_INSTANCE` | 先 `vs_status` 拿 instanceId，再 `vs_connect` |
| 断点加不上 | 行号必须是可执行语句；文件要属于当前解决方案；给 `file` 时内部会自动补列号 |

## 从源码开发

```powershell
# 组件测试：schema 子集、格式化、协议（假宿主）、插件加载
node test/run.mjs

# 错误码路径
node test/errors.mjs

# 端到端（会另起一个独立 VS 实例，不碰你已打开的实例）
node test/e2e-vs.mjs --launch --sln samples/ConsoleSampleNet8/ConsoleSampleNet8.sln
```

单独编译宿主：

```powershell
pwsh -NoProfile -ExecutionPolicy Bypass -File helper/build-helper.ps1
```

脚本会依次定位 VS 安装（vswhere → 注册表 → 常见路径）、找 \Common7\IDE\PublicAssemblies 下的互操作程序集、用系统 csc 编译 \helper/VsBridge/*.cs\，最后把运行期依赖复制到 \helper/bin\。该目录不入库，也不会进入发布包——每个使用者用自己的 VS 现场编译。

## 目录结构

```text
lib/                    插件入口、子进程桥、14 个工具、格式化
helper/VsBridge/        C# STA 宿主源码
helper/build-helper.ps1 csc 编译脚本
helper/fallback/        无 csc 时的 PowerShell 兜底桥
samples/                两个演示工程（FX 4.8 legacy、net8 SDK 风格）
test/                   组件测试、协议测试、错误路径、端到端
```

## English quick start

```text
dsh plugin add dsh-visualstudio-using-0.1.0.tgz
```

Then ask your agent to call `vs_capabilities` → `vs_status` → `vs_connect` → `vs_solution(action=build)` → `vs_breakpoints(action=add)` → `vs_debug(action=start)`, and inspect with `vs_stack`, `vs_locals`, `vs_evaluate`, `vs_step`, `vs_output`, `vs_metrics`. Use `vs_auto_debug` for a scripted breakpoint loop with a JSON report.

## 许可

MIT。见 LICENSE。

EnvDTE 互操作程序集来自你本机的 Visual Studio 安装，本仓库不附带任何微软二进制文件。