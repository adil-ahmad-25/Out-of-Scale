param([string]$inp, [string]$planPath, [string]$mp4, [double]$hold = 2.5)
$ErrorActionPreference = "Stop"
$plan = Get-Content -Raw -Encoding UTF8 $planPath | ConvertFrom-Json
$app = New-Object -ComObject PowerPoint.Application
# open a read-only copy so the auto-advance timings never touch the real deck
$pres = $app.Presentations.Open((Resolve-Path $inp).Path, $true, $true, $false)
foreach ($p in $plan) {
    $tr = $pres.Slides.Item([int]$p.slide).SlideShowTransition
    $tr.AdvanceOnTime = -1
    $tr.AdvanceTime = [double]$p.anim_seconds + [double]$p.tdur + $hold
}
$mp4 = Join-Path (Resolve-Path (Split-Path $mp4 -Parent)).Path (Split-Path $mp4 -Leaf)
if (Test-Path $mp4) { Remove-Item $mp4 }
$pres.CreateVideo($mp4, $true, 5, 720, 30, 85)
$t0 = Get-Date
while ($pres.CreateVideoStatus -eq 1 -or $pres.CreateVideoStatus -eq 2) {
    Start-Sleep -Seconds 3
    if (((Get-Date) - $t0).TotalMinutes -gt 25) { throw "video timeout" }
}
$status = $pres.CreateVideoStatus
$pres.Close()
Write-Output "video status $status -> $mp4"
