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
$recovery="$mod/build/replay-0.9.7-8f46d67a"
$desktop="$mod/build/replay-desktop-0.9.7-6d9b801b"
Pin "$recovery/$name" '8F46D67A287B214041BDA8CC3CC4A03F0906C05C83FFABB7BE6E10747FF2E8C6'
Pin "$desktop/$name" '6D9B801BC078B32008B6F23D680AF59C7B89E8576D9E59AA29511026DA7C6611'
$baseManifest=Get-Content "$recovery/build.json" -Raw | ConvertFrom-Json
$sourceList=@(foreach ($e in $baseManifest.Sources) {
    if($e.File -match '^(src/|net/|character/|recovery/SlotContent.cs$|replay97/interop-inputs.sha256$|withdrawal/WithdrawalWire.cs$)') {
        Pin "$mod/$($e.File)" $e.SHA256
        $e
    }
})
$refsPolicy=@('replay97/desktop-build/DesktopPolicy.cs','playable98/DesktopBuild.cs')
foreach($rel in $refsPolicy){$sourceList+=@([ordered]@{File=$rel;SHA256=Hash "$mod/$rel"})}
$files=@(Get-ChildItem -LiteralPath $PSScriptRoot -File -Filter '*.cs' | Where-Object Name -ne 'DesktopBuild.cs'
    Get-ChildItem "$PSScriptRoot/authority/*.cs","$PSScriptRoot/native/*.cs"
    Get-Item $PSCommandPath)
foreach($f in ($files | Sort-Object FullName)){
    $rel=$f.FullName.Substring($mod.Length+1).Replace('\','/')
    $sourceList+=@([ordered]@{File=$rel;SHA256=Hash $f.FullName})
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
    if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne '0.9.8.0'){throw 'Candidate version mismatch'}
    [ordered]@{Version='0.9.8.0';Mode='PlayableSharedStash';SHA256=Hash $dll;Baseline096=$oldPin;InputSHA256=$fingerprint;Sources=$sourceList;References=$refInputs;Compiler=$compilerInputs}|ConvertTo-Json -Depth 5|Set-Content "$bin/build.json" -Encoding UTF8
    Write-Host "Compiled $(Hash $dll)"
}finally{$lock.Dispose()}
