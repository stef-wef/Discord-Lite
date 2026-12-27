# Discord Lite

Ein schlankes Windows-Fenster für die Web-Version von Discord, gebaut mit C# und WebView2.

Dies ist kein offizielles Produkt von Discord.

## Funktionen

- Tabs für **Call**, **Server** und **Alles** (Alt+1, Alt+2, Alt+3)
- Tastenkürzel für Mikro (Strg+Umschalt+M) und Ton (Strg+Umschalt+D)
- RAM-Anzeige, die bei hohem Verbrauch im Leerlauf neu lädt, aber nie während eines Calls
- Gibt im Leerlauf ungenutzten Speicher frei
- Schlafmodus (im Menü, anfangs aus): entlädt Discord nach 10 Minuten im Hintergrund, nie im Call. Solange Discord schläft, kommen keine Mitteilungen
- Zeigt wie die normale App, welches Spiel du gerade spielst (braucht Vencord, im Menü abschaltbar)
- Meldet neue Versionen mit einem Knopf in der Leiste, zeigt die Änderungen und installiert sie auf Klick
- Kann mit Windows im Hintergrund starten (im Menü, anfangs aus)
- Läuft im Infobereich weiter, wenn das Fenster geschlossen wird
- Vencord ist eingebaut und lässt sich im Menü „⋯“ ausschalten

## Herunterladen

[DiscordLite.zip herunterladen](https://github.com/stef-wef/Discord-Lite/releases/latest/download/DiscordLite.zip), ganz entpacken und `DiscordLite.exe` starten. Du brauchst Windows 10 oder 11 (64 Bit) mit der WebView2-Laufzeit. Die App ist nicht signiert, deshalb kann Windows beim ersten Start warnen. Ab Version 2.4 aktualisiert sich die App auf Klick selbst, was neu ist steht in [CHANGELOG.md](CHANGELOG.md).

## Selbst bauen

Der Compiler ist in Windows enthalten.

```powershell
powershell -ExecutionPolicy Bypass -File src\build.ps1
```

Danach liegt `DiscordLite.exe` im Hauptordner.

## Private Daten

Die App legt die Discord-Anmeldung im Ordner `Data` ab. Gib diesen Ordner nie weiter. Er ist über `.gitignore` gesperrt.

## Hinweis zu Vencord

Veränderte Discord-Clients verstossen gegen die Nutzungsbedingungen von Discord. Die Nutzung geschieht auf eigenes Risiko. Die Plugins FakeNitro und WebScreenShare sind beim ersten Start ausgeschaltet.

Damit Übersetzen, Online-Themes und Abzeichen funktionieren, erlaubt die App bei eingeschaltetem Vencord zusätzliche Adressen (Liste in `src/VencordNet.cs`), die Discord sonst sperrt. Fremde Skripte bleiben gesperrt.

## Fremde Bestandteile

- [Vencord](https://github.com/Vendicated/Vencord), unveränderter Web-Build 6955774, GPL-3.0, siehe `vencord/LICENSE.txt`
- [Microsoft WebView2](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.2903.40) 1.0.2903.40, siehe `WebView2.LICENSE.txt`
