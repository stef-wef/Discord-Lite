# Baut DiscordLite.exe mit dem in Windows enthaltenen C#-Compiler (keine Installation nötig).
#   powershell -ExecutionPolicy Bypass -File src\build.ps1
param([string]$Out = '', [switch]$Test)
$ErrorActionPreference = 'Stop'
$src = $PSScriptRoot
$root = Split-Path $src
if (-not $Out) { $Out = Join-Path $root 'DiscordLite.exe' }

# Eigene Vencord-Startwerte liegen nur auf dem PC; fehlen sie, gilt das Beispiel.
$defaults = Join-Path $root 'vencord\startwerte.json'
if (-not (Test-Path -LiteralPath $defaults)) { Copy-Item -LiteralPath (Join-Path $root 'vencord\startwerte.beispiel.json') $defaults }

$wpf = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
$cscArgs = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001', '/warn:4',
    "/win32icon:$root\DiscordLite.ico", "/out:$Out",
    '/r:System.dll', '/r:System.Core.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.IO.Compression.dll', '/r:System.Runtime.Serialization.dll',
    "/r:$wpf\UIAutomationClient.dll", "/r:$wpf\UIAutomationTypes.dll", "/r:$wpf\WindowsBase.dll",
    "/r:$root\Microsoft.Web.WebView2.Core.dll", "/r:$root\Microsoft.Web.WebView2.WinForms.dll",
    "/resource:$src\lite.css,lite.css", "/resource:$src\lite.js,lite.js", "/resource:$src\share.js,share.js"
)
if ($Test) { $cscArgs += '/define:TEST' }
$cscArgs += (Get-ChildItem $src -Filter *.cs | ForEach-Object { $_.FullName })

# Eine laufende App sperrt ihre Datei; umbenennen geht trotzdem, die neue Version gilt ab dem nächsten Start.
if (Test-Path -LiteralPath $Out) {
    $old = "$Out.alt"
    if (Test-Path -LiteralPath $old) { Remove-Item -LiteralPath $old -Force -ErrorAction SilentlyContinue }
    if (Test-Path -LiteralPath $old) { throw "Bitte Discord Lite zuerst beenden: $old ist noch in Benutzung." }
    Move-Item -LiteralPath $Out $old
}
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" $cscArgs
if ($LASTEXITCODE -ne 0) {
    if (Test-Path -LiteralPath "$Out.alt") { Move-Item -LiteralPath "$Out.alt" $Out -Force }
    throw 'Bauen fehlgeschlagen.'
}
Remove-Item -LiteralPath "$Out.alt" -Force -ErrorAction SilentlyContinue
Write-Output "Fertig: $Out"
