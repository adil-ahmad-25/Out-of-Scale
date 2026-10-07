param([string]$inp, [string]$planPath, [string]$out)
$ErrorActionPreference = "Stop"
$plan = Get-Content -Raw -Encoding UTF8 $planPath | ConvertFrom-Json
$app = New-Object -ComObject PowerPoint.Application
$pres = $app.Presentations.Open((Resolve-Path $inp).Path, $false, $false, $false)
foreach ($p in $plan) {
    $slide = $pres.Slides.Item([int]$p.slide)
    $seq = $slide.TimeLine.MainSequence
    while ($seq.Count -gt 0) { $seq.Item(1).Delete() }   # transitions are left exactly as they are
    $first = $true
    foreach ($s in $p.steps) {
        $shape = $slide.Shapes.Item([int]$s.idx)
        if ($shape.Name -ne $s.name) { throw "slide $($p.slide): shape $($s.idx) is '$($shape.Name)' not '$($s.name)'" }
        $trig = 2
        if ($first) { $trig = 3; $first = $false }
        $e = $seq.AddEffect($shape, [int]$s.fx, 0, $trig)
        $e.Timing.Duration = [double]$s.dur
        $e.Timing.TriggerDelayTime = [double]$s.start
        if ($s.dir) { $e.EffectParameters.Direction = [int]$s.dir }
        if ($s.bounce) { $e.Timing.BounceEnd = -1; $e.Timing.BounceEndIntensity = 0.45 }
        elseif ([int]$s.fx -eq 39) { $e.Timing.SmoothEnd = -1 }
        if ($s.emph) { $e.EffectParameters.Size = [double]$s.emph.size; $e.Timing.AutoReverse = -1 }
        if ($s.path) {
            $m = $seq.AddEffect($shape, 149, 0, 2)     # motion path, retargeted below
            $m.Timing.Duration = [double]$s.dur
            $m.Timing.TriggerDelayTime = [double]$s.start
            $m.Timing.SmoothEnd = -1
            $m.Behaviors.Item(1).MotionEffect.Path = [string]$s.path
        }
    }
    Write-Output ("slide {0}: {1} effects" -f $p.slide, $seq.Count)
}
$outFull = Join-Path (Resolve-Path (Split-Path $out -Parent)).Path (Split-Path $out -Leaf)
$pres.SaveAs($outFull, 24, -1)
$pres.Close()
Write-Output "saved $outFull"
