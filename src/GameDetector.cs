using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading.Tasks;
using System.Xml;

namespace DiscordLite
{
    internal class Game
    {
        public string Id, Name;
        public uint Pid;
        public long StartMs;
    }

    /// <summary>
    /// Erkennt laufende Spiele anhand von Discords öffentlicher Spieleliste. Im Speicher bleiben nur die Treffer zu
    /// laufenden Programmen, die Liste selbst liegt als kleiner Auszug auf der Platte.
    /// </summary>
    internal class GameDetector
    {
        private const string ListUrl = "https://discord.com/api/v9/applications/detectable";

        private class Entry { public string Path, Id, Name, Arguments; }

        private readonly string file;
        private readonly Dictionary<string, List<Entry>> known = new Dictionary<string, List<Entry>>();
        private DateTime nextDownload = DateTime.MinValue;

        public GameDetector(string file) { this.file = file; }

        /// <summary>Das zuletzt gestartete Spiel oder null. Läuft im Hintergrund, nie zweimal gleichzeitig aufrufen.</summary>
        public Task<Game> FindAsync() { return Task.Run(new Func<Game>(Find)); }

        private Game Find()
        {
            UpdateList();
            if (!File.Exists(file)) return null;

            List<KeyValuePair<uint, string>> processes = Native.Processes();
            HashSet<string> unknown = new HashSet<string>(), running = new HashSet<string>();
            foreach (KeyValuePair<uint, string> p in processes)
            {
                running.Add(p.Value);
                if (!known.ContainsKey(p.Value)) unknown.Add(p.Value);
            }
            foreach (string gone in new List<string>(known.Keys)) if (!running.Contains(gone)) known.Remove(gone);
            if (unknown.Count > 0) LookUp(unknown);

            Game best = null;
            foreach (KeyValuePair<uint, string> p in processes)
            {
                List<Entry> entries = known[p.Value];
                if (entries == null) continue;
                foreach (Entry e in entries)
                {
                    if (!Matches(e, p.Key)) continue;
                    long start = Native.StartTimeMs(p.Key);
                    if (best == null || start > best.StartMs)
                    {
                        best = new Game();
                        best.Id = e.Id; best.Name = e.Name; best.Pid = p.Key; best.StartMs = start;
                    }
                    break;
                }
            }
            return best;
        }

        private static bool Matches(Entry e, uint pid)
        {
            if (e.Path.IndexOf('/') >= 0)
            {
                string full = Native.ProcessPath(pid);
                if (full == null || !full.Replace('\\', '/').EndsWith("/" + e.Path, StringComparison.OrdinalIgnoreCase)) return false;
            }
            if (e.Arguments.Length == 0) return true;
            string line = Native.CommandLine(pid);
            return line != null && line.IndexOf(e.Arguments, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private void LookUp(HashSet<string> names)
        {
            foreach (string n in names) known[n] = null;
            foreach (string line in File.ReadLines(file, Encoding.UTF8))
            {
                int tab = line.IndexOf('\t');
                if (tab <= 0) continue;
                string exe = line.Substring(line.LastIndexOf('/', tab) + 1, tab - line.LastIndexOf('/', tab) - 1);
                if (!names.Contains(exe)) continue;
                string[] c = line.Split('\t');
                if (c.Length != 4) continue;
                Entry e = new Entry();
                e.Path = c[0]; e.Id = c[1]; e.Name = c[2]; e.Arguments = c[3];
                if (known[exe] == null) known[exe] = new List<Entry>();
                known[exe].Add(e);
            }
        }

        // ------------------------------------------------------------------ Spieleliste, einmal pro Woche

        private void UpdateList()
        {
            if (DateTime.UtcNow < nextDownload) return;
            nextDownload = DateTime.UtcNow.AddHours(1); // nächster Versuch, falls es nicht klappt
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(7)) return;
            string temp = file + ".neu";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                HttpWebRequest request = (HttpWebRequest)WebRequest.Create(ListUrl);
                request.UserAgent = "Mozilla/5.0";
                request.AutomaticDecompression = DecompressionMethods.GZip;
                request.Timeout = 30000;
                int count;
                using (WebResponse response = request.GetResponse())
                using (Stream s = response.GetResponseStream())
                using (StreamWriter w = new StreamWriter(temp, false, new UTF8Encoding(false)))
                    count = Extract(s, w);
                if (count < 1000) return; // unerwartete Antwort: alte Liste behalten
                File.Delete(file);
                File.Move(temp, file);
                known.Clear();
            }
            catch { }
            finally { try { File.Delete(temp); } catch { } }
        }

        /// <summary>Liest das JSON stückweise; pro Spiel und Windows-Programm eine Zeile: Pfad, Id, Name, Argumente.</summary>
        private static int Extract(Stream json, TextWriter output)
        {
            int count = 0;
            using (XmlDictionaryReader r = JsonReaderWriterFactory.CreateJsonReader(json, XmlDictionaryReaderQuotas.Max))
            {
                string id = "", name = "", exe = "", os = "", launcher = "", arguments = "", field = "";
                List<string[]> programs = new List<string[]>();
                bool inPrograms = false;
                // Tiefe: 1 = Spiel, 2 = Feld, 3 = Programm, 4 = Feld des Programms
                while (r.Read())
                {
                    if (r.NodeType == XmlNodeType.Element)
                    {
                        field = r.LocalName;
                        if (r.Depth == 1) { id = name = ""; programs.Clear(); }
                        else if (r.Depth == 2) inPrograms = field == "executables";
                        else if (r.Depth == 3 && inPrograms) exe = os = launcher = arguments = "";
                    }
                    else if (r.NodeType == XmlNodeType.Text)
                    {
                        if (r.Depth == 3)
                        {
                            if (field == "id") id += r.Value; else if (field == "name") name += r.Value;
                        }
                        else if (r.Depth == 5 && inPrograms)
                        {
                            if (field == "name") exe += r.Value;
                            else if (field == "os") os += r.Value;
                            else if (field == "is_launcher") launcher += r.Value;
                            else if (field == "arguments") arguments += r.Value;
                        }
                    }
                    else if (r.NodeType == XmlNodeType.EndElement)
                    {
                        if (r.Depth == 3 && inPrograms && os == "win32" && launcher != "true" && exe.Length > 0)
                            programs.Add(new string[] { exe, arguments });
                        else if (r.Depth == 1 && id.Length > 0)
                            foreach (string[] p in programs)
                            {
                                output.WriteLine(Clean(p[0]).TrimStart('>').Replace('\\', '/').ToLowerInvariant() + "\t" + Clean(id) + "\t" + Clean(name) + "\t" + Clean(p[1]));
                                count++;
                            }
                    }
                }
            }
            return count;
        }

        private static string Clean(string s) { return s.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }
    }
}
