# Measuring a remote character in game-window captures

Use native-resolution PNGs from the same receiver. Keep the receiver's player and camera still, the diagnostic diamond off, and both body locations clear of NPCs, foliage, menus and cinematics. Retain the raw screenshots, plugin log, burst timestamps and packet evidence. A short burst can be collected with the character QA guest harness.

For the background, capture the same location after the peer moves well away, changes maps or disconnects. Check both screenshots visually for incidental changes inside the body area. Supply the body's rectangle as `left,top,width,height` and the foot anchor as `x,y`, in screenshot pixels measured from the top left. For Unity coordinates measured from the bottom left, convert the Y coordinate using the framebuffer height. Match the particular frame's resolution.

Example with the recorded 0.7.0 **native-player detector control**:

~~~powershell
$qa = (Resolve-Path 'local/heros-adventure/mod/character/qa').Path
$r = (Resolve-Path 'local/heros-adventure/mod/build/thelastgame-dual-dd55a43595/results').Path
& "$qa/Measure-Character.ps1" -FirstPng "$r/029-Host.png" -BackgroundPng "$r/030-Host.png" -FirstBox '456,347,61,149' -FirstFoot '492,488'
~~~

A visibility pass measures a connected, multicolored foreground body at the supplied location. It excludes strong cyan pixels, checks agreement of textured scenery across the screen, and reports body dimensions and color bins. Review the figure itself in the raw frames and correlate its position with the local camera projection, peer grid and owning PID. The detector alone cannot identify a character or its ownership.

For an animation interval, supply two receiver frames from the same mode and facing, their boxes and foot anchors, and `-Expectation ChangedPose`. Use `-SecondBackgroundPng` if a different empty view is needed for the second body. The detector aligns each foreground component by its foot, allows small projection rounding errors, and measures differences in the overlapping interior. Translation of a static cutout is a negative control. At least two visual frames together with matching changes of the displayed sprite ID provide evidence of animation during the observed interval. A stationary body changing pose needs a stationary peer grid as well. Do not score facing when only a direction parameter is logged and no corresponding change in visible front/back or flip is demonstrated.

Run `Test-CharacterPixels.ps1` for seven positive and negative controls. Its generated images and old native-player controls test the detector independently of the new plugin. `Test-CompiledTransport.ps1 -ExpectedSHA256 <0.8.0 SHA>` runs the existing eight simulator tests against the specified release DLL's socket type. It copies the 0.7.0 test source to a new run folder and changes the expected pin and label there. The original test program and plugin remain available for regression testing.

For a standing model 100 at the forest test's native 1518×814 capture scale, compare textured interior pixels of the hair and coat against a visible native player at its recorded foot. With native feet at a substantially different pixel scale, use the subtracted native sprite mode with a matching reference image. Always inspect the source and receiver crops for occluding UI, map transitions, overlapping bodies and scale differences.

~~~powershell
$r = 'local/heros-adventure/mod/build/thelastgame-dual-7dcf64e941/results'
$ref = "$r/character-Host-1/01-1400-idle-up-1.png"
& "$qa/Measure-NativeMatch.ps1" -StandingInterior -NativePng $ref -NativeFoot '535,679' -ReceiverPng "$r/023-Host.png" -ReceiverFoot '663,615'
& "$qa/Measure-NativeMatch.ps1" -StandingInterior -NativePng $ref -NativeFoot '535,679' -ReceiverPng "$r/024-Host.png" -ReceiverFoot '663,615'
& "$qa/Measure-WalkFrames.ps1" -GameLog "$r/018-Join-LogOutput.log" -CaptureDirectory "$r/character-Join-1" -BackgroundPng "$r/burst-host-walk-Join/00.png"
~~~

Adding `-Mirror` tests the competing horizontal orientation. Each template test also samples displaced scenery as a control. To measure a walk without a separate background, omit `-BackgroundPng` where the two same-facing figures have disjoint bounds on an otherwise fixed camera scene. The pair then supplies each other's empty cell.
