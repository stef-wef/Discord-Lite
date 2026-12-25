using System;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace DiscordLite
{
    /// <summary>
    /// Discords Sicherheitsregel (CSP) sperrt fremde Adressen, dadurch gingen Übersetzen, Online-Themes und Abzeichen von Vencord nicht.
    /// Hier kommen nur die Adressen dazu, die Vencord selbst braucht. Fremde Skripte bleiben gesperrt.
    /// </summary>
    internal static class VencordNet
    {
        private const string ThemeHosts =
            " https://raw.githubusercontent.com https://*.github.io https://*.gitlab.io https://*.codeberg.page https://cdn.jsdelivr.net";
        private const string ConnectHosts = ThemeHosts +
            " https://translate-pa.googleapis.com https://api.vencord.dev https://badges.vencord.dev https://manti.vendicated.dev" +
            " https://reviewdb.mantikafasi.dev https://decor.fieryflames.dev https://usrbg.is-hardly.online https://sponsor.ajay.app" +
            " https://dearrow-thumb.ajay.app https://ws.audioscrobbler.com https://api.listenbrainz.org https://musicbrainz.org";
        private const string ImageHosts = ThemeHosts +
            " https://badges.vencord.dev https://imgur.com https://i.ibb.co https://i.pinimg.com https://files.catbox.moe https://icons.duckduckgo.com" +
            " https://ugc.decor.fieryflames.dev https://usrbg.is-hardly.online https://dearrow-thumb.ajay.app https://coverartarchive.org";

        private const string Patterns =
            "{\"patterns\":[" +
            "{\"urlPattern\":\"https://discord.com/*\",\"resourceType\":\"Document\",\"requestStage\":\"Response\"}," +
            "{\"urlPattern\":\"https://raw.githubusercontent.com/*\",\"resourceType\":\"Stylesheet\",\"requestStage\":\"Response\"}]}";

        public static void Attach(CoreWebView2 core)
        {
            core.GetDevToolsProtocolEventReceiver("Fetch.requestPaused").DevToolsProtocolEventReceived +=
                delegate(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e) { OnPaused(core, e.ParameterObjectAsJson); };
        }

        public static Task SetEnabledAsync(CoreWebView2 core, bool on)
        {
            return core.CallDevToolsProtocolMethodAsync(on ? "Fetch.enable" : "Fetch.disable", on ? Patterns : "{}");
        }

        private static async void OnPaused(CoreWebView2 core, string json)
        {
            string id = Regex.Match(json, "\"requestId\":\"([^\"]+)\"").Groups[1].Value;
            bool done = false;
            try
            {
                string status = Regex.Match(json, "\"responseStatusCode\":(\\d+)").Groups[1].Value;
                string headers = JsonArray(json, "\"responseHeaders\":");
                string changed = headers == null ? null : Rewrite(headers);
                if (status == "200" && changed != null && changed != headers)
                {
                    // continueResponse reicht nicht: der Browser hat die alte Regel dann schon ausgewertet
                    string answer = await core.CallDevToolsProtocolMethodAsync("Fetch.getResponseBody", "{\"requestId\":\"" + id + "\"}");
                    string body = Regex.Match(answer, "\"body\":\"((?:[^\"\\\\]|\\\\.)*)\"").Groups[1].Value.Replace("\\/", "/");
                    if (!Regex.IsMatch(answer, "\"base64Encoded\":\\s*true"))
                        body = Convert.ToBase64String(Encoding.UTF8.GetBytes(Regex.Unescape(body)));
                    await core.CallDevToolsProtocolMethodAsync("Fetch.fulfillRequest",
                        "{\"requestId\":\"" + id + "\",\"responseCode\":200,\"responseHeaders\":" + changed + ",\"body\":\"" + body + "\"}");
                    done = true;
                }
            }
            catch { }
            // Auf keinen Fall eine Anfrage hängen lassen: sonst unverändert weitergeben
            if (!done) try { await core.CallDevToolsProtocolMethodAsync("Fetch.continueRequest", "{\"requestId\":\"" + id + "\"}"); } catch { }
        }

        private static string Rewrite(string headers)
        {
            if (headers.IndexOf("content-security-policy", StringComparison.OrdinalIgnoreCase) < 0)
                return headers.Replace("\"text/plain; charset=utf-8\"", "\"text/css; charset=utf-8\""); // GitHub liefert Themes als reinen Text aus
            headers = AddHosts(headers, "connect-src", ConnectHosts);
            headers = AddHosts(headers, "style-src", ThemeHosts + " https://fonts.googleapis.com");
            headers = AddHosts(headers, "font-src", ThemeHosts);
            return AddHosts(headers, "img-src", ImageHosts);
        }

        private static string AddHosts(string headers, string directive, string hosts)
        {
            return Regex.Replace(headers, "(?<=[;\"]\\s*)" + directive + "(?=\\s)", directive + hosts);
        }

        /// <summary>Schneidet das JSON-Feld nach „key“ aus; Klammern innerhalb von Texten zählen nicht.</summary>
        private static string JsonArray(string json, string key)
        {
            int start = json.IndexOf(key, StringComparison.Ordinal);
            if (start < 0) return null;
            start = json.IndexOf('[', start);
            if (start < 0) return null;
            bool text = false;
            for (int i = start, depth = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (text) { if (c == '\\') i++; else if (c == '"') text = false; }
                else if (c == '"') text = true;
                else if (c == '[') depth++;
                else if (c == ']' && --depth == 0) return json.Substring(start, i - start + 1);
            }
            return null;
        }
    }
}
