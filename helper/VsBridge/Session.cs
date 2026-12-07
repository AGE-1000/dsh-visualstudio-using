using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using EnvDTE;
using EnvDTE80;
using Thread = System.Threading.Thread;

namespace VsBridge
{
    public sealed class Session
    {
        public DTE2 Dte;
        public string DisplayName;
        public string ProgId;
        public int Pid;
        public string Version;
        public bool Ambiguous;
        public DateTime ConnectedAt = DateTime.UtcNow;

        public IDictionary<string, object> ToDict(bool withMode)
        {
            var map = Json.New();
            map["instanceId"] = DisplayName;
            map["progId"] = ProgId;
            map["pid"] = Pid;
            map["version"] = Version;
            map["versionName"] = Rot.VersionName(Version);
            map["ambiguous"] = Ambiguous;
            map["solution"] = SafeString(() => Dte.Solution != null && Dte.Solution.IsOpen ? Dte.Solution.FullName : null);
            if (withMode)
            {
                string mode = null;
                try { mode = ModeName(Dte.Debugger.CurrentMode); } catch (Exception) { }
                map["mode"] = mode;
            }
            return map;
        }

        public static string SafeString(Func<string> f)
        {
            try { return f(); } catch (Exception) { return null; }
        }

        public static string ModeName(dbgDebugMode mode)
        {
            switch (mode)
            {
                case dbgDebugMode.dbgDesignMode: return "design";
                case dbgDebugMode.dbgBreakMode: return "break";
                case dbgDebugMode.dbgRunMode: return "run";
                default: return "unknown";
            }
        }

        public static string ReasonName(dbgEventReason reason)
        {
            return reason.ToString().Replace("dbgEventReason", "").ToLowerInvariant();
        }

        public string CurrentLocation(out string lineSource)
        {
            lineSource = null;
            try
            {
                var last = Dte.Debugger.BreakpointLastHit as Breakpoint2;
                if (last != null && last.LocationType == dbgBreakpointLocationType.dbgBreakpointLocationTypeFile
                    && !string.IsNullOrEmpty(last.File) && last.FileLine > 0)
                {
                    lineSource = "breakpointLastHit";
                    return last.File + ":" + last.FileLine;
                }
            }
            catch (Exception) { }

            try
            {
                var doc = Dte.ActiveDocument;
                if (doc != null && !string.IsNullOrEmpty(doc.FullName))
                {
                    lineSource = "activeDocument";
                    var sel = doc.Selection as TextSelection;
                    if (sel == null) return null;
                    return doc.FullName + ":" + sel.ActivePoint.Line;
                }
            }
            catch (Exception) { }
            return null;
        }
    }

    /// <summary>COM 忙重试：VS 在忙时会返回 RPC_E_CALL_REJECTED / 服务器忙。</summary>
    public static class Com
    {
        public static T Retry<T>(Func<T> action, int attempts = 25, int delayMs = 120)
        {
            for (int i = 0; ; i++)
            {
                try { return action(); }
                catch (COMException ex)
                {
                    if (i >= attempts || !IsBusy(ex.HResult)) throw;
                    Thread.Sleep(delayMs);
                }
            }
        }

        public static void Retry(Action action, int attempts = 25, int delayMs = 120)
        {
            Retry<object>(() => { action(); return null; }, attempts, delayMs);
        }

        static bool IsBusy(int hresult)
        {
            // RPC_E_CALL_REJECTED, RPC_E_SERVERCALL_RETRYLATER, RPC_E_CALL_CANCELED
            return hresult == unchecked((int)0x80010001)
                || hresult == unchecked((int)0x8001010A)
                || hresult == unchecked((int)0x80010002);
        }

        public static BridgeException Map(Exception ex, string op)
        {
            var comex = ex as COMException;
            if (comex != null)
            {
                int hr = comex.HResult;
                if (hr == unchecked((int)0x80070005) || hr == unchecked((int)0x8001010E) || hr == unchecked((int)0x8001011B))
                    return new BridgeException("ELEVATION_MISMATCH", "访问 Visual Studio 被拒绝（0x" + hr.ToString("X8") + "）", "以与 VS 相同的权限级别运行 DSH（同为管理员或同为普通权限）");
                if (hr == unchecked((int)0x8001010A) || hr == unchecked((int)0x80010001))
                    return new BridgeException("VS_BUSY", "Visual Studio 正忙，未响应 " + op, "等 VS 完成当前操作（构建、加载解决方案）后重试");
                return new BridgeException("COM_ERROR", "COM 调用失败（" + op + "，0x" + hr.ToString("X8") + "）：" + ex.Message, null);
            }
            return new BridgeException("INTERNAL_ERROR", "内部错误（" + op + "）：" + ex.Message, null);
        }
    }
}
