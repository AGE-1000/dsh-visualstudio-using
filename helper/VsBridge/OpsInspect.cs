using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using EnvDTE;
using EnvDTE80;

namespace VsBridge
{
    public static class OpsInspect
    {
        public static IDictionary<string, object> Stack(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            if (Session.ModeName(s.Dte.Debugger.CurrentMode) != "break")
                throw new BridgeException("NOT_BREAKING", "当前不在断点状态，读不到调用栈", "先 vs_debug action=break，或让程序停在断点");

            int maxFrames = Json.Int(args, "maxFrames", 64);
            int threadId = Json.Int(args, "threadId", 0);
            int frameIndex = Json.Int(args, "frameIndex", -1);

            EnvDTE.Thread thread = s.Dte.Debugger.CurrentThread;
            if (threadId > 0) thread = FindThread(s, threadId) ?? thread;
            if (frameIndex >= 0) Com.Retry(() => s.Dte.Debugger.CurrentStackFrame = thread.StackFrames.Item(frameIndex + 1));

            var frames = new List<object>();
            var coll = thread.StackFrames;
            int count = coll.Count;
            for (int i = 0; i < count && i < maxFrames; i++)
            {
                var f = coll.Item(i + 1);
                var item = Json.New();
                item["index"] = i;
                item["function"] = Session.SafeString(() => f.FunctionName);
                item["module"] = Session.SafeString(() => f.Module);
                item["language"] = Session.SafeString(() => f.Language);
                item["returnType"] = Session.SafeString(() => f.ReturnType);
                item["current"] = i == frameIndex;
                frames.Add(item);
            }
            var map = Json.New();
            map["threadId"] = thread.ID;
            map["threadName"] = Session.SafeString(() => thread.Name);
            map["frames"] = frames;
            map["totalFrames"] = count;
            map["truncated"] = count > maxFrames;
            string source;
            string loc = s.CurrentLocation(out source);
            if (loc != null)
            {
                int i2 = loc.LastIndexOf(':');
                if (i2 > 1)
                {
                    map["file"] = loc.Substring(0, i2);
                    int line; int.TryParse(loc.Substring(i2 + 1), out line);
                    map["line"] = line;
                }
            }
            map["lineSource"] = source;
            return map;
        }

        static EnvDTE.Thread FindThread(Session s, int threadId)
        {
            try
            {
                var p = s.Dte.Debugger.CurrentProcess as Process2;
                if (p == null) return null;
                var threads = p.Threads;
                for (int i = 0; i < threads.Count; i++)
                {
                    var t = threads.Item(i + 1);
                    if (t.ID == threadId) return t;
                }
            }
            catch (Exception) { }
            return null;
        }

        public static IDictionary<string, object> Threads(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            var list = new List<object>();
            var p = s.Dte.Debugger.CurrentProcess as Process2;
            if (p != null)
            {
                var threads = p.Threads;
                for (int i = 0; i < threads.Count; i++)
                {
                    var t = threads.Item(i + 1);
                    var item = Json.New();
                    item["id"] = t.ID;
                    item["name"] = Session.SafeString(() => t.Name);
                    item["isAlive"] = Session.SafeString(() => t.IsAlive ? "true" : "false") == "true";
                    item["isFrozen"] = Session.SafeString(() => t.IsFrozen ? "true" : "false") == "true";
                    item["location"] = Session.SafeString(() => t.Location);
                    item["priority"] = Session.SafeString(() => t.Priority.ToString());
                    item["current"] = Session.SafeString(() => s.Dte.Debugger.CurrentThread != null && s.Dte.Debugger.CurrentThread.ID == t.ID ? "true" : "false") == "true";
                    list.Add(item);
                }
            }
            var map = Json.New();
            map["threads"] = list;
            map["count"] = list.Count;
            return map;
        }

        public static IDictionary<string, object> Locals(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            if (Session.ModeName(s.Dte.Debugger.CurrentMode) != "break")
                throw new BridgeException("NOT_BREAKING", "当前不在断点状态，读不到局部变量", "先让程序停在断点");

            int depth = Json.Int(args, "depth", 3);
            int maxChildren = Json.Int(args, "maxChildren", 50);
            if (depth < 1) depth = 1;
            if (depth > 6) depth = 6;
            if (maxChildren < 1) maxChildren = 1;
            if (maxChildren > 200) maxChildren = 200;

            var frame = s.Dte.Debugger.CurrentStackFrame;
            if (frame == null) throw new BridgeException("NOT_BREAKING", "当前没有可用的栈帧", null);

            var map = Json.New();
            map["locals"] = ReadExpressions(frame.Locals, depth, maxChildren);
            map["arguments"] = ReadExpressions(frame.Arguments, depth, maxChildren);
            map["function"] = Session.SafeString(() => frame.FunctionName);
            map["depth"] = depth;
            map["maxChildren"] = maxChildren;
            return map;
        }

        static List<object> ReadExpressions(Expressions coll, int depth, int maxChildren)
        {
            var list = new List<object>();
            if (coll == null) return list;
            int count;
            try { count = coll.Count; } catch (Exception) { return list; }
            for (int i = 0; i < count && i < maxChildren; i++)
            {
                Expression e;
                try { e = coll.Item(i + 1); } catch (Exception) { continue; }
                if (e == null) continue;
                var item = Json.New();
                item["name"] = Session.SafeString(() => e.Name);
                item["type"] = Session.SafeString(() => e.Type);
                item["value"] = Truncate(Session.SafeString(() => e.Value), 400);
                item["isValid"] = Session.SafeString(() => e.IsValidValue ? "true" : "false") == "true";
                if (depth > 1)
                {
                    var children = TruncateChildren(e, depth - 1, maxChildren);
                    if (children != null && children.Count > 0) item["children"] = children;
                }
                list.Add(item);
            }
            return list;
        }

        static List<object> TruncateChildren(Expression e, int depth, int maxChildren)
        {
            try
            {
                Expressions members = e.DataMembers;
                if (members == null) return null;
                int count = members.Count;
                if (count <= 0) return null;
                return ReadExpressions(members, depth, maxChildren);
            }
            catch (Exception) { return null; }
        }

        public static IDictionary<string, object> Evaluate(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            int timeout = Json.Int(args, "timeoutMs", 1000);
            if (timeout < 100) timeout = 100;
            if (timeout > 5000) timeout = 5000;

            var expressions = Json.Arr(args, "expressions");
            var single = Json.Str(args, "expression");
            var list = new List<string>();
            if (expressions != null) foreach (var o in expressions) if (o != null) list.Add(Convert.ToString(o, CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(single)) list.Add(single);
            if (list.Count == 0) throw new BridgeException("INVALID_ARGUMENT", "需要 expressions 或 expression", null);

            var results = new List<object>();
            foreach (string expr in list)
            {
                var item = Json.New();
                item["expression"] = expr;
                try
                {
                    var e = s.Dte.Debugger.GetExpression(expr, false, timeout);
                    item["value"] = Truncate(Session.SafeString(() => e.Value), 2000);
                    item["type"] = Session.SafeString(() => e.Type);
                    item["isValid"] = Session.SafeString(() => e.IsValidValue ? "true" : "false") == "true";
                    item["error"] = item["isValid"].Equals(true) ? null : Truncate(Convert.ToString(item["value"], CultureInfo.InvariantCulture), 400);
                }
                catch (Exception ex)
                {
                    item["value"] = null;
                    item["type"] = null;
                    item["isValid"] = false;
                    item["error"] = ex.Message;
                }
                results.Add(item);
            }
            var map = Json.New();
            map["results"] = results;
            map["count"] = results.Count;
            return map;
        }

        public static IDictionary<string, object> Output(Ctx ctx, IDictionary<string, object> args)
        {
            var s = OpsVs.Require(ctx);
            string paneName = Json.Str(args, "pane", "Debug");
            int sinceOffset = Json.Int(args, "sinceOffset", 0);
            int maxBytes = Json.Int(args, "maxBytes", 60000);
            if (maxBytes < 1000) maxBytes = 1000;
            if (maxBytes > 512000) maxBytes = 512000;

            OutputWindowPane pane = null;
            var panes = s.Dte.ToolWindows.OutputWindow.OutputWindowPanes;
            for (int i = 0; i < panes.Count; i++)
            {
                var p = panes.Item(i + 1);
                if (string.Equals(p.Name, paneName, StringComparison.OrdinalIgnoreCase)) { pane = p; break; }
            }

            bool fallback = false;
            string foundName = pane == null ? null : pane.Name;
            if (pane == null)
            {
                // VS 的 Debug 面板是延迟创建的：断点处若还没有调试输出，它可能根本不存在。
                // 退到「常规/General」，并在结果里标明回退，绝不假装读到了 Debug 面板。
                string[] alternates = new string[] { "General", "常规", "Build", "生成" };
                foreach (string alt in alternates)
                {
                    for (int i = 0; i < panes.Count; i++)
                    {
                        var p = panes.Item(i + 1);
                        if (string.Equals(p.Name, alt, StringComparison.OrdinalIgnoreCase)) { pane = p; fallback = true; foundName = p.Name; break; }
                    }
                    if (pane != null) break;
                }
            }
            if (pane == null)
            {
                var paneNames = new List<string>();
                for (int i = 0; i < panes.Count; i++) paneNames.Add(panes.Item(i + 1).Name);
                throw new BridgeException("PANE_NOT_FOUND", "输出窗口没有名为 " + paneName + " 的面板", "可用面板：" + string.Join(", ", paneNames.ToArray()));
            }

            var doc = pane.TextDocument;
            int total = 0;
            try { total = doc.EndPoint.AbsoluteCharOffset; } catch (Exception) { }
            bool reset = false;
            if (sinceOffset > total) { sinceOffset = 0; reset = true; }

            // GetText(TextPoint) 在部分 VS 版本上抛 E_INVALIDARG；用 -1 表示「取到文档末尾」
            string text = Com.Retry(() => doc.StartPoint.CreateEditPoint().GetText(-1));
            if (text == null) text = string.Empty;

            int start = Math.Min(sinceOffset, text.Length);
            int available = text.Length - start;
            bool truncated = available > maxBytes;
            string slice = truncated ? text.Substring(text.Length - maxBytes) : text.Substring(start);
            int nextOffset = start + slice.Length;

            var map = Json.New();
            map["pane"] = foundName;
            map["requestedPane"] = paneName;
            map["fallback"] = fallback;
            map["text"] = slice;
            map["sinceOffset"] = sinceOffset;
            map["nextOffset"] = nextOffset;
            map["totalChars"] = text.Length;
            map["truncated"] = truncated;
            map["reset"] = reset;
            return map;
        }

        public static string Truncate(string value, int max)
        {
            if (string.IsNullOrEmpty(value)) return value;
            if (value.Length <= max) return value;
            return value.Substring(0, max) + "…(截断 " + (value.Length - max) + " 字符)";
        }
    }
}
