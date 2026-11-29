param([switch]$IncludeDoor,[ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$CandidateSHA256)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$pin='6C90DFB989FEE73DE5C40D26F27979B7535AA2BBBD9A4A6541655CECC17B2E20'
$plugin="$mod/build/character-0.8.0/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash -LiteralPath $plugin).Hash -ne $pin){throw 'Baseline release pin mismatch'}
$run=(New-Item -ItemType Directory "$mod/build/interaction-regress-$([guid]::NewGuid().ToString('N').Substring(0,10))").FullName
$inputDir=(New-Item -ItemType Directory "$run/input").FullName
$out=(New-Item -ItemType Directory "$run/results").FullName
function Stage($src,$relative){
    $dest=Join-Path $inputDir $relative
    [void][IO.Directory]::CreateDirectory((Split-Path $dest))
    Copy-Item -LiteralPath $src -Destination $dest
}
# Only the installed .NET runtime and previously compiled project fixtures are needed.
$runtime=Join-Path $env:ProgramFiles 'dotnet'
$version='10.0.15'
Stage "$runtime/dotnet.exe" 'runtime/dotnet.exe'
foreach($part in "host/fxr/$version","shared/Microsoft.NETCore.App/$version"){
    foreach($f in Get-ChildItem -File -Recurse "$runtime/$part"){
        Stage $f.FullName ("runtime/"+$f.FullName.Substring($runtime.Length+1))
    }
}
$apps=@{
    Mock='mock'; NetworkTests='network-tests'; Simulator='simulator'
    SimulatorTests='build/character-transport-656a72f2c7'
}
if($IncludeDoor){$apps['DoorTests']='interaction/network-tests'}
foreach($name in $apps.Keys){
    foreach($extension in 'dll','runtimeconfig.json','deps.json'){
        Stage "$mod/$($apps[$name])/bin/Debug/net10.0/$name.$extension" "apps/$name/$name.$extension"
    }
}
Stage $plugin 'release/HerosAdventureCoop.Diagnostics.dll'
if($CandidateSHA256){
    $candidate="$mod/interaction/bin/HerosAdventureCoop.Diagnostics.dll"
    if((Get-FileHash $candidate).Hash -ne $CandidateSHA256 -or
        [Reflection.AssemblyName]::GetAssemblyName($candidate).Version -ne [version]'0.9.0.0'){throw 'Candidate identity mismatch'}
    $fixture=(New-Item -ItemType Directory "$run/compiled-fixture").FullName
    foreach($file in 'SimulatorTests.csproj','Program.cs','PinnedHost.cs','ReportTap.cs','SimulatorProcess.cs'){
        $source=[IO.File]::ReadAllText("$mod/build/character-transport-656a72f2c7/$file")
        if($file -eq 'PinnedHost.cs' -and ([regex]::Matches($source,$pin)).Count -ne 1){throw 'Expected one archived DLL pin'}
        [IO.File]::WriteAllText("$fixture/$file",$source.Replace($pin,$CandidateSHA256.ToUpperInvariant()).Replace('0.8.0 DLL','0.9.0 DLL').Replace('0.8.0 plugin','0.9.0 plugin'))
    }
    $env:DOTNET_CLI_HOME="$mod/../offline-inspector/.dotnet-home"
    $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
    & dotnet build "$fixture/SimulatorTests.csproj" --configfile "$mod/mock/NuGet.Config" | Out-Host
    if($LASTEXITCODE){throw 'Candidate fixture compilation failed'}
    foreach($extension in 'dll','runtimeconfig.json','deps.json'){
        Stage "$fixture/bin/Debug/net10.0/SimulatorTests.$extension" "apps/CompiledCandidate/SimulatorTests.$extension"
    }
    Stage $candidate 'candidate/HerosAdventureCoop.Diagnostics.dll'
}
foreach($f in 'Test-CharacterPixels.ps1','Measure-Character.ps1','CharacterPixels.cs'){
    Stage "$mod/character/qa/$f" "mod/character/qa/$f"
}
foreach($name in '029-Host','030-Host','029-Join','030-Join'){
    $rel="build/thelastgame-dual-dd55a43595/results/$name.png"
    Stage "$mod/$rel" "mod/$rel"
}
$forest=(Resolve-Path "$mod/build/thelastgame-dual-7dcf64e941").Path
$pairFile="$forest/image-verification/bidirectional-walk-initial.json"
$pairs=Get-Content -LiteralPath $pairFile -Raw | ConvertFrom-Json
$cases=foreach($role in 'Host','Join'){
    $row=$pairs|Where-Object Receiver -eq $role|Select-Object -First 1
    $m=$row.Pairs[0].Measurement
    if($m.Status -ne 'PASS'){throw "Missing recorded walk reference for $role"}
    $measureArgs=@{FirstFoot=$m.FirstFoot;SecondFoot=$m.SecondFoot;FirstBox=$m.FirstBox;SecondBox=$m.SecondBox;Expectation='ChangedPose'}
    foreach($k in 'FirstPng','SecondPng','FirstBackground','SecondBackground'){
        $file=(Resolve-Path -LiteralPath $m.$k).Path
        if(!$file.StartsWith("$forest\results\",[StringComparison]::OrdinalIgnoreCase)){throw 'Unexpected reference frame'}
        $rel="forest/$role-$k.png"
        Stage $file $rel
        $key=if($k -eq 'FirstBackground'){'BackgroundPng'}elseif($k -eq 'SecondBackground'){'SecondBackgroundPng'}else{$k}
        $measureArgs[$key]="C:\HeroRegression\$rel"
    }
    [pscustomobject]@{Receiver=$role;Args=$measureArgs}
}
$cases|ConvertTo-Json -Depth 4|Set-Content "$inputDir/walks.json" -Encoding UTF8
Stage "$PSScriptRoot/Run-Regressions.ps1" 'Run-Regressions.ps1'
$config=[xml](Get-Content "$forest/Dual.wsb" -Raw)
$c=$config.Configuration
if($c.Networking -ne 'Disable' -or $c.ClipboardRedirection -ne 'Disable' -or $c.ProtectedClient -ne 'Enable' -or $c.vGPU -ne 'Disable'){throw 'Unexpected Sandbox isolation'}
$mapped=$c.SelectSingleNode('MappedFolders')
$mapped.RemoveAll()
foreach($mapping in @(@($inputDir,'C:\HeroRegression','true'),@($out,'C:\HeroResults','false'))){
    $m=$config.CreateElement('MappedFolder')
    for($i=0;$i -lt 3;$i++){
        $e=$config.CreateElement(@('HostFolder','SandboxFolder','ReadOnly')[$i]);$e.InnerText=$mapping[$i];[void]$m.AppendChild($e)
    }
    [void]$mapped.AppendChild($m)
}
$c.LogonCommand.Command='powershell.exe -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File C:\HeroRegression\Run-Regressions.ps1'
$config.Save("$run/Regression.wsb")
$run
