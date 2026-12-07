using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using EnvDTE80;

namespace VsBridge
{
    public sealed class RotEntry
    {
        public string DisplayName;
        public string ProgId;
        public int Pid;
        public string Version;
        public string VersionName;
    }

    /// <summary>ROT 枚举：多实例时唯一可靠的入口，GetActiveObject 只作兜底。</summary>
    public static class Rot
    {
        [DllImport("ole32.dll")]
        static extern int CreateBindCtx(int reserved, out IBindCtx ppbc);

        [DllImport("ole32.dll")]
        static extern int GetRunningObjectTable(int reserved, out IRunningObjectTable prot);

        const string DtePrefix = "!VisualStudio.DTE.";

        public static List<RotEntry> List()
        {
            var result = new List<RotEntry>();
            IRunningObjectTable table;
            int hr = GetRunningObjectTable(0, out table);
            if (hr != 0) throw new BridgeException("ROT_UNAVAILABLE", "无法访问运行对象表 (0x" + hr.ToString("X8") + ")", "确认 DSH 与 Visual Studio 在同一个登录会话中运行");
            IBindCtx ctx;
            hr = CreateBindCtx(0, out ctx);
            if (hr != 0) throw new BridgeException("ROT_UNAVAILABLE", "CreateBindCtx 失败 (0x" + hr.ToString("X8") + ")", null);

            IEnumMoniker enumMoniker;
            table.EnumRunning(out enumMoniker);
            enumMoniker.Reset();
            var buffer = new IMoniker[1];
            while (enumMoniker.Next(1, buffer, IntPtr.Zero) == 0)
            {
                IMoniker moniker = buffer[0];
                if (moniker == null) continue;
                string name = null;
                try { moniker.GetDisplayName(ctx, null, out name); }
                catch (COMException) { continue; }
                if (string.IsNullOrEmpty(name) || !name.StartsWith(DtePrefix, StringComparison.Ordinal)) continue;

                var entry = new RotEntry();
                entry.DisplayName = name;
                string body = name.Substring(1); // 去掉前导 '!'
                int colon = body.LastIndexOf(':');
                if (colon > 0)
                {
                    entry.ProgId = body.Substring(0, colon);
                    int pid;
                    int.TryParse(body.Substring(colon + 1), out pid);
                    entry.Pid = pid;
                }
                else entry.ProgId = body;

                string ver = entry.ProgId.Substring("VisualStudio.DTE.".Length);
                int us = ver.IndexOf('_');
                if (us > 0) ver = ver.Substring(0, us);
                entry.Version = ver;
                entry.VersionName = VersionName(ver);
                result.Add(entry);
            }
            result.Sort((a, b) => string.CompareOrdinal(b.Version, a.Version));
            return result;
        }

        public static string VersionName(string ver)
        {
            switch (ver)
            {
                case "18.0": return "2026";
                case "17.0": return "2022";
                case "16.0": return "2019";
                case "15.0": return "2017";
                case "14.0": return "2015";
                case "12.0": return "2013";
                case "11.0": return "2012";
                case "10.0": return "2010";
                default: return "未知";
            }
        }

        /// <summary>
        /// 用枚举到的 IMoniker 直接 ROT.GetObject 绑定。
        /// 不能走 Marshal.BindToMoniker(displayName)：实测对 "!VisualStudio.DTE.17.0:pid" 返回 MK_E_SYNTAX。
        /// </summary>
        public static DTE2 Bind(string displayName)
        {
            IRunningObjectTable table;
            int hr = GetRunningObjectTable(0, out table);
            if (hr != 0) throw new BridgeException("ROT_UNAVAILABLE", "无法访问运行对象表 (0x" + hr.ToString("X8") + ")", null);
            IBindCtx ctx;
            hr = CreateBindCtx(0, out ctx);
            if (hr != 0) throw new BridgeException("ROT_UNAVAILABLE", "CreateBindCtx 失败 (0x" + hr.ToString("X8") + ")", null);

            IEnumMoniker enumMoniker;
            table.EnumRunning(out enumMoniker);
            enumMoniker.Reset();
            var buffer = new IMoniker[1];
            while (enumMoniker.Next(1, buffer, IntPtr.Zero) == 0)
            {
                IMoniker moniker = buffer[0];
                if (moniker == null) continue;
                string name = null;
                try { moniker.GetDisplayName(ctx, null, out name); }
                catch (COMException) { continue; }
                if (!string.Equals(name, displayName, StringComparison.OrdinalIgnoreCase)) continue;

                object com = null;
                try { table.GetObject(moniker, out com); }
                catch (Exception ex)
                {
                    throw new BridgeException("VS_BIND_FAILED", "ROT.GetObject 失败（" + displayName + "）：" + ex.Message, "确认 VS 未处于模态对话框状态；必要时重新启动 VS");
                }
                var dte = com as DTE2;
                if (dte == null) throw new BridgeException("VS_BIND_FAILED", "绑定结果不是 DTE2：" + displayName, null);
                return dte;
            }

            // 兜底：按 ProgID 取活动对象（多实例时结果不确定）
            try
            {
                int colon = displayName.LastIndexOf(':');
                string progId = colon > 0 ? displayName.Substring(1, colon - 1) : displayName.TrimStart('!');
                object com = Marshal.GetActiveObject(progId);
                var dte = com as DTE2;
                if (dte != null) return dte;
            }
            catch (Exception) { }

            throw new BridgeException("INSTANCE_NOT_FOUND", "ROT 中找不到实例：" + displayName, "实例可能已关闭；重新调用 vs_status");
        }

        /// <summary>GetActiveObject 兜底：多实例时结果不确定，调用方必须标注 ambiguous。</summary>
        public static DTE2 Active(int versionMajor)
        {
            string progId = "VisualStudio.DTE." + versionMajor + ".0";
            try
            {
                object com = Marshal.GetActiveObject(progId);
                return com as DTE2;
            }
            catch (Exception ex)
            {
                throw new BridgeException("VS_NOT_RUNNING", "没有正在运行的 Visual Studio 实例（" + progId + "）：" + ex.Message, "先启动 VS，或调用 vs_connect 并传 launch:true");
            }
        }
    }
}
