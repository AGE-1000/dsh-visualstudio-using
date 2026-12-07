using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace VsBridge
{
    public static class OpsMetrics
    {
        public static IDictionary<string, object> Sample(IDictionary<string, object> args)
        {
            int pid = Json.Int(args, "pid", 0);
            string name = Json.Str(args, "processName");
            int interval = Json.Int(args, "intervalMs", 500);
            int samples = Json.Int(args, "samples", 6);
            if (interval < 200) interval = 200;
            if (interval > 5000) interval = 5000;
            if (samples < 1) samples = 1;
            if (samples > 60) samples = 60;

            var candidates = new List<object>();
            Process proc = null;
            if (pid > 0)
            {
                proc = GetProcess(pid);
            }
            else if (!string.IsNullOrEmpty(name))
            {
                string clean = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
                var found = Process.GetProcessesByName(clean);
                if (found.Length == 0)
                    throw new BridgeException("PROCESS_NOT_FOUND", "找不到进程：" + name, "确认进程名（不带 .exe）或改用 pid");
                foreach (var f in found) candidates.Add(f.Id);
                proc = found[0];
                if (found.Length > 1)
                {
                    var ids = new List<object>();
                    foreach (var f in found) ids.Add(f.Id);
                    candidates.Clear();
                    foreach (var o in ids) candidates.Add(o);
                }
            }
            else
            {
                throw new BridgeException("INVALID_ARGUMENT", "需要 pid 或 processName", null);
            }

            var points = new List<object>();
            double sum = 0, peak = 0;
            long peakWorkingSet = 0, lastWorkingSet = 0;
            for (int i = 0; i < samples; i++)
            {
                var sw = Stopwatch.StartNew();
                TimeSpan t0;
                try { t0 = proc.TotalProcessorTime; }
                catch (Exception ex) { throw new BridgeException("PROCESS_NOT_FOUND", "无法读取进程 " + proc.Id + " 的 CPU 时间：" + ex.Message, "进程可能已退出"); }
                Thread.Sleep(interval);
                TimeSpan t1;
                try { proc.Refresh(); t1 = proc.TotalProcessorTime; }
                catch (InvalidOperationException) { throw new BridgeException("PROCESS_EXITED", "进程 " + proc.Id + " 已退出", null); }
                double elapsedMs = sw.Elapsed.TotalMilliseconds;
                double cpu = elapsedMs <= 0 ? 0 : (t1 - t0).TotalMilliseconds / elapsedMs / Environment.ProcessorCount * 100.0;
                if (cpu < 0) cpu = 0;

                long ws = SafeLong(() => proc.WorkingSet64);
                long priv = SafeLong(() => proc.PrivateMemorySize64);
                long paged = SafeLong(() => proc.PagedMemorySize64);
                int handles = (int)SafeLong(() => proc.HandleCount);
                int threads = 0;
                try { threads = proc.Threads.Count; } catch (Exception) { }

                var point = Json.New();
                point["cpuPercent"] = Math.Round(cpu, 2);
                point["workingSetMB"] = Math.Round(ws / 1048576.0, 2);
                point["privateMB"] = Math.Round(priv / 1048576.0, 2);
                point["pagedMB"] = Math.Round(paged / 1048576.0, 2);
                point["handles"] = handles;
                point["threads"] = threads;
                points.Add(point);

                sum += cpu;
                if (cpu > peak) peak = cpu;
                if (ws > peakWorkingSet) peakWorkingSet = ws;
                lastWorkingSet = ws;
            }

            var map = Json.New();
            map["pid"] = proc.Id;
            map["processName"] = SafeString(() => proc.ProcessName);
            map["samples"] = points;
            map["count"] = points.Count;
            map["intervalMs"] = interval;
            map["cpuAvg"] = Math.Round(sum / points.Count, 2);
            map["cpuPeak"] = Math.Round(peak, 2);
            map["workingSetPeakMB"] = Math.Round(peakWorkingSet / 1048576.0, 2);
            map["workingSetLastMB"] = Math.Round(lastWorkingSet / 1048576.0, 2);
            map["source"] = "os";
            var warn = new List<string>();
            if (candidates.Count > 1) warn.Add("存在多个同名进程，已取 PID " + proc.Id + "；可用 pid 精确指定");
            if (warn.Count > 0) map["warnings"] = warn;
            return map;
        }

        static Process GetProcess(int pid)
        {
            try { return Process.GetProcessById(pid); }
            catch (Exception) { throw new BridgeException("PROCESS_NOT_FOUND", "找不到 PID " + pid + " 的进程", null); }
        }

        static long SafeLong(Func<long> f) { try { return f(); } catch (Exception) { return 0; } }
        static string SafeString(Func<string> f) { try { return f(); } catch (Exception) { return null; } }

        public static IDictionary<string, object> Profile(IDictionary<string, object> args)
        {
            int pid = Json.Int(args, "pid", 0);
            string mode = Json.Str(args, "mode", "auto");
            int duration = Json.Int(args, "durationSec", 10);
            if (duration < 2) duration = 2;
            if (duration > 120) duration = 120;

            var warnings = new List<string>();
            var map = Json.New();
            map["mode"] = mode;
            map["pid"] = pid;

            if (pid <= 0)
                throw new BridgeException("INVALID_ARGUMENT", "profile 需要 pid（被调试进程的 PID）", "在断点状态下用 vs_debug state 或 vs_metrics 拿 PID");

            string traceTool = Env.OnPath("dotnet-trace.exe");
            if (traceTool == null) traceTool = Env.OnPath("dotnet-trace");
            if (traceTool != null && mode != "sample")
            {
                string dir = Path.Combine(Path.GetTempPath(), "dsh-visualstudio-using");
                Directory.CreateDirectory(dir);
                string file = Path.Combine(dir, "trace-" + pid + "-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture) + ".nettrace");
                string argsLine = "collect --process-id " + pid + " --profile cpu-sampling --duration " + duration + "s --output \"" + file + "\"";
                var psi = new ProcessStartInfo(traceTool, argsLine)
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    string stdout = p.StandardOutput.ReadToEnd();
                    string stderr = p.StandardError.ReadToEnd();
                    if (!p.WaitForExit((duration + 30) * 1000))
                    {
                        try { p.Kill(); } catch (Exception) { }
                        warnings.Add("dotnet-trace 超时，已终止");
                    }
                    map["tool"] = "dotnet-trace";
                    map["output"] = File.Exists(file) ? file : null;
                    map["exitCode"] = p.HasExited ? p.ExitCode : -1;
                    if (stderr.Trim().Length > 0) warnings.Add(OpsInspect.Truncate(stderr.Trim(), 600));
                    if (File.Exists(file))
                    {
                        map["degraded"] = false;
                        map["warnings"] = warnings;
                        return map;
                    }
                }
            }

            // 降级：OS 采样摘要，明确标注，不伪装成采样剖析
            warnings.Add("本机没有可用的 dotnet-trace 或调用被拒绝，已降级为 OS CPU/内存采样");
            var sampleArgs = Json.New();
            sampleArgs["pid"] = pid;
            sampleArgs["intervalMs"] = 500;
            sampleArgs["samples"] = Math.Min(12, duration * 2);
            var sample = Sample(sampleArgs);
            map["degraded"] = true;
            map["tool"] = "os-sampling";
            map["summary"] = sample;
            map["warnings"] = warnings;
            map["output"] = null;
            return map;
        }
    }
}
