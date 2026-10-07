param([string]$pptx, [string]$outdir, [int]$width = 1600)
$pptx = (Resolve-Path $pptx).Path
New-Item -ItemType Directory -Force $outdir | Out-Null
$outdir = (Resolve-Path $outdir).Path
Get-ChildItem $outdir -Filter *.png | Remove-Item -Force
$app = New-Object -ComObject PowerPoint.Application
$pres = $app.Presentations.Open($pptx, $true, $false, $false)
$h = [int]($width * $pres.PageSetup.SlideHeight / $pres.PageSetup.SlideWidth)
$i = 0
foreach ($s in $pres.Slides) { $i++; $s.Export((Join-Path $outdir ("s{0:D2}.png" -f $i)), "PNG", $width, $h) }
$pres.Close()
Write-Output "exported $i"
