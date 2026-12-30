using System;
using System.Collections.Generic;
using System.Management;
using System.Runtime.InteropServices;

namespace PCQuickInspect.Services
{
    internal static class Wmi
    {
        public static List<ManagementBaseObject> Query(string query, string scope = @"root\cimv2", int timeoutSec = 15)
        {
            var list = new List<ManagementBaseObject>();
            try
            {
                var ms = new ManagementScope(scope);
                ms.Connect();
                var opts = new EnumerationOptions { Timeout = TimeSpan.FromSeconds(timeoutSec), ReturnImmediately = true, Rewindable = false };
                using (var searcher = new ManagementObjectSearcher(ms, new ObjectQuery(query), opts))
                {
                    foreach (var o in searcher.Get()) list.Add(o);
                }
            }
            catch { }
            return list;
        }

        public static T Get<T>(this ManagementBaseObject o, string prop, T def = default)
        {
            try
            {
                var v = o[prop];
                if (v == null) return def;
                if (v is T t) return t;
                return (T)Convert.ChangeType(v, typeof(T));
            }
            catch { return def; }
        }

        public static string Str(this ManagementBaseObject o, string prop)
        {
            try
            {
                var v = o[prop];
                return v?.ToString()?.Trim() ?? "";
            }
            catch { return ""; }
        }

        public static string FromUShortArray(object v)
        {
            if (v is ushort[] arr)
            {
                var chars = new List<char>();
                foreach (var c in arr) if (c != 0) chars.Add((char)c);
                return new string(chars.ToArray()).Trim();
            }
            return v?.ToString() ?? "";
        }

        public static DateTime? ParseCimDate(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try { return ManagementDateTimeConverter.ToDateTime(s); } catch { return null; }
        }
    }

    internal static class Native
    {
        [DllImport("kernel32.dll")]
        public static extern bool GetFirmwareType(out FirmwareType firmwareType);

        public enum FirmwareType { Unknown = 0, Bios = 1, Uefi = 2, Max = 3 }

        [DllImport("kernel32.dll")]
        public static extern bool IsProcessorFeaturePresent(uint feature);
        public const uint PF_VIRT_FIRMWARE_ENABLED = 21;
        public const uint PF_SECOND_LEVEL_ADDRESS_TRANSLATION = 20;

        [StructLayout(LayoutKind.Sequential)]
        public struct TPM_DEVICE_INFO
        {
            public uint structVersion;
            public uint tpmVersion;   // 1 = TPM 1.2, 2 = TPM 2.0
            public uint tpmInterfaceType;
            public uint tpmImpRevision;
        }

        [DllImport("tbs.dll")]
        public static extern uint Tbsi_GetDeviceInfo(uint size, ref TPM_DEVICE_INFO info);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        public class MEMORYSTATUSEX
        {
            public uint dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        [DllImport("kernel32.dll")]
        public static extern bool GetPhysicallyInstalledSystemMemory(out ulong totalMemoryInKilobytes);

        [DllImport("dwmapi.dll", PreserveSig = true)]
        public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        public static void EnableDarkTitleBar(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                int useDark = 1;
                // Win11 & Win10 20H1+ (attr 20); Win10 1903/1909 fallback (attr 19)
                if (DwmSetWindowAttribute(hwnd, 20, ref useDark, sizeof(int)) != 0)
                    DwmSetWindowAttribute(hwnd, 19, ref useDark, sizeof(int));
            }
            catch { }
        }
    }
}
