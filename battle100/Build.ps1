param([switch]$Force,[string]$OutputDirectory)
$ErrorActionPreference='Stop'
$mod=Split-Path $PSScriptRoot
$project=Split-Path $mod
$game="$project/test-install"
$base="$mod/build/withdrawal-0.9.6-8ad5e847"
$name='HerosAdventureCoop.Diagnostics.dll'
function Hash($path){ (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash }
function Pin($path,$expected){if((Hash $path) -cne $expected){throw "Input hash mismatch at $path"}}
$oldPin='8AD5E84794FF42A6D54F3840B2EFB2603820BF399B2B0351703A9666F945DB10'
Pin "$base/$name" $oldPin
$old=Get-Content "$base/build.json" -Raw|ConvertFrom-Json
if($old.SHA256 -cne $oldPin){throw 'Wrong baseline manifest'}
foreach($p in (Get-Content "$project/identity.json" -Raw|ConvertFrom-Json).Hashes){Pin "$game/$($p.File)" $p.SHA256}
Pin "$game/Wulin_Data/Plugins/x86_64/steam_api64.dll" '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431'
$catalog="$mod/replay97/interop-inputs.sha256"
$expected=@{}
foreach($line in Get-Content $catalog){
    $path,$digest=$line -split ' '
    $expected[$path]=$digest
}
# Include additions and removals as well as content changes in the generation contract.
$sets=@(Get-ChildItem "$project/offline-inspector/output/*.dll","$project/offline-inspector/interop/*.dll","$game/BepInEx/unity-libs/*.dll","$game/BepInEx/core/*.dll"
    Get-Item "$project/offline-inspector/Program.cs","$project/offline-inspector/OfflineInspector.csproj")
if($sets.Count -ne $expected.Count){throw 'IL2CPP input or wrapper inventory changed. Revalidate generated wrappers.'}
foreach($f in $sets){Pin $f.FullName $expected[$f.FullName.Substring($project.Length+1).Replace('\','/')]}
$baseline="$mod/build/npc-0.9.9-b671df0d"
$baselinePin='B671DF0D281A4ED7FB34C11FE347AFCD21D40797776183F3D7C924B27DC0EEE4'
Pin "$baseline/$name" $baselinePin
Pin "$baseline/build.json" 'B2EE25723B73260B3C85AFE4997818FDAF7656126D4329BBEF133913D02E2BDF'
$manifest=Get-Content "$baseline/build.json" -Raw|ConvertFrom-Json
$replace=@{'npc99/Build.ps1'='battle100/Build.ps1';'npc99/DiagnosticPlugin.cs'='battle100/DiagnosticPlugin.cs'}
$live=@{'npc99/runtime/StashPanel.cs'='npc99/runtime/StashPanel.cs';'playable98/native/NativeStashBag.cs'='playable98/native/NativeStashBag.cs';'withdrawal/WithdrawalWire.cs'='withdrawal/WithdrawalWire.cs';'net/DiamondLink.cs'='net/DiamondLink.cs';'character/NativeRemote.cs'='character/NativeRemote.cs';'character/RemoteVisual.cs'='character/RemoteVisual.cs'}
$sourceList=@(foreach($s in $manifest.Sources){
    if($live.ContainsKey($s.File)){
        # These runtime files are intentionally live overrides; the pinned 0.9.9
        # archive remains immutable and is not rewritten by the candidate build.
        $rel=$live[$s.File]
        [ordered]@{File=$rel;SHA256=Hash "$mod/$rel"}
    }else{
        Pin "$mod/$($s.File)" $s.SHA256
    }
    if($live.ContainsKey($s.File)){
        # The replacement entry was already emitted above.
    }elseif($replace.ContainsKey($s.File)){
        $rel=$replace[$s.File]
        [ordered]@{File=$rel;SHA256=Hash "$mod/$rel"}
    }else{$s}
})
foreach($directory in 'runtime','native','protocol','loadout'){
    foreach($file in Get-ChildItem -LiteralPath "$PSScriptRoot/$directory" -File -Filter '*.cs' | Sort-Object Name){
        $rel="battle100/$directory/$($file.Name)"
        $sourceList+=@([ordered]@{File=$rel;SHA256=Hash $file.FullName})
    }
}
$src=@($sourceList|Where-Object {$_.File.EndsWith('.cs')}|ForEach-Object {"$mod/$($_.File)"})
$sdk="$env:ProgramFiles/dotnet"
$compiler="$sdk/sdk/10.0.404/Roslyn/bincore/csc.dll"
$refs=@(foreach($f in Get-ChildItem "$game/dotnet/*.dll"|Sort-Object Name){
    try{[void][Reflection.AssemblyName]::GetAssemblyName($f.FullName);$f.FullName}catch [BadImageFormatException]{}
})
foreach($f in 'BepInEx.Core','BepInEx.Unity.IL2CPP','Il2CppInterop.Runtime','0Harmony'){$refs+="$game/BepInEx/core/$f.dll"}
foreach($f in 'Assembly-CSharp','UnityEngine.CoreModule','UnityEngine.UIModule','UnityEngine.TextRenderingModule','UnityEngine.UI','UnityEngine.InputLegacyModule','UnityEngine.ScreenCaptureModule','UnityEngine.AnimationModule','ModShare.Runtime','Il2CppSystem.Core','Il2Cppmscorlib','GamePlugins.InspectorEnhance.Runtime','XNode'){$refs+="$project/offline-inspector/interop/$f.dll"}
$opt=@('/nologo','/target:library','/nostdlib+','/langversion:latest','/deterministic+')
$refInputs=@(foreach($f in $refs){[IO.Path]::GetFileName($f)+' '+(Hash $f)})
$compilerInputs=@(foreach($f in Get-ChildItem (Join-Path (Split-Path $compiler) '*.dll')|Sort-Object Name){$f.Name+' '+(Hash $f.FullName)})
$key=($opt+$refInputs+$compilerInputs+@($sourceList|ForEach-Object {$_.File+' '+$_.SHA256})) -join "`n"
$sha=[Security.Cryptography.SHA256]::Create()
try{$fingerprint=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($key))).Replace('-','')}finally{$sha.Dispose()}
if(!$OutputDirectory){$OutputDirectory="$PSScriptRoot/bin"}
$bin=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$dll="$bin/$name"
$lock=[IO.File]::Open("$bin/build.lock",'OpenOrCreate','ReadWrite','None')
try{
    if(!$Force -and (Test-Path "$bin/build.json") -and (Test-Path $dll)){
        $last=Get-Content "$bin/build.json" -Raw|ConvertFrom-Json
        if($last.InputSHA256 -ceq $fingerprint -and (Hash $dll) -ceq $last.SHA256){
            Write-Host "Compilation cached $($last.SHA256)";return
        }
    }
    $options=$opt+@("/pathmap:$mod=/_/mod","/out:$dll","/resource:$mod/character/bin/native-frames.txt,Hero.NativeFrames")
    $options+=@($refs|ForEach-Object {"/reference:$_"})
    & "$sdk/dotnet.exe" $compiler @options @src
    if($LASTEXITCODE){throw "Compilation failed ($LASTEXITCODE)"}
    if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne '0.10.0.0'){throw 'Candidate version mismatch'}
    [ordered]@{Version='0.10.0.0';Mode='ExperimentalNativeBattle';SHA256=Hash $dll;Baseline099=$baselinePin;InputSHA256=$fingerprint;Sources=$sourceList;References=$refInputs;Compiler=$compilerInputs}|ConvertTo-Json -Depth 5|Set-Content "$bin/build.json" -Encoding UTF8
    Write-Host "Compiled $(Hash $dll)"
}finally{$lock.Dispose()}

