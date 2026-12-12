# Builds the made-up sample files for screenshots: quotation, chapters, scan and house plan. Needs Perl, Edge and ffmpeg.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Force $Out | Out-Null; $Out = (Resolve-Path $Out).Path
perl (Join-Path $PSScriptRoot 'make-samples.pl') $Out; if ($LASTEXITCODE) { throw 'make-samples.pl failed' }
$edge = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"; $browserData = Join-Path $Out 'edge-profile'
function Run-Edge([string[]]$a) { Start-Process $edge -ArgumentList (@('--headless=new','--disable-gpu','--no-first-run',"`"--user-data-dir=$browserData`"") + $a) -Wait -WindowStyle Hidden }
function Url($f) { '"' + ([Uri](Join-Path $Out $f)).AbsoluteUri + '"' }
foreach ($n in 'quotation-th','quotation-en','chapters-th','chapters-en') {
  Run-Edge @('--no-pdf-header-footer','--generate-pdf-document-outline',"`"--print-to-pdf=$Out\$n.pdf`"",(Url "$n.html"))
  if (-not (Test-Path "$Out\$n.pdf")) { throw "Edge did not write $n.pdf" }
}
# A "scan": page 1 crooked, page 2 blank, page 3 with a black edge.
foreach ($l in 'th','en') {
  Run-Edge @('--window-size=900,1270','--hide-scrollbars',"`"--screenshot=$Out\page-$l.png`"",(Url "quotation-$l.html"))
  ffmpeg -v error -y -i "$Out\page-$l.png" -vf "pad=1020:1440:60:85:white,rotate=2*PI/180:fillcolor=white,format=gray" "$Out\s1.png"
  ffmpeg -v error -y -f lavfi -i "color=white:s=1020x1440" -frames:v 1 "$Out\s2.png"
  ffmpeg -v error -y -i "$Out\page-$l.png" -vf "pad=1020:1440:60:85:white,drawbox=0:0:38:1440:black:fill,format=gray" "$Out\s3.png"
  $img = (1..3 | ForEach-Object { "<img src=s$_.png>" }) -join ''
  Set-Content "$Out\scan-$l.html" "<!doctype html><meta charset=utf-8><style>@page{size:A4;margin:0}body{margin:0}img{display:block;width:210mm;height:296.4mm;break-after:page}img:last-child{break-after:auto}</style>$img" -Encoding UTF8
  Run-Edge @('--no-pdf-header-footer',"`"--print-to-pdf=$Out\scan-$l.pdf`"",(Url "scan-$l.html"))
}
Remove-Item $browserData -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item "$Out\*.html","$Out\*.png" -Force
Get-ChildItem $Out -File | Select-Object Name, Length
