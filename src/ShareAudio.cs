using System;
using System.Threading;
using System.Windows.Automation;

namespace DiscordLite
{
    /// <summary>
    /// Im Auswahlfenster zum Streamen ist der Ton immer ausgeschaltet, und WebView2 bietet dafür keine Einstellung.
    /// Deshalb wird der Schalter wie von Hand umgelegt, einmal pro Reiter. Wer ihn danach ausschaltet, behält recht.
    /// </summary>
    internal static class ShareAudio
    {
        private static int current; // Nummer der laufenden Auswahl, 0 = keine

        public static void Begin(IntPtr browserWindow)
        {
            int id = Interlocked.Increment(ref current);
            Thread t = new Thread(delegate() { try { Watch(browserWindow, id); } catch { } });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.MTA);
            t.Start();
        }

        public static void End() { Interlocked.Increment(ref current); }

        private static void Watch(IntPtr window, int id)
        {
            AutomationElement root = AutomationElement.FromHandle(window);
            string last = null;
            DateTime end = DateTime.UtcNow.AddMinutes(5);
            while (Volatile.Read(ref current) == id && DateTime.UtcNow < end)
            {
                try
                {
                    // Jedes Mal neu suchen: beim Reiterwechsel verschwindet der alte Schalter, ohne ungültig zu werden
                    AutomationElement found = FindSwitch(root, 0);
                    if (found != null)
                    {
                        string name = found.Current.Name; // jeder Reiter hat seinen eigenen Schalter
                        if (name != last)
                        {
                            TogglePattern p = (TogglePattern)found.GetCurrentPattern(TogglePattern.Pattern);
                            if (p.Current.ToggleState == ToggleState.Off) p.Toggle();
                            last = name;
                        }
                    }
                }
                catch { } // Reiter wechselt gerade oder Fenster zu
                Thread.Sleep(300);
            }
        }

        private static AutomationElement FindSwitch(AutomationElement parent, int depth)
        {
            if (depth > 25) return null;
            TreeWalker walker = TreeWalker.ControlViewWalker;
            for (AutomationElement e = walker.GetFirstChild(parent); e != null; e = walker.GetNextSibling(e))
            {
                // Die Discord-Seite selbst auslassen: sie ist riesig und hat hier nichts zu suchen
                if (e.Current.ControlType == ControlType.Document || e.Current.ClassName == "Chrome_RenderWidgetHostHWND") continue;
                object p;
                if (e.Current.ClassName.Contains("Toggle") && e.TryGetCurrentPattern(TogglePattern.Pattern, out p)) return e;
                AutomationElement inner = FindSwitch(e, depth + 1);
                if (inner != null) return inner;
            }
            return null;
        }
    }
}
