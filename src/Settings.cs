using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;

namespace DiscordLite
{
    internal class Settings
    {
        public string Mode = "server";
        public Rectangle Bounds = Rectangle.Empty;
        public bool Maximized = false;
        public bool TopMost = false;
        public bool Hotkeys = true;
        public bool CloseToTray = true;
        public bool RamGuard = true;
        public bool HardwareAcceleration = false;
        public bool Vencord = true;
        public bool Sleep = false;
        public bool ShowGame = true;
        public double Zoom = 1.0;

        private readonly string path;

        public Settings(string file)
        {
            path = file;
            Dictionary<string, string> v = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (string line in File.ReadAllLines(path))
                {
                    int eq = line.IndexOf('=');
                    if (eq > 0) v[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim();
                }
            }
            catch { }

            string s;
            if (v.TryGetValue("Mode", out s) && (s == "call" || s == "server" || s == "all")) Mode = s;
            if (v.TryGetValue("Bounds", out s))
            {
                string[] p = s.Split(',');
                int x, y, w, h;
                if (p.Length == 4 && int.TryParse(p[0], out x) && int.TryParse(p[1], out y) && int.TryParse(p[2], out w) && int.TryParse(p[3], out h))
                    Bounds = new Rectangle(x, y, w, h);
            }
            double z;
            if (v.TryGetValue("Zoom", out s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out z) && z >= 0.3 && z <= 3) Zoom = z;
            ReadBool(v, "Maximized", ref Maximized);
            ReadBool(v, "TopMost", ref TopMost);
            ReadBool(v, "Hotkeys", ref Hotkeys);
            ReadBool(v, "CloseToTray", ref CloseToTray);
            ReadBool(v, "RamGuard", ref RamGuard);
            ReadBool(v, "Vencord", ref Vencord);
            ReadBool(v, "Sleep", ref Sleep);
            ReadBool(v, "ShowGame", ref ShowGame);
            ReadBool(v, "HardwareAcceleration", ref HardwareAcceleration);
        }

        private static void ReadBool(Dictionary<string, string> v, string key, ref bool target)
        {
            string s; bool b;
            if (v.TryGetValue(key, out s) && bool.TryParse(s, out b)) target = b;
        }

        public void Save()
        {
            try
            {
                File.WriteAllLines(path, new string[]
                {
                    "Mode=" + Mode,
                    "Bounds=" + Bounds.X + "," + Bounds.Y + "," + Bounds.Width + "," + Bounds.Height,
                    "Maximized=" + Maximized,
                    "TopMost=" + TopMost,
                    "Hotkeys=" + Hotkeys,
                    "CloseToTray=" + CloseToTray,
                    "RamGuard=" + RamGuard,
                    "Vencord=" + Vencord,
                    "Sleep=" + Sleep,
                    "ShowGame=" + ShowGame,
                    "HardwareAcceleration=" + HardwareAcceleration,
                    "Zoom=" + Zoom.ToString("0.###", CultureInfo.InvariantCulture)
                });
            }
            catch { }
        }
    }
}
