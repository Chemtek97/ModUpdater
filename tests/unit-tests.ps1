<#
  Unit-Tests für die Versions-/Kompatibilitätslogik und die Erkennung der Minecraft-Version.
  Lädt ModUpdater.exe als .NET-Assembly (braucht Windows PowerShell 5.1 bzw. .NET Framework) und ruft die
  öffentlichen Klassen direkt auf. Wird von run-tests.ps1 in einem eigenen Prozess gestartet (damit die EXE
  danach nicht gesperrt bleibt), kann aber auch einzeln laufen:
    powershell -ExecutionPolicy Bypass -File tests\unit-tests.ps1 [-Exe <Pfad>] [-Work <Ordner>]
#>
param(
    [string]$Exe = (Join-Path $PSScriptRoot "..\src\ModUpdater\bin\Release\net48\ModUpdater.exe"),
    [string]$Work = (Join-Path $PSScriptRoot "work\unit")
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$null = [System.Reflection.Assembly]::LoadFrom((Resolve-Path $Exe).Path)

if (Test-Path $Work) { Remove-Item -Recurse -Force $Work }
New-Item -ItemType Directory -Force $Work | Out-Null

$script:Pass = 0
$script:Fail = 0
function Check([bool]$cond, [string]$msg) {
    if ($cond) { $script:Pass++; Write-Host "  PASS  $msg" -ForegroundColor Green }
    else { $script:Fail++; Write-Host "  FAIL  $msg" -ForegroundColor Red }
}

$FV = [ModUpdater.Core.FabricVersion]
$VP = [ModUpdater.Core.VersionPredicate]
$CC = [ModUpdater.Core.CompatChecker]
$MD = [ModUpdater.Core.McVersionDetector]

function Cmp([string]$a, [string]$b) { return $FV::Compare($a, $b) }
function P([string]$pred, [string]$ver) { return [string]$VP::Test($pred, $ver) }
function PV([object]$val, [string]$ver) { return [string]$VP::TestValue($val, $ver) }

# ============================================================================= Versionen
Write-Host "`n[U1] Versionsvergleich (Fabric-SemVer)" -ForegroundColor Cyan
Check ((Cmp "1.0.0" "1.0.0") -eq 0) "1.0.0 = 1.0.0"
Check ((Cmp "1.0" "1.0.0") -eq 0) "1.0 = 1.0.0 (fehlende Stellen = 0)"
Check ((Cmp "1.10.0" "1.9.0") -gt 0) "1.10.0 > 1.9.0 (numerisch)"
Check ((Cmp "0.30.3" "0.30.2") -gt 0) "0.30.3 > 0.30.2"
Check ((Cmp "0.29.2-" "0.29.2-beta") -lt 0) "0.29.2- < 0.29.2-beta (leeres Pre-Release ist das kleinste)"
Check ((Cmp "0.29.2-beta" "0.29.2") -lt 0) "0.29.2-beta < 0.29.2"
Check ((Cmp "0.29.2-" "0.29.1") -gt 0) "0.29.2- > 0.29.1"
$chain = @("1.0.0-alpha", "1.0.0-alpha.1", "1.0.0-alpha.beta", "1.0.0-beta", "1.0.0-beta.2", "1.0.0-beta.11", "1.0.0-rc.1", "1.0.0")
$ok = $true
for ($i = 0; $i -lt $chain.Count - 1; $i++) { if ((Cmp $chain[$i] $chain[$i + 1]) -ge 0) { $ok = $false; Write-Host "      $($chain[$i]) !< $($chain[$i+1])" } }
Check $ok "SemVer-Pre-Release-Reihenfolge alpha < alpha.1 < alpha.beta < beta < beta.2 < beta.11 < rc.1 < Release"
Check ((Cmp "0.141.0+26.3" "0.141.0+26.4") -eq 0) "Build-Metadaten werden ignoriert (0.141.0+26.3 = 0.141.0+26.4)"
Check ((Cmp "0.141.1+26.3" "0.141.0+26.4") -gt 0) "0.141.1+26.3 > 0.141.0+26.4"
Check ($null -eq (Cmp "1.0.6_26.3" "1.0.7_26.3")) "Nicht-SemVer: nicht vergleichbar (null)"
Check ((Cmp "1.0.6_26.3" "1.0.6_26.3") -eq 0) "Nicht-SemVer: gleicher Text = gleich"
Check (-not $FV::Parse("1.0.6_26.3").IsSemantic) "1.0.6_26.3 ist kein SemVer"
Check (-not $FV::Parse("v1.0").IsSemantic) "v1.0 ist kein SemVer"
Check ($FV::Parse("0.29.2-").IsSemantic -and $FV::Parse("0.29.2-").Prerelease -eq "") "0.29.2- ist SemVer mit leerem Pre-Release"

# ============================================================================= Prädikate
Write-Host "`n[U2] Versions-Prädikate: Operatoren" -ForegroundColor Cyan
Check ((P "*" "1.2.3") -eq "Match") "* passt immer"
Check ((P "" "1.2.3") -eq "Match") "leerer String passt immer"
Check ((P "=1.2.3" "1.2.3") -eq "Match" -and (P "=1.2.3" "1.2.4") -eq "NoMatch") "=1.2.3"
Check ((P "1.2.3" "1.2.3") -eq "Match" -and (P "1.2.3" "1.2.4") -eq "NoMatch") "ohne Operator = Gleichheit"
Check ((P ">=1.2.0" "1.2.0") -eq "Match" -and (P ">=1.2.0" "1.1.9") -eq "NoMatch") ">=1.2.0"
Check ((P ">1.2.0" "1.2.0") -eq "NoMatch" -and (P ">1.2.0" "1.2.1") -eq "Match") ">1.2.0"
Check ((P "<=1.2.0" "1.2.0") -eq "Match" -and (P "<=1.2.0" "1.2.1") -eq "NoMatch") "<=1.2.0"
Check ((P "<1.2.0" "1.1.9") -eq "Match" -and (P "<1.2.0" "1.2.0") -eq "NoMatch") "<1.2.0"
Check ((P "~1.2.3" "1.2.9") -eq "Match" -and (P "~1.2.3" "1.3.0") -eq "NoMatch" -and (P "~1.2.3" "1.2.2") -eq "NoMatch") "~1.2.3 (gleiche Major.Minor, >=)"
Check ((P "^1.2.3" "1.9.0") -eq "Match" -and (P "^1.2.3" "2.0.0") -eq "NoMatch" -and (P "^1.2.3" "1.2.2") -eq "NoMatch") "^1.2.3 (gleiche Major, >=)"
Check ((P "~26.3" "26.3.1") -eq "Match" -and (P "~26.3" "26.4") -eq "NoMatch") "~26.3 (Minecraft-Stil)"

Write-Host "`n[U3] x-Bereiche" -ForegroundColor Cyan
Check ((P "1.2.x" "1.2.0") -eq "Match" -and (P "1.2.x" "1.2.99") -eq "Match") "1.2.x passt auf 1.2.0 und 1.2.99"
Check ((P "1.2.x" "1.3.0") -eq "NoMatch" -and (P "1.2.x" "1.1.9") -eq "NoMatch") "1.2.x passt nicht auf 1.3.0 / 1.1.9"
Check ((P "1.x" "1.5") -eq "Match" -and (P "1.x" "2.0") -eq "NoMatch") "1.x"
Check ((P "1.2.X" "1.2.7") -eq "Match" -and (P "1.2.*" "1.2.7") -eq "Match") "1.2.X und 1.2.* wie 1.2.x"
Check ((P "1.x.x" "1.4.2") -eq "Match") "1.x.x wie 1.x"
Check ((P ">=1.x" "1.5") -eq "Unknown") ">=1.x ist ungültig -> nicht auswertbar"

Write-Host "`n[U4] UND (Leerzeichen) / ODER (Array) / Pre-Release-Grenzen" -ForegroundColor Cyan
$range = ">=0.30.2- <0.31.0-"
Check ((P $range "0.30.2") -eq "Match" -and (P $range "0.30.3") -eq "Match") "$range passt auf 0.30.2, 0.30.3"
Check ((P $range "0.30.2-beta.1") -eq "Match") "$range passt auf 0.30.2-beta.1"
Check ((P $range "0.30.1") -eq "NoMatch" -and (P $range "0.31.0") -eq "NoMatch" -and (P $range "0.31.0-alpha") -eq "NoMatch") "$range passt nicht auf 0.30.1, 0.31.0, 0.31.0-alpha"
Check ((P "<0.29.2-" "0.29.1") -eq "Match") "<0.29.2- passt auf 0.29.1"
Check ((P "<0.29.2-" "0.29.2") -eq "NoMatch") "<0.29.2- passt NICHT auf 0.29.2"
Check ((P "<0.29.2-" "0.29.2-beta") -eq "NoMatch") "<0.29.2- passt NICHT auf 0.29.2-beta (unter jedem 0.29.2-Build)"
Check ((P "<0.29.2" "0.29.2-beta") -eq "Match") "<0.29.2 (ohne -) passt dagegen auf 0.29.2-beta"
Check ((P ">=0.29.2-" "0.29.2-rc.1") -eq "Match") ">=0.29.2- passt auf 0.29.2-rc.1"
Check ((PV @("<1.0", ">=2.0") "1.5") -eq "NoMatch" -and (PV @("<1.0", ">=2.0") "2.1") -eq "Match" -and (PV @("<1.0", ">=2.0") "0.5") -eq "Match") "Array = ODER"
Check ((PV ([object[]]@()) "1.0") -eq "Unknown") "leeres Array: nicht auswertbar"
Check ((PV ">=1.0 <2.0" "1.5") -eq "Match") "TestValue mit String"

Write-Host "`n[U5] Build-Metadaten und Nicht-SemVer" -ForegroundColor Cyan
Check ((P ">=0.141.0" "0.141.0+26.3") -eq "Match") ">=0.141.0 passt auf 0.141.0+26.3"
Check ((P "=0.141.0+26.4" "0.141.0+26.3") -eq "Match") "= ignoriert Build-Metadaten"
Check ((P "=1.0.6_26.3" "1.0.6_26.3") -eq "Match" -and (P "1.0.6_26.3" "1.0.6_26.3") -eq "Match") "Nicht-SemVer: Gleichheit"
Check ((P "=1.0.6_26.3" "1.0.7_26.3") -eq "NoMatch") "Nicht-SemVer: Ungleichheit"
Check ((P ">=1.0.0" "1.0.6_26.3") -eq "Unknown") "Bereich gegen Nicht-SemVer-Version: nicht auswertbar"
Check ((P ">=1.0.6_26.3" "1.0.7_26.3") -eq "Unknown") "Bereich mit Nicht-SemVer-Grenze: nicht auswertbar"
Check ((P "1.0.6" "1.0.6_26.3") -eq "NoMatch") "=1.0.6 gegen 1.0.6_26.3: Textvergleich -> passt nicht"
Check ((P ">=1.0.0 =2.0.0" "x_y") -eq "NoMatch") "UND: nicht auswertbar + passt nicht = passt nicht"
Check ((P ">=1.0.0 <9" "x_y") -eq "Unknown") "UND: nur nicht auswertbare Teile = nicht auswertbar"

# ============================================================================= Kompatibilität
Write-Host "`n[U6] Kompatibilitätsprüfung (fabric.mod.json)" -ForegroundColor Cyan
function M([string]$json) { return [ModUpdater.Core.JarInspector]::ParseModJson($json) }
function L() { return , (New-Object 'System.Collections.Generic.List[ModUpdater.Core.FabricModInfo]') }
function Self([int]$n) { return [Func[int, bool]] { param($g) $g -eq $n }.GetNewClosure() }

$lite291 = M '{"id":"litematica","name":"Litematica","version":"0.29.1","depends":{"minecraft":">=26.3 <26.4","malilib":">=0.30.2- <0.31.0-"},"breaks":{"malilib":"<0.30.2-"}}'
$lite292 = M '{"id":"litematica","name":"Litematica","version":"0.29.2","depends":{"minecraft":">=26.3 <26.4","malilib":">=0.30.3- <0.31.0-"},"breaks":{"malilib":"<0.30.3-"}}'
$mini412 = M '{"id":"minihud","name":"MiniHUD","version":"0.41.2","depends":{"malilib":">=0.30.2- <0.31.0-"},"breaks":{"malilib":"<0.30.2-"}}'
$tweak301 = M '{"id":"tweakeroo","name":"Tweakeroo","version":"0.30.1","depends":{"malilib":">=0.30.2- <0.31.0-"},"breaks":{"malilib":"<0.30.2-"}}'
$mali303 = M '{"id":"malilib","name":"MaLiLib","version":"0.30.3","depends":{"minecraft":">=26.3 <26.4","fabric-networking-api-v1":"*"},"breaks":{"sodium":"<0.9.2-","litematica":"<0.29.2-","minihud":"<0.41.3-","tweakeroo":"<0.30.2-"}}'
$mali302 = M '{"id":"malilib","name":"MaLiLib","version":"0.30.2","depends":{"minecraft":">=26.3 <26.4"},"breaks":{"sodium":"<0.9.2-","litematica":"<0.29.1-","minihud":"<0.41.2-","tweakeroo":"<0.30.1-"}}'
Check ($mali303.Breaks.Count -eq 4 -and $lite291.Depends["malilib"] -eq ">=0.30.2- <0.31.0-") "fabric.mod.json: depends/breaks gelesen"

$others = L; $others.Add($lite291); $others.Add($mini412); $others.Add($tweak301)
$r = $CC::CheckCandidate($others, $mali303, "26.3")
$desc = $CC::Describe($r.Problems, (Self 3))
Check ($r.Problems.Count -eq 3) "Vorfall: MaLiLib 0.30.3 gegen Litematica 0.29.1/MiniHUD 0.41.2/Tweakeroo 0.30.1 -> 3 Konflikte"
Check ($desc -eq "benötigt Litematica ≥ 0.29.2, MiniHUD ≥ 0.41.3, Tweakeroo ≥ 0.30.2") "Beschreibung: '$desc'"
$r = $CC::CheckCandidate($others, $mali302, "26.3")
Check ($r.Problems.Count -eq 0) "MaLiLib 0.30.2 passt zu denselben Mods"

$o2 = L; $o2.Add($lite292)
$r = $CC::CheckCandidate($o2, $mali302, "26.3")
$desc = $CC::Describe($r.Problems, (Self 1))
Check ($r.Problems.Count -eq 2) "(b)+(c): Litematica 0.29.2 verlangt MaLiLib >=0.30.3 und bricht <0.30.3 -> 2 Konflikte mit MaLiLib 0.30.2"
Check ($desc -match "Litematica 0\.29\.2 verlangt MaLiLib ≥ 0\.30\.3 und < 0\.31\.0" -and $desc -match "Litematica 0\.29\.2 ist nicht kompatibel mit MaLiLib 0\.30\.2") "Beschreibung: '$desc'"
$r = $CC::CheckCandidate($o2, $mali303, "26.3")
Check ($r.Problems.Count -eq 0) "MaLiLib 0.30.3 passt zu Litematica 0.29.2"

$fapi140 = M '{"id":"fabric-api","name":"Fabric API","version":"0.140.0+26.3"}'
$own = M '{"id":"chestcatalog","name":"Chest Catalog","version":"1.9.9_26.3","depends":{"fabric-api":">=0.141.0","sodium":">=1.0","java":">=99","fabricloader":">=9.9"}}'
$o3 = L; $o3.Add($fapi140)
$r = $CC::CheckCandidate($o3, $own, "26.3")
$desc = $CC::Describe($r.Problems, (Self 1))
Check ($r.Problems.Count -eq 1 -and $desc -eq "benötigt Fabric API ≥ 0.141.0 (vorhanden: 0.140.0+26.3)") "eigene depends gegen ältere Fabric API: '$desc' (sodium fehlt -> egal, java/fabricloader ignoriert)"

$mcmod = M '{"id":"x","name":"X","version":"1.0.0","depends":{"minecraft":"~26.4"}}'
$r = $CC::CheckCandidate((L), $mcmod, "26.3")
Check ($r.Problems.Count -eq 1 -and ($CC::Describe($r.Problems, (Self 0))) -eq "benötigt Minecraft 26.4.x (vorhanden: 26.3)") "depends.minecraft gegen die Instanz-Version"
Check ($CC::CheckCandidate((L), $mcmod, "26.4").Problems.Count -eq 0) "depends.minecraft passt bei 26.4"
Check ($CC::CheckCandidate((L), $mcmod, $null).Problems.Count -eq 0) "ohne bekannte Minecraft-Version keine Prüfung"

$prov = M '{"id":"newlib","name":"NewLib","version":"1.0.0","provides":["oldlib"]}'
$user = M '{"id":"user","name":"User","version":"1.0.0","depends":{"oldlib":">=2.0.0"}}'
$o4 = L; $o4.Add($user)
Check ($CC::CheckCandidate($o4, $prov, "26.3").Problems.Count -eq 1) "provides: Abhängigkeit auf Alias wird gegen den Kandidaten geprüft"

$nestUser = M '{"id":"user2","name":"User2","version":"1.0.0","depends":{"libx":">=2.0.0"}}'
$withNested = M '{"id":"bundle","name":"Bundle","version":"1.0.0"}'
$withNested.Nested.Add((M '{"id":"libx","name":"LibX","version":"1.0.0"}'))
$o5 = L; $o5.Add($nestUser)
Check ($CC::CheckCandidate($o5, $withNested, "26.3").Problems.Count -eq 1) "jar-in-jar: mitgelieferte Mod wird geprüft"
$o5.Add((M '{"id":"libx","name":"LibX","version":"2.1.0"}'))
Check ($CC::CheckCandidate($o5, $withNested, "26.3").Problems.Count -eq 0) "jar-in-jar: andere passende Version vorhanden -> kein Konflikt"

$soft = M '{"id":"soft","name":"Soft","version":"1.0.0","recommends":{"litematica":">=9"},"suggests":{"litematica":">=9"},"conflicts":{"litematica":"*"}}'
$o6 = L; $o6.Add($lite291)
$r = $CC::CheckCandidate($o6, $soft, "26.3")
Check ($r.Problems.Count -eq 0 -and $r.Hints.Count -eq 3) "recommends/suggests/conflicts: nur Hinweise, kein Konflikt"

$ccNon = M '{"id":"chestcatalog","name":"Chest Catalog","version":"1.0.6_26.3"}'
$dep = M '{"id":"addon","name":"Addon","version":"1.0.0","depends":{"chestcatalog":">=1.0.0"}}'
$o7 = L; $o7.Add($dep)
$r = $CC::CheckCandidate($o7, $ccNon, "26.3")
Check ($r.Problems.Count -eq 0 -and $r.Hints.Count -eq 1) "Bereich gegen Nicht-SemVer-Version: kein Konflikt, aber Hinweis"

$all = L; $all.Add($mali303); $all.Add($lite291); $all.Add((M '{"id":"other","version":"1.0.0","breaks":{"foo":"*"}}')); $all.Add((M '{"id":"foo","version":"1.0.0"}'))
$r = $CC::Evaluate($all, (Self 0), "26.3")
Check ($r.Problems.Count -eq 1) "Ordner-Prüfung: nur Konflikte mit Beteiligung der geprüften Mod (fremde Konflikte ignoriert)"

# ============================================================================= Jar-in-Jar lesen
Write-Host "`n[U7] Jar mit mitgelieferten Jars lesen" -ForegroundColor Cyan
function New-Zip([string]$Path, [hashtable]$Files) {
    $tmp = Join-Path $Work ("z-" + [guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Force $tmp | Out-Null
    foreach ($k in $Files.Keys) {
        $p = Join-Path $tmp $k
        New-Item -ItemType Directory -Force (Split-Path $p) | Out-Null
        if ($Files[$k] -is [byte[]]) { [System.IO.File]::WriteAllBytes($p, $Files[$k]) } else { [System.IO.File]::WriteAllText($p, $Files[$k]) }
    }
    if (Test-Path $Path) { Remove-Item -Force $Path }
    [System.IO.Compression.ZipFile]::CreateFromDirectory($tmp, $Path)
    Remove-Item -Recurse -Force $tmp
}
$innerPath = Join-Path $Work "inner.jar"
New-Zip $innerPath @{ "fabric.mod.json" = '{"id":"libx","version":"1.2.3","provides":["libx-alias"]}' }
$outerPath = Join-Path $Work "outer.jar"
New-Zip $outerPath @{
    "fabric.mod.json" = '{"id":"outer","version":"1.0.0","jars":[{"file":"META-INF/jars/inner.jar"},{"file":"META-INF/jars/kaputt.jar"},{"file":"META-INF/jars/fehlt.jar"}]}'
    "META-INF/jars/inner.jar" = [System.IO.File]::ReadAllBytes($innerPath)
    "META-INF/jars/kaputt.jar" = "kein zip"
}
$info = [ModUpdater.Core.JarInspector]::Read($outerPath)
Check ($info.Id -eq "outer" -and $info.Nested.Count -eq 1 -and $info.Nested[0].Id -eq "libx" -and $info.Nested[0].Provides[0] -eq "libx-alias") "mitgeliefertes Jar gelesen, defektes/fehlendes ignoriert"

# ============================================================================= Minecraft-Version
Write-Host "`n[U8] Minecraft-Version: Release-Tags" -ForegroundColor Cyan
$UE = [ModUpdater.Core.UpdateEngine]
Check ($UE::McOfTag("colorchanger-1.0.6_26.3", "colorchanger") -eq "26.3") "colorchanger-1.0.6_26.3 -> 26.3"
Check ($UE::McOfTag("chestcatalog-1.9.9_26.3.1", "chestcatalog") -eq "26.3.1") "Text nach dem letzten _"
Check ($null -eq $UE::McOfTag("colorchanger-1.0.6", "colorchanger")) "Tag ohne _<mc> (Altlast) -> keine Version"

Write-Host "`n[U9] Minecraft-Version erkennen" -ForegroundColor Cyan
# Prism/MultiMC
$prism = Join-Path $Work "prism\Inst"
New-Item -ItemType Directory -Force (Join-Path $prism ".minecraft\mods") | Out-Null
[System.IO.File]::WriteAllText((Join-Path $prism "mmc-pack.json"), '{"components":[{"uid":"net.fabricmc.fabric-loader","version":"0.17.0"},{"uid":"net.minecraft","version":"26.4"}],"formatVersion":1}')
$d = $MD::Detect((Join-Path $prism ".minecraft\mods"), $null)
Check ($d.Version -eq "26.4" -and $d.Confident -and $d.Source -eq "mmc-pack.json") "Prism: mmc-pack.json (net.minecraft) -> 26.4"
# CurseForge
$cf = Join-Path $Work "curseforge\Inst"
New-Item -ItemType Directory -Force (Join-Path $cf "mods") | Out-Null
[System.IO.File]::WriteAllText((Join-Path $cf "minecraftinstance.json"), '{"name":"Inst","gameVersion":"26.2","baseModLoader":{"name":"fabric-0.17.0-26.2"}}')
$d = $MD::Detect((Join-Path $cf "mods"), $null)
Check ($d.Version -eq "26.2" -and $d.Confident -and $d.Source -eq "minecraftinstance.json") "CurseForge: minecraftinstance.json -> 26.2"
# Modrinth (alt)
$mr = Join-Path $Work "modrinth\Profil"
New-Item -ItemType Directory -Force (Join-Path $mr "mods") | Out-Null
[System.IO.File]::WriteAllText((Join-Path $mr "profile.json"), '{"metadata":{"name":"Profil","game_version":"26.1","loader":"fabric"}}')
$d = $MD::Detect((Join-Path $mr "mods"), $null)
Check ($d.Version -eq "26.1" -and $d.Confident) "Modrinth (alt): profile.json -> 26.1"
# Fabric API (fabric.mod.json-Version)
$fa = Join-Path $Work "official1\mods"
New-Item -ItemType Directory -Force $fa | Out-Null
New-Zip (Join-Path $fa "fabric-api.jar") @{ "fabric.mod.json" = '{"id":"fabric-api","version":"0.141.0+26.3"}' }
$d = $MD::Detect($fa, $null)
Check ($d.Version -eq "26.3" -and $d.Confident) "Fabric API-Version 0.141.0+26.3 -> 26.3"
# Fabric API (nur Dateiname)
$fa2 = Join-Path $Work "official2\mods"
New-Item -ItemType Directory -Force $fa2 | Out-Null
New-Zip (Join-Path $fa2 "fabric-api-0.120.0+26.1.jar") @{ "readme.txt" = "ohne fabric.mod.json" }
$d = $MD::Detect($fa2, $null)
Check ($d.Version -eq "26.1" -and $d.Confident) "Dateiname fabric-api-0.120.0+26.1.jar -> 26.1"
# depends.minecraft (unsicher)
$dm = Join-Path $Work "official3\mods"
New-Item -ItemType Directory -Force $dm | Out-Null
New-Zip (Join-Path $dm "a.jar") @{ "fabric.mod.json" = '{"id":"a","version":"1.0","depends":{"minecraft":"~26.3"}}' }
New-Zip (Join-Path $dm "b.jar") @{ "fabric.mod.json" = '{"id":"b","version":"1.0","depends":{"minecraft":">=26.3- <26.4-"}}' }
New-Zip (Join-Path $dm "c.jar") @{ "fabric.mod.json" = '{"id":"c","version":"1.0","depends":{"minecraft":"26.2"}}' }
$d = $MD::Detect($dm, $null)
Check ($d.Version -eq "26.3" -and -not $d.Confident) "depends.minecraft der Mods (Mehrheit) -> 26.3, nur vermutet"
$none = Join-Path $Work "official4\mods"
New-Item -ItemType Directory -Force $none | Out-Null
Check ($null -eq $MD::Detect($none, $null)) "nichts erkennbar -> null"

Write-Host "`n[U10] Minecraft-Version: gespeichert vs. erkannt" -ForegroundColor Cyan
function Det([string]$v, [bool]$conf = $true) { $x = New-Object ModUpdater.Core.McDetection; $x.Version = $v; $x.Source = "test"; $x.Confident = $conf; return $x }
$r = $MD::Resolve("26.9", (Det "26.4"), "26.3", "26.3", "26.3", $true)
Check ($r.Version -eq "26.9" -and -not $r.ShouldSave) "--mc gewinnt immer, nichts gespeichert"
$r = $MD::Resolve($null, (Det "26.4"), $null, $null, "26.3", $true)
Check ($r.Version -eq "26.4" -and $r.ShouldSave -and $r.SaveVersion -eq "26.4" -and $r.SaveDetected -eq "26.4") "alte config.json ohne Version: erkannt und gespeichert"
$r = $MD::Resolve($null, $null, $null, $null, "26.3", $true)
Check ($r.Version -eq "26.3" -and -not $r.ShouldSave) "alte config.json, nichts erkannt: Standard aus mods.json"
$r = $MD::Resolve($null, (Det "26.4"), "26.3", "26.3", "26.3", $true)
Check ($r.Version -eq "26.4" -and $r.ShouldSave -and $r.ChangedFrom -eq "26.3") "Instanz umgestellt (erkannt 26.4 statt 26.3): neue Version benutzt und gespeichert"
$r = $MD::Resolve($null, (Det "26.4"), "26.3", $null, "26.3", $true)
Check ($r.Version -eq "26.4" -and $r.ShouldSave) "gespeichert 26.3 ohne Erkennungs-Stand, erkannt 26.4: erkannte gewinnt"
$r = $MD::Resolve($null, (Det "26.4"), "26.2", "26.4", "26.3", $true)
Check ($r.Version -eq "26.2" -and -not $r.ShouldSave) "vom Benutzer korrigiert (26.2, Erkennung unverändert 26.4): Korrektur bleibt"
$r = $MD::Resolve($null, $null, "26.4", "26.4", "26.3", $true)
Check ($r.Version -eq "26.4" -and -not $r.ShouldSave) "Erkennung ergebnislos: gespeicherte Version"
$r = $MD::Resolve($null, (Det "26.4" $false), "26.3", "26.3", "26.3", $true)
Check ($r.Version -eq "26.3") "nur vermutete Erkennung überschreibt gespeicherte Version nicht"
$r = $MD::Resolve($null, (Det "26.3"), "26.3", $null, "26.3", $true)
Check ($r.Version -eq "26.3" -and $r.ShouldSave -and $r.SaveDetected -eq "26.3") "Erkennung bestätigt gespeicherte Version: Erkennungs-Stand wird nachgetragen"
$r = $MD::Resolve($null, (Det "26.4"), "26.3", "26.3", "26.3", $false)
Check ($r.Version -eq "26.4" -and -not $r.ShouldSave) "anderer Ordner als in config.json: Erkennung, nichts speichern"

Write-Host "`nUnit-Ergebnis: $script:Pass bestanden, $script:Fail fehlgeschlagen" -ForegroundColor $(if ($script:Fail -eq 0) { "Green" } else { "Red" })
if ($script:Fail -gt 0) { exit 1 }
