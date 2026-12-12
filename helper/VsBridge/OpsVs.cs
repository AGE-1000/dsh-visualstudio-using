using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.IO;
using System.Security.Principal;
using System.Text;
using EnvDTE;
using EnvDTE80;
using Process = System.Diagnostics.Process;

namespace VsBridge
{
    public sealed class Ctx
    {
        public Session Session;
        public string HelperDir;
        public string HostVersion = "0.1.0";
        public int Protocol = 1;
        public AutoDebug Auto;
    }

    public static class OpsVs
    {
        public static IDictionary<string, object> Capabilities(Ctx ctx, IDictionary<string, object> args)
        {
            var map = Json.New();
            var helper = Json.New();
            helper["version"] = ctx.HostVersion;
            helper["protocol"] = ctx.Protocol;
            helper["clr"] = Environment.Version.ToString();
            helper["degraded"] = false;
            helper["exe"] = Process.GetCurrentProcess().MainModule.FileName;
            map["helper"] = helper;

            var os = Json.New();
            os["version"] = Environment.OSVersion.VersionString;
            os["arch"] = Environment.Is64BitProcess ? "x64" : "x86";
            os["processorCount"] = Environment.ProcessorCount;
            os["user"] = Environment.UserName;
            map["os"] = os;

            bool elevated = Env.IsElevated();
            var elev = Json.New();
            elev["self"] = elevated;
            map["elevation"] = elev;

            var vs = VsDiscovery.Describe();
            map["vs"] = vs;

            var perf = Json.New();
            perf["os"] = true;
            var tools = Env.DotnetTools();
            perf["dotnetCounters"] = tools.Contains("dotnet-counters");
            perf["dotnetTrace"] = tools.Contains("dotnet-trace");
            var dotnet = Json.New();
            dotnet["onPath"] = Env.OnPath("dotnet.exe") != null;
            var list = new List<object>();
            foreach (string t in tools) list.Add(t);
            dotnet["globalTools"] = list;
            perf["dotnet"] = dotnet;
            map["perf"] = perf;

            if (ctx.Session != null) map["current"] = ctx.Session.ToDict(true);
            return map;
        }

        public static IDictionary<string, object> Status(Ctx ctx, IDictionary<string, object> args)
        {
            var list = new List<object>();
            bool refresh = Json.Bool(args, "refresh", true);
            if (refresh)
            {
                foreach (var e in Rot.List())
                {
                    var item = Json.New();
                    item["instanceId"] = e.DisplayName;
                    item["progId"] = e.ProgId;
                    item["pid"] = e.Pid;
                    item["version"] = e.Version;
                    item["versionName"] = e.VersionName;
                    if (ctx.Session != null && ctx.Session.DisplayName == e.DisplayName)
                    {
                        try
                        {
                            item["solution"] = ctx.Session.Dte.Solution != null && ctx.Session.Dte.Solution.IsOpen ? ctx.Session.Dte.Solution.FullName : null;
                            item["mode"] = Session.ModeName(ctx.Session.Dte.Debugger.CurrentMode);
                        }
                        catch (Exception) { }
                        item["current"] = true;
                    }
                    list.Add(item);
                }
            }
            var map = Json.New();
            map["instances"] = list;
            map["count"] = list.Count;
            map["connected"] = ctx.Session != null;
            if (ctx.Session != null) map["current"] = ctx.Session.ToDict(true);
            return map;
        }

        public static IDictionary<string, object> Connect(Ctx ctx, IDictionary<string, object> args)
        {
            var entries = Rot.List();
            string wantId = Json.Str(args, "instanceId");
            int wantPid = Json.Int(args, "pid", 0);
            string wantSolution = Json.Str(args, "solutionPath");
            bool launch = Json.Bool(args, "launch", false);

            if (wantId != null)
            {
                foreach (var e in entries)
                {
                    if (string.Equals(e.DisplayName, wantId, StringComparison.OrdinalIgnoreCase))
                        return Attach(ctx, e, false);
                }
                // 允许传 progId 或 pid 的简短形式
                foreach (var e in entries)
                {
                    if (string.Equals(e.ProgId, wantId, StringComparison.OrdinalIgnoreCase) || wantId == e.Pid.ToString(CultureInfo.InvariantCulture))
                        return Attach(ctx, e, false);
                }
                throw new BridgeException("INSTANCE_NOT_FOUND", "找不到实例：" + wantId, "调用 vs_status 查看当前实例列表");
            }

            if (wantPid > 0)
            {
                foreach (var e in entries)
                    if (e.Pid == wantPid) return Attach(ctx, e, false);
                throw new BridgeException("INSTANCE_NOT_FOUND", "找不到 PID 为 " + wantPid + " 的 Visual Studio 实例", null);
            }

            if (wantSolution != null)
            {
                foreach (var e in entries)
                {
                    DTE2 dte = null;
                    try { dte = Rot.Bind(e.DisplayName); }
                    catch (Exception) { continue; }
                    string sol = Session.SafeString(() => dte.Solution != null && dte.Solution.IsOpen ? dte.Solution.FullName : null);
                    if (sol != null && string.Equals(Normalize(sol), Normalize(wantSolution), StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Session = new Session { Dte = dte, DisplayName = e.DisplayName, ProgId = e.ProgId, Pid = e.Pid, Version = e.Version };
                        return ctx.Session.ToDict(true);
                    }
                }
                throw new BridgeException("INSTANCE_NOT_FOUND", "没有实例打开着解决方案：" + wantSolution, "先 vs_solution open，或省略该参数");
            }

            if (entries.Count == 1) return Attach(ctx, entries[0], false);
            if (entries.Count > 1)
            {
                var candidates = new List<object>();
                foreach (var e in entries) candidates.Add(e.DisplayName);
                var ex = new BridgeException("AMBIGUOUS_INSTANCE", "有 " + entries.Count + " 个 Visual Studio 实例，请指定 instanceId／pid／solutionPath", "先调用 vs_status 拿到 instanceId");
                throw new BridgeException("AMBIGUOUS_INSTANCE", ex.Message + "：" + string.Join(", ", Array.ConvertAll(entries.ToArray(), x => x.DisplayName)), ex.Hint);
            }

            if (launch)
            {
                string devenv = VsDiscovery.LatestDevenv();
                if (devenv == null) throw new BridgeException("VS_NOT_INSTALLED", "找不到 devenv.exe，无法启动 Visual Studio", "安装 Visual Studio，或手动启动后再试");
                var psi = new ProcessStartInfo(devenv) { UseShellExecute = true, Arguments = "" };
                Process.Start(psi);
                for (int i = 0; i < 120; i++)
                {
                    System.Threading.Thread.Sleep(1000);
                    var now = Rot.List();
                    if (now.Count > 0) return Attach(ctx, now[0], now.Count > 1);
                }
                throw new BridgeException("TIMEOUT", "启动 Visual Studio 后 120 秒内未出现在 ROT 中", "确认 VS 启动过程中没有停在登录/更新/模态对话框");
            }

            throw new BridgeException("VS_NOT_RUNNING", "没有正在运行的 Visual Studio 实例", "先启动 VS，或调用 vs_connect 并传 launch:true");
        }

        static IDictionary<string, object> Attach(Ctx ctx, RotEntry e, bool ambiguous)
        {
            var dte = Com.Retry(() => Rot.Bind(e.DisplayName));
            ctx.Session = new Session { Dte = dte, DisplayName = e.DisplayName, ProgId = e.ProgId, Pid = e.Pid, Version = e.Version, Ambiguous = ambiguous };
            return ctx.Session.ToDict(true);
        }

        public static string Normalize(string path)
        {
            if (string.IsNullOrEmpty(path)) return path;
            try { return Path.GetFullPath(path).TrimEnd('\\'); } catch (Exception) { return path; }
        }

        // ---------------- solution ----------------

        public static IDictionary<string, object> Solution(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string action = Json.Str(args, "action", "list");
            var map = Json.New();
            switch (action)
            {
                case "open":
                {
                    string path = Json.Str(args, "path");
                    if (string.IsNullOrEmpty(path)) throw new BridgeException("INVALID_ARGUMENT", "open 需要 path（.sln 绝对路径）", null);
                    path = Normalize(path);
                    if (!File.Exists(path)) throw new BridgeException("INVALID_ARGUMENT", "解决方案文件不存在：" + path, "检查路径，注意中文与空格");
                    Com.Retry(() => s.Dte.Solution.Open(path));
                    bool wait = Json.Bool(args, "wait", true);
                    if (wait) WaitSolutionLoaded(s, 60000);
                    map["solution"] = Session.SafeString(() => s.Dte.Solution.FullName);
                    map["projects"] = Projects(s);
                    map["startupProjects"] = StartupProjects(s);
                    break;
                }
                case "close":
                    Com.Retry(() => s.Dte.Solution.Close(false));
                    map["solution"] = null;
                    break;
                case "build":
                case "clean":
                {
                    string config = Json.Str(args, "configuration");
                    if (config != null) Com.Retry(() => SolBuild(s).SolutionConfigurations.Item(config).Activate());
                    bool wait = Json.Bool(args, "wait", true);
                    if (action == "build") Com.Retry(() => SolBuild(s).Build(wait));
                    else Com.Retry(() => SolBuild(s).Clean(wait));
                    int errors;
                    try { errors = SolBuild(s).LastBuildInfo; } catch (Exception) { errors = -1; }
                    string state;
                    try { state = SolBuild(s).BuildState.ToString(); } catch (Exception) { state = "unknown"; }
                    int warnings = 0;
                    map["buildErrors"] = errors;
                    map["buildState"] = state;
                    map["succeeded"] = errors == 0 && action == "build";
                    map["warnings"] = warnings;
                    map["solution"] = Session.SafeString(() => s.Dte.Solution.FullName);
                    break;
                }
                case "setStartupProject":
                {
                    string name = Json.Str(args, "project");
                    if (string.IsNullOrEmpty(name)) throw new BridgeException("INVALID_ARGUMENT", "setStartupProject 需要 project（名称或唯一名）", null);
                    Project target = FindProject(s, name);
                    if (target == null) throw new BridgeException("INVALID_ARGUMENT", "解决方案里没有项目：" + name, "调用 vs_solution action=listProjects 查看项目名");
                    Com.Retry(() => SolBuild(s).StartupProjects = new string[] { target.UniqueName });
                    map["startupProjects"] = StartupProjects(s);
                    break;
                }
                case "listProjects":
                    map["solution"] = Session.SafeString(() => s.Dte.Solution.IsOpen ? s.Dte.Solution.FullName : null);
                    map["projects"] = Projects(s);
                    map["startupProjects"] = StartupProjects(s);
                    break;
                default:
                    throw new BridgeException("INVALID_ARGUMENT", "未知 action：" + action, "可用：open, close, build, clean, setStartupProject, listProjects");
            }
            return map;
        }

        static void WaitSolutionLoaded(Session s, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                try
                {
                    if (s.Dte.Solution.IsOpen && s.Dte.Solution.Projects.Count > 0) return;
                }
                catch (Exception) { }
                System.Threading.Thread.Sleep(250);
            }
        }

        static List<object> Projects(Session s)
        {
            var list = new List<object>();
            try
            {
                if (!s.Dte.Solution.IsOpen) return list;
                foreach (Project p in s.Dte.Solution.Projects)
                {
                    var item = Json.New();
                    item["name"] = p.Name;
                    item["uniqueName"] = p.UniqueName;
                    item["fullName"] = Session.SafeString(() => p.FullName);
                    item["kind"] = p.Kind;
                    list.Add(item);
                }
            }
            catch (Exception) { }
            return list;
        }

        static List<object> StartupProjects(Session s)
        {
            var list = new List<object>();
            try
            {
                object raw = SolBuild(s).StartupProjects;
                var arr = raw as Array;
                if (arr != null) foreach (object o in arr) list.Add(o);
                else if (raw is string && !string.IsNullOrEmpty((string)raw)) list.Add(raw);
            }
            catch (Exception) { }
            return list;
        }

        /// <summary>SolutionBuild 挂在 _Solution 接口上，Solution 类本身不暴露它。</summary>
        public static SolutionBuild SolBuild(Session s)
        {
            return ((EnvDTE._Solution)s.Dte.Solution).SolutionBuild;
        }

        static Project FindProject(Session s, string name)
        {
            foreach (Project p in s.Dte.Solution.Projects)
            {
                if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(p.UniqueName, name, StringComparison.OrdinalIgnoreCase)) return p;
            }
            return null;
        }

        // ---------------- debug ----------------

        public static IDictionary<string, object> Debug(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string action = Json.Str(args, "action", "state");
            var d = s.Dte.Debugger;
            switch (action)
            {
                case "start":
                case "continue":
                    try { Com.Retry(() => d.Go(false), 60, 150); }
                    catch (Exception primary)
                    {
                        // Go 在部分状态下会返回 VS 私有错误（如 0x89711007），改用命令面兜底
                        try { Com.Retry(() => s.Dte.ExecuteCommand("Debug.Start")); }
                        catch (Exception secondary)
                        {
                            throw new BridgeException(
                                "DEBUG_START_FAILED",
                                "启动调试失败。Go：" + primary.Message + "；Debug.Start：" + secondary.Message,
                                "确认解决方案里有可启动项目（vs_solution action=setStartupProject），并关闭 VS 里的模态对话框");
                        }
                    }
                    break;
                case "break":
                    Com.Retry(() => d.Break(false));
                    WaitUntilStopped(s, 5000);
                    break;
                case "stop":
                    // 程序已自然结束时调试器已回到设计模式，此时 Stop 会抛 E_FAIL
                    if (Session.ModeName(Com.Retry(() => s.Dte.Debugger.CurrentMode)) == "design") break;
                    try { Com.Retry(() => d.Stop(false), 60, 150); }
                    catch (Exception) { Com.Retry(() => s.Dte.ExecuteCommand("Debug.StopDebugging")); }
                    // 停止是异步的：等回到设计模式再读状态
                    System.Threading.Thread.Sleep(400);
                    WaitUntilStopped(s, 5000);
                    break;
                case "detach":
                    if (Session.ModeName(Com.Retry(() => s.Dte.Debugger.CurrentMode)) != "design") Com.Retry(() => d.DetachAll());
                    break;
                case "restart":
                    Com.Retry(() => d.Stop(false));
                    System.Threading.Thread.Sleep(400);
                    Com.Retry(() => d.Go(false));
                    break;
                case "state":
                    break;
                default:
                    throw new BridgeException("INVALID_ARGUMENT", "未知 action：" + action, "可用：start, continue, break, stop, detach, restart, state");
            }
            return StateOf(s);
        }

        static readonly Dictionary<string, int> ObservedHits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        static string _lastHitKey;

        static string HitKey(string file, int line) { return Normalize(file) + ":" + line; }

        /// <summary>每次观察到「停在断点」，给对应断点累加一次命中（CurrentHits 在本机 interop 上恒为 0）。</summary>
        static void ObserveHit(Session s, string reason)
        {
            if (reason != "breakpoint") return;
            try
            {
                var last = s.Dte.Debugger.BreakpointLastHit as Breakpoint2;
                if (last == null) return;
                string file = Session.SafeString(() => last.File);
                int line = Station(last);
                if (string.IsNullOrEmpty(file) || line <= 0) return;
                string key = HitKey(file, line);
                if (string.Equals(key, _lastHitKey, StringComparison.OrdinalIgnoreCase)) return;
                _lastHitKey = key;
                int n;
                ObservedHits[key] = ObservedHits.TryGetValue(key, out n) ? n + 1 : 1;
            }
            catch (Exception) { }
        }

        public static IDictionary<string, object> StateOf(Session s)
        {
            var map = Json.New();
            string mode = "unknown", reason = "none";
            try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
            try { reason = Session.ReasonName(s.Dte.Debugger.LastBreakReason); } catch (Exception) { }
            if (mode == "break") ObserveHit(s, reason);
            map["mode"] = mode;
            map["reason"] = reason;
            string source;
            string loc = s.CurrentLocation(out source);
            if (loc != null)
            {
                int i = loc.LastIndexOf(':');
                if (i > 1)
                {
                    map["file"] = loc.Substring(0, i);
                    int line;
                    int.TryParse(loc.Substring(i + 1), out line);
                    map["line"] = line;
                }
            }
            map["lineSource"] = source;
            try
            {
                var th = s.Dte.Debugger.CurrentThread;
                if (th != null) { map["threadId"] = th.ID; map["threadName"] = th.Name; }
            }
            catch (Exception) { }
            try
            {
                var f = s.Dte.Debugger.CurrentStackFrame;
                if (f != null)
                {
                    map["function"] = f.FunctionName;
                    map["module"] = Session.SafeString(() => f.Module);
                    map["language"] = Session.SafeString(() => f.Language);
                }
            }
            catch (Exception) { }
            return map;
        }

        /// <summary>诊断用：逐条尝试启动调试的四种路径，返回每条的真实结果，便于定位 VS 私有错误码。</summary>
        public static IDictionary<string, object> Probe(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string kind = Json.Str(args, "kind", "state");
            var map = Json.New();
            string before = Session.ModeName(Com.Retry(() => s.Dte.Debugger.CurrentMode));
            map["userControl"] = Session.SafeString(() => s.Dte.UserControl ? "true" : "false");
            map["suppressUI"] = Session.SafeString(() => s.Dte.SuppressUI ? "true" : "false");
            map["mainWindowVisible"] = Session.SafeString(() => s.Dte.MainWindow.Visible ? "true" : "false");
            map["modeBefore"] = before;
            map["kind"] = kind;
            try
            {
                switch (kind)
                {
                    case "go": Com.Retry(() => s.Dte.Debugger.Go(false)); break;
                    case "cmdDebugStart": Com.Retry(() => s.Dte.ExecuteCommand("Debug.Start")); break;
                    case "solutionRun": Com.Retry(() => SolBuild(s).Run()); break;
                    case "cmdStartWithoutDebugging": Com.Retry(() => s.Dte.ExecuteCommand("Debug.StartWithoutDebugging")); break;
                    case "setStartupByName":
                    {
                        string name = Json.Str(args, "project", "ConsoleSample");
                        Project p = FindProject(s, name);
                        if (p == null) throw new BridgeException("INVALID_ARGUMENT", "找不到项目：" + name, null);
                        Com.Retry(() => SolBuild(s).StartupProjects = new string[] { p.Name });
                        map["setTo"] = p.Name;
                        break;
                    }
                    case "setStartupByUnique":
                    {
                        string name = Json.Str(args, "project", "ConsoleSample");
                        Project p = FindProject(s, name);
                        if (p == null) throw new BridgeException("INVALID_ARGUMENT", "找不到项目：" + name, null);
                        Com.Retry(() => SolBuild(s).StartupProjects = new string[] { p.UniqueName });
                        map["setTo"] = p.UniqueName;
                        break;
                    }
                    case "startupCandidates":
                    {
                        var results = new List<object>();
                        var p = FindProject(s, Json.Str(args, "project", "ConsoleSample"));
                        if (p == null) throw new BridgeException("INVALID_ARGUMENT", "找不到项目", null);
                        map["projectKind"] = p.Kind;
                        map["projectName"] = p.Name;
                        map["projectUnique"] = p.UniqueName;
                        map["projectFull"] = Session.SafeString(() => p.FullName);
                        map["activeConfig"] = Session.SafeString(() => SolBuild(s).ActiveConfiguration.Name);
                        string[] candidates = new string[] { p.Name, p.UniqueName, Session.SafeString(() => p.FullName) ?? p.UniqueName };
                        foreach (string candidate in candidates)
                        {
                            var item = Json.New();
                            item["candidate"] = candidate;
                            try
                            {
                                Com.Retry(() => SolBuild(s).StartupProjects = new string[] { candidate });
                                item["set"] = true;
                            }
                            catch (Exception ex) { item["set"] = false; item["error"] = ex.Message; }
                            try
                            {
                                object readback = SolBuild(s).StartupProjects;
                                var arr = readback as Array;
                                var list = new List<object>();
                                if (arr != null) foreach (object o in arr) list.Add(o);
                                item["readback"] = list;
                            }
                            catch (Exception) { }
                            try { Com.Retry(() => s.Dte.Debugger.Go(false)); item["go"] = true; }
                            catch (Exception ex) { item["go"] = false; item["goError"] = ex.Message; }
                            System.Threading.Thread.Sleep(500);
                            string mode = "unknown";
                            try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                            item["modeAfterGo"] = mode;
                            results.Add(item);
                            if (mode != "design")
                            {
                                // 已经起来了，收尾回设计模式，避免影响后续
                                try { Com.Retry(() => s.Dte.Debugger.Stop(false)); } catch (Exception) { }
                                break;
                            }
                        }
                        map["candidates"] = results;
                        break;
                    }
                    case "activateGo":
                    {
                        try { s.Dte.MainWindow.Visible = true; } catch (Exception) { }
                        try { s.Dte.MainWindow.Activate(); } catch (Exception) { }
                        System.Threading.Thread.Sleep(400);
                        Com.Retry(() => s.Dte.Debugger.Go(false));
                        break;
                    }
                    case "solutionDebug":
                        Com.Retry(() => SolBuild(s).Debug());
                        break;
                    case "goPump":
                    {
                        string goError = null;
                        try { s.Dte.Debugger.Go(false); }
                        catch (Exception ex) { goError = ex.Message; }
                        map["goError"] = goError;
                        for (int i = 0; i < 25; i++)
                        {
                            System.Windows.Forms.Application.DoEvents();
                            System.Threading.Thread.Sleep(80);
                        }
                        break;
                    }
                    case "goWithUI":
                    {
                        try { s.Dte.SuppressUI = false; } catch (Exception ex) { map["suppressError"] = ex.Message; }
                        System.Threading.Thread.Sleep(200);
                        map["suppressUIAfter"] = Session.SafeString(() => s.Dte.SuppressUI ? "true" : "false");
                        Com.Retry(() => s.Dte.Debugger.Go(false));
                        for (int i = 0; i < 15; i++) { System.Windows.Forms.Application.DoEvents(); System.Threading.Thread.Sleep(100); }
                        break;
                    }
                    case "state": break;
                    default: throw new BridgeException("INVALID_ARGUMENT", "未知 kind：" + kind, "可用：go, cmdDebugStart, solutionRun, cmdStartWithoutDebugging, setStartupByName, setStartupByUnique, state");
                }
                map["ok"] = true;
            }
            catch (Exception ex)
            {
                map["ok"] = false;
                map["error"] = ex.Message;
                var comex = ex as COMException;
                if (comex != null) map["hresult"] = "0x" + comex.HResult.ToString("X8");
            }
            System.Threading.Thread.Sleep(600);
            string after = "unknown";
            try { after = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
            map["modeAfter"] = after;
            try { map["debuggedProcesses"] = s.Dte.Debugger.DebuggedProcesses.Count; } catch (Exception) { }
            try
            {
                object sp = SolBuild(s).StartupProjects;
                var arr = sp as Array;
                var list = new List<object>();
                if (arr != null) foreach (object o in arr) list.Add(o);
                map["startupProjects"] = list;
            }
            catch (Exception) { }
            return map;
        }

        /// <summary>泵消息并轮询，直到调试器不再处于运行态（断点或设计模式）。</summary>
        public static void WaitUntilStopped(Session s, int timeoutMs)
        {
            // 注意：这里不能 Application.DoEvents()。在 STA 上泵消息会把队列里的下一个请求
            // 重入执行，导致后面的状态读取错乱（实测 step 之后 mode=unknown）。
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                System.Threading.Thread.Sleep(100);
                string mode = "unknown";
                try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                if (mode != "run") return;
            }
        }

        public static void WaitForStepSettled(Session s, int timeoutMs)
        {
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                System.Threading.Thread.Sleep(60);
                if (sw.ElapsedMilliseconds < 260) continue;
                string mode = "unknown";
                try { mode = Session.ModeName(s.Dte.Debugger.CurrentMode); } catch (Exception) { }
                if (mode == "design") return;
                if (mode != "break") continue;
                try { if (s.Dte.Debugger.CurrentStackFrame != null) return; }
                catch (Exception) { }
            }
        }

        /// <summary>诊断用：按名字执行任意 VS 命令（性能探查器就靠这组命令驱动）。</summary>
        public static IDictionary<string, object> Command(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string name = Json.Str(args, "command");
            string commandArgs = Json.Str(args, "commandArgs", "");
            if (string.IsNullOrEmpty(name)) throw new BridgeException("INVALID_ARGUMENT", "需要 command（VS 命令名）", null);
            try
            {
                if (string.IsNullOrEmpty(commandArgs)) Com.Retry(() => s.Dte.ExecuteCommand(name), 40, 150);
                else Com.Retry(() => s.Dte.ExecuteCommand(name, commandArgs), 40, 150);
            }
            catch (Exception ex)
            {
                throw new BridgeException("COMMAND_FAILED", "执行命令 " + name + " 失败：" + ex.Message, "确认该命令在当前 VS 状态可用（有些命令只在调试或项目打开时可用）");
            }
            var map = StateOf(s);
            map["command"] = name;
            return map;
        }

        public static IDictionary<string, object> Step(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string kind = Json.Str(args, "kind");
            if (kind == null) throw new BridgeException("INVALID_ARGUMENT", "缺少 kind（into/over/out/runToCursor/setNextStatement）", null);
            var d = s.Dte.Debugger;
            var sw = Stopwatch.StartNew();

            if (Session.ModeName(Com.Retry(() => d.CurrentMode)) != "break" && kind != "runToCursor")
                throw new BridgeException("NOT_BREAKING", "调试器当前不在断点状态，无法单步", "先 vs_debug action=break，或设置断点后运行到断点");

            switch (kind)
            {
                case "into": Com.Retry(() => d.StepInto(false)); break;
                case "over": Com.Retry(() => d.StepOver(false)); break;
                case "out": Com.Retry(() => d.StepOut(false)); break;
                case "runToCursor":
                {
                    string file = Json.Str(args, "file");
                    int line = Json.Int(args, "line", 0);
                    if (file != null)
                    {
                        if (!File.Exists(file)) throw new BridgeException("BREAKPOINT_INVALID", "文件不存在：" + file, null);
                        var doc = Com.Retry(() => s.Dte.ItemOperations.OpenFile(file, EnvDTE.Constants.vsViewKindTextView) as Document);
                        var sel = doc == null ? null : doc.Selection as TextSelection;
                        if (sel != null && line > 0) Com.Retry(() => sel.GotoLine(line, false));
                    }
                    Com.Retry(() => d.RunToCursor(false));
                    break;
                }
                case "setNextStatement":
                    Com.Retry(() => d.SetNextStatement());
                    break;
                default:
                    throw new BridgeException("INVALID_ARGUMENT", "未知 kind：" + kind, "可用：into, over, out, runToCursor, setNextStatement");
            }

            // 单步是异步的，而且 StepXxx 返回时可能还停在旧断点上：
            // 必须等到「过了启动宽限 + 处于断点态 + 栈帧可用」才算真的走完。
            WaitForStepSettled(s, 8000);
            var map = StateOf(s);
            map["elapsedMs"] = (int)sw.ElapsedMilliseconds;
            map["kind"] = kind;
            return map;
        }

        // ---------------- breakpoints ----------------

        public static IDictionary<string, object> Breakpoint(Ctx ctx, IDictionary<string, object> args)
        {
            var s = Require(ctx);
            string action = Json.Str(args, "action", "list");
            var d = s.Dte.Debugger;
            var map = Json.New();

            if (action == "add")
            {
                string file = Json.Str(args, "file");
                string function = Json.Str(args, "function");
                int line = Json.Int(args, "line", 0);
                // EnvDTE 要求：给 File 时必须同时给 Line 与 Column（Column 至少 1）
                int column = Json.Int(args, "column", 1);
                if (column < 1) column = 1;
                if (string.IsNullOrEmpty(file) && string.IsNullOrEmpty(function))
                    throw new BridgeException("INVALID_ARGUMENT", "add 需要 file+line 或 function", null);
                if (!string.IsNullOrEmpty(file) && !File.Exists(file))
                    throw new BridgeException("BREAKPOINT_INVALID", "文件不存在：" + file, "传绝对路径；中文与空格路径照传即可");

                string condition = Json.Str(args, "condition");
                string conditionType = Json.Str(args, "conditionType", "true");
                dbgBreakpointConditionType ctype = conditionType == "changed"
                    ? dbgBreakpointConditionType.dbgBreakpointConditionTypeWhenChanged
                    : dbgBreakpointConditionType.dbgBreakpointConditionTypeWhenTrue;
                int hitCount = Json.Int(args, "hitCount", 0);
                string hitCountType = Json.Str(args, "hitCountType", "equal");
                dbgHitCountType htype = hitCount <= 0
                    ? dbgHitCountType.dbgHitCountTypeNone
                    : (hitCountType == "greaterOrEqual" ? dbgHitCountType.dbgHitCountTypeGreaterOrEqual
                        : (hitCountType == "multiple" ? dbgHitCountType.dbgHitCountTypeMultiple : dbgHitCountType.dbgHitCountTypeEqual));

                // 本机 interop 实测：Breakpoints.Add 返回的是集合（EnvDTE.Breakpoints），不是单个断点
                try
                {
                    Com.Retry(() => d.Breakpoints.Add(function ?? "", file ?? "", line, column, condition ?? "", ctype, "", "", 0, "", hitCount, htype));
                }
                catch (Exception ex)
                {
                    throw new BridgeException("BREAKPOINT_INVALID", "添加断点失败：" + ex.Message, "检查文件是否为解决方案内的源文件，行号是否落在可执行语句上");
                }

                Breakpoint2 created = null;
                var bpsNow = d.Breakpoints;
                for (int i = bpsNow.Count - 1; i >= 0; i--)
                {
                    var candidate = bpsNow.Item(i + 1) as Breakpoint2;
                    if (candidate == null) continue;
                    if (!string.IsNullOrEmpty(file)
                        && string.Equals(Normalize(Session.SafeString(() => candidate.File)), Normalize(file), StringComparison.OrdinalIgnoreCase)
                        && (line <= 0 || Station(candidate) == line)) { created = candidate; break; }
                    if (!string.IsNullOrEmpty(function)
                        && string.Equals(Session.SafeString(() => candidate.FunctionName), function, StringComparison.OrdinalIgnoreCase)) { created = candidate; break; }
                }
                if (created == null) throw new BridgeException("BREAKPOINT_INVALID", "断点添加后未能定位到该断点", "确认文件属于当前解决方案，且行号落在可执行语句上");
                map["added"] = BreakpointDict(created);
            }
            else if (action == "remove")
            {
                int index = Json.Int(args, "index", -1);
                string file = Json.Str(args, "file");
                int line = Json.Int(args, "line", -1);
                var bps = d.Breakpoints;
                int removed = 0;
                for (int i = bps.Count - 1; i >= 0; i--)
                {
                    var bp = bps.Item(i + 1) as Breakpoint2;
                    if (bp == null) continue;
                    bool match = index >= 0 ? i == index : (file != null && string.Equals(Normalize(bp.File), Normalize(file), StringComparison.OrdinalIgnoreCase) && (line < 0 || bp.FileLine == line));
                    if (!match) continue;
                    Com.Retry(() => bp.Delete());
                    removed++;
                }
                map["removed"] = removed;
            }
            else if (action == "enable" || action == "disable")
            {
                int index = Json.Int(args, "index", -1);
                var bps = d.Breakpoints;
                int changed = 0;
                for (int i = 0; i < bps.Count; i++)
                {
                    if (index >= 0 && i != index) continue;
                    var bp = bps.Item(i + 1) as Breakpoint2;
                    if (bp == null) continue;
                    bool value = action == "enable";
                    Com.Retry(() => bp.Enabled = value);
                    changed++;
                }
                map["changed"] = changed;
            }
            else if (action == "clear")
            {
                var all = d.Breakpoints;
                for (int i = all.Count - 1; i >= 0; i--)
                {
                    var bp = all.Item(i + 1) as Breakpoint2;
                    if (bp != null) Com.Retry(() => bp.Delete());
                }
            }
            else if (action != "list")
            {
                throw new BridgeException("INVALID_ARGUMENT", "未知 action：" + action, "可用：list, add, remove, enable, disable, clear");
            }

            map["breakpoints"] = BreakpointList(d);
            map["count"] = ((IList<object>)map["breakpoints"]).Count;
            return map;
        }

        static List<object> BreakpointList(EnvDTE.Debugger d)
        {
            var list = new List<object>();
            var bps = d.Breakpoints;
            for (int i = 0; i < bps.Count; i++)
            {
                var bp = bps.Item(i + 1) as Breakpoint2;
                if (bp == null) continue;
                var item = BreakpointDict(bp);
                item["index"] = i;
                list.Add(item);
            }
            return list;
        }

        static IDictionary<string, object> BreakpointDict(Breakpoint2 bp)
        {
            if (bp == null) return Json.New();
            var item = Json.New();
            item["name"] = Session.SafeString(() => bp.Name);
            item["file"] = Session.SafeString(() => bp.File);
            item["line"] = Station(bp);
            item["column"] = Session.SafeString(() => bp.FileColumn.ToString(CultureInfo.InvariantCulture));
            item["function"] = Session.SafeString(() => bp.FunctionName);
            item["locationType"] = Session.SafeString(() => bp.LocationType.ToString().Replace("dbgBreakpointLocationType", "").ToLowerInvariant());
            item["enabled"] = Session.SafeString(() => bp.Enabled ? "true" : "false") == "true";
            item["condition"] = Session.SafeString(() => bp.Condition);
            int observed = 0;
            string fileForHit = Session.SafeString(() => bp.File);
            int lineForHit = Station(bp);
            if (!string.IsNullOrEmpty(fileForHit) && lineForHit > 0)
            {
                int n;
                if (ObservedHits.TryGetValue(HitKey(fileForHit, lineForHit), out n)) observed = n;
            }
            int reported = Hits(bp);
            item["currentHits"] = reported > observed ? reported : observed;
            item["hitCountTarget"] = Target(bp);
            item["hitCountType"] = Session.SafeString(() => bp.HitCountType.ToString().Replace("dbgHitCountType", "").ToLowerInvariant());
            return item;
        }

        static int Station(Breakpoint2 bp) { try { return bp.FileLine; } catch (Exception) { return 0; } }
        static int Hits(Breakpoint2 bp) { try { return bp.CurrentHits; } catch (Exception) { return -1; } }
        static int Target(Breakpoint2 bp) { try { return bp.HitCountTarget; } catch (Exception) { return 0; } }

        public static Session Require(Ctx ctx)
        {
            if (ctx.Session == null || ctx.Session.Dte == null)
                throw new BridgeException("VS_NOT_CONNECTED", "尚未连接 Visual Studio 实例", "先调用 vs_status，再调用 vs_connect");
            return ctx.Session;
        }
    }

    static class VsDiscovery
    {
        static IDictionary<string, object> _cache;
        static DateTime _cacheAt = DateTime.MinValue;

        public static IDictionary<string, object> Describe()
        {
            if (_cache != null && (DateTime.UtcNow - _cacheAt).TotalSeconds < 10) return _cache;
            var map = Json.New();
            string vswhere = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft Visual Studio", "Installer", "vswhere.exe");
            map["vswhere"] = File.Exists(vswhere) ? vswhere : null;
            var list = new List<object>();
            if (File.Exists(vswhere))
            {
                string json = RunCapture(vswhere, "-all -prerelease -products * -format json -utf8", 20000);
                try
                {
                    var arr = Json.Parse(json) as IList<object>;
                    if (arr != null)
                    {
                        foreach (var raw in arr)
                        {
                            var d = raw as IDictionary<string, object>;
                            if (d == null) continue;
                            var item = Json.New();
                            item["installationPath"] = Json.Str(d, "installationPath");
                            item["installationVersion"] = Json.Str(d, "installationVersion");
                            item["displayName"] = Json.Str(d, "displayName");
                            item["productId"] = Json.Str(d, "productId");
                            item["devenv"] = Json.Str(d, "productPath");
                            item["isLaunchable"] = Json.Bool(d, "isLaunchable", false);
                            string pia = Path.Combine(Json.Str(d, "installationPath", ""), "Common7", "IDE", "PublicAssemblies");
                            item["piaPath"] = Directory.Exists(pia) ? pia : null;
                            item["piaPresent"] = File.Exists(Path.Combine(pia, "envdte.dll"));
                            list.Add(item);
                        }
                    }
                }
                catch (Exception ex)
                {
                    map["vswhereError"] = ex.Message;
                }
            }
            map["installed"] = list.Count > 0;
            map["instances"] = list;

            string best = null;
            string bestVer = null;
            foreach (var raw in list)
            {
                var item = raw as IDictionary<string, object>;
                string devenv = Json.Str(item, "devenv");
                string ver = Json.Str(item, "installationVersion", "0");
                if (devenv != null && File.Exists(devenv) && (bestVer == null || string.CompareOrdinal(ver, bestVer) > 0))
                {
                    best = devenv;
                    bestVer = ver;
                }
            }
            map["latestDevenv"] = best;
            _cache = map;
            _cacheAt = DateTime.UtcNow;
            return map;
        }

        public static string LatestDevenv()
        {
            var d = Describe();
            return Json.Str(d, "latestDevenv");
        }

        public static string RunCapture(string exe, string args, int timeoutMs)
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var p = Process.Start(psi))
            {
                if (p == null) return string.Empty;
                var readTask = p.StandardOutput.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch (Exception) { }
                    return readTask.Wait(1000) ? readTask.Result : string.Empty;
                }
                return readTask.Wait(2000) ? readTask.Result : string.Empty;
            }
        }
    }

    public static class Env
    {
        public static bool IsElevated()
        {
            try
            {
                var identity = WindowsIdentity.GetCurrent();
                var principal = new WindowsPrincipal(identity);
                return principal.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch (Exception) { return false; }
        }

        public static string OnPath(string exe)
        {
            string path = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
            foreach (string dir in path.Split(';'))
            {
                if (string.IsNullOrWhiteSpace(dir)) continue;
                try
                {
                    string full = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(full)) return full;
                }
                catch (Exception) { }
            }
            return null;
        }

        public static List<string> DotnetTools()
        {
            var found = new List<string>();
            foreach (string name in new string[] { "dotnet-counters", "dotnet-trace", "dotnet-dump" })
            {
                if (OnPath(name + ".exe") != null) { found.Add(name); continue; }
                try
                {
                    string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                    if (File.Exists(Path.Combine(home, ".dotnet", "tools", name + ".exe"))) found.Add(name);
                }
                catch (Exception) { }
            }
            return found;
        }
    }
}
