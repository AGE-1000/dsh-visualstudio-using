## 0.2.0

- 新增 GPU 诊断：`vs_gpu` 按引擎（3d / compute / copy / videodecode / videoencode）给出利用率，并给出专用与共享显存。
- 新增函数级 CPU 归因：`vs_hotspots` 用调试器栈采样统计栈顶与调用链出现频率，不依赖任何外部剖析工具。
- 新增帧预算报告：`vs_frame_report` 在同一窗口内同时采 CPU 与 GPU，输出 CPU-bound / GPU-bound 结论与优化方向。
- 新增 `metrics.threads`：按线程给出 CPU 占用（ProcessThread 计时差分）。
- 工具数 14 → 17；文档补充诊断工作流与限制。
# Changelog

## 0.1.0

- 首个版本：14 个工具，覆盖调试控制、断点、局部变量、调用栈、表达式求值、输出面板、CPU/内存指标、性能探测与自动调试。
- C# net48 STA 宿主 + NDJSON 子进程桥，首次使用时用系统 csc 现场编译；编译失败退到 PowerShell 兜底桥。
- 能力探测与降级：无 VS、VS 未启动、多实例、权限不一致、无 dotnet-trace 都有稳定错误码或明确降级说明。
- 组件测试 132 项、错误路径 9 项、端到端 17 步。