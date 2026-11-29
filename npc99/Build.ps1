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
$baseline="$mod/build/playable-0.9.8-2ab25ead"
$baselinePin='2AB25EAD6AFC7D0391264BA7C8407EE23AED9553B1453703C15CD022BD1CAAC4'
Pin "$baseline/$name" $baselinePin
Pin "$baseline/build.json" 'C18AC7D291EC7815253642B13F8BDDF82EBE097A071E9E21501855B4FE89ADE2'
$manifest=Get-Content "$baseline/build.json" -Raw|ConvertFrom-Json
$replace=@{'playable98/Build.ps1'='npc99/Build.ps1';'playable98/DiagnosticPlugin.cs'='npc99/DiagnosticPlugin.cs';'playable98/StashPanel.cs'='npc99/runtime/StashPanel.cs'}
$sourceList=@(foreach($s in $manifest.Sources){
    Pin "$mod/$($s.File)" $s.SHA256
    if($replace.ContainsKey($s.File)){
        $rel=$replace[$s.File]
        [ordered]@{File=$rel;SHA256=Hash "$mod/$rel"}
    }else{$s}
})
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
    if([Reflection.AssemblyName]::GetAssemblyName($dll).Version.ToString() -ne '0.9.9.0'){throw 'Candidate version mismatch'}
    [ordered]@{Version='0.9.9.0';Mode='IndependentNpcDialogue';SHA256=Hash $dll;Baseline098=$baselinePin;InputSHA256=$fingerprint;Sources=$sourceList;References=$refInputs;Compiler=$compilerInputs}|ConvertTo-Json -Depth 5|Set-Content "$bin/build.json" -Encoding UTF8
    Write-Host "Compiled $(Hash $dll)"
}finally{$lock.Dispose()}
