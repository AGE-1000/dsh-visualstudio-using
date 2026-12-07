using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using EnvDTE;
using EnvDTE80;
using WinForms = System.Windows.Forms;

namespace VsBridge
{
    public sealed class AutoDebug
    {
        readonly Ctx _ctx;
        readonly WinForms.Timer _timer;
        string _state = "idle";
        string _id;
        DateTime _startedAt;
        DateTime _deadline;
        int _maxBreaks = 20;
        int _breaks;
        bool _handled;
        bool _timedOut;
        string _stoppedBy;
        readonly List<object> _hits = new List<object>();
        readonly List<string> _warnings = new List<string>();
        readonly List<string> _watches = new List<string>();
        string _tracePath;
        int _outputOffset;
        string _snapshotJson;

        public AutoDebug(Ctx ctx)
        {
            _ctx = ctx;
            _timer = new WinForms.Timer();
            _timer.Interval = 200;
            _timer.Tick += (sender, e) => Tick();
        }

        public IDictionary<string, object> Start(IDictionary<string, object> args)
        {
            var s = OpsVs.Require(_ctx);
            if (_state == "running") throw new BridgeException("AUTODEBUG_RUNNING", "已有自动调试会话在运行", "先 autodebug.cancel");

            _state = "running";
            _id = "ad-" + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
            _startedAt = DateTime.UtcNow;
            _breaks = 0;
            _handled = false;
            _timedOut = false;
            _stoppedBy = null;
            _hits.Clear();
            _warnings.Clear();
            _watches.Clear();
            _snapshotJson = null;

            int maxDurationMs = Json.Int(args, "maxDurationMs", 120000);
            if (maxDurationMs < 5000) maxDurationMs = 5000;
            _deadline = _startedAt.AddMilliseconds(maxDurationMs);
            _maxBreaks = Json.Int(args, "maxBreaks", 20);
            if (_maxBreaks < 1) _maxBreaks = 1;

            var watchArr = Json.Arr(args, "watches");
            if (watchArr != null) foreach (var w in watchArr) if (w != null) _watches.Add(Convert.ToString(w, CultureInfo.InvariantCulture));

            string tracePath = Json.Str(args, "tracePath");
            if (string.IsNullOrEmpty(tracePath))
            {
                string dir = Path.Combine(Path.GetTempPath(), "dsh-visualstudio-using");
                Directory.CreateDirectory(dir);
                tracePath = Path.Combine(dir, _id + ".jsonl");
            }
            _tracePath = tracePath;

            var outArgs = Json.New();
            outArgs["pane"] = "Debug";
            outArgs["maxBytes"] = 4000;
            try { _outputOffset = OpsInspect.Output(_ctx, outArgs).ContainsKey("nextOffset") ? Convert.ToInt32(OpsInspect.Output(_ctx, outArgs)["nextOffset"], CultureInfo.InvariantCulture) : 0; }
            catch (Exception) { _outputOffset = 0; }

            string mode = Session.ModeName(s.Dte.Debugger.CurrentMode);
            bool shouldStart = Json.Bool(args, "start", true);
            if (shouldStart && mode == "design") Com.Retry(() => s.Dte.Debugger.Go(false));

            Log("start", Json.New());
            _timer.Start();
            return Status(Json.New());
        }

        public void Cancel()
        {
            StopTimer();
            _state = "idle";
        }

        public void Dispose() { try { _timer.Dispose(); } catch (Exception) { } }

        void StopTimer() { try { _timer.Stop(); } catch (Exception) { } }

        void Tick()
        {
            if (_state != "running") return;
            try
            {
                var s = _ctx.Session;
                if (s == null || s.Dte == null) { Finish("error", "会话丢失"); return; }

                if (DateTime.UtcNow >= _deadline)
                {
                    _timedOut = true;
                    _warnings.Add("超出总预算，已请求暂停并停止调试");
                    try { Com.Retry(() => s.Dte.Debugger.Break(false)); } catch (Exception) { }
                    try { Com.Retry(() => s.Dte.Debugger.Stop(false)); } catch (Exception) { }
                    Finish("timeout", null);
                    return;
                }

                string mode = Session.ModeName(Com.Retry(() => s.Dte.Debugger.CurrentMode));
                if (mode == "design")
                {
                    Finish("end", null);
                    return;
                }
                if (mode == "break")
                {
                    if (_handled) return;
                    _handled = true;
                    _breaks++;
                    var hit = Snapshot(s);
                    _hits.Add(hit);
                    Log("hit", hit);
                    if (_breaks >= _maxBreaks)
                    {
                        try { Com.Retry(() => s.Dte.Debugger.Stop(false)); } catch (Exception) { }
                        Finish("maxBreaks", null);
                        return;
                    }
                    Com.Retry(() => s.Dte.Debugger.Go(false));
                    return;
                }
                _handled = false;
            }
            catch (BridgeException ex)
            {
                _warnings.Add(ex.Code + ": " + ex.Message);
                Finish("error", ex.Message);
            }
            catch (Exception ex)
            {
                _warnings.Add(ex.Message);
                Finish("error", ex.Message);
            }
        }

        IDictionary<string, object> Snapshot(Session s)
        {
            var hit = Json.New();
            hit["seq"] = _breaks;
            hit["at"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            try { hit["reason"] = Session.ReasonName(s.Dte.Debugger.LastBreakReason); } catch (Exception) { hit["reason"] = "unknown"; }
            string source;
            string loc = s.CurrentLocation(out source);
            if (loc != null)
            {
                int i = loc.LastIndexOf(':');
                if (i > 1)
                {
                    hit["file"] = loc.Substring(0, i);
                    int line; int.TryParse(loc.Substring(i + 1), out line);
                    hit["line"] = line;
                }
            }
            hit["lineSource"] = source;

            var frames = new List<object>();
            try
            {
                var coll = s.Dte.Debugger.CurrentThread.StackFrames;
                for (int i = 0; i < coll.Count && i < 8; i++)
                {
                    var f = coll.Item(i + 1);
                    var item = Json.New();
                    item["function"] = Session.SafeString(() => f.FunctionName);
                    item["module"] = Session.SafeString(() => f.Module);
                    frames.Add(item);
                }
            }
            catch (Exception) { }
            hit["stackTop"] = frames;

            var localsArgs = Json.New();
            localsArgs["depth"] = 2;
            localsArgs["maxChildren"] = 20;
            try
            {
                var locals = OpsInspect.Locals(_ctx, localsArgs);
                hit["locals"] = locals["locals"];
                hit["arguments"] = locals["arguments"];
            }
            catch (Exception ex) { _warnings.Add("读取局部变量失败：" + ex.Message); }

            var watches = new List<object>();
            foreach (string w in _watches)
            {
                var item = Json.New();
                item["expression"] = w;
                try
                {
                    var e = s.Dte.Debugger.GetExpression(w, false, 1000);
                    item["value"] = OpsInspect.Truncate(Session.SafeString(() => e.Value), 300);
                    item["isValid"] = Session.SafeString(() => e.IsValidValue ? "true" : "false") == "true";
                }
                catch (Exception ex) { item["error"] = ex.Message; item["isValid"] = false; }
                watches.Add(item);
            }
            if (watches.Count > 0) hit["watches"] = watches;
            return hit;
        }

        void Finish(string stoppedBy, string error)
        {
            _stoppedBy = stoppedBy;
            StopTimer();
            _state = "done";
            _snapshotJson = Json.Write(Report(error));
            Wire.Event("autodebug.done", Report(error));
        }

        public IDictionary<string, object> Status(IDictionary<string, object> args)
        {
            var map = Json.New();
            map["sessionId"] = _id;
            map["state"] = _state;
            map["breaks"] = _breaks;
            map["maxBreaks"] = _maxBreaks;
            map["startedAt"] = _startedAt == default(DateTime) ? null : _startedAt.ToString("o", CultureInfo.InvariantCulture);
            map["deadline"] = _deadline == default(DateTime) ? null : _deadline.ToString("o", CultureInfo.InvariantCulture);
            map["timedOut"] = _timedOut;
            map["stoppedBy"] = _stoppedBy;
            map["tracePath"] = _tracePath;
            map["hits"] = _hits;
            if (_warnings.Count > 0) map["warnings"] = _warnings;
            return map;
        }

        public IDictionary<string, object> Report(string error)
        {
            var map = Status(Json.New());
            map["error"] = error;
            map["endedAt"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            map["durationMs"] = (int)(DateTime.UtcNow - _startedAt).TotalMilliseconds;
            if (_state == "done" && _snapshotJson != null) map["report"] = _snapshotJson;
            return map;
        }

        void Log(string kind, object data)
        {
            if (string.IsNullOrEmpty(_tracePath)) return;
            var frame = Json.New();
            frame["kind"] = kind;
            frame["session"] = _id;
            frame["at"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            frame["data"] = data;
            try
            {
                string dir = Path.GetDirectoryName(_tracePath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.AppendAllText(_tracePath, Json.Write(frame) + "\n", new UTF8Encoding(false));
            }
            catch (Exception ex) { _warnings.Add("写 trace 失败：" + ex.Message); }
        }
    }
}
