using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DiscordLite
{
    internal static class Native
    {
        public const int WM_NCCALCSIZE = 0x83, WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1,
            WM_NCLBUTTONUP = 0xA2, WM_NCLBUTTONDBLCLK = 0xA3, WM_NCMOUSELEAVE = 0x2A2, WM_HOTKEY = 0x312;
        public const int HTTRANSPARENT = -1, HTCLIENT = 1, HTCAPTION = 2, HTMAXBUTTON = 9, HTTOP = 12, HTTOPLEFT = 13, HTTOPRIGHT = 14;
        public const uint MOD_CONTROL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct TRACKMOUSEEVENT { public int cbSize; public uint dwFlags; public IntPtr hwndTrack; public uint dwHoverTime; }

        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        [DllImport("user32.dll")] public static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT e);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr hIcon);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterWindowMessage(string name);
        [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr hWnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] public static extern bool AllowSetForegroundWindow(int pid);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr hWnd, int attr, ref int value, int size);

        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] public static extern int SetWindowTheme(IntPtr hWnd, string app, string ids);

        public static int ResizeBorder { get { return GetSystemMetrics(33) + GetSystemMetrics(92); } }

        // ---------- Anzahl ungelesener Erwähnungen auf dem Taskleistensymbol ----------
        [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList3
        {
            void HrInit(); void AddTab(IntPtr h); void DeleteTab(IntPtr h); void ActivateTab(IntPtr h); void SetActiveAlt(IntPtr h);
            void MarkFullscreenWindow(IntPtr h, bool f);
            void SetProgressValue(IntPtr h, ulong a, ulong b); void SetProgressState(IntPtr h, int s);
            void RegisterTab(IntPtr a, IntPtr b); void UnregisterTab(IntPtr a); void SetTabOrder(IntPtr a, IntPtr b); void SetTabActive(IntPtr a, IntPtr b, uint c);
            void ThumbBarAddButtons(IntPtr h, uint n, IntPtr b); void ThumbBarUpdateButtons(IntPtr h, uint n, IntPtr b); void ThumbBarSetImageList(IntPtr h, IntPtr l);
            void SetOverlayIcon(IntPtr h, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string text);
        }

        [ComImport, Guid("56fdf344-fd6d-11d0-958a-006097c9a090")]
        private class TaskbarList { }

        private static ITaskbarList3 taskbar;

        public static void SetOverlayIcon(IntPtr hWnd, IntPtr icon, string text)
        {
            try
            {
                if (taskbar == null) { taskbar = (ITaskbarList3)new TaskbarList(); taskbar.HrInit(); }
                taskbar.SetOverlayIcon(hWnd, icon, text);
            }
            catch { }
        }

        // ---------- Mit Windows starten ----------
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
#if TEST
        private const string RunName = "DiscordLite.Test";
#else
        private const string RunName = "DiscordLite";
#endif
        private static string RunCommand { get { return "\"" + System.Windows.Forms.Application.ExecutablePath + "\" --tray"; } }

        public static bool Autostart
        {
            get
            {
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey))
                        return k != null && string.Equals(k.GetValue(RunName) as string, RunCommand, StringComparison.OrdinalIgnoreCase);
                }
                catch { return false; }
            }
            set
            {
                try
                {
                    using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey))
                        if (value) k.SetValue(RunName, RunCommand); else k.DeleteValue(RunName, false);
                }
                catch { }
            }
        }

        // ---------- Laufende Programme für die Spielerkennung: nur Name, Pfad, Startzeit, kein Zugriff auf den Speicher ----------
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool QueryFullProcessImageNameW(IntPtr h, uint flags, System.Text.StringBuilder path, ref uint size);
        [DllImport("kernel32.dll")] private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
        [DllImport("ntdll.dll")] private static extern int NtQueryInformationProcess(IntPtr h, int info, IntPtr buffer, int size, out int needed);

        public static List<KeyValuePair<uint, string>> Processes()
        {
            List<KeyValuePair<uint, string>> result = new List<KeyValuePair<uint, string>>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == new IntPtr(-1)) return result;
            try
            {
                PROCESSENTRY32 e = new PROCESSENTRY32();
                e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    result.Add(new KeyValuePair<uint, string>(e.th32ProcessID, e.szExeFile.ToLowerInvariant()));
            }
            finally { CloseHandle(snap); }
            return result;
        }

        public static string ProcessPath(uint pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                System.Text.StringBuilder s = new System.Text.StringBuilder(1024);
                uint size = 1024;
                return QueryFullProcessImageNameW(h, 0, s, ref size) ? s.ToString() : null;
            }
            finally { CloseHandle(h); }
        }

        public static long StartTimeMs(uint pid)
        {
            DateTime start = DateTime.UtcNow;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h != IntPtr.Zero)
            {
                long created, exited, kernel, user;
                if (GetProcessTimes(h, out created, out exited, out kernel, out user)) start = DateTime.FromFileTimeUtc(created);
                CloseHandle(h);
            }
            return (long)(start - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        /// <summary>Nur für Spiele wie Minecraft, die Discord an den Startargumenten erkennt.</summary>
        public static string CommandLine(uint pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid), buffer = IntPtr.Zero;
            if (h == IntPtr.Zero) return null;
            try
            {
                int size;
                NtQueryInformationProcess(h, 60, IntPtr.Zero, 0, out size);
                if (size <= 0 || size > 1 << 20) return null;
                buffer = Marshal.AllocHGlobal(size);
                if (NtQueryInformationProcess(h, 60, buffer, size, out size) != 0) return null;
                int bytes = (ushort)Marshal.ReadInt16(buffer);
                IntPtr text = Marshal.ReadIntPtr(buffer, IntPtr.Size);
                return text == IntPtr.Zero ? null : Marshal.PtrToStringUni(text, bytes / 2);
            }
            finally { if (buffer != IntPtr.Zero) Marshal.FreeHGlobal(buffer); CloseHandle(h); }
        }

        // ---------- Speicher des eigenen Prozessbaums ----------
        [StructLayout(LayoutKind.Sequential)]
        private struct MEMORY_COUNTERS
        {
            public uint cb, PageFaultCount;
            public UIntPtr PeakWorkingSet, WorkingSet, QuotaPeakPaged, QuotaPaged, QuotaPeakNonPaged, QuotaNonPaged,
                Pagefile, PeakPagefile, PrivateUsage, PrivateWorkingSet;
            public ulong SharedCommit;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct PROCESSENTRY32
        {
            public uint dwSize, cntUsage, th32ProcessID;
            public IntPtr th32DefaultHeapID;
            public uint th32ModuleID, cntThreads, th32ParentProcessID;
            public int pcPriClassBase;
            public uint dwFlags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
        }

        [DllImport("kernel32.dll")] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32FirstW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32NextW(IntPtr snap, ref PROCESSENTRY32 e);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll")] private static extern bool K32GetProcessMemoryInfo(IntPtr h, out MEMORY_COUNTERS c, uint size);
        [DllImport("kernel32.dll")] private static extern bool K32EmptyWorkingSet(IntPtr h);

        private static List<uint> OwnProcesses()
        {
            uint self = (uint)Process.GetCurrentProcess().Id;
            List<uint> result = new List<uint>();
            result.Add(self);
            List<KeyValuePair<uint, uint>> webviews = new List<KeyValuePair<uint, uint>>();
            IntPtr snap = CreateToolhelp32Snapshot(2, 0);
            if (snap == new IntPtr(-1)) return result;
            try
            {
                PROCESSENTRY32 e = new PROCESSENTRY32();
                e.dwSize = (uint)Marshal.SizeOf(typeof(PROCESSENTRY32));
                for (bool ok = Process32FirstW(snap, ref e); ok; ok = Process32NextW(snap, ref e))
                    if (string.Equals(e.szExeFile, "msedgewebview2.exe", StringComparison.OrdinalIgnoreCase))
                        webviews.Add(new KeyValuePair<uint, uint>(e.th32ProcessID, e.th32ParentProcessID));
            }
            finally { CloseHandle(snap); }

            for (int i = 0; i < result.Count; i++)
                foreach (KeyValuePair<uint, uint> p in webviews)
                    if (p.Value == result[i] && !result.Contains(p.Key)) result.Add(p.Key);
            return result;
        }

        /// <summary>physical = wie im Task-Manager, committed = insgesamt angefordert (auch Ausgelagertes).</summary>
        public static void MeasureMemory(out long physical, out long committed)
        {
            physical = 0; committed = 0;
            uint size = (uint)Marshal.SizeOf(typeof(MEMORY_COUNTERS));
            foreach (uint pid in OwnProcesses())
            {
                IntPtr h = OpenProcess(0x1000, false, pid);
                if (h == IntPtr.Zero) continue;
                try
                {
                    MEMORY_COUNTERS c;
                    if (K32GetProcessMemoryInfo(h, out c, size))
                    {
                        physical += (long)c.PrivateWorkingSet.ToUInt64();
                        committed += (long)c.PrivateUsage.ToUInt64();
                    }
                    else if (K32GetProcessMemoryInfo(h, out c, size - 16)) // vor Windows 11 22H2
                    {
                        physical += (long)c.WorkingSet.ToUInt64();
                        committed += (long)c.PrivateUsage.ToUInt64();
                    }
                }
                finally { CloseHandle(h); }
            }
        }

        public static void TrimMemory()
        {
            foreach (uint pid in OwnProcesses())
            {
                IntPtr h = OpenProcess(0x1100, false, pid);
                if (h == IntPtr.Zero) continue;
                K32EmptyWorkingSet(h);
                CloseHandle(h);
            }
        }
    }
}
