using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace VsBridge
{
    public sealed class BridgeException : Exception
    {
        public readonly string Code;
        public readonly string Hint;

        public BridgeException(string code, string message, string hint) : base(message)
        {
            Code = code;
            Hint = hint;
        }
    }

    /// <summary>stdout 只允许出协议帧；所有帧由同一个锁串行写出。</summary>
    public static class Wire
    {
        static readonly object Gate = new object();
        static readonly TextWriter Out = Console.Out;

        public static void Ok(object id, object data, IList<string> warnings)
        {
            var frame = Json.New();
            frame["id"] = id;
            frame["ok"] = true;
            frame["data"] = data ?? Json.New();
            if (warnings != null && warnings.Count > 0) frame["warnings"] = warnings;
            Write(frame);
        }

        public static void Error(object id, string code, string message, string hint)
        {
            var err = Json.New();
            err["code"] = code;
            err["message"] = message ?? string.Empty;
            if (!string.IsNullOrEmpty(hint)) err["hint"] = hint;
            var frame = Json.New();
            frame["id"] = id;
            frame["ok"] = false;
            frame["error"] = err;
            Write(frame);
        }

        public static void Event(string name, object data)
        {
            var frame = Json.New();
            frame["event"] = name;
            frame["data"] = data ?? Json.New();
            Write(frame);
        }

        static void Write(IDictionary<string, object> frame)
        {
            string line = null;
            try { line = Json.Write(frame); } catch (Exception) { return; }
            lock (Gate)
            {
                Out.WriteLine(line);
                Out.Flush();
            }
        }
    }
}
