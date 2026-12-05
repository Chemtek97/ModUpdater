<#
  End-to-End-Tests für ModUpdater.exe (Konsolen-Modus).

  Nutzt nur Test-Ordner unter -Work; %APPDATA%\ModUpdater wird dank --data-dir nicht angefasst.
  Eigene Mods werden über eine gefälschte Releases-Liste (--releases-json) mit selbst gebauten
  Jars (file://) getestet, die Kompatibilitätsprüfung mit einer gefälschten Modrinth-API (lokaler
  TCP-Server, --modrinth-api), Fabric API / MaLiLib zusätzlich live gegen Modrinth.
  Vorab laufen die Unit-Tests aus unit-tests.ps1 (Versions-Prädikate, Kompatibilität, Minecraft-Version).

  Aufruf (Windows PowerShell 5.1 oder pwsh):
    dotnet build src\ModUpdater\ModUpdater.csproj -c Release
    powershell -ExecutionPolicy Bypass -File tests\run-tests.ps1 [-Work <Ordner>] [-SkipOnline] [-SkipSelfUpdate]
#>
param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\src\ModUpdater\bin\Release\net48\ModUpdater.exe"),
    [string]$Work = (Join-Path $PSScriptRoot "work"),
    [switch]$SkipOnline,
    [switch]$SkipSelfUpdate
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$Exe = (Resolve-Path $Exe).Path
$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
$ModsJson = Join-Path $RepoRoot "mods.json"
$UA = @{ "User-Agent" = "Chemtek97/ModUpdater-tests/1.0.0" }

if (Test-Path $Work) { Remove-Item -Recurse -Force $Work }
New-Item -ItemType Directory -Force $Work | Out-Null
$Data = Join-Path $Work "data"
New-Item -ItemType Directory -Force $Data | Out-Null

$script:Pass = 0
$script:Fail = 0

# ----------------------------------------------------------------------------- Helfer

function Check([bool]$cond, [string]$msg) {
    if ($cond) { $script:Pass++; Write-Host "  PASS  $msg" -ForegroundColor Green }
    else { $script:Fail++; Write-Host "  FAIL  $msg" -ForegroundColor Red }
}

function Quote([string]$a) {
    if ($a -match '[\s"]') { return '"' + ($a -replace '"', '\"') + '"' }
    return $a
}

function Invoke-Updater([string[]]$ArgList, [string]$ExePath = $Exe) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $ExePath
    $psi.Arguments = ($ArgList | ForEach-Object { Quote $_ }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.StandardOutputEncoding = [System.Text.Encoding]::UTF8
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEnd()
    $p.WaitForExit()
    Write-Host ($out.TrimEnd() -split "`n" | ForEach-Object { "      | " + $_.TrimEnd() } | Out-String).TrimEnd()
    return [pscustomobject]@{ Code = $p.ExitCode; Out = $out }
}

function New-FakeJar([string]$Path, [string]$Id, [string]$Version, [string]$Filler = "") {
    $tmp = Join-Path $Work ("jarsrc-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $json = '{"schemaVersion":1,"id":"' + $Id + '","version":"' + $Version + '","name":"' + $Id + '"}'
    [System.IO.File]::WriteAllText((Join-Path $tmp "fabric.mod.json"), $json)
    [System.IO.File]::WriteAllText((Join-Path $tmp "filler.txt"), "$Id $Version $Filler")
    if (Test-Path $Path) { Remove-Item -Force $Path }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($tmp, $Path)
    Remove-Item -Recurse -Force $tmp
    return (Get-Item $Path)
}

# Jar mit beliebigen zusätzlichen fabric.mod.json-Feldern (depends, breaks, …)
function New-ModJar([string]$Path, [string]$Id, [string]$Version, [string]$Name, [hashtable]$Extra = @{}) {
    $tmp = Join-Path $Work ("jarsrc-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    $o = [ordered]@{ schemaVersion = 1; id = $Id; version = $Version; name = $Name }
    foreach ($k in $Extra.Keys) { $o[$k] = $Extra[$k] }
    [System.IO.File]::WriteAllText((Join-Path $tmp "fabric.mod.json"), (ConvertTo-Json -InputObject $o -Depth 6 -Compress))
    [System.IO.File]::WriteAllText((Join-Path $tmp "filler.txt"), "$Id $Version")
    if (Test-Path $Path) { Remove-Item -Force $Path }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($tmp, $Path)
    Remove-Item -Recurse -Force $tmp
    return (Get-Item $Path)
}

function Get-JarInfo([string]$Path) {
    $z = [System.IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $e = $z.GetEntry("fabric.mod.json")
        $r = New-Object System.IO.StreamReader($e.Open())
        $j = $r.ReadToEnd() | ConvertFrom-Json
        $r.Dispose()
        return $j
    } finally { $z.Dispose() }
}

function New-ModsDir([string]$Name) {
    $d = Join-Path $Work $Name
    New-Item -ItemType Directory -Force $d | Out-Null
    return $d
}

function Names([string]$Dir) { return @(Get-ChildItem $Dir -File | Sort-Object Name | ForEach-Object Name) }
function Hash([string]$Path) { return (Get-FileHash -Algorithm SHA256 $Path).Hash }

function New-Release([string]$Tag, [string]$Published, [object[]]$Assets, [bool]$Pre = $false, [bool]$Draft = $false) {
    return [ordered]@{ tag_name = $Tag; draft = $Draft; prerelease = $Pre; published_at = $Published; html_url = "https://example.invalid/$Tag"; assets = @($Assets) }
}

function New-Asset([System.IO.FileInfo]$File, [long]$SizeOverride = -1) {
    $size = if ($SizeOverride -ge 0) { $SizeOverride } else { $File.Length }
    return [ordered]@{ name = $File.Name; size = $size; browser_download_url = ([Uri]$File.FullName).AbsoluteUri }
}

function Write-Releases([string]$Path, [object[]]$Releases) {
    $json = ConvertTo-Json -InputObject @($Releases) -Depth 8
    [System.IO.File]::WriteAllText($Path, $json, (New-Object System.Text.UTF8Encoding($false)))
}

$Common = @("--cli", "--no-self-update", "--data-dir", $Data)

# ============================================================================= Unit-Tests (eigener Prozess, Windows PowerShell 5.1)

Write-Host "`n[0] Unit-Tests (tests\unit-tests.ps1)" -ForegroundColor Cyan
$unitOut = & powershell.exe -NoProfile -ExecutionPolicy Bypass -File (Join-Path $PSScriptRoot "unit-tests.ps1") -Exe $Exe -Work (Join-Path $Work "unit") 2>&1 | Out-String
$unitCode = $LASTEXITCODE
Write-Host ($unitOut.TrimEnd() -split "`n" | ForEach-Object { "  " + $_.TrimEnd() } | Out-String).TrimEnd()
$um = [regex]::Match($unitOut, "Unit-Ergebnis: (\d+) bestanden, (\d+) fehlgeschlagen")
if ($um.Success) { $script:Pass += [int]$um.Groups[1].Value; $script:Fail += [int]$um.Groups[2].Value }
Check ($um.Success -and $unitCode -eq 0) "Unit-Tests ohne Fehler durchgelaufen"

# Mod-Liste nur mit eigenen Mods (offline-Tests)
$OwnModsJson = Join-Path $Work "mods-own.json"
$own = [ordered]@{ minecraftVersion = "26.3"; loader = "fabric"; mods = @(
        [ordered]@{ id = "chestcatalog"; name = "Chest Catalog"; source = "github" },
        [ordered]@{ id = "colorchanger"; name = "Color Changer"; source = "github" },
        [ordered]@{ id = "guikit"; name = "GuiKit"; source = "github" },
        [ordered]@{ id = "semi"; name = "SEMI (Chemtek97 fork)"; source = "github" },
        [ordered]@{ id = "smarttrading"; name = "Smart Trading"; source = "github" }) }
[System.IO.File]::WriteAllText($OwnModsJson, (ConvertTo-Json -InputObject $own -Depth 5))

$EmptyReleases = Join-Path $Work "releases-empty.json"
[System.IO.File]::WriteAllText($EmptyReleases, "[]")

# Gefälschte Release-Assets
$Assets = Join-Path $Work "assets"
New-Item -ItemType Directory -Force $Assets | Out-Null
$ccOld = New-FakeJar (Join-Path $Assets "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
$ccNew = New-FakeJar (Join-Path $Assets "chestcatalog-1.9.9_26.3.jar") "chestcatalog" "1.9.9_26.3" "neu"
$ccPre = New-FakeJar (Join-Path $Assets "chestcatalog-2.0.0_26.3.jar") "chestcatalog" "2.0.0_26.3"
$cc264 = New-ModJar (Join-Path $Assets "chestcatalog-2.1.0_26.4.jar") "chestcatalog" "2.1.0_26.4" "Chest Catalog" @{ depends = @{ minecraft = "~26.4" } }
$colNew = New-FakeJar (Join-Path $Assets "colorchanger-1.0.6_26.3.jar") "colorchanger" "1.0.6_26.3"
$colLegacy = New-FakeJar (Join-Path $Assets "colorchanger-1.0.9.jar") "colorchanger" "1.0.9"
$gk3 = New-FakeJar (Join-Path $Assets "guikit-1.0.3_26.3.jar") "guikit" "1.0.3_26.3"
$semiPre = New-FakeJar (Join-Path $Assets "semi-0.9.0_26.3.jar") "semi" "0.9.0_26.3"
$stWrong = New-FakeJar (Join-Path $Assets "smarttrading-1.0.0_26.3.jar") "otherid" "1.0.0"

$OwnReleases = Join-Path $Work "releases-own.json"
Write-Releases $OwnReleases @(
    (New-Release "chestcatalog-1.9.8_26.3" "2026-11-01T10:00:00Z" @((New-Asset $ccOld))),
    (New-Release "chestcatalog-1.9.9_26.3" "2026-11-20T10:00:00Z" @((New-Asset $ccNew))),
    (New-Release "chestcatalog-2.0.0_26.3" "2026-11-25T10:00:00Z" @((New-Asset $ccPre)) $true),
    (New-Release "chestcatalog-3.0.0_26.3" "2026-11-26T10:00:00Z" @((New-Asset $ccPre)) $false $true),
    (New-Release "chestcatalog-2.1.0_26.4" "2026-11-27T10:00:00Z" @((New-Asset $cc264))),
    (New-Release "colorchanger-1.0.6_26.3" "2026-11-21T10:00:00Z" @((New-Asset $colNew))),
    (New-Release "colorchanger-1.0.9" "2026-11-28T10:00:00Z" @((New-Asset $colLegacy))),
    (New-Release "guikit-1.0.3_26.3" "2026-11-22T10:00:00Z" @((New-Asset $gk3))),
    (New-Release "semi-0.9.0_26.3" "2026-11-23T10:00:00Z" @((New-Asset $semiPre)) $true),
    (New-Release "updater-v9.9.9" "2026-11-24T10:00:00Z" @())
)

# ============================================================================= Eigene Mods (offline)

Write-Host "`n[1] Eigene Mods: Update, Neuinstallation, Duplikate, Prerelease/Draft ignorieren" -ForegroundColor Cyan
$d = New-ModsDir "own"
$null = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
$null = New-FakeJar (Join-Path $d "guikit-1.0.2.jar") "guikit" "1.0.2"
Copy-Item $gk3.FullName (Join-Path $d "guikit-1.0.3.jar")
$other = New-FakeJar (Join-Path $d "othermod-1.0.jar") "othermod" "1.0"
$otherHash = Hash $other.FullName
[System.IO.File]::WriteAllText((Join-Path $d "kaputt.jar"), "kein zip")
$dis = New-FakeJar (Join-Path $d "chestcatalog-1.0.0.jar.disabled") "chestcatalog" "1.0.0"
$disHash = Hash $dis.FullName

$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases, "--dry-run"))
Check ($r.Code -eq 0) "Dry-Run: Exit-Code 0"
Check ($r.Out -match "Chest Catalog: würde aktualisiert werden von 1\.9\.8_26\.3 auf 1\.9\.9_26\.3") "Dry-Run: Chest Catalog würde aktualisiert"
Check ((Names $d) -contains "guikit-1.0.2.jar" -and (Names $d) -contains "chestcatalog-1.9.8_26.3.jar") "Dry-Run: nichts verändert"

$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases))
$n = Names $d
Check ($r.Code -eq 0) "Exit-Code 0"
Check ($r.Out -match "Chest Catalog: aktualisiert von 1\.9\.8_26\.3 auf 1\.9\.9_26\.3") "Chest Catalog aktualisiert (Prerelease 2.0.0, Draft 3.0.0 und 2.1.0_26.4 für andere MC-Version ignoriert)"
Check ($r.Out -match "Minecraft-Version: 26\.3 \(Standard aus mods\.json\)") "Minecraft-Version: Standard aus mods.json (nichts erkennbar)"
Check (($n -contains "chestcatalog-1.9.9_26.3.jar") -and -not ($n -contains "chestcatalog-1.9.8_26.3.jar")) "alte Chest-Catalog-Datei ersetzt"
Check ($r.Out -match "Color Changer: installiert \(1\.0\.6_26\.3\)") "Color Changer 1.0.6_26.3 installiert (neuerer Alt-Tag colorchanger-1.0.9 ohne _<mc> ignoriert)"
Check ($r.Out -match "GuiKit: aktuell \(1\.0\.3_26\.3\), doppelte Datei\(en\) entfernt: guikit-1\.0\.2\.jar") "GuiKit-Duplikat entfernt"
Check (-not ($n -contains "guikit-1.0.2.jar") -and ($n -contains "guikit-1.0.3.jar")) "nur guikit-1.0.3.jar übrig"
Check ($r.Out -match "SEMI \(Chemtek97 fork\): noch keine Version veröffentlicht") "SEMI: nur Prerelease -> noch keine Version"
Check ($r.Out -match "Smart Trading: noch keine Version veröffentlicht") "Smart Trading: noch keine Version"
Check ((Hash (Join-Path $d "othermod-1.0.jar")) -eq $otherHash) "fremdes Jar unverändert"
Check ((Test-Path (Join-Path $d "kaputt.jar"))) "unlesbares Jar unverändert"
Check ((Hash $dis.FullName) -eq $disHash) ".disabled-Datei unverändert"
Check (-not (Get-ChildItem $d -Filter "*.download")) "keine .download-Reste"

Write-Host "`n[2] Eigene Mods: zweiter Lauf ändert nichts" -ForegroundColor Cyan
$before = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + $_.LastWriteTimeUtc.Ticks }) -join ","
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases))
$after = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + $_.LastWriteTimeUtc.Ticks }) -join ","
Check ($r.Code -eq 0) "Exit-Code 0"
Check ($r.Out -match "Chest Catalog: aktuell \(1\.9\.9_26\.3\)" -and $r.Out -match "Color Changer: aktuell \(1\.0\.6_26\.3\)") "alles aktuell"
Check ($before -eq $after) "keine Datei verändert"

Write-Host "`n[3] Falsche Mod-ID im Release-Jar" -ForegroundColor Cyan
$rel3 = Join-Path $Work "releases-wrongid.json"
Write-Releases $rel3 @((New-Release "smarttrading-1.0.0_26.3" "2026-11-01T10:00:00Z" @((New-Asset $stWrong))))
$d = New-ModsDir "wrongid"
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $rel3))
Check ($r.Code -eq 1) "Exit-Code 1"
Check ($r.Out -match "Smart Trading: Fehler .*Mod-ID") "verständliche Fehlermeldung"
Check ((Names $d).Count -eq 0) "nichts installiert, keine Reste"

Write-Host "`n[4] Gesperrte Datei (Minecraft läuft)" -ForegroundColor Cyan
$d = New-ModsDir "locked"
$lockedJar = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
$lockedHash = Hash $lockedJar.FullName
$fs = [System.IO.File]::Open($lockedJar.FullName, 'Open', 'Read', 'Read')
try {
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases))
} finally { $fs.Dispose() }
Check ($r.Code -eq 1) "Exit-Code 1"
Check ($r.Out -match "Bitte Minecraft schließen und erneut starten") "Meldung 'Bitte Minecraft schließen'"
Check ((Hash $lockedJar.FullName) -eq $lockedHash) "altes Jar unverändert"
Check (-not (Test-Path (Join-Path $d "chestcatalog-1.9.9_26.3.jar"))) "neues Jar nicht abgelegt"
Check (-not (Get-ChildItem $d -Filter "*.download") -and -not (Get-ChildItem $d -Filter "*.modupdater-old")) "Temp-Dateien entfernt"

Write-Host "`n[5] Größe stimmt nicht (abgebrochener Download)" -ForegroundColor Cyan
$rel5 = Join-Path $Work "releases-badsize.json"
Write-Releases $rel5 @((New-Release "colorchanger-1.0.6_26.3" "2026-11-01T10:00:00Z" @((New-Asset $colNew 12345))))
$d = New-ModsDir "badsize"
$null = New-FakeJar (Join-Path $d "colorchanger-1.0.5.jar") "colorchanger" "1.0.5"
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $rel5))
Check ($r.Code -eq 1) "Exit-Code 1"
Check ($r.Out -match "unvollständig") "Meldung 'Download unvollständig'"
Check (((Names $d) -join ",") -eq "colorchanger-1.0.5.jar") "altes Jar bleibt, keine Reste"

Write-Host "`n[6] Keine Verbindung (GitHub/Modrinth nicht erreichbar)" -ForegroundColor Cyan
$d = New-ModsDir "offline"
$r = Invoke-Updater (@("--cli", "--no-self-update", "--data-dir", $Data, "--mods-dir", $d,
        "--mods-json", "http://127.0.0.1:9/mods.json", "--github-api", "http://127.0.0.1:9", "--modrinth-api", "http://127.0.0.1:9"))
Check ($r.Code -eq 1) "Exit-Code 1 (kein Absturz)"
Check ($r.Out -match "eingebaute Liste") "Fallback auf eingebaute Mod-Liste"
Check ($r.Out -match "nicht erreichbar") "verständliche Meldung"
Check ((Names $d).Count -eq 0) "nichts verändert"

Write-Host "`n[6b] GitHub-Anfragelimit (HTTP 403, X-RateLimit-Remaining: 0) über lokalen Fake-Server" -ForegroundColor Cyan
$probe = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
$probe.Start(); $port = $probe.LocalEndpoint.Port; $probe.Stop()
$job = Start-Job -ArgumentList $port -ScriptBlock {
    param($port)
    $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $port)
    $l.Start()
    try {
        for ($i = 0; $i -lt 3; $i++) {
            $c = $l.AcceptTcpClient(); $s = $c.GetStream()
            $buf = New-Object byte[] 16384; $null = $s.Read($buf, 0, $buf.Length)
            $body = '{"message":"API rate limit exceeded for 127.0.0.1."}'
            $resp = "HTTP/1.1 403 Forbidden`r`nContent-Type: application/json`r`nX-RateLimit-Limit: 60`r`nX-RateLimit-Remaining: 0`r`nX-RateLimit-Reset: 1999999999`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n$body"
            $bytes = [System.Text.Encoding]::ASCII.GetBytes($resp)
            $s.Write($bytes, 0, $bytes.Length); $s.Flush(); $c.Close()
        }
    } finally { $l.Stop() }
}
Start-Sleep -Seconds 3
$d = New-ModsDir "ratelimit"
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--github-api", "http://127.0.0.1:$port"))
Stop-Job $job -ErrorAction SilentlyContinue; Remove-Job $job -Force -ErrorAction SilentlyContinue
Check ($r.Code -eq 1) "Exit-Code 1 (kein Absturz)"
Check ($r.Out -match "Zu viele Anfragen" -and $r.Out -match "Wieder möglich ab ca\.") "verständliche Limit-Meldung mit Uhrzeit"

Write-Host "`n[7] Mod-Ordner existiert nicht" -ForegroundColor Cyan
$r = Invoke-Updater ($Common + @("--mods-dir", (Join-Path $Work "gibtsnicht"), "--mods-json", $OwnModsJson, "--releases-json", $EmptyReleases))
Check ($r.Code -eq 1 -and $r.Out -match "existiert nicht") "Fehler 'Mod-Ordner existiert nicht'"

# ============================================================================= Minecraft-Version (eigene Mods)

Write-Host "`n[7b] Eigene Mods nur für die Minecraft-Version der Instanz" -ForegroundColor Cyan
$d = New-ModsDir "mc264"
$null = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases, "--mc", "26.4"))
$n = Names $d
Check ($r.Code -eq 0) "Exit-Code 0"
Check ($r.Out -match "Minecraft-Version: 26\.4 \(--mc\)") "Minecraft-Version per --mc"
Check ($r.Out -match "Chest Catalog: aktualisiert von 1\.9\.8_26\.3 auf 2\.1\.0_26\.4") "Instanz 26.4: Chest Catalog 2.1.0_26.4"
Check ($r.Out -match "Color Changer: keine Version für Minecraft 26\.4 veröffentlicht") "Instanz 26.4: Color Changer -> keine Version für 26.4"
Check (($n -contains "chestcatalog-2.1.0_26.4.jar") -and $n.Count -eq 1) "nur Chest Catalog 2.1.0_26.4 im Ordner"

$d = New-ModsDir "mc262"
$cc262 = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
$cc262Hash = Hash $cc262.FullName
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases, "--mc", "26.2"))
Check ($r.Code -eq 0) "Exit-Code 0"
Check ($r.Out -match "Chest Catalog: keine Version für Minecraft 26\.2 veröffentlicht \(installiert: 1\.9\.8_26\.3\)") "Instanz 26.2: 'keine Version für Minecraft 26.2'"
Check ($r.Out -match "Smart Trading: noch keine Version veröffentlicht") "Mod ganz ohne Releases: weiterhin 'noch keine Version veröffentlicht'"
Check ((Hash $cc262.FullName) -eq $cc262Hash -and (Names $d).Count -eq 1) "installiertes Jar unverändert"

# ============================================================================= Kompatibilitätsprüfung (gefälschte Modrinth-API)

$MrRoot = Join-Path $Work "modrinth-api"
$MrFiles = Join-Path $Work "modrinth-files"
New-Item -ItemType Directory -Force $MrRoot, $MrFiles | Out-Null

function MaliBreaks([string]$l, [string]$m, [string]$t) {
    return @{ depends = @{ minecraft = ">=26.3 <26.4" }; breaks = [ordered]@{ sodium = "<0.9.2-"; litematica = "<$l-"; minihud = "<$m-"; tweakeroo = "<$t-" } }
}
function NeedsMali([string]$min) { return @{ depends = [ordered]@{ minecraft = ">=26.3 <26.4"; malilib = ">=$min- <0.31.0-" }; breaks = @{ malilib = "<$min-" } } }

$mali = @{
    "0.30.0" = (New-ModJar (Join-Path $MrFiles "malilib-fabric-26.3-0.30.0.jar") "malilib" "0.30.0" "MaLiLib" (MaliBreaks "0.29.0" "0.41.0" "0.30.0"))
    "0.30.1" = (New-ModJar (Join-Path $MrFiles "malilib-fabric-26.3-0.30.1.jar") "malilib" "0.30.1" "MaLiLib" (MaliBreaks "0.29.0" "0.41.1" "0.30.0"))
    "0.30.2" = (New-ModJar (Join-Path $MrFiles "malilib-fabric-26.3-0.30.2.jar") "malilib" "0.30.2" "MaLiLib" (MaliBreaks "0.29.1" "0.41.2" "0.30.1"))
    "0.30.3" = (New-ModJar (Join-Path $MrFiles "malilib-fabric-26.3-0.30.3.jar") "malilib" "0.30.3" "MaLiLib" (MaliBreaks "0.29.2" "0.41.3" "0.30.2"))
}
function New-Lite([string]$Dir, [string]$v, [string]$min) { return New-ModJar (Join-Path $Dir "litematica-fabric-26.3-$v.jar") "litematica" $v "Litematica" (NeedsMali $min) }
function New-Mini([string]$Dir, [string]$v, [string]$min) { return New-ModJar (Join-Path $Dir "minihud-fabric-26.3-$v.jar") "minihud" $v "MiniHUD" (NeedsMali $min) }
function New-Tweak([string]$Dir, [string]$v, [string]$min) { return New-ModJar (Join-Path $Dir "tweakeroo-fabric-26.3-$v.jar") "tweakeroo" $v "Tweakeroo" (NeedsMali $min) }

function MrVersion([string]$Number, [string]$Type, [string]$Date, [System.IO.FileInfo]$File) {
    return [ordered]@{
        version_number = $Number; version_type = $Type; date_published = $Date; game_versions = @("26.3"); loaders = @("fabric")
        files = @([ordered]@{
                filename = $File.Name; url = ([Uri]$File.FullName).AbsoluteUri; size = $File.Length; primary = $true
                hashes = [ordered]@{ sha1 = (Get-FileHash -Algorithm SHA1 $File.FullName).Hash.ToLower(); sha512 = (Get-FileHash -Algorithm SHA512 $File.FullName).Hash.ToLower() }
            })
    }
}
$maliJson = ConvertTo-Json -Depth 8 -InputObject @(
    (MrVersion "0.30.3" "release" "2026-11-30T10:00:00Z" $mali["0.30.3"]),
    (MrVersion "0.30.2" "release" "2026-09-27T10:00:00Z" $mali["0.30.2"]),
    (MrVersion "0.30.1" "release" "2026-09-22T10:00:00Z" $mali["0.30.1"]),
    (MrVersion "0.30.0" "beta" "2026-09-21T10:00:00Z" $mali["0.30.0"]))
[System.IO.File]::WriteAllText((Join-Path $MrRoot "malilib.json"), $maliJson, (New-Object System.Text.UTF8Encoding($false)))

function Write-ModsJson([string]$Path, [string]$Policy, [object[]]$Extra = @()) {
    $m = [ordered]@{ minecraftVersion = "26.3"; loader = "fabric"; mods = @(@([ordered]@{ id = "malilib"; name = "MaLiLib"; source = "modrinth"; project = "malilib"; policy = $Policy }) + $Extra) }
    [System.IO.File]::WriteAllText($Path, (ConvertTo-Json -InputObject $m -Depth 5))
}
$MaliOlder = Join-Path $Work "mods-malilib-ifMissingOrOlder.json"
Write-ModsJson $MaliOlder "ifMissingOrOlder"
$MaliMissing = Join-Path $Work "mods-malilib-ifMissing.json"
Write-ModsJson $MaliMissing "ifMissing"

# Lokaler Fake-Server: /project/<slug>/version -> <MrRoot>\<slug>.json (Query wird ignoriert)
$probe = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, 0)
$probe.Start(); $mrPort = $probe.LocalEndpoint.Port; $probe.Stop()
$mrJob = Start-Job -ArgumentList $mrPort, $MrRoot -ScriptBlock {
    param($port, $root)
    $l = New-Object System.Net.Sockets.TcpListener([System.Net.IPAddress]::Loopback, $port)
    $l.Start()
    try {
        while ($true) {
            # nicht blockierend warten, damit Stop-Job den Server beenden kann
            if (-not $l.Pending()) { Start-Sleep -Milliseconds 20; continue }
            $c = $l.AcceptTcpClient()
            try {
                $s = $c.GetStream()
                $buf = New-Object byte[] 16384; $n = $s.Read($buf, 0, $buf.Length)
                $req = [System.Text.Encoding]::ASCII.GetString($buf, 0, [Math]::Max($n, 0))
                $path = (($req -split ' ')[1] -split '\?')[0]
                $status = "404 Not Found"; $body = [System.Text.Encoding]::UTF8.GetBytes('{"error":"not_found"}')
                if ($path -match '^/project/([^/]+)/version$') {
                    $f = Join-Path $root ($Matches[1] + ".json")
                    if (Test-Path $f) { $status = "200 OK"; $body = [System.IO.File]::ReadAllBytes($f) }
                }
                $head = [System.Text.Encoding]::ASCII.GetBytes("HTTP/1.1 $status`r`nContent-Type: application/json`r`nContent-Length: $($body.Length)`r`nConnection: close`r`n`r`n")
                $s.Write($head, 0, $head.Length); $s.Write($body, 0, $body.Length); $s.Flush()
            } catch { } finally { $c.Close() }
        }
    } finally { $l.Stop() }
}
$ready = $false
for ($i = 0; $i -lt 60 -and -not $ready; $i++) {
    try { $tc = New-Object System.Net.Sockets.TcpClient; $tc.Connect("127.0.0.1", $mrPort); $tc.Close(); $ready = $true } catch { Start-Sleep -Milliseconds 250 }
}
$MrApi = "http://127.0.0.1:$mrPort"
$MrCommon = $Common + @("--releases-json", $EmptyReleases, "--modrinth-api", $MrApi)

try {
    Check $ready "Fake-Modrinth-Server läuft"

    Write-Host "`n[13] Vorfall: MaLiLib 0.30.2 + Litematica 0.29.1, MiniHUD 0.41.2, Tweakeroo 0.30.1 -> MaLiLib bleibt 0.30.2" -ForegroundColor Cyan
    $d = New-ModsDir "incident"
    $j = @(
        (Copy-Item $mali["0.30.2"].FullName $d -PassThru),
        (New-Lite $d "0.29.1" "0.30.2"), (New-Mini $d "0.41.2" "0.30.2"), (New-Tweak $d "0.30.1" "0.30.2"),
        (New-FakeJar (Join-Path $d "othermod-1.0.jar") "othermod" "1.0"))
    $hashes = $j | ForEach-Object { Hash $_.FullName }
    $expected = "[HINWEIS] MaLiLib: Update auf 0.30.3 übersprungen – benötigt Litematica ≥ 0.29.2, MiniHUD ≥ 0.41.3, Tweakeroo ≥ 0.30.2 (bitte im Launcher aktualisieren)"
    $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $MaliOlder, "--dry-run"))
    Check ($r.Out.Contains($expected)) "Dry-Run: Warnung wie erwartet"
    $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $MaliOlder))
    Check ($r.Code -eq 0) "Exit-Code 0 (Warnung, kein Fehler)"
    Check ($r.Out.Contains($expected)) "Warnung: '$expected'"
    Check (-not ($r.Out -match "passt nicht zu den installierten Mods")) "kein 'kaputter Zustand' gemeldet (0.30.2 passt)"
    Check ($r.Out -match "Fertig mit 1 Hinweis") "Lauf endet mit Hinweis (Fenster bliebe offen)"
    Check ((@($j | ForEach-Object { Hash $_.FullName }) -join ",") -eq ($hashes -join ",") -and (Names $d).Count -eq 5) "alle Jars unverändert"
    Check (-not (Get-ChildItem $d -Filter "*.download") -and -not (Get-ChildItem $d -Filter "*.modupdater-old")) "keine Temp-Reste"

    Write-Host "`n[14] Litematica 0.29.2, MiniHUD 0.41.3, Tweakeroo 0.30.2 installiert -> MaLiLib wird 0.30.3" -ForegroundColor Cyan
    $d = New-ModsDir "compat-ok"
    $null = Copy-Item $mali["0.30.2"].FullName $d
    $others = @((New-Lite $d "0.29.2" "0.30.3"), (New-Mini $d "0.41.3" "0.30.3"), (New-Tweak $d "0.30.2" "0.30.3"))
    $oh = ($others | ForEach-Object { Hash $_.FullName }) -join ","
    $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $MaliOlder))
    $n = Names $d
    Check ($r.Code -eq 0) "Exit-Code 0"
    Check ($r.Out -match "MaLiLib: aktualisiert von 0\.30\.2 auf 0\.30\.3") "MaLiLib aktualisiert auf 0.30.3"
    Check (($n -contains "malilib-fabric-26.3-0.30.3.jar") -and -not ($n -contains "malilib-fabric-26.3-0.30.2.jar")) "Datei ersetzt"
    Check ($r.Out -match "Fertig – alles in Ordnung") "keine Hinweise (vorher kaputter Zustand ist behoben)"
    Check ((($others | ForEach-Object { Hash $_.FullName }) -join ",") -eq $oh) "Litematica/MiniHUD/Tweakeroo unverändert"

    Write-Host "`n[15] MaLiLib fehlt, Litematica 0.29.1 installiert -> neueste passende MaLiLib (0.30.2)" -ForegroundColor Cyan
    foreach ($case in @(@("missing-older", $MaliOlder), @("missing-ifmissing", $MaliMissing))) {
        $d = New-ModsDir $case[0]
        $lite = New-Lite $d "0.29.1" "0.30.2"
        $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $case[1]))
        $n = Names $d
        $pol = Split-Path -Leaf $case[1]
        Check ($r.Code -eq 0) "${pol}: Exit-Code 0"
        Check ($r.Out -match "MaLiLib: installiert \(0\.30\.2\)" -and ($n -contains "malilib-fabric-26.3-0.30.2.jar") -and $n.Count -eq 2) "${pol}: MaLiLib 0.30.2 installiert (nicht 0.30.3)"
        Check ($r.Out -match "MaLiLib: die neuere Version 0\.30\.3 passt noch nicht zu den installierten Mods – benötigt Litematica ≥ 0\.29\.2") "${pol}: Hinweis auf 0.30.3"
    }

    Write-Host "`n[16] Schon kaputter Zustand (MaLiLib 0.30.3 + Litematica 0.29.1) wird gemeldet, nicht herabgestuft" -ForegroundColor Cyan
    foreach ($case in @(@("broken-older", $MaliOlder, "MaLiLib: aktuell \(0\.30\.3\)"), @("broken-ifmissing", $MaliMissing, "MaLiLib: vorhanden \(0\.30\.3\)"))) {
        $d = New-ModsDir $case[0]
        $m303 = Copy-Item $mali["0.30.3"].FullName $d -PassThru
        $mh = Hash $m303.FullName
        $null = New-Lite $d "0.29.1" "0.30.2"
        $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $case[1]))
        $pol = Split-Path -Leaf $case[1]
        Check ($r.Code -eq 0 -and $r.Out -match $case[2]) "${pol}: Exit-Code 0, MaLiLib bleibt"
        Check ($r.Out.Contains("[HINWEIS] MaLiLib 0.30.3 passt nicht zu den installierten Mods – benötigt Litematica ≥ 0.29.2. Minecraft startet so vermutlich nicht")) "${pol}: Warnung nennt den Konflikt"
        Check ((Hash $m303.FullName) -eq $mh -and (Names $d).Count -eq 2) "${pol}: keine automatische Herabstufung"
    }

    Write-Host "`n[17] Update auf ältere passende Version (MaLiLib 0.30.1 -> 0.30.2, 0.30.3 passt nicht)" -ForegroundColor Cyan
    $d = New-ModsDir "walkback"
    $null = Copy-Item $mali["0.30.1"].FullName $d
    $null = New-Lite $d "0.29.1" "0.30.2"
    $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $MaliOlder))
    $n = Names $d
    Check ($r.Code -eq 0 -and $r.Out -match "MaLiLib: aktualisiert von 0\.30\.1 auf 0\.30\.2") "auf 0.30.2 aktualisiert"
    Check (($n -contains "malilib-fabric-26.3-0.30.2.jar") -and $n.Count -eq 2) "nur 0.30.2 im Ordner"
    Check ($r.Out -match "die neuere Version 0\.30\.3 passt noch nicht") "Hinweis auf 0.30.3"

    Write-Host "`n[18] Keine passende Version: nichts installieren, Warnung" -ForegroundColor Cyan
    $d = New-ModsDir "nocompat"
    $null = New-ModJar (Join-Path $d "litematica-old.jar") "litematica" "0.28.0" "Litematica" @{ depends = @{ malilib = ">=0.29.0- <0.30.0-" } }
    $r = Invoke-Updater ($MrCommon + @("--mods-dir", $d, "--mods-json", $MaliOlder))
    Check ($r.Code -eq 0) "Exit-Code 0"
    Check ($r.Out.Contains("[HINWEIS] MaLiLib: Installation von 0.30.3 übersprungen – benötigt Litematica ≥ 0.29.2; Litematica 0.28.0 verlangt MaLiLib ≥ 0.29.0 und < 0.30.0 (bitte im Launcher aktualisieren)")) "Warnung nennt beide Richtungen (breaks von MaLiLib, depends von Litematica 0.28.0)"
    Check ((Names $d).Count -eq 1) "nichts installiert (Beta 0.30.0 wird nicht genommen)"

    Write-Host "`n[19] Eigene Mod (GitHub) mit Konflikt wird übersprungen" -ForegroundColor Cyan
    $ccBreaks = New-ModJar (Join-Path $Assets "chestcatalog-1.9.9_26.3-breaks.jar") "chestcatalog" "1.9.9_26.3" "Chest Catalog" @{ breaks = @{ litematica = "<0.29.2-" } }
    $relC = Join-Path $Work "releases-conflict.json"
    Write-Releases $relC @((New-Release "chestcatalog-1.9.9_26.3" "2026-11-20T10:00:00Z" @((New-Asset $ccBreaks))))
    $d = New-ModsDir "own-conflict"
    $ccOldJar = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
    $ccOldHash = Hash $ccOldJar.FullName
    $null = New-Lite $d "0.29.1" "0.30.2"
    $exp = "[HINWEIS] Chest Catalog: Update auf 1.9.9_26.3 übersprungen – benötigt Litematica ≥ 0.29.2 (bitte im Launcher aktualisieren)"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $relC, "--dry-run"))
    Check ($r.Out.Contains($exp)) "Dry-Run: Warnung"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $relC))
    Check ($r.Code -eq 0 -and $r.Out.Contains($exp)) "Warnung: '$exp'"
    Check ((Hash $ccOldJar.FullName) -eq $ccOldHash -and (Names $d).Count -eq 2 -and -not (Get-ChildItem $d -Filter "*.download")) "altes Jar unverändert, keine Reste"

    Write-Host "`n[19b] Nicht auswertbare Bedingung (Bereich gegen 1.9.9_26.3) blockiert nicht" -ForegroundColor Cyan
    $d = New-ModsDir "own-unknown"
    $null = New-FakeJar (Join-Path $d "chestcatalog-1.9.8_26.3.jar") "chestcatalog" "1.9.8_26.3"
    $null = New-ModJar (Join-Path $d "addon.jar") "ccaddon" "1.0.0" "CC Addon" @{ depends = @{ chestcatalog = ">=1.9.0" } }
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases))
    Check ($r.Code -eq 0 -and $r.Out -match "Chest Catalog: aktualisiert von 1\.9\.8_26\.3 auf 1\.9\.9_26\.3") "Update trotzdem installiert"
    Check ((Get-Content -Raw -Encoding UTF8 (Join-Path $Data "log.txt")) -match "Bedingung nicht auswertbar.*CC Addon 1\.0\.0 depends chestcatalog") "Hinweis steht im Log"
}
finally {
    Stop-Job $mrJob -ErrorAction SilentlyContinue; Remove-Job $mrJob -Force -ErrorAction SilentlyContinue
}

# ============================================================================= Minecraft-Version: Erkennung + config.json

Write-Host "`n[20] Erkennung aus mmc-pack.json, Übernahme in alte config.json, Umstellung, Korrektur" -ForegroundColor Cyan
$Data2 = Join-Path $Work "data-mc"
New-Item -ItemType Directory -Force $Data2 | Out-Null
$inst = Join-Path $Work "prism\Inst"
$pd = Join-Path $inst ".minecraft\mods"
New-Item -ItemType Directory -Force $pd | Out-Null
function Set-Pack([string]$v) { [System.IO.File]::WriteAllText((Join-Path $inst "mmc-pack.json"), '{"components":[{"uid":"net.minecraft","version":"' + $v + '"},{"uid":"net.fabricmc.fabric-loader","version":"0.17.0"}],"formatVersion":1}') }
function Set-Cfg([hashtable]$c) { [System.IO.File]::WriteAllText((Join-Path $Data2 "config.json"), (ConvertTo-Json -InputObject $c)) }
function Get-Cfg() { return (Get-Content -Raw (Join-Path $Data2 "config.json") | ConvertFrom-Json) }
$CfgArgs = @("--cli", "--no-self-update", "--data-dir", $Data2, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases)

Set-Pack "26.4"
Set-Cfg @{ modsPath = $pd }   # altes Format ohne minecraftVersion
$r = Invoke-Updater $CfgArgs
$cfg = Get-Cfg
Check ($r.Code -eq 0 -and $r.Out -match "Minecraft-Version: 26\.4 \(erkannt: mmc-pack\.json\)") "alte config.json: Version aus mmc-pack.json erkannt"
Check ($r.Out -match "Chest Catalog: installiert \(2\.1\.0_26\.4\)") "passende Mod-Version (26.4) installiert"
Check ($cfg.modsPath -eq $pd -and $cfg.minecraftVersion -eq "26.4" -and $cfg.detectedMinecraftVersion -eq "26.4") "config.json ergänzt (minecraftVersion 26.4)"

Set-Pack "26.3"
$r = Invoke-Updater $CfgArgs
$cfg = Get-Cfg
Check ($r.Out -match "auf Minecraft 26\.3 umgestellt \(bisher eingestellt: 26\.4\)" -and $r.Out -match "Minecraft-Version: 26\.3") "Instanz umgestellt: neue Version erkannt und benutzt"
Check ($r.Out -match "Chest Catalog: aktualisiert von 2\.1\.0_26\.4 auf 1\.9\.9_26\.3") "Mod passend zur neuen Version ersetzt"
Check ($cfg.minecraftVersion -eq "26.3") "config.json aktualisiert"

Set-Cfg @{ modsPath = $pd; minecraftVersion = "26.4"; detectedMinecraftVersion = "26.3" }   # vom Benutzer korrigiert
$r = Invoke-Updater ($CfgArgs + @("--dry-run"))
Check ($r.Out -match "Minecraft-Version: 26\.4 \(gespeichert\)") "Korrektur des Benutzers bleibt, solange die Erkennung unverändert ist"

Remove-Item (Join-Path $inst "mmc-pack.json")
Set-Cfg @{ modsPath = $pd; minecraftVersion = "26.4"; detectedMinecraftVersion = "26.4" }
$r = Invoke-Updater ($CfgArgs + @("--dry-run"))
Check ($r.Out -match "Minecraft-Version: 26\.4 \(gespeichert\)") "Erkennung ergebnislos: gespeicherte Version"

Write-Host "`n[21] Erkennung aus Fabric API / minecraftinstance.json" -ForegroundColor Cyan
$d = New-ModsDir "fapi-detect"
$null = New-FakeJar (Join-Path $d "fabric-api-0.120.0+26.2.jar") "fabric-api" "0.120.0+26.2"
$r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases))
Check ($r.Out -match "Minecraft-Version: 26\.2 \(erkannt: Fabric API 0\.120\.0\+26\.2\)" -and $r.Out -match "Chest Catalog: keine Version für Minecraft 26\.2") "Fabric API 0.120.0+26.2 -> 26.2"
$cfInst = Join-Path $Work "curseforge\Inst"
New-Item -ItemType Directory -Force (Join-Path $cfInst "mods") | Out-Null
[System.IO.File]::WriteAllText((Join-Path $cfInst "minecraftinstance.json"), '{"name":"Inst","gameVersion":"26.4","baseModLoader":{"name":"fabric-0.17.0-26.4"}}')
$r = Invoke-Updater ($Common + @("--mods-dir", (Join-Path $cfInst "mods"), "--mods-json", $OwnModsJson, "--releases-json", $OwnReleases, "--dry-run"))
Check ($r.Out -match "Minecraft-Version: 26\.4 \(erkannt: minecraftinstance\.json\)" -and $r.Out -match "Chest Catalog: würde installiert werden \(2\.1\.0_26\.4\)") "CurseForge minecraftinstance.json -> 26.4"

# ============================================================================= Modrinth (online)

if (-not $SkipOnline) {
    $q = [uri]::EscapeDataString('["fabric"]'); $g = [uri]::EscapeDataString('["26.3"]')
    $fapi = Invoke-RestMethod -Headers $UA "https://api.modrinth.com/v2/project/fabric-api/version?loaders=$q&game_versions=$g"
    $mali = Invoke-RestMethod -Headers $UA "https://api.modrinth.com/v2/project/malilib/version?loaders=$q&game_versions=$g"
    $fapiRel = @($fapi | Where-Object version_type -eq 'release' | Sort-Object { [datetime]$_.date_published } -Descending)
    $maliRel = @($mali | Where-Object version_type -eq 'release' | Sort-Object { [datetime]$_.date_published } -Descending)
    $fapiNewest = $fapiRel[0]; $fapiOldest = $fapiRel[-1]; $maliNewest = $maliRel[0]
    Write-Host "Modrinth: Fabric API neueste Release $($fapiNewest.version_number), älteste $($fapiOldest.version_number); MaLiLib $($maliNewest.version_number)"

    $Cache = Join-Path $Work "cache"
    New-Item -ItemType Directory -Force $Cache | Out-Null
    function Get-MrFile($ver) {
        $f = @($ver.files | Where-Object primary)[0]
        $p = Join-Path $Cache $f.filename
        if (-not (Test-Path $p)) { Invoke-WebRequest -UseBasicParsing -Headers $UA $f.url -OutFile $p }
        return (Get-Item $p)
    }
    $fapiOldFile = Get-MrFile $fapiOldest
    $maliNewFile = Get-MrFile $maliNewest

    Write-Host "`n[8] Leerer Ordner: Fabric API + MaLiLib werden installiert, eigene Mods 'noch keine Version'" -ForegroundColor Cyan
    $d = New-ModsDir "empty"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases, "--dry-run"))
    Check ($r.Code -eq 0 -and $r.Out -match "Fabric API: würde installiert werden" -and (Names $d).Count -eq 0) "Dry-Run: würde installieren, Ordner bleibt leer"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases))
    $n = Names $d
    Check ($r.Code -eq 0) "Exit-Code 0"
    Check ($n -contains (@($fapiNewest.files | Where-Object primary)[0].filename)) "Fabric API $($fapiNewest.version_number) installiert"
    Check ($n -contains (@($maliNewest.files | Where-Object primary)[0].filename)) "MaLiLib $($maliNewest.version_number) installiert"
    Check (([regex]::Matches($r.Out, "noch keine Version veröffentlicht")).Count -eq 5) "5x 'noch keine Version veröffentlicht'"
    Check ($n.Count -eq 2) "genau 2 Dateien"

    Write-Host "`n[9] Ältere Fabric API wird ersetzt, fremde Jars bleiben" -ForegroundColor Cyan
    $d = New-ModsDir "older"
    Copy-Item $fapiOldFile.FullName $d
    $other = New-FakeJar (Join-Path $d "othermod-1.0.jar") "othermod" "1.0"
    $otherHash = Hash $other.FullName
    $dis = New-FakeJar (Join-Path $d "fabric-api-0.1.0+26.3.jar.disabled") "fabric-api" "0.1.0+26.3"
    $disHash = Hash $dis.FullName
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases, "--dry-run"))
    Check ($r.Out -match "Fabric API: würde aktualisiert werden von $([regex]::Escape($fapiOldest.version_number)) auf $([regex]::Escape($fapiNewest.version_number))") "Dry-Run: würde aktualisieren"
    Check ((Names $d) -contains $fapiOldFile.Name) "Dry-Run: nichts verändert"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases))
    $n = Names $d
    Check ($r.Code -eq 0) "Exit-Code 0"
    Check ($r.Out -match "Fabric API: aktualisiert von $([regex]::Escape($fapiOldest.version_number)) auf $([regex]::Escape($fapiNewest.version_number))") "Fabric API aktualisiert"
    Check (-not ($n -contains $fapiOldFile.Name)) "alte Fabric API entfernt"
    Check ((Hash $other.FullName) -eq $otherHash) "fremdes Jar unverändert"
    Check ((Hash $dis.FullName) -eq $disHash) ".disabled-Datei unverändert"

    Write-Host "`n[10] Neuere bzw. gleiche Version bleibt unverändert" -ForegroundColor Cyan
    $d = New-ModsDir "newer"
    $newer = New-FakeJar (Join-Path $d "fabric-api-999.0.0+26.3.jar") "fabric-api" "999.0.0+26.3"
    $newerHash = Hash $newer.FullName
    Copy-Item $maliNewFile.FullName $d
    $before = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + $_.LastWriteTimeUtc.Ticks }) -join ","
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases))
    $after = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + $_.LastWriteTimeUtc.Ticks }) -join ","
    Check ($r.Code -eq 0) "Exit-Code 0"
    Check ($r.Out -match "Fabric API: installierte Version 999\.0\.0\+26\.3 ist neuer als") "neuere Fabric API bleibt"
    # MaLiLib steht in mods.json auf "ifMissing" (Aktualisierung nur über den Launcher)
    Check ($r.Out -match "MaLiLib: vorhanden \($([regex]::Escape($maliNewest.version_number))\), wird laut mods.json nicht aktualisiert") "MaLiLib vorhanden: bleibt (Policy ifMissing)"
    Check ($before -eq $after -and (Hash $newer.FullName) -eq $newerHash) "keine Datei verändert"

    Write-Host "`n[11] Live-GitHub-API + Online-mods.json (Smoke-Test)" -ForegroundColor Cyan
    $d = New-ModsDir "live"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--dry-run"))
    Check ($r.Code -eq 0) "Exit-Code 0 mit echter GitHub-API"

    Write-Host "`n[11b] Live: echte Litematica 0.29.1 / MiniHUD 0.41.2 / Tweakeroo 0.30.1 -> MaLiLib nicht über 0.30.2 hinaus" -ForegroundColor Cyan
    function Get-MrVersionFile([string]$Project, [string]$Number) {
        $list = Invoke-RestMethod -Headers $UA "https://api.modrinth.com/v2/project/$Project/version?loaders=$q&game_versions=$g"
        $v = @($list | Where-Object version_number -eq $Number)[0]
        if (-not $v) { return $null }
        return Get-MrFile $v
    }
    $realJars = @(
        (Get-MrVersionFile "malilib" "0.30.2"), (Get-MrVersionFile "litematica" "0.29.1"),
        (Get-MrVersionFile "minihud" "0.41.2"), (Get-MrVersionFile "tweakeroo" "0.30.1"))
    if ($realJars -contains $null) {
        Write-Host "  INFO  benötigte alte Versionen nicht mehr auf Modrinth – Live-Test übersprungen" -ForegroundColor Yellow
    }
    else {
        $LiveOlder = Join-Path $Work "mods-live-malilib-ifMissingOrOlder.json"
        Write-ModsJson $LiveOlder "ifMissingOrOlder"
        $d = New-ModsDir "live-incident"
        $realJars | ForEach-Object { Copy-Item $_.FullName $d }
        $before = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + (Hash $_.FullName) }) -join ","
        $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $LiveOlder, "--releases-json", $EmptyReleases))
        $after = (Get-ChildItem $d -File | ForEach-Object { $_.Name + ":" + (Hash $_.FullName) }) -join ","
        Check ($r.Code -eq 0) "Exit-Code 0"
        Check ($r.Out -match "MaLiLib: Update auf \S+ übersprungen – benötigt Litematica ≥") "Update übersprungen, Warnung nennt Litematica"
        Check ($before -eq $after) "alle Jars unverändert (MaLiLib bleibt 0.30.2)"

        Write-Host "`n[11c] Live: MaLiLib fehlt, echte Litematica 0.29.1 -> MaLiLib 0.30.2 (Repo-mods.json, ifMissing)" -ForegroundColor Cyan
        $d = New-ModsDir "live-missing"
        $realJars | Select-Object -Skip 1 | ForEach-Object { Copy-Item $_.FullName $d }
        $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--mods-json", $ModsJson, "--releases-json", $EmptyReleases))
        Check ($r.Code -eq 0) "Exit-Code 0"
        Check ($r.Out -match "MaLiLib: installiert \(0\.30\.2\)" -and ((Names $d) -contains $realJars[0].Name)) "MaLiLib 0.30.2 installiert"
    }
}

# ============================================================================= Selbst-Update

if (-not $SkipSelfUpdate) {
    Write-Host "`n[12] Selbst-Update auf eine neuere Version" -ForegroundColor Cyan
    $v999Dir = Join-Path $Work "build-v9.9.9"
    & dotnet build (Join-Path $RepoRoot "src\ModUpdater\ModUpdater.csproj") -c Release -p:Version=9.9.9 -o $v999Dir --nologo -v q | Out-Null
    $v999 = Get-Item (Join-Path $v999Dir "ModUpdater.exe")
    $suDir = New-ModsDir "selfupdate"
    $suExe = Join-Path $suDir "ModUpdater.exe"
    Copy-Item $Exe $suExe
    $mods = New-ModsDir "selfupdate-mods"
    $relSu = Join-Path $Work "releases-selfupdate.json"
    # Wie nach dem Aufräumen im Release-Workflow: nur noch EIN Updater-Release vorhanden
    Write-Releases $relSu @(
        (New-Release "updater-v9.9.9" "2026-11-24T10:00:00Z" @((New-Asset $v999))),
        (New-Release "chestcatalog-1.9.9_26.3" "2026-11-20T10:00:00Z" @((New-Asset $ccNew)))
    )
    $r = Invoke-Updater @("--cli", "--data-dir", $Data, "--mods-dir", $mods, "--mods-json", $OwnModsJson, "--releases-json", $relSu) $suExe
    Check ($r.Out -match "Neue Updater-Version 9\.9\.9 verfügbar") "neue Version erkannt"
    $curVer = ([version](Get-Item $Exe).VersionInfo.FileVersion).ToString(3)
    Check ($r.Out -match "Updater wurde von Version $([regex]::Escape($curVer)) auf 9\.9\.9 aktualisiert") "neue Version gestartet und läuft durch"
    Start-Sleep -Seconds 2
    Check ((Get-Item $suExe).VersionInfo.FileVersion -eq "9.9.9.0") "ModUpdater.exe hat jetzt Version 9.9.9"
    Check (-not (Test-Path "$suExe.new")) "keine .new-Datei übrig"
    if (Test-Path "$suExe.old") { Write-Host "  INFO  .old noch vorhanden (wird beim nächsten Start gelöscht)" }
}

Write-Host "`nErgebnis: $script:Pass bestanden, $script:Fail fehlgeschlagen" -ForegroundColor $(if ($script:Fail -eq 0) { "Green" } else { "Red" })
if ($script:Fail -gt 0) { exit 1 }
