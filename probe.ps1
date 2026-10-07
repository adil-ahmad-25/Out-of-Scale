param([string]$inp)
$app = New-Object -ComObject PowerPoint.Application
$pres = $app.Presentations.Open((Resolve-Path $inp).Path, $true, $true, $false)
$s = $pres.Slides.Item(4)
$seq = $s.TimeLine.MainSequence
$sh = $s.Shapes.Item($s.Shapes.Count)
foreach ($id in 10, 23, 34, 39, 30, 53, 48, 59, 149, 12, 51) {
  try { $e = $seq.AddEffect($sh, $id, 0, 3); "{0} -> {1} (class {2})" -f $id, $e.DisplayName, $e.Exit; $e.Delete() } catch { "$id failed: $($_.Exception.Message)" }
}
$e = $seq.AddEffect($sh, 23, 0, 3)
try { $e.Timing.BounceEnd = -1; $e.Timing.BounceEndIntensity = 0.5; "bounce ok: " + $e.Timing.BounceEnd } catch { "bounce failed: $($_.Exception.Message)" }
$pres.Close()
