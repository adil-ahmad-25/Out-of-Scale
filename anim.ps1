param([string]$inp, [string]$planPath, [string]$out)
$ErrorActionPreference = "Stop"
$MORPH = 3953      # ppEffectMorphByObject (not in the old interop enum)
$DOORS = 3884      # ppEffectDoorsVertical - chamber doors
$plan = Get-Content -Raw -Encoding UTF8 $planPath | ConvertFrom-Json
$app = New-Object -ComObject PowerPoint.Application
$pres = $app.Presentations.Open((Resolve-Path $inp).Path, $false, $false, $false)
foreach ($p in $plan) {
    $slide = $pres.Slides.Item([int]$p.slide)
    $tr = $slide.SlideShowTransition
    if ($p.transition -eq "morph") { $tr.EntryEffect = $MORPH } else { $tr.EntryEffect = $DOORS }
    $tr.Duration = [double]$p.tdur
    $tr.AdvanceOnClick = -1
    $tr.AdvanceOnTime = 0
    $seq = $slide.TimeLine.MainSequence
    while ($seq.Count -gt 0) { $seq.Item(1).Delete() }
    foreach ($s in $p.steps) {
        $shape = $slide.Shapes.Item([int]$s.idx)
        if ($shape.Name -ne $s.name) { throw "slide $($p.slide): shape $($s.idx) is '$($shape.Name)' not '$($s.name)'" }
        $e = $seq.AddEffect($shape, [int]$s.fx, 0, [int]$s.trig)
        $e.Timing.Duration = [double]$s.dur
        $e.Timing.TriggerDelayTime = [double]$s.delay
        if ($s.dir) { $e.EffectParameters.Direction = [int]$s.dir }
    }
    $check = $slide.SlideShowTransition.EntryEffect
    Write-Output ("slide {0}: transition {1}, {2} effects" -f $p.slide, $check, $seq.Count)
}
$outFull = Join-Path (Resolve-Path (Split-Path $out -Parent)).Path (Split-Path $out -Leaf)
$pres.SaveAs($outFull, 24, -1)
$pres.Close()
Write-Output "saved $out"
