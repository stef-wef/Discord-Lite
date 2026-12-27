using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Discord Lite")]
[assembly: AssemblyProduct("Discord Lite")]
[assembly: AssemblyVersion("2.4.0.0")]

namespace DiscordLite
{
    internal static class Program
    {
#if TEST
        private const string InstanceName = "DiscordLite.Test";
#else
        private const string InstanceName = "DiscordLite.App";
#endif

        [STAThread]
        private static void Main(string[] args)
        {
            int after = Array.IndexOf(args, "--nach-update");
            if (after >= 0 && after + 1 < args.Length) WaitForExit(args[after + 1]);
            int showMessage = Native.RegisterWindowMessage(InstanceName + ".Show");
            bool first;
            using (Mutex mutex = new Mutex(true, InstanceName, out first))
            {
                if (!first)
                {
                    // Läuft schon: vorhandenes Fenster nach vorne holen statt doppelt RAM zu belegen
                    Native.AllowSetForegroundWindow(-1);
                    Native.PostMessage(new IntPtr(0xFFFF), showMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
#if !TEST
                if (!CloseOldVersion()) return;
#endif
                Updater.DeleteOldFiles();
                Application.Run(new MainForm(showMessage, Array.IndexOf(args, "--tray") >= 0));
            }
        }

        /// <summary>Nach einem Update: warten, bis die alte Version ganz beendet ist.</summary>
        private static void WaitForExit(string id)
        {
            int pid;
            if (!int.TryParse(id, out pid)) return;
            try { using (Process p = Process.GetProcessById(pid)) p.WaitForExit(20000); } catch { } // schon beendet
        }

#if !TEST
        /// <summary>Version 1 kennt den Doppelstart-Schutz nicht und würde den Datenordner blockieren.</summary>
        private static bool CloseOldVersion()
        {
            foreach (Process p in Process.GetProcessesByName("DiscordLite"))
            {
                using (p)
                {
                    if (p.Id == Process.GetCurrentProcess().Id) continue;
                    if (MessageBox.Show("Die alte Version von Discord Lite läuft noch im Hintergrund.\n\nJetzt beenden und die neue Version starten? Ein laufender Call wird dabei getrennt.",
                        "Discord Lite", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return false;
                    try { p.Kill(); p.WaitForExit(5000); } catch { }
                }
            }
            return true;
        }
#endif
    }
}
