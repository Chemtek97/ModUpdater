<#
  Erzeugt das ModUpdater-Icon (Pixel-Art-Block mit gruenem Download-Pfeil) komplett selbst gezeichnet,
  ohne fremde Texturen. Ausgabe:
    src\ModUpdater\app.ico   (16, 24, 32, 48, 64, 128, 256 px; 256 als PNG, Rest als BMP/DIB)
    docs\icon-preview.png    (256 px)
  Aufruf:  powershell -ExecutionPolicy Bypass -File tools\GenerateIcon.ps1
  Das Raster (16x16) ist von Hand gezeichnet und wird per Nearest-Neighbour skaliert -> immer scharfe Pixel.
#>
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent

# Farben (RGB). '.' = transparent
$pal = @{
  'O' = @(0x2B,0x1B,0x12)   # Umriss
  'T' = @(0x6F,0xC2,0x3A)   # Gras oben (hell)
  'i' = @(0x8D,0xDB,0x55)   # Gras-Highlight
  'g' = @(0x4F,0x9A,0x2C)   # Gras links
  'h' = @(0x37,0x74,0x22)   # Gras rechts
  'D' = @(0x9A,0x65,0x3A)   # Erde links
  'E' = @(0x6B,0x42,0x24)   # Erde rechts
  'k' = @(0x7C,0x4D,0x2A)   # Erde-Fleck (dunkler)
  'q' = @(0x0B,0x5A,0x22)   # Pfeil-Umriss
  'A' = @(0x2E,0xE0,0x5A)   # Pfeil
  'W' = @(0x9B,0xFF,0xB4)   # Pfeil-Highlight
}

$rows = @(
  '.......OO.......',
  '.....OTTiTO.....',
  '...OTTTTTTTTO...',
  '.OTTiTTTTTTiTTO.',
  '.OgTTTTTiTTTThO.',
  '.OgggTTTTTThhhO.',
  '.OgggggTThhhhhO.',
  '.ODDDDDDEEEEEEO.',
  '.ODDkDDDEEEkEEO.',
  '.ODDDDDDEEEEEEO.',
  '.ODDDkDDEEkEEEO.',
  '..ODDDDDEEEEEO..',
  '....ODDDEEEO....',
  '......ODEO......',
  '.......OO.......',
  '................'
)
# Pfeil (zeigt nach unten) in den Block gezeichnet, Mitte = Spalte 11
$arrow = @(
  @(6,  '.........qqqqq..'),
  @(7,  '.........qWAAq..'),
  @(8,  '.........qWAAq..'),
  @(9,  '.........qWAAq..'),
  @(10, '.......qqqqqqqqq'),
  @(11, '.......qWWAAAAAq'),
  @(12, '........qWAAAAq.'),
  @(13, '.........qAAAq..'),
  @(14, '..........qAq...'),
  @(15, '...........q....')
)
$grid = New-Object 'object[,]' 16,16
for ($y=0; $y -lt 16; $y++) { for ($x=0; $x -lt 16; $x++) { $grid[$y,$x] = $rows[$y][$x] } }
foreach ($a in $arrow) {
  $y = $a[0]; $line = $a[1]
  for ($x=0; $x -lt 16; $x++) { if ($line[$x] -ne '.') { $grid[$y,$x] = $line[$x] } }
}

# Pixel (BGRA-Bytes) fuer Groesse $n per Nearest-Neighbour aus dem 16er-Raster
function Get-Pixels([int]$n) {
  $px = New-Object 'byte[]' ($n*$n*4)
  for ($y=0; $y -lt $n; $y++) {
    $sy = [Math]::Min(15, [int][Math]::Floor($y*16/$n))
    for ($x=0; $x -lt $n; $x++) {
      $sx = [Math]::Min(15, [int][Math]::Floor($x*16/$n))
      $c = $grid[$sy,$sx]
      $i = ($y*$n+$x)*4
      if ($c -ne '.') {
        $rgb = $pal[[string]$c]
        $px[$i]=$rgb[2]; $px[$i+1]=$rgb[1]; $px[$i+2]=$rgb[0]; $px[$i+3]=255
      }
    }
  }
  return ,$px
}

function Get-PngBytes([int]$n) {
  $px = Get-Pixels $n
  $bmp = New-Object System.Drawing.Bitmap $n,$n,([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
  $bd = $bmp.LockBits((New-Object System.Drawing.Rectangle 0,0,$n,$n),[System.Drawing.Imaging.ImageLockMode]::WriteOnly,$bmp.PixelFormat)
  [System.Runtime.InteropServices.Marshal]::Copy($px,0,$bd.Scan0,$px.Length)
  $bmp.UnlockBits($bd)
  $ms = New-Object System.IO.MemoryStream
  $bmp.Save($ms,[System.Drawing.Imaging.ImageFormat]::Png)
  $bmp.Dispose()
  return ,$ms.ToArray()
}

function Get-DibBytes([int]$n) {
  $px = Get-Pixels $n
  $ms = New-Object System.IO.MemoryStream
  $bw = New-Object System.IO.BinaryWriter $ms
  $bw.Write([int]40); $bw.Write([int]$n); $bw.Write([int]($n*2)); $bw.Write([int16]1); $bw.Write([int16]32)
  $bw.Write([int]0); $bw.Write([int]($n*$n*4)); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0); $bw.Write([int]0)
  for ($y=$n-1; $y -ge 0; $y--) { $bw.Write($px, $y*$n*4, $n*4) }   # unten-nach-oben
  $maskRow = [int]([Math]::Ceiling($n/32.0))*4
  $bw.Write((New-Object 'byte[]' ($maskRow*$n)))                     # AND-Maske (Alpha zaehlt)
  $bw.Flush()
  return ,$ms.ToArray()
}

$sizes = 16,24,32,48,64,128,256
$images = @()
foreach ($s in $sizes) {
  if ($s -ge 256) { $images += ,(Get-PngBytes $s) } else { $images += ,(Get-DibBytes $s) }
}

$ms = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $ms
$bw.Write([int16]0); $bw.Write([int16]1); $bw.Write([int16]$sizes.Count)
$offset = 6 + 16*$sizes.Count
for ($i=0; $i -lt $sizes.Count; $i++) {
  $s = $sizes[$i]; $len = $images[$i].Length
  $dim = if ($s -ge 256) { 0 } else { $s }
  $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([int16]1); $bw.Write([int16]32); $bw.Write([int]$len); $bw.Write([int]$offset)
  $offset += $len
}
foreach ($img in $images) { $bw.Write($img) }
$bw.Flush()

$icoPath = Join-Path $root 'src\ModUpdater\app.ico'
$pngPath = Join-Path $root 'docs\icon-preview.png'
New-Item -ItemType Directory -Force (Split-Path $pngPath) | Out-Null
[System.IO.File]::WriteAllBytes($icoPath, $ms.ToArray())
[System.IO.File]::WriteAllBytes($pngPath, (Get-PngBytes 256))
Write-Host "Geschrieben: $icoPath ($($ms.Length) Bytes), $pngPath"
