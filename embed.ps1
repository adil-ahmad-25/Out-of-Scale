param([string]$inp, [string]$out)
$inp = (Resolve-Path $inp).Path
$app = New-Object -ComObject PowerPoint.Application
$pres = $app.Presentations.Open($inp, $false, $false, $false)
$pres.SaveAs($out, 24, -1)
$pres.Close()
Write-Output "saved $out"
