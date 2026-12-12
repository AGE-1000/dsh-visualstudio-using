# 设计说明

这份文档解释插件的分层、协议与关键取舍，方便二次开发。README 面向使用者，这里面向改代码的人。

## 三层结构

```text
lib/index.js            Cordis 插件入口：ctx.inject(['tools']) 后注册工具 + 一段静态提示词
lib/bridge/client.js    子进程桥：NDJSON 帧、请求超时、cancel、崩溃重启、stderr 环形缓冲
helper/VsBridge/*.cs    C# net48 [STAThread] 宿主：COM 调用、指标采样、自动调试状态机
```

为什么中间要隔一个 C# 进程：

- EnvDTE 是 COM。.NET（Core/Node）没有 PIA，直接 P/Invoke 每个接口不现实。
- 调试器要求 STA 线程 + 消息泵，Node 做不到。
- 把 COM 放在独立进程里，DSH 崩溃不会带走用户的调试会话，反之亦然。

## 线程模型

宿主主线程是 STA 并跑 `Application.Run()`。stdin 读取在后台线程，解析后通过 `SynchronizationContext.Post` 投递到 STA 执行，结果写回 stdout。

两条纪律：

1. **不要在等待循环里 `Application.DoEvents()`**。实测会把队列里的下一个请求重入执行，导致后续状态错乱（step 之后 `mode=unknown`）。等待一律用 `Thread.Sleep` 轮询。
2. **一次只跑一个 COM 请求**。VS 对重入很敏感，串行比并发稳。

## 协议

一行一个 JSON 帧，UTF-8 无 BOM：

```json
{"id":1,"op":"debug.step","args":{"kind":"over"}}
{"id":1,"ok":true,"data":{},"warnings":[]}
{"id":1,"ok":false,"error":{"code":"NOT_BREAKING","message":"...","hint":"..."}}
{"event":"autodebug.done","data":{}}
```

- `op` 命名 `domain.action`，域名固定：vs / solution / debug / breakpoint / inspect / output / metrics / profile / autodebug / shell。
- 请求必须有 `id`；事件帧没有 `id`。任何一次请求都不依赖事件也能完成。
- 错误码稳定，中文 message + 可执行 hint，模型会读 hint 并重试。

## 错误码策略

| 层 | 处理 |
| --- | --- |
| 宿主内部 | 抛 `BridgeException(code, message, hint)` |
| COM 异常 | 集中映射：E_ACCESSDENIED → ELEVATION_MISMATCH，RPC 忙 → VS_BUSY 并重试 |
| 插件层 | 把 code 原样传给模型；参数错误在 execute 里先校验，给出 INVALID_ARGUMENT |
| 兜底桥 | 不支持的操作一律 CAPABILITY_UNAVAILABLE，绝不假装成功 |

## 自动调试状态机

`AutoDebug` 用 `System.Windows.Forms.Timer`（200ms）驱动，跑在 STA 上，不会阻塞 COM：

```text
start → 记录 deadline / maxBreaks / watches
tick:
  超时        → Break + Stop，timedOut=true
  设计模式    → 结束（program ended）
  运行模式    → 什么都不做
  断点模式    → 抓快照（栈 8 帧 + 局部变量 depth=2 + watches + 输出增量）
                达到 maxBreaks → Stop 结束
                否则 Go 继续
done → 写 JSONL、发 autodebug.done 事件、状态变 done
```

## 指标采样

- CPU：两次 `Process.TotalProcessorTime` 差分 ÷ 墙钟 ÷ `Environment.ProcessorCount` × 100。
- 内存：`WorkingSet64` / `PrivateMemorySize64` / `PagedMemorySize64`，另附句柄与线程数。
- 采样走线程池，不占 STA，所以采的时候仍然可以单步。
- 没有 `dotnet-trace` 时 `vs_profile` 返回 `degraded:true` 与 OS 采样摘要，不伪装成采样剖析。

## EnvDTE 实测差异（都是踩过的坑）

| 现象 | 事实 |
| --- | --- |
| `Breakpoints.Add` 返回什么 | 本机 interop 返回 **Breakpoints 集合**，不是单个断点；加完要按 file+line 回查 |
| 断点参数 | 给 `File` 就必须给 `Line` 与 `Column`（Column ≥ 1），否则报"指定文件名时必须提供行和列信息" |
| `DTE.SolutionBuild` | 不在 `DTE2` 上，也不在 `Solution` 类上，要 `((EnvDTE._Solution)DTE.Solution).SolutionBuild` |
| 集合索引 | `Breakpoints` / `StackFrames` / `Threads` / `OutputWindowPanes` / `Expressions` 全部 **1 基** |
| 绑定实例 | `Marshal.BindToMoniker("!VisualStudio.DTE.17.0:pid")` 返回 `MK_E_SYNTAX`；要用枚举到的 `IMoniker` 调 `ROT.GetObject` |
| 运行期程序集 | VS2022 的 `envdte.dll` 是转发程序集，真实类型在 `Microsoft.VisualStudio.Interop.dll`，必须与 exe 同目录 |
| `Document.Selection` | 声明类型是 `object`，要转 `TextSelection` 才能 `GotoLine` |
| `EditPoint.GetText` | 传 `TextPoint` 会抛 `E_INVALIDARG`，用 `GetText(-1)` |
| `CurrentHits` | 本机 interop 上不可靠（恒 0），宿主自己按 `BreakpointLastHit` 观察计数 |
| Debug 输出面板 | 延迟创建，没有调试输出时面板不存在，需要回退到常规面板 |

## 测试策略

- **假宿主**：`test/fixtures/fake-helper.mjs` 按协议回帧，覆盖成功、错误、超时、崩溃、事件五种路径，桥的健壮性不依赖真 VS。
- **schema**：自己实现 PTC 子集校验（type/oneOf/properties/items/enum/const + 注解），禁止 `pattern`、`minItems` 等会让工具退化成 unknown 的关键字。
- **端到端**：另起一个独立 VS 实例（`--launch`），跑完整链路；测试结束 taskkill 该实例，不碰用户已打开的 IDE。
## 诊断：GPU / CPU 归因（0.2.0）

这一层不依赖 VS，除了函数级归因要借调试器读栈。

### GPU：为什么只能走性能计数器

DXGI 的显存查询是「本进程内」的 API，跨进程拿不到别人的 GPU 占用；能跨进程的只有 Windows 性能计数器：

- `\GPU Engine(*)\Utilization Percentage`：实例名形如 `pid_1234_luid_0x..._phys_0_eng_0_engtype_3d`，按 pid 过滤、按 engtype 聚合。
- `\GPU Process Memory(*)\Dedicated Usage` / `Shared Usage`：同进程的专用/共享显存。

用 `PdhAddEnglishCounter` 而不是 `PdhAddCounter`，避免中文系统上计数器名被本地化。读取用 `PdhGetFormattedCounterArray`（先取长度、再分配缓冲），逐项解析实例名。

限制：虚拟机与远程桌面里常常没有 GPU Engine 计数器；进程没有 GPU 活动时实例根本不会出现（返回 0 是正常的，不是 bug）。

### 按线程：不用 PDH

`\Thread(*)\% Processor Time` 的实例名在不同 Windows 版本上并不稳定（有时是裸线程 ID，有时带进程前缀），所以按线程的 CPU 直接用 `ProcessThread.TotalProcessorTime` 做两次差分：拿到目标进程的线程 ID 集合，采样前后各读一次，除以时间窗与逻辑核数。

### 按函数：调试器栈采样

没有 dotnet-trace、也不想依赖 xperf/WPA 的 ETL 解析，所以做一个「栈采样器」：反复 暂停 → 读 `CurrentThread.StackFrames` → 继续，统计每个函数出现在栈顶（self）与调用链中的次数。

两个实测结论写在代码注释里，避免后来者重踩：

1. `Debugger.Break(false)` 在运行态下会被接受但**不会改变模式**——必须用 IDE 命令 `Debug.BreakAll`。而且 BreakAll 在调试器已经停下时会返回 E_FAIL，这是正常的回退场景，不该刷告警。
2. 连续暂停会让 VS 偶尔回 `RPC_E_CALL_REJECTED`，读栈要短重试。

这个方法对 .NET 与原生进程都有效（函数名来自调试符号），代价是目标会被反复冻住：它是 profiling 手段，不是生产环境常驻监控。

### 帧预算报告

同一时间窗内同时采进程 CPU 与 GPU（各自差分），按窗口均值判断：

| 条件 | 结论 |
| --- | --- |
| GPU 均值 ≥ 85% | GPU 瓶颈：看 DrawCall、着色器、后处理、分辨率 |
| CPU 均值 ≥ 60% | CPU 瓶颈：用 vs_hotspots 找栈顶热点 |
| GPU ≥ 55% 但未满载 | GPU 偏重：先降渲染开销 |
| 都不高 | 等待/限帧/串行：检查垂直同步与 Present 设置 |

GPU 计数器不可用时返回 `bound: unknown` 并说明原因，不猜。
## 性能探查器（0.3.0）

VS 的性能探查器属于 Diagnostics Hub，没有任何可用的命令行入口（本机没有 VSDiagnostics.exe，vsperfcmd 也没有），但它暴露了一组 DTE 命令，插件就是靠这组命令驱动的：

| 命令 | 作用 |
| --- | --- |
| `Debug.DiagnosticsHub.Launch` | 打开探查器页面 |
| `Debug.StartPerformanceAnalysis` | 按当前勾选启动一次采集 |
| `Debug.StopPerformanceAnalysis` | 停止采集 |
| `Debug.DiagnosticsHub.StopCollection` | 停止采集的备用命令 |
| `Debug.DiagnosticsHub.Relaunch` | 用上次配置重跑 |

关键实现细节：**这条命令的成功返回值不可信**。实测 `Debug.StartPerformanceAnalysis` 经常返回 `E_FAIL` 或 `RPC_E_CALL_REJECTED`，而 VS 窗口标题已经变成 `...报告20261212-1458.diagsession`，采集确实开始了。所以成败判据改成文件系统：

1. 记录启动时刻 `t0`；
2. 执行命令（忽略返回错误）；
3. 轮询 `%TEMP%\dh` 下是否有 `*.diagsession` 的修改时间晚于 `t0 - 2s`；
4. 没有就重试 3 次，并在重试之间触发 `Relaunch`；
5. 仍没有才报 `PROFILER_START_FAILED`，并提示先在页面上勾选工具。

真实采样数据不在那个 22 字节的 `.diagsession` 里，而在同目录的 `Report.<guid>` 中（CPU/GPU/内存采样分片，几十 MB 级别）。工具同时返回会话路径与数据目录的文件数/字节数，用来证明确实采到了东西。
