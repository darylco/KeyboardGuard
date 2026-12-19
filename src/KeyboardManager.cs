using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

namespace KeyboardGuard
{
    class KbDevice
    {
        public string Id = "";
        public string Name = "";
        public int ErrorCode;            // 当前运行状态（22 = 已禁用）
        public bool ConfigDisabled;      // 系统里保存的设置：是否禁用（重启后的状态）
        public bool ConfigKnown;

        public bool IsOk { get { return ErrorCode == 0; } }
        public bool IsDisabled { get { return ErrorCode == 22; } }   // CM_PROB_DISABLED

        /// <summary>目标状态：系统里保存的是"禁用"</summary>
        public bool TargetDisabled { get { return ConfigKnown ? ConfigDisabled : IsDisabled; } }

        /// <summary>已写入系统，但要重启才生效</summary>
        public bool PendingDisable { get { return TargetDisabled && !IsDisabled; } }
        public bool PendingEnable { get { return !TargetDisabled && IsDisabled; } }
        public bool IsPending { get { return PendingDisable || PendingEnable; } }
    }

    class ChangeResult
    {
        public bool Success;
        public bool RebootRequired;
        public string Method = "";
        public string Output = "";
    }

    /// <summary>
    /// 和设备管理器「禁用设备」一样的系统接口（SetupAPI + DICS_FLAG_GLOBAL），
    /// 禁用状态会永久保存，设备暂时停不下来时重启后生效。
    /// </summary>
    static class SetupApi
    {
        const int DIF_PROPERTYCHANGE = 0x12;
        const int DICS_ENABLE = 1;
        const int DICS_DISABLE = 2;
        const int DICS_FLAG_GLOBAL = 1;
        const int DICS_FLAG_CONFIGSPECIFIC = 2;
        const int DI_NEEDRESTART = 0x80;
        const int DI_NEEDREBOOT = 0x100;
        const int SPDRP_CONFIGFLAGS = 0x0A;
        const uint CONFIGFLAG_DISABLED = 0x1;
        static readonly IntPtr INVALID_HANDLE = new IntPtr(-1);

        [StructLayout(LayoutKind.Sequential)]
        struct SP_DEVINFO_DATA
        {
            public int cbSize;
            public Guid ClassGuid;
            public int DevInst;
            public IntPtr Reserved;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SP_CLASSINSTALL_HEADER
        {
            public int cbSize;
            public int InstallFunction;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct SP_PROPCHANGE_PARAMS
        {
            public SP_CLASSINSTALL_HEADER ClassInstallHeader;
            public int StateChange;
            public int Scope;
            public int HwProfile;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct SP_DEVINSTALL_PARAMS
        {
            public int cbSize;
            public int Flags;
            public int FlagsEx;
            public IntPtr hwndParent;
            public IntPtr InstallMsgHandler;
            public IntPtr InstallMsgHandlerContext;
            public IntPtr FileQueue;
            public IntPtr ClassInstallReserved;
            public int Reserved;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string DriverPath;
        }

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern IntPtr SetupDiCreateDeviceInfoList(IntPtr classGuid, IntPtr hwndParent);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiOpenDeviceInfo(IntPtr set, string instanceId, IntPtr hwndParent, int flags, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiSetClassInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_PROPCHANGE_PARAMS p, int size);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiCallClassInstaller(int installFunction, IntPtr set, ref SP_DEVINFO_DATA data);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceInstallParams(IntPtr set, ref SP_DEVINFO_DATA data, ref SP_DEVINSTALL_PARAMS p);

        [DllImport("setupapi.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool SetupDiGetDeviceRegistryProperty(IntPtr set, ref SP_DEVINFO_DATA data, int property,
            out int regType, out uint buffer, int bufferSize, out int requiredSize);

        [DllImport("setupapi.dll", SetLastError = true)]
        static extern bool SetupDiDestroyDeviceInfoList(IntPtr set);

        static IntPtr Open(string id, ref SP_DEVINFO_DATA dev)
        {
            IntPtr set = SetupDiCreateDeviceInfoList(IntPtr.Zero, IntPtr.Zero);
            if (set == INVALID_HANDLE) throw new Win32Exception(Marshal.GetLastWin32Error());
            dev.cbSize = Marshal.SizeOf(typeof(SP_DEVINFO_DATA));
            if (!SetupDiOpenDeviceInfo(set, id, IntPtr.Zero, 0, ref dev))
            {
                int err = Marshal.GetLastWin32Error();
                SetupDiDestroyDeviceInfoList(set);
                throw new Win32Exception(err);
            }
            return set;
        }

        /// <summary>读系统里保存的禁用标志（CONFIGFLAG_DISABLED）。读不到返回 null。</summary>
        public static bool? ReadConfigDisabled(string id)
        {
            SP_DEVINFO_DATA dev = new SP_DEVINFO_DATA();
            IntPtr set;
            try { set = Open(id, ref dev); } catch { return null; }
            try
            {
                int type, req;
                uint flags;
                if (!SetupDiGetDeviceRegistryProperty(set, ref dev, SPDRP_CONFIGFLAGS, out type, out flags, 4, out req))
                    return false;   // 没有这个值 = 没有设置禁用
                return (flags & CONFIGFLAG_DISABLED) != 0;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        static void CallPropertyChange(IntPtr set, ref SP_DEVINFO_DATA dev, int state, int scope)
        {
            SP_PROPCHANGE_PARAMS p = new SP_PROPCHANGE_PARAMS();
            p.ClassInstallHeader.cbSize = Marshal.SizeOf(typeof(SP_CLASSINSTALL_HEADER));
            p.ClassInstallHeader.InstallFunction = DIF_PROPERTYCHANGE;
            p.StateChange = state;
            p.Scope = scope;
            p.HwProfile = 0;
            if (!SetupDiSetClassInstallParams(set, ref dev, ref p, Marshal.SizeOf(typeof(SP_PROPCHANGE_PARAMS))))
                throw new Win32Exception(Marshal.GetLastWin32Error());
            if (!SetupDiCallClassInstaller(DIF_PROPERTYCHANGE, set, ref dev))
                throw new Win32Exception(Marshal.GetLastWin32Error());
        }

        /// <summary>返回 true 表示系统提示需要重启</summary>
        public static bool SetEnabled(string id, bool enable)
        {
            SP_DEVINFO_DATA dev = new SP_DEVINFO_DATA();
            IntPtr set = Open(id, ref dev);
            try
            {
                if (enable)
                {
                    CallPropertyChange(set, ref dev, DICS_ENABLE, DICS_FLAG_GLOBAL);
                    try { CallPropertyChange(set, ref dev, DICS_ENABLE, DICS_FLAG_CONFIGSPECIFIC); } catch { }
                }
                else
                {
                    CallPropertyChange(set, ref dev, DICS_DISABLE, DICS_FLAG_GLOBAL);
                }

                SP_DEVINSTALL_PARAMS ip = new SP_DEVINSTALL_PARAMS();
                ip.cbSize = Marshal.SizeOf(typeof(SP_DEVINSTALL_PARAMS));
                if (SetupDiGetDeviceInstallParams(set, ref dev, ref ip))
                    return (ip.Flags & (DI_NEEDREBOOT | DI_NEEDRESTART)) != 0;
                return false;
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }
    }

    static class KeyboardManager
    {
        const string KeyboardClassGuid = "{4d36e96b-e325-11ce-bfc1-08002be10318}";

        public static List<KbDevice> GetKeyboards()
        {
            List<KbDevice> list = new List<KbDevice>();
            try
            {
                string q = "SELECT DeviceID, Name, ConfigManagerErrorCode FROM Win32_PnPEntity WHERE ClassGuid = '" + KeyboardClassGuid + "'";
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(q))
                using (ManagementObjectCollection col = s.Get())
                {
                    foreach (ManagementObject o in col)
                    {
                        KbDevice d = new KbDevice();
                        d.Id = Convert.ToString(o["DeviceID"]);
                        d.Name = Convert.ToString(o["Name"]);
                        object ec = o["ConfigManagerErrorCode"];
                        d.ErrorCode = ec == null ? 0 : Convert.ToInt32(ec);
                        if (string.IsNullOrEmpty(d.Name)) d.Name = d.Id;
                        bool? cd = SetupApi.ReadConfigDisabled(d.Id);
                        d.ConfigKnown = cd.HasValue;
                        d.ConfigDisabled = cd.HasValue && cd.Value;
                        list.Add(d);
                        o.Dispose();
                    }
                }
            }
            catch (Exception ex)
            {
                AppConfig.Log("枚举键盘失败：" + ex.Message);
            }
            return list;
        }

        public static KbDevice Find(IEnumerable<KbDevice> list, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return list.FirstOrDefault(d => string.Equals(d.Id, id, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>笔记本内置键盘一般是 ACPI\ 开头的 PS/2 键盘</summary>
        public static bool LooksInternal(KbDevice d)
        {
            return d.Id.StartsWith("ACPI\\", StringComparison.OrdinalIgnoreCase)
                || d.Name.IndexOf("PS/2", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>USB / 蓝牙 键盘</summary>
        public static bool LooksExternal(KbDevice d)
        {
            string id = d.Id.ToUpperInvariant();
            return id.StartsWith("HID\\VID_")
                || id.StartsWith("HID\\{00001124")      // 经典蓝牙 HID
                || id.StartsWith("HID\\{00001812")      // 低功耗蓝牙 HID
                || id.StartsWith("USB\\")
                || id.StartsWith("BTHENUM\\")
                || id.StartsWith("BTHLEDEVICE\\");
        }

        public static int WindowsBuild()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int b;
                    if (k != null && int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out b)) return b;
                }
            }
            catch { }
            return Environment.OSVersion.Version.Build;
        }

        static string SystemTool(string exe)
        {
            string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string p = Path.Combine(win, "Sysnative", exe);
            if (File.Exists(p)) return p;
            return Path.Combine(win, "System32", exe);
        }

        /// <summary>
        /// 先用 SetupAPI（和设备管理器一样，永久保存）；失败才退回 pnputil。
        /// 最后以系统里实际保存的状态为准来判断成功与否。
        /// </summary>
        public static ChangeResult SetEnabled(string id, bool enable)
        {
            ChangeResult r = new ChangeResult();
            try
            {
                SetupApi.SetEnabled(id, enable);
                r.Method = "SetupAPI";
            }
            catch (Exception ex)
            {
                r.Output = "SetupAPI 失败：" + ex.Message;
                try
                {
                    string output;
                    int code = Proc.Run(SystemTool("pnputil.exe"), (enable ? "/enable-device " : "/disable-device ") + Proc.Quote(id), out output);
                    r.Method = "pnputil";
                    r.Output += "\r\npnputil（退出码 " + code + "）：" + output;
                }
                catch (Exception ex2)
                {
                    r.Output += "\r\npnputil 失败：" + ex2.Message;
                }
            }

            Thread.Sleep(800);
            KbDevice d = Find(GetKeyboards(), id);
            if (d == null)
            {
                r.Success = false;
                r.Output += "\r\n操作后找不到这个设备。";
                return r;
            }
            // 以"系统里保存的设置"为准
            r.Success = d.TargetDisabled == !enable;
            r.RebootRequired = r.Success && d.IsPending;
            if (!r.Success)
                r.Output += "\r\n系统里没有保存成功（当前保存的是：" + (d.TargetDisabled ? "禁用" : "启用") + "）。";
            return r;
        }
    }
}
