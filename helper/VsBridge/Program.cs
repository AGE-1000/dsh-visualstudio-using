using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EnvDTE;
using Thread = System.Threading.Thread;
using EnvDTE80;

namespace VsBridge
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(false);
            Console.InputEncoding = new UTF8Encoding(false);
            var sta = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(sta);

            var ctx = new Ctx();
            ctx.HelperDir = AppDomain.CurrentDomain.BaseDirectory;
            ctx.Auto = new AutoDebug(ctx);
            var host = new Host(ctx, sta);
            var reader = new Thread(host.ReadLoop);
            reader.IsBackground = true;
            reader.Name = "vsbridge-stdin";
            reader.Start();

            Application.ApplicationExit += delegate { try { ctx.Auto.Dispose(); } catch (Exception) { } };
            Application.Run(new ApplicationContext());
        }
    }

    sealed class Host
    {
        readonly Ctx _ctx;
        readonly SynchronizationContext _sta;

        public Host(Ctx ctx, SynchronizationContext sta)
        {
            _ctx = ctx;
            _sta = sta;
        }

        public void ReadLoop()
        {
            string line;
            while ((line = Console.In.ReadLine()) != null)
            {
                if (line.Length == 0) continue;
                IDictionary<string, object> frame = null;
                try { frame = Json.Parse(line) as IDictionary<string, object>; }
                catch (Exception ex)
                {
                    Wire.Error(null, "PROTOCOL_MISMATCH", "无法解析请求帧：" + ex.Message, "每行必须是一个完整 JSON 对象");
                    continue;
                }
                if (frame == null)
                {
                    Wire.Error(null, "PROTOCOL_MISMATCH", "请求帧不是 JSON 对象", null);
                    continue;
                }

                object id = frame.ContainsKey("id") ? frame["id"] : null;
                string op = Json.Str(frame, "op");
                var args = Json.Obj(frame, "args");
                if (args == null) args = Json.New();

                if (string.IsNullOrEmpty(op))
                {
                    Wire.Error(id, "PROTOCOL_MISMATCH", "缺少 op 字段", null);
                    continue;
                }
                if (op == "hello")
                {
                    Wire.Ok(id, Hello(), null);
                    continue;
                }
                if (op == "metrics.sample" || op == "profile.start" || op == "metrics.threads" || op == "gpu.sample" || op == "frame.report")
                {
                    var captured = args;
                    Task.Run(() => Handle(op, id, captured));
                    continue;
                }
                var capturedArgs = args;
                _sta.Post(delegate { Handle(op, id, capturedArgs); }, null);
            }
            // 父进程关闭了管道：干净退出，不留孤儿进程
            try { _ctx.Auto.Dispose(); } catch (Exception) { }
            Environment.Exit(0);
        }

        IDictionary<string, object> Hello()
        {
            var map = Json.New();
            map["protocol"] = _ctx.Protocol;
            map["helperVersion"] = _ctx.HostVersion;
            map["clr"] = Environment.Version.ToString();
            map["osVersion"] = Environment.OSVersion.VersionString;
            map["arch"] = Environment.Is64BitProcess ? "x64" : "x86";
            map["elevated"] = Env.IsElevated();
            map["degraded"] = false;
            map["pid"] = System.Diagnostics.Process.GetCurrentProcess().Id;
            return map;
        }

        void Handle(string op, object id, IDictionary<string, object> args)
        {
            try
            {
                object data = Dispatch(op, args);
                Wire.Ok(id, data, TakeWarnings(data));
            }
            catch (BridgeException ex)
            {
                Wire.Error(id, ex.Code, ex.Message, ex.Hint);
            }
            catch (Exception ex)
            {
                var mapped = Com.Map(ex, op);
                Wire.Error(id, mapped.Code, mapped.Message, mapped.Hint);
            }
        }

        static IList<string> TakeWarnings(object data)
        {
            var map = data as IDictionary<string, object>;
            if (map == null) return null;
            object w;
            if (!map.TryGetValue("warnings", out w)) return null;
            var arr = w as IList<object>;
            if (arr == null) return null;
            var list = new List<string>();
            foreach (var o in arr) if (o != null) list.Add(Convert.ToString(o));
            return list;
        }

        object Dispatch(string op, IDictionary<string, object> args)
        {
            switch (op)
            {
                case "vs.capabilities": return OpsVs.Capabilities(_ctx, args);
                case "vs.status": return OpsVs.Status(_ctx, args);
                case "vs.connect": return OpsVs.Connect(_ctx, args);
                case "solution.exec": return OpsVs.Solution(_ctx, args);
                case "debug.exec": return OpsVs.Debug(_ctx, args);
                case "debug.state": return OpsVs.StateOf(OpsVs.Require(_ctx));
                case "debug.step": return OpsVs.Step(_ctx, args);
                case "debug.command": return OpsVs.Command(_ctx, args);
                case "profiler.open": return OpsProfiler.Open(_ctx, args);
                case "profiler.start": return OpsProfiler.Start(_ctx, args);
                case "profiler.stop": return OpsProfiler.Stop(_ctx, args);
                case "profiler.status": return OpsProfiler.Status(_ctx, args);
                case "profiler.list": return OpsProfiler.List(_ctx, args);
                case "debug.probe": return OpsVs.Probe(_ctx, args);
                case "breakpoint.exec": return OpsVs.Breakpoint(_ctx, args);
                case "inspect.stack": return OpsInspect.Stack(_ctx, args);
                case "inspect.threads": return OpsInspect.Threads(_ctx, args);
                case "inspect.locals": return OpsInspect.Locals(_ctx, args);
                case "inspect.evaluate": return OpsInspect.Evaluate(_ctx, args);
                case "output.read": return OpsInspect.Output(_ctx, args);
                case "metrics.sample": return OpsMetrics.Sample(args);
                case "metrics.threads": return OpsDiag.Threads(args);
                case "gpu.sample": return OpsDiag.Gpu(args);
                case "frame.report": return OpsDiag.Frame(args);
                case "hotspots.collect": return OpsDiag.Hotspots(_ctx, args);
                case "profile.start": return OpsMetrics.Profile(args);
                case "autodebug.start": return _ctx.Auto.Start(args);
                case "autodebug.status": return _ctx.Auto.Status(args);
                case "autodebug.report": return _ctx.Auto.Report(null);
                case "autodebug.cancel": _ctx.Auto.Cancel(); return _ctx.Auto.Status(args);
                case "shell.ping":
                    {
                        var map = Json.New();
                        map["pong"] = DateTime.UtcNow.ToString("o");
                        return map;
                    }
                default:
                    throw new BridgeException("UNKNOWN_OP", "未知操作：" + op, null);
            }
        }
    }
}
