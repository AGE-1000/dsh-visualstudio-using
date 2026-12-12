using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using EnvDTE;
using EnvDTE80;
using Thread = System.Threading.Thread;

namespace VsBridge
{
    /// <summary>
    /// 性能探查器：VS 的 Diagnostics Hub 没有命令行入口，只能靠 DTE 命令驱动；
    /// 命令会返回 E_FAIL 但实际已经开始采集，所以必须用「会话文件是否出现」来判定成败。
    /// </summary>
    public static class OpsProfiler
    {
        static string _session;
        static DateTime _startedAt;

        static string DhDir() { return Path.Combine(Path.GetTempPath(), "dh"); }

        static List<FileInfo> Sessions(int limit)
        {
            var list = new List<FileInfo>();
            string dir = DhDir();
            if (!Directory.Exists(dir)) return list;
            var files = new DirectoryInfo(dir).GetFiles("*.diagsession");
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (int i = 0; i < files.Length && i < Math.Max(1, limit); i++) list.Add(files[i]);
            return list;
        }

        static IDictionary<string, object> SessionInfo(FileInfo f)
        {
            var map = Json.New();
            if (f == null) return map;
            map["name"] = f.Name;
            map["path"] = f.FullName;
            map["sizeBytes"] = f.Length;
            map["modifiedAt"] = f.LastWriteTimeUtc.ToString("o");
            return map;
        }

        /// <summary>探查器把真实采样数据放在 %TEMP%\dh\Report.&lt;guid&gt; 里，会话文件本身只是个壳。</summary>
        static IDictionary<string, object> DataDir()
        {
            var map = Json.New();
            string dir = DhDir();
            if (!Directory.Exists(dir)) return map;
            DirectoryInfo newest = null;
            long bytes = 0;
            int files = 0;
            foreach (var d in new DirectoryInfo(dir).GetDirectories("Report.*"))
            {
                if (newest == null || d.LastWriteTimeUtc > newest.LastWriteTimeUtc) newest = d;
            }
            if (newest == null) return map;
            foreach (var f in newest.GetFiles("*", SearchOption.AllDirectories))
            {
                files++;
                bytes += f.Length;
            }
            map["path"] = newest.FullName;
            map["files"] = files;
            map["bytes"] = bytes;
            map["modifiedAt"] = newest.LastWriteTimeUtc.ToString("o");
            return map;
        }

        public static IDictionary<string, object> Open(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            Com.Retry(() => s.Dte.ExecuteCommand("Debug.DiagnosticsHub.Launch"), 40, 150);
            var map = Json.New();
            map["opened"] = true;
            map["window"] = "性能探查器（分析目标 + 可用工具：CPU 使用率 / GPU 使用情况 / 内存使用率 / 事件查看器 / 文件 IO）";
            map["hint"] = "在页面里勾选需要的工具后点『开始』；也可以直接调用 vs_profiler action=start（沿用上次勾选）";
            return map;
        }

        public static IDictionary<string, object> Start(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            var before = Sessions(1);
            string beforePath = before.Count > 0 ? before[0].FullName : null;
            DateTime t0 = DateTime.UtcNow;
            string commandError = null;

            try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.StartPerformanceAnalysis"), 40, 150); }
            catch (Exception ex) { commandError = ex.Message; }

            FileInfo created = null;
            for (int attempt = 0; attempt < 3 && created == null; attempt++)
            {
                if (attempt > 0)
                {
                    try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.DiagnosticsHub.Relaunch"), 15, 150); }
                    catch (Exception) { }
                }
                for (int i = 0; i < 25 && created == null; i++)
                {
                    Thread.Sleep(200);
                    // 只认「在 t0 之后写过」的会话文件；旧的同名文件不能算数
                    foreach (var f in Sessions(5))
                    {
                        if (f.LastWriteTimeUtc > t0.AddSeconds(-2)) { created = f; break; }
                    }
                }
                if (created == null) Thread.Sleep(1200);
            }

            if (created == null)
                throw new BridgeException("PROFILER_START_FAILED", "未能启动性能分析：" + (commandError ?? "没有生成会话文件"),
                    "先 vs_profiler action=open 打开探查器页面并勾选工具；确认解决方案已构建、有可启动项目");

            _session = created.FullName;
            _startedAt = DateTime.UtcNow;

            var map = Json.New();
            map["started"] = true;
            map["method"] = "vs-profiler";
            map["session"] = SessionInfo(created);
            map["commandError"] = commandError;
            map["hint"] = "采集期间正常操作程序即可；停止用 vs_profiler action=stop，结果可在 VS 里打开该会话";
            return map;
        }

        public static IDictionary<string, object> Stop(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            string commandError = null;
            try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.StopPerformanceAnalysis"), 40, 150); }
            catch (Exception ex)
            {
                commandError = ex.Message;
                try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.DiagnosticsHub.StopCollection"), 20, 150); }
                catch (Exception ex2) { commandError += " | StopCollection: " + ex2.Message; }
            }
            Thread.Sleep(1500);

            var latest = Sessions(1);
            FileInfo session = latest.Count > 0 ? latest[0] : null;
            _session = session == null ? null : session.FullName;
            _startedAt = DateTime.MinValue;

            var map = Json.New();
            map["stopped"] = true;
            map["method"] = "vs-profiler";
            map["session"] = SessionInfo(session);
            map["dataDir"] = DataDir();
            map["commandError"] = commandError;
            map["hint"] = "在 VS 里打开该 .diagsession 即可看到 CPU 使用率 / GPU 使用情况 / 内存等视图";
            return map;
        }

        public static IDictionary<string, object> Status(Ctx ctx, IDictionary<string, object> args)
        {
            var map = Json.New();
            bool running = _startedAt != DateTime.MinValue && (DateTime.UtcNow - _startedAt).TotalMinutes < 120;
            map["running"] = running;
            map["startedAt"] = _startedAt == DateTime.MinValue ? null : _startedAt.ToString("o");
            map["elapsedSec"] = _startedAt == DateTime.MinValue ? 0 : (int)(DateTime.UtcNow - _startedAt).TotalSeconds;
            map["sessionPath"] = _session;
            var latest = Sessions(1);
            if (latest.Count > 0) map["latest"] = SessionInfo(latest[0]);
            map["dataDir"] = DataDir();
            return map;
        }

        public static IDictionary<string, object> List(Ctx ctx, IDictionary<string, object> args)
        {
            int limit = Json.Int(args, "limit", 10);
            if (limit < 1) limit = 1;
            if (limit > 50) limit = 50;
            var items = new List<object>();
            foreach (var f in Sessions(limit)) items.Add(SessionInfo(f));
            var map = Json.New();
            map["sessions"] = items;
            map["count"] = items.Count;
            map["dir"] = DhDir();
            return map;
        }
    }
}
