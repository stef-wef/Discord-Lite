using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace DiscordLite
{
    internal class Release
    {
        public Version Version;
        public string Notes, Date, Url, Sha256;
    }

    /// <summary>Sucht neue Versionen auf GitHub und tauscht die Dateien der App aus. Data und settings.ini bleiben unberührt.</summary>
    internal static class Updater
    {
        public const string PageUrl = "https://github.com/stef-wef/Discord-Lite/releases";
#if TEST
        private static readonly string ListUrl = Environment.GetEnvironmentVariable("DLITE_TEST_UPDATE") + "/releases";
        private static readonly string DownloadPrefix = Environment.GetEnvironmentVariable("DLITE_TEST_UPDATE") + "/";
#else
        private const string ListUrl = "https://api.github.com/repos/stef-wef/Discord-Lite/releases?per_page=20";
        private const string DownloadPrefix = "https://github.com/stef-wef/Discord-Lite/releases/download/";
#endif
        private const string PackageFolder = "Discord Lite/", OldSuffix = ".alt";
        private const int MaxSize = 100 * 1024 * 1024;

        private static readonly string AppDir = AppDomain.CurrentDomain.BaseDirectory;

        public static Version Current { get { return Assembly.GetExecutingAssembly().GetName().Version; } }

        /// <summary>Alle Versionen, die neuer sind als die laufende, neueste zuerst.</summary>
        public static List<Release> FindNewer()
        {
            List<Release> result = new List<Release>();
            XElement root;
            using (WebResponse response = Open(ListUrl))
            using (Stream s = response.GetResponseStream())
            using (XmlDictionaryReader r = JsonReaderWriterFactory.CreateJsonReader(s, XmlDictionaryReaderQuotas.Max))
                root = XElement.Load(r);

            foreach (XElement e in root.Elements())
            {
                Version v;
                if (Text(e, "draft") == "true" || Text(e, "prerelease") == "true") continue;
                if (!Version.TryParse(Text(e, "tag_name").TrimStart('v'), out v) || v <= Current) continue;
                Release rel = new Release();
                rel.Version = v;
                rel.Notes = CleanNotes(Text(e, "body"));
                DateTime date;
                if (DateTime.TryParse(Text(e, "published_at"), out date)) rel.Date = date.ToString("dd.MM.yyyy");
                XElement assets = e.Element("assets");
                if (assets != null)
                    foreach (XElement a in assets.Elements())
                        if (Text(a, "name") == "DiscordLite.zip")
                        {
                            rel.Url = Text(a, "browser_download_url");
                            string digest = Text(a, "digest");
                            if (digest.StartsWith("sha256:", StringComparison.Ordinal)) rel.Sha256 = digest.Substring(7);
                        }
                if (rel.Url != null) result.Add(rel);
            }
            result.Sort(delegate(Release a, Release b) { return b.Version.CompareTo(a.Version); });
            return result;
        }

        /// <summary>Lädt, prüft und tauscht die Dateien. Laufende Programme darf Windows umbenennen, deshalb braucht es kein Hilfsprogramm.</summary>
        public static void Install(Version version, Action<int> progress)
        {
            // Frisch nachfragen: der Release kann seit der letzten Prüfung ersetzt worden sein
            Release release = FindNewer().Find(delegate(Release r) { return r.Version == version; });
            if (release == null) throw new InvalidDataException("Diese Version gibt es nicht mehr.");
            if (!release.Url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) throw new InvalidDataException("Unerwartete Download-Adresse.");
            if (string.IsNullOrEmpty(release.Sha256)) throw new InvalidDataException("GitHub liefert keine Prüfsumme zu dieser Version.");

            using (MemoryStream data = Download(release.Url, progress))
            {
                using (SHA256 sha = SHA256.Create())
                    if (!string.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-", ""), release.Sha256, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Der Download ist beschädigt (Prüfsumme stimmt nicht).");
                data.Position = 0;
                using (ZipArchive zip = new ZipArchive(data, ZipArchiveMode.Read)) Replace(zip);
            }
        }

        private static void Replace(ZipArchive zip)
        {
            Dictionary<string, ZipArchiveEntry> files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (ZipArchiveEntry e in zip.Entries)
            {
                string name = e.FullName.Replace('\\', '/');
                if (!name.StartsWith(PackageFolder, StringComparison.Ordinal)) continue;
                name = name.Substring(PackageFolder.Length);
                // Nur Dateien der App selbst: direkt im Ordner oder in „vencord“
                if (!Regex.IsMatch(name, @"^(vencord/)?[A-Za-z0-9_][A-Za-z0-9_.\-]*$")) continue;
                string target = Path.Combine(AppDir, name.Replace('/', '\\'));
                if (name.Equals("settings.ini", StringComparison.OrdinalIgnoreCase) || name.Equals("README.md", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Equals("vencord/startwerte.json", StringComparison.OrdinalIgnoreCase) && File.Exists(target)) continue; // eigene Startwerte behalten
                files[target] = e;
            }
            if (!files.ContainsKey(Path.Combine(AppDir, "DiscordLite.exe"))) throw new InvalidDataException("Im Download fehlt DiscordLite.exe.");

            // Erst alles auspacken, dann tauschen: bricht etwas ab, bleibt die alte Version vollständig
            List<string> moved = new List<string>(), placed = new List<string>();
            try
            {
                Directory.CreateDirectory(Path.Combine(AppDir, "vencord"));
                foreach (KeyValuePair<string, ZipArchiveEntry> f in files)
                    using (Stream s = f.Value.Open())
                    using (FileStream o = File.Create(f.Key + ".neu")) s.CopyTo(o);
                foreach (string target in files.Keys)
                {
                    if (File.Exists(target))
                    {
                        File.Delete(target + OldSuffix);
                        File.Move(target, target + OldSuffix);
                        moved.Add(target);
                    }
                    File.Move(target + ".neu", target);
                    placed.Add(target);
                }
            }
            catch
            {
                foreach (string t in placed) try { File.Delete(t); } catch { }
                foreach (string t in moved) try { File.Move(t + OldSuffix, t); } catch { }
                foreach (string t in files.Keys) try { File.Delete(t + ".neu"); } catch { }
                throw;
            }
        }

        /// <summary>Räumt beim Start die alten Dateien des letzten Updates weg.</summary>
        public static void DeleteOldFiles()
        {
            foreach (string dir in new string[] { AppDir, Path.Combine(AppDir, "vencord") })
                try { foreach (string f in Directory.GetFiles(dir, "*" + OldSuffix)) try { File.Delete(f); } catch { } } catch { }
        }

        private static WebResponse Open(string url)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            HttpWebRequest request = (HttpWebRequest)WebRequest.Create(url);
            request.UserAgent = "DiscordLite";
            request.Timeout = request.ReadWriteTimeout = 20000;
            return request.GetResponse();
        }

        private static MemoryStream Download(string url, Action<int> progress)
        {
            using (WebResponse response = Open(url))
            using (Stream s = response.GetResponseStream())
            {
                MemoryStream data = new MemoryStream();
                byte[] buffer = new byte[81920];
                for (int n, last = -1; (n = s.Read(buffer, 0, buffer.Length)) > 0; )
                {
                    data.Write(buffer, 0, n);
                    if (data.Length > MaxSize) throw new InvalidDataException("Der Download ist unerwartet gross.");
                    int percent = response.ContentLength > 0 ? (int)(data.Length * 100 / response.ContentLength) : 0;
                    if (percent != last) progress(last = percent);
                }
                data.Position = 0;
                return data;
            }
        }

        private static string Text(XElement parent, string name)
        {
            XElement e = parent.Element(name);
            return e == null ? "" : e.Value;
        }

        /// <summary>Nur die Änderungen: alles ab „Installation“ gehört zur Downloadseite, nicht ins Update-Fenster.</summary>
        private static string CleanNotes(string body)
        {
            string s = body.Replace("\r", "");
            int end = s.IndexOf("## Installation", StringComparison.Ordinal);
            if (end >= 0) s = s.Substring(0, end);
            s = Regex.Replace(s, @"(?m)^[-*] ", "•  ");
            s = Regex.Replace(s, @"(?m)^#+ *", "");
            s = Regex.Replace(s, @"\[([^\]]+)\]\([^)]*\)", "$1").Replace("**", "").Replace("`", "").Trim();
            return s.Length > 0 ? s : "Keine Angaben zu den Änderungen.";
        }
    }
}
