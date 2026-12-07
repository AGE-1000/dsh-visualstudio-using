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
