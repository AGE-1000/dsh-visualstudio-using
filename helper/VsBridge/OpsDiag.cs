using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;
using EnvDTE;
using EnvDTE80;
using Process = System.Diagnostics.Process;
using Thread = System.Threading.Thread;

namespace VsBridge
{
    /// <summary>PDH 封装：GPU 计数器只有性能计数器这条路，DXGI 不跨进程。</summary>
    internal sealed class PdhQuery : IDisposable
    {
        const uint PDH_FMT_DOUBLE = 0x00000200;
        const uint PDH_MORE_DATA = 0x800007D2;
        const uint PDH_CSTATUS_VALID_DATA = 0x00000000;
        const uint PDH_CSTATUS_NEW_DATA = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        struct FmtCounterValue { public uint Status; public double DoubleValue; }

        [StructLayout(LayoutKind.Sequential)]
        struct FmtCounterValueItem { public IntPtr Name; public FmtCounterValue Value; }

        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhAddCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);
        [DllImport("pdh.dll")]
        static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
        static extern uint PdhGetFormattedCounterArray(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
        [DllImport("pdh.dll")]
        static extern uint PdhRemoveCounter(IntPtr counter);
        [DllImport("pdh.dll")]
        static extern uint PdhCloseQuery(IntPtr query);

        IntPtr _query;
        readonly List<IntPtr> _counters = new List<IntPtr>();

        public PdhQuery()
        {
            uint rc = PdhOpenQuery(null, IntPtr.Zero, out _query);
            if (rc != 0) throw new BridgeException("PDH_UNAVAILABLE", "无法初始化性能计数器查询 (0x" + rc.ToString("X8") + ")", "确认 Performance Logs and Alerts 服务未被禁用");
        }

        public void Add(string path)
        {
            IntPtr counter;
            uint rc = PdhAddEnglishCounter(_query, path, IntPtr.Zero, out counter);
            if (rc != 0) rc = PdhAddCounter(_query, path, IntPtr.Zero, out counter);
            if (rc != 0) throw new BridgeException("PDH_COUNTER_UNAVAILABLE", "无法注册计数器：" + path, "该计数器在本机可能不存在（例如没有安装显卡驱动时 GPU 计数器缺失）");
            _counters.Add(counter);
        }

        public void Collect()
        {
            uint rc = PdhCollectQueryData(_query);
            if (rc != 0) throw new BridgeException("PDH_COLLECT_FAILED", "采集性能计数器失败 (0x" + rc.ToString("X8") + ")", null);
        }

        public List<KeyValuePair<string, double>> Read(int index)
        {
            var result = new List<KeyValuePair<string, double>>();
            IntPtr counter = _counters[index];
            uint size = 0;
            uint count = 0;
            uint rc = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, IntPtr.Zero);
            if (rc != PDH_MORE_DATA && rc != 0) return result;
            if (size == 0 || count == 0) return result;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArray(counter, PDH_FMT_DOUBLE, ref size, out count, buffer);
                if (rc != 0) return result;
                int itemSize = Marshal.SizeOf(typeof(FmtCounterValueItem));
                for (int i = 0; i < count; i++)
                {
                    IntPtr at = new IntPtr(buffer.ToInt64() + (long)itemSize * i);
                    var item = (FmtCounterValueItem)Marshal.PtrToStructure(at, typeof(FmtCounterValueItem));
                    if (item.Value.Status != PDH_CSTATUS_VALID_DATA && item.Value.Status != PDH_CSTATUS_NEW_DATA) continue;
                    string name = Marshal.PtrToStringUni(item.Name) ?? string.Empty;
                    result.Add(new KeyValuePair<string, double>(name, item.Value.DoubleValue));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
            return result;
        }

        public void Dispose()
        {
            for (int i = 0; i < _counters.Count; i++) { try { PdhRemoveCounter(_counters[i]); } catch (Exception) { } }
            _counters.Clear();
            if (_query != IntPtr.Zero) { try { PdhCloseQuery(_query); } catch (Exception) { } _query = IntPtr.Zero; }
        }
    }

    public static class OpsDiag
    {
        static string FindToken(string instance, string key)
        {
            string[] parts = instance.Split('_');
            for (int i = 0; i < parts.Length - 1; i++)
                if (string.Equals(parts[i], key, StringComparison.OrdinalIgnoreCase)) return parts[i + 1];
            return null;
        }

        static int PidOf(string instance)
        {
            string raw = FindToken(instance, "pid");
            int pid;
            return int.TryParse(raw, out pid) ? pid : 0;
        }

        static string EngineOf(string instance)
        {
            string raw = FindToken(instance, "engtype");
            return raw == null ? "unknown" : raw.ToLowerInvariant();
        }

        /// <summary>GPU 使用率与显存：按 pid 过滤 GPU Engine / GPU Process Memory 实例。</summary>
        public static IDictionary<string, object> Gpu(IDictionary<string, object> args)
        {
            int pid = Json.Int(args, "pid", 0);
            string name = Json.Str(args, "processName");
            int interval = Json.Int(args, "intervalMs", 500);
            int samples = Json.Int(args, "samples", 4);
            if (interval < 200) interval = 200;
            if (interval > 5000) interval = 5000;
            if (samples < 1) samples = 1;
            if (samples > 30) samples = 30;

            if (pid <= 0 && !string.IsNullOrEmpty(name))
            {
                var found = Process.GetProcessesByName(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name);
                if (found.Length == 0) throw new BridgeException("PROCESS_NOT_FOUND", "找不到进程：" + name, "确认进程名（不带 .exe）或改用 pid");
                pid = found[0].Id;
            }
            if (pid <= 0) throw new BridgeException("INVALID_ARGUMENT", "需要 pid 或 processName", null);

            var points = new List<object>();
            var peak = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            double avgTotal = 0;
            double peakTotal = 0;
            double dedicated = 0, shared = 0;
            var warnings = new List<string>();
            bool hasMem = false;

            using (var query = new PdhQuery())
            {
                try { query.Add(@"\GPU Engine(*)\Utilization Percentage"); }
                catch (BridgeException ex) { throw new BridgeException("CAPABILITY_UNAVAILABLE", "本机没有 GPU Engine 计数器：" + ex.Message, "确认显卡驱动正常；远程桌面/虚拟机里可能没有该计数器"); }
                try { query.Add(@"\GPU Process Memory(*)\Dedicated Usage"); query.Add(@"\GPU Process Memory(*)\Shared Usage"); hasMem = true; }
                catch (BridgeException) { hasMem = false; }

                query.Collect();
                for (int i = 0; i < samples; i++)
                {
                    Thread.Sleep(interval);
                    query.Collect();
                    var engines = Json.New();
                    double sampleTotal = 0;
                    foreach (var kv in query.Read(0))
                    {
                        if (PidOf(kv.Key) != pid) continue;
                        string engine = EngineOf(kv.Key);
                        double value = Math.Round(kv.Value, 2);
                        engines[engine] = value;
                        if (value > sampleTotal) sampleTotal = value;
                        double prev;
                        if (!peak.TryGetValue(engine, out prev) || value > prev) peak[engine] = value;
                    }
                    if (hasMem)
                    {
                        foreach (var kv in query.Read(1)) if (PidOf(kv.Key) == pid) dedicated = kv.Value;
                        foreach (var kv in query.Read(2)) if (PidOf(kv.Key) == pid) shared = kv.Value;
                    }
                    var point = Json.New();
                    point["engines"] = engines;
                    point["maxEnginePercent"] = Math.Round(sampleTotal, 2);
                    point["dedicatedMB"] = Math.Round(dedicated / 1048576.0, 2);
                    point["sharedMB"] = Math.Round(shared / 1048576.0, 2);
                    points.Add(point);
                    avgTotal += sampleTotal;
                    if (sampleTotal > peakTotal) peakTotal = sampleTotal;
                }
            }

            var peakMap = Json.New();
            foreach (var kv in peak) peakMap[kv.Key] = Math.Round(kv.Value, 2);

            var map = Json.New();
            map["pid"] = pid;
            map["processName"] = Session.SafeString(() => Process.GetProcessById(pid).ProcessName);
            map["samples"] = points;
            map["count"] = points.Count;
            map["intervalMs"] = interval;
            map["gpuAvgPercent"] = Math.Round(avgTotal / Math.Max(1, points.Count), 2);
            map["gpuPeakPercent"] = Math.Round(peakTotal, 2);
            map["peakByEngine"] = peakMap;
            map["dedicatedMB"] = Math.Round(dedicated / 1048576.0, 2);
            map["sharedMB"] = Math.Round(shared / 1048576.0, 2);
            map["source"] = "pdh-gpu-engine";
            if (!hasMem) warnings.Add("本机没有 GPU Process Memory 计数器，显存数据不可用");
            if (warnings.Count > 0) map["warnings"] = warnings;
            return map;
        }

        /// <summary>按线程的 CPU 归因，用 ProcessThread.TotalProcessorTime 差分，不依赖 PDH。</summary>
        public static IDictionary<string, object> Threads(IDictionary<string, object> args)
        {
            int pid = Json.Int(args, "pid", 0);
            string name = Json.Str(args, "processName");
            int interval = Json.Int(args, "intervalMs", 500);
            int top = Json.Int(args, "top", 6);
            if (interval < 200) interval = 200;
            if (pid <= 0 && !string.IsNullOrEmpty(name))
            {
                var found = Process.GetProcessesByName(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name);
                if (found.Length == 0) throw new BridgeException("PROCESS_NOT_FOUND", "找不到进程：" + name, null);
                pid = found[0].Id;
            }
            if (pid <= 0) throw new BridgeException("INVALID_ARGUMENT", "需要 pid 或 processName", null);

            var proc = Process.GetProcessById(pid);
            var first = new Dictionary<int, double>();
            foreach (ProcessThread t in proc.Threads) { try { first[t.Id] = t.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { } }
            var sw = Stopwatch.StartNew();
            Thread.Sleep(interval);
            proc.Refresh();
            double elapsed = sw.Elapsed.TotalMilliseconds;

            var rows = new List<object>();
            int threads = 0;
            foreach (ProcessThread t in proc.Threads)
            {
                threads++;
                double before;
                if (!first.TryGetValue(t.Id, out before)) continue;
                double after;
                try { after = t.TotalProcessorTime.TotalMilliseconds; } catch (Exception) { continue; }
                double cpu = elapsed <= 0 ? 0 : (after - before) / elapsed / Environment.ProcessorCount * 100.0;
                var row = Json.New();
                row["threadId"] = t.Id;
                row["cpuPercent"] = Math.Round(Math.Max(0, cpu), 2);
                row["state"] = ThreadStateOf(t);
                rows.Add(row);
            }
            rows.Sort((a, b) => Convert.ToDouble(((IDictionary<string, object>)b)["cpuPercent"]).CompareTo(Convert.ToDouble(((IDictionary<string, object>)a)["cpuPercent"])));
            var trimmed = new List<object>();
            for (int i = 0; i < rows.Count && i < Math.Max(1, top); i++) trimmed.Add(rows[i]);

            var map = Json.New();
            map["pid"] = pid;
            map["processName"] = Session.SafeString(() => proc.ProcessName);
            map["threadCount"] = threads;
            map["intervalMs"] = interval;
            map["threads"] = trimmed;
            return map;
        }

        static string ThreadStateOf(ProcessThread t)
        {
            try { return t.ThreadState.ToString(); } catch (Exception) { return "unknown"; }
        }

        /// <summary>
        /// 函数级 CPU 归因。优先 dotnet-trace（.NET 采样），没有就用调试器栈采样：
        /// 反复 Break → 读栈 → Go，统计每个函数作为栈顶出现的次数。
        /// </summary>
        static string _stage = "init";

        /// <summary>包一层：任何阶段失败都返回结构化结果，而不是让 VS_BUSY 之类的错误吞掉整单。</summary>
        public static IDictionary<string, object> Hotspots(Ctx ctx, IDictionary<string, object> args)
        {
            try { return HotspotsCore(ctx, args); }
            catch (BridgeException ex) { return Fail(ex.Code, ex.Message, ex.Hint, _stage); }
            catch (Exception ex) { return Fail("INTERNAL_ERROR", ex.Message, null, _stage); }
        }

        static IDictionary<string, object> Fail(string code, string message, string hint, string stage)
        {
            var map = Json.New();
            map["mode"] = "debugger-sampling";
            map["samplesTaken"] = 0;
            map["selfTop"] = new List<object>();
            map["inclusiveTop"] = new List<object>();
            map["error"] = code + " @ " + stage + ": " + message;
            if (!string.IsNullOrEmpty(hint)) map["hint"] = hint;
            return map;
        }

        static IDictionary<string, object> HotspotsCore(Ctx ctx, IDictionary<string, object> args)
        {
            _stage = "capability";
            string requested = Json.Str(args, "mode", "auto");
            if (requested == "dotnet" && Env.OnPath("dotnet-trace.exe") == null)
                throw new BridgeException("CAPABILITY_UNAVAILABLE", "本机没有 dotnet-trace，无法做 .NET 采样剖析", "安装 dotnet-trace 后改用 mode=dotnet，或使用 mode=debugger（不依赖外部工具）");

            _stage = "require";
            var s = OpsVs.Require(ctx);
            string mode = Json.Str(args, "mode", "auto");
            int samples = Json.Int(args, "samples", 40);
            int interval = Json.Int(args, "intervalMs", 80);
            int depth = Json.Int(args, "depth", 6);
            if (samples < 5) samples = 5;
            if (samples > 300) samples = 300;
            if (interval < 20) interval = 20;

            if (mode == "dotnet")
            {
                string tool = Env.OnPath("dotnet-trace.exe");
                if (tool == null) throw new BridgeException("CAPABILITY_UNAVAILABLE", "本机没有 dotnet-trace，无法做 .NET 采样剖析", "安装 dotnet-trace 后改用 mode=dotnet，或使用 mode=debugger");
            }

            var warnings = new List<string>();
            var selfCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            var inclusiveCounts = new Dictionary<string, int>(StringComparer.Ordinal);
            int taken = 0;

            _stage = "connect-debugger";
            var d = Com.Retry(() => s.Dte.Debugger, 40, 150);
            string startMode = WaitForReady(s, 15000);
            if (startMode == "design")
                throw new BridgeException("DEBUG_START_FAILED", "调试器不在运行状态，无法采样", "先 vs_debug action=start 并在断点处继续");

            bool resumedFromBreak = false;
            if (startMode == "break")
            {
                Com.Retry(() => d.Go(false));
                resumedFromBreak = true;
                WaitUntilRunning(s, 3000);
            }

            try
            {
            for (int i = 0; i < samples; i++)
            {
                _stage = "break";
                DoBreak(s, warnings);
                _stage = "wait-break";
                if (!WaitUntilBreak(s, 8000)) { warnings.Add("等待断点超时，采样提前结束"); break; }

                _stage = "read-stack";
                var frames = new List<string>();
                try
                {
                    var thread = d.CurrentThread;
                    var coll = thread.StackFrames;
                    int count = coll.Count;
                    for (int f = 0; f < count && f < depth; f++)
                    {
                        string fn = Session.SafeString(() => Com.Retry(() => coll.Item(f + 1).FunctionName, 15, 60));
                        if (string.IsNullOrEmpty(fn)) continue;
                        frames.Add(fn);
                    }
                }
                catch (Exception ex) { warnings.Add("读取栈失败：" + ex.Message); }

                if (frames.Count > 0)
                {
                    taken++;
                    int n;
                    string leaf = frames[0];
                    selfCounts[leaf] = selfCounts.TryGetValue(leaf, out n) ? n + 1 : 1;
                    var seen = new HashSet<string>(StringComparer.Ordinal);
                    foreach (string fn in frames)
                    {
                        if (!seen.Add(fn)) continue;
                        inclusiveCounts[fn] = inclusiveCounts.TryGetValue(fn, out n) ? n + 1 : 1;
                    }
                }

                _stage = "resume";
                DoResume(s, warnings);
                WaitUntilRunning(s, 3000);
                Thread.Sleep(interval);
            }
            }
            catch (BridgeException ex) { warnings.Add("采样中断 [" + ex.Code + "] " + ex.Message); }
            catch (Exception ex) { warnings.Add("采样中断：" + ex.Message); }

            // 采样结束后回到断点态，方便继续排查
            DoBreak(s, warnings); WaitUntilBreak(s, 5000);

            var self = Sort(selfCounts, taken);
            var inclusive = Sort(inclusiveCounts, taken);
            var map = Json.New();
            map["mode"] = "debugger-sampling";
            map["samplesRequested"] = samples;
            map["samplesTaken"] = taken;
            map["intervalMs"] = interval;
            map["selfTop"] = self;
            map["inclusiveTop"] = inclusive;
            map["resumedFromBreak"] = resumedFromBreak;
            map["note"] = "栈采样会让被调试进程反复暂停，帧率会明显下降；百分比是采样占比，不是耗时百分比";
            var unique = new List<string>();
            foreach (string w in warnings) if (!unique.Contains(w)) unique.Add(w);
            if (unique.Count > 0) map["warnings"] = unique;
            return map;
        }

        static List<object> Sort(Dictionary<string, int> counts, int total)
        {
            var list = new List<KeyValuePair<string, int>>(counts);
            list.Sort((a, b) => b.Value.CompareTo(a.Value));
            var result = new List<object>();
            for (int i = 0; i < list.Count && i < 15; i++)
            {
                var row = Json.New();
                row["function"] = list[i].Key;
                row["samples"] = list[i].Value;
                row["percent"] = total <= 0 ? 0 : Math.Round(list[i].Value * 100.0 / total, 1);
                result.Add(row);
            }
            return result;
        }

        /// <summary>
        /// 暂停调试器。实测 Debugger.Break(false) 在运行态下不会真的暂停（命令被接受但模式不变），
        /// 必须走 IDE 命令 Debug.BreakAll。
        /// </summary>
        static void DoBreak(Session s, List<string> warnings)
        {
            // BreakAll 在调试器已经停下时会返回 E_FAIL，属于正常回退场景，只有两条路都失败才记录
            try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.BreakAll"), 6, 120); return; }
            catch (Exception) { }
            try { Com.Retry(() => s.Dte.Debugger.Break(false), 40, 150); }
            catch (Exception ex) { warnings.Add("暂停调试器失败：" + ex.Message); }
        }

        static void DoResume(Session s, List<string> warnings)
        {
            try { Com.Retry(() => s.Dte.Debugger.Go(false), 40, 150); return; }
            catch (Exception) { }
            try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.Start"), 40, 150); }
            catch (Exception ex) { warnings.Add("继续运行失败：" + ex.Message); }
        }

        /// <summary>等调试器脱离启动瞬间的忙状态：返回 run / break / design。</summary>
        static string WaitForReady(Session s, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            string last = "unknown";
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try { last = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                if (last == "run" || last == "break" || last == "design") return last;
                Thread.Sleep(150);
            }
            return last;
        }

        static bool WaitUntilBreak(Session s, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(40);
                string mode = "unknown";
                try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                if (mode == "break") return true;
                if (mode == "design") return false;
            }
            return false;
        }

        static void WaitUntilRunning(Session s, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                Thread.Sleep(40);
                string mode = "unknown";
                try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                if (mode == "run" || mode == "design") return;
            }
        }

        /// <summary>帧预算报告：同一窗口里同时测 CPU 与 GPU，给出瓶颈判断。</summary>
        public static IDictionary<string, object> Frame(IDictionary<string, object> args)
        {
            int pid = Json.Int(args, "pid", 0);
            string name = Json.Str(args, "processName");
            int durationSec = Json.Int(args, "durationSec", 8);
            int interval = Json.Int(args, "intervalMs", 500);
            if (durationSec < 2) durationSec = 2;
            if (durationSec > 60) durationSec = 60;
            if (interval < 200) interval = 200;

            if (pid <= 0 && string.IsNullOrEmpty(name)) throw new BridgeException("INVALID_ARGUMENT", "需要 pid 或 processName", null);
            if (pid <= 0)
            {
                var found = Process.GetProcessesByName(name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name);
                if (found.Length == 0) throw new BridgeException("PROCESS_NOT_FOUND", "找不到进程：" + name, null);
                pid = found[0].Id;
            }

            var proc = Process.GetProcessById(pid);
            int samples = Math.Max(2, durationSec * 1000 / interval);
            if (samples > 120) samples = 120;

            var cpuSeries = new List<object>();
            var gpuSeries = new List<object>();
            double cpuSum = 0, cpuPeak = 0, gpuSum = 0, gpuPeak = 0;
            double dedicated = 0;
            bool gpuOk = true;
            string gpuError = null;

            PdhQuery query = null;
            var warnings = new List<string>();
            try
            {
                try
                {
                    query = new PdhQuery();
                    query.Add(@"\GPU Engine(*)\Utilization Percentage");
                    try { query.Add(@"\GPU Process Memory(*)\Dedicated Usage"); } catch (BridgeException) { }
                    query.Collect();
                }
                catch (BridgeException ex) { gpuOk = false; gpuError = ex.Message; }

                TimeSpan lastCpu;
                try { lastCpu = proc.TotalProcessorTime; }
                catch (Exception ex) { throw new BridgeException("PROCESS_NOT_FOUND", "无法读取进程 CPU 时间：" + ex.Message, null); }
                var sw = Stopwatch.StartNew();

                for (int i = 0; i < samples; i++)
                {
                    Thread.Sleep(interval);
                    proc.Refresh();
                    double elapsed = sw.Elapsed.TotalMilliseconds;
                    sw.Restart();
                    TimeSpan now;
                    try { now = proc.TotalProcessorTime; } catch (Exception) { break; }
                    double cpu = elapsed <= 0 ? 0 : (now - lastCpu).TotalMilliseconds / elapsed / Environment.ProcessorCount * 100.0;
                    lastCpu = now;
                    if (cpu < 0) cpu = 0;
                    cpuSum += cpu;
                    if (cpu > cpuPeak) cpuPeak = cpu;
                    cpuSeries.Add(Math.Round(cpu, 2));

                    if (gpuOk)
                    {
                        try
                        {
                            query.Collect();
                            double maxEngine = 0;
                            var engines = Json.New();
                            foreach (var kv in query.Read(0))
                            {
                                if (PidOf(kv.Key) != pid) continue;
                                string engine = EngineOf(kv.Key);
                                double v = Math.Round(kv.Value, 2);
                                engines[engine] = v;
                                if (v > maxEngine) maxEngine = v;
                            }
                            gpuSum += maxEngine;
                            if (maxEngine > gpuPeak) gpuPeak = maxEngine;
                            gpuSeries.Add(Math.Round(maxEngine, 2));
                            try
                            {
                                foreach (var kv in query.Read(1)) if (PidOf(kv.Key) == pid) dedicated = kv.Value;
                            }
                            catch (Exception) { }
                        }
                        catch (BridgeException ex) { gpuOk = false; gpuError = ex.Message; }
                    }
                }
            }
            finally { if (query != null) query.Dispose(); }

            double cpuAvg = Math.Round(cpuSum / Math.Max(1, cpuSeries.Count), 2);
            double gpuAvg = Math.Round(gpuSum / Math.Max(1, gpuSeries.Count), 2);
            string bound;
            string advice;
            if (!gpuOk)
            {
                bound = "unknown";
                advice = "没有 GPU 计数器，无法区分 CPU/GPU 瓶颈；先用 vs_hotspots 看 CPU 归因。若目标是游戏，优先确认是否运行在独显（而非核显/远程桌面）。";
            }
            else if (gpuAvg >= 85)
            {
                bound = "gpu";
                advice = "GPU 已接近满载：优先看 DrawCall/批次、着色器复杂度、分辨率与后处理（SSAO、Bloom、阴影分辨率），而不是继续优化 C# 逻辑。";
            }
            else if (cpuAvg >= 60)
            {
                bound = "cpu";
                advice = "GPU 有余量但 CPU 占用高：用 vs_hotspots 找出栈顶热点函数，重点看每帧的分配、GC、锁竞争与主线程上的同步等待。";
            }
            else if (gpuAvg >= 55)
            {
                bound = "gpu-lean";
                advice = "GPU 中等偏高：先降低渲染开销（阴影、后处理、分辨率比例），再确认 CPU 侧没有周期性尖峰。";
            }
            else
            {
                bound = "balanced";
                advice = "CPU 与 GPU 都没有打满：瓶颈可能在等待（垂直同步/限帧）、单线程串行或提交间隔，检查帧率上限与 Present 设置。";
            }

            var map = Json.New();
            map["pid"] = pid;
            map["processName"] = Session.SafeString(() => proc.ProcessName);
            map["durationSec"] = Math.Round(cpuSeries.Count * interval / 1000.0, 1);
            map["intervalMs"] = interval;
            map["cpuAvgPercent"] = cpuAvg;
            map["cpuPeakPercent"] = Math.Round(cpuPeak, 2);
            map["cpuSeries"] = cpuSeries;
            map["gpuAvailable"] = gpuOk;
            map["gpuAvgPercent"] = gpuAvg;
            map["gpuPeakPercent"] = Math.Round(gpuPeak, 2);
            map["gpuSeries"] = gpuSeries;
            map["vramDedicatedMB"] = Math.Round(dedicated / 1048576.0, 2);
            map["bound"] = bound;
            map["advice"] = advice;
            if (gpuError != null) map["gpuError"] = gpuError;
            if (warnings.Count > 0) map["warnings"] = warnings;
            return map;
        }
    }
}
