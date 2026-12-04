<#
  End-to-End-Tests für ModUpdater.exe (Konsolen-Modus).

  Nutzt nur Test-Ordner unter -Work; %APPDATA%\ModUpdater wird dank --data-dir nicht angefasst.
  Eigene Mods werden über eine gefälschte Releases-Liste (--releases-json) mit selbst gebauten
  Jars (file://) getestet, Fabric API / MaLiLib live gegen Modrinth.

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
$colNew = New-FakeJar (Join-Path $Assets "colorchanger-1.0.6.jar") "colorchanger" "1.0.6"
$gk3 = New-FakeJar (Join-Path $Assets "guikit-1.0.3.jar") "guikit" "1.0.3"
$semiPre = New-FakeJar (Join-Path $Assets "semi-0.9.0.jar") "semi" "0.9.0"
$stWrong = New-FakeJar (Join-Path $Assets "smarttrading-1.0.0.jar") "otherid" "1.0.0"

$OwnReleases = Join-Path $Work "releases-own.json"
Write-Releases $OwnReleases @(
    (New-Release "chestcatalog-1.9.8_26.3" "2026-11-01T10:00:00Z" @((New-Asset $ccOld))),
    (New-Release "chestcatalog-1.9.9_26.3" "2026-11-20T10:00:00Z" @((New-Asset $ccNew))),
    (New-Release "chestcatalog-2.0.0_26.3" "2026-11-25T10:00:00Z" @((New-Asset $ccPre)) $true),
    (New-Release "chestcatalog-3.0.0_26.3" "2026-11-26T10:00:00Z" @((New-Asset $ccPre)) $false $true),
    (New-Release "colorchanger-1.0.6" "2026-11-21T10:00:00Z" @((New-Asset $colNew))),
    (New-Release "guikit-1.0.3" "2026-11-22T10:00:00Z" @((New-Asset $gk3))),
    (New-Release "semi-0.9.0" "2026-11-23T10:00:00Z" @((New-Asset $semiPre)) $true),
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
Check ($r.Out -match "Chest Catalog: aktualisiert von 1\.9\.8_26\.3 auf 1\.9\.9_26\.3") "Chest Catalog aktualisiert (Prerelease 2.0.0 und Draft 3.0.0 ignoriert)"
Check (($n -contains "chestcatalog-1.9.9_26.3.jar") -and -not ($n -contains "chestcatalog-1.9.8_26.3.jar")) "alte Chest-Catalog-Datei ersetzt"
Check ($r.Out -match "Color Changer: installiert \(1\.0\.6\)") "Color Changer installiert"
Check ($r.Out -match "GuiKit: aktuell \(1\.0\.3\), doppelte Datei\(en\) entfernt: guikit-1\.0\.2\.jar") "GuiKit-Duplikat entfernt"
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
Check ($r.Out -match "Chest Catalog: aktuell \(1\.9\.9_26\.3\)" -and $r.Out -match "Color Changer: aktuell \(1\.0\.6\)") "alles aktuell"
Check ($before -eq $after) "keine Datei verändert"

Write-Host "`n[3] Falsche Mod-ID im Release-Jar" -ForegroundColor Cyan
$rel3 = Join-Path $Work "releases-wrongid.json"
Write-Releases $rel3 @((New-Release "smarttrading-1.0.0" "2026-11-01T10:00:00Z" @((New-Asset $stWrong))))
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
Write-Releases $rel5 @((New-Release "colorchanger-1.0.6" "2026-11-01T10:00:00Z" @((New-Asset $colNew 12345))))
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
    Check ($r.Out -match "MaLiLib: aktuell \($([regex]::Escape($maliNewest.version_number))\)") "gleiche MaLiLib: aktuell"
    Check ($before -eq $after -and (Hash $newer.FullName) -eq $newerHash) "keine Datei verändert"

    Write-Host "`n[11] Live-GitHub-API + Online-mods.json (Smoke-Test)" -ForegroundColor Cyan
    $d = New-ModsDir "live"
    $r = Invoke-Updater ($Common + @("--mods-dir", $d, "--dry-run"))
    Check ($r.Code -eq 0) "Exit-Code 0 mit echter GitHub-API"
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
    Write-Releases $relSu @(
        (New-Release "updater-v9.9.9" "2026-11-24T10:00:00Z" @((New-Asset $v999))),
        (New-Release "updater-v1.0.0" "2026-11-01T10:00:00Z" @())
    )
    $r = Invoke-Updater @("--cli", "--data-dir", $Data, "--mods-dir", $mods, "--mods-json", $OwnModsJson, "--releases-json", $relSu) $suExe
    Check ($r.Out -match "Neue Updater-Version 9\.9\.9 verfügbar") "neue Version erkannt"
    Check ($r.Out -match "Updater wurde von Version 1\.0\.0 auf 9\.9\.9 aktualisiert") "neue Version gestartet und läuft durch"
    Start-Sleep -Seconds 2
    Check ((Get-Item $suExe).VersionInfo.FileVersion -eq "9.9.9.0") "ModUpdater.exe hat jetzt Version 9.9.9"
    Check (-not (Test-Path "$suExe.new")) "keine .new-Datei übrig"
    if (Test-Path "$suExe.old") { Write-Host "  INFO  .old noch vorhanden (wird beim nächsten Start gelöscht)" }
}

Write-Host "`nErgebnis: $script:Pass bestanden, $script:Fail fehlgeschlagen" -ForegroundColor $(if ($script:Fail -eq 0) { "Green" } else { "Red" })
if ($script:Fail -gt 0) { exit 1 }
