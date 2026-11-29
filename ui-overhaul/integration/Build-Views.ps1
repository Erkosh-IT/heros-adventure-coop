param([string]$OutputDirectory,[switch]$IncludePlugin,[string]$SourceDirectory)
$ErrorActionPreference='Stop'
$ui=Split-Path $PSScriptRoot
$mod=Split-Path $ui
$project=Split-Path $mod
if($SourceDirectory){$ui=(Resolve-Path -LiteralPath $SourceDirectory).Path}
if(!$OutputDirectory){$OutputDirectory="$mod/build/ui-overhaul/views"}
$out=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$manifest="$mod/build/battle-0.10.0-247fe3ff/build.json"
if((Get-FileHash $manifest).Hash -cne '9458A0D589C9305C631A473ACAD838992F3BDA4035102F5FA94BE188142BFBEE'){throw 'Core reference manifest changed'}
$core=Get-Content $manifest -Raw|ConvertFrom-Json
$sdk="$env:ProgramFiles/dotnet/sdk/10.0.404/Roslyn/bincore"
foreach($pin in $core.Compiler){
    $name,$hash=$pin -split ' ',2
    if((Get-FileHash "$sdk/$name").Hash -cne $hash){throw "Compiler mismatch: $name"}
}
$refs=foreach($pin in @($core.References)+@('Unity.TextMeshPro.dll E99BA13CEC8BE855DA805735D2DDBE890A20766B64D8829AFEA98E4E71AA1ACD')){
    $name,$hash=$pin -split ' ',2
    $path=@("$project/test-install/dotnet/$name","$project/test-install/BepInEx/core/$name","$project/offline-inspector/interop/$name")|
        Where-Object {(Test-Path $_) -and (Get-FileHash $_).Hash -ceq $hash}|Select-Object -First 1
    if(!$path){throw "Missing pinned reference: $name"}
    "/reference:$path"
}
$sources=@(Get-ChildItem "$ui/presentation/*.cs","$ui/views/*.cs","$ui/integration/*.cs" -File|Sort-Object FullName|ForEach-Object FullName)
& dotnet "$sdk/csc.dll" /nologo /nostdlib+ /langversion:latest /target:library /deterministic+ "/pathmap:$ui=/_/ui" "/out:$out/HerosAdventureCoop.Views.dll" @refs @sources
if($LASTEXITCODE){throw 'Unity interop compilation failed'}
(Get-FileHash "$out/HerosAdventureCoop.Views.dll").Hash

if($IncludePlugin){
    $pin=(Get-FileHash "$out/HerosAdventureCoop.Views.dll").Hash
    "namespace HerosAdventureCoop.UiIntegration; internal static class ViewIdentity { internal const string SHA256 = `"$pin`"; }" | Set-Content "$out/ViewIdentity.g.cs" -Encoding ASCII
    $sources=@(Get-ChildItem "$ui/runtime/*.cs" -File|Sort-Object FullName|ForEach-Object FullName)
    & dotnet "$sdk/csc.dll" /nologo /nostdlib+ /langversion:latest /target:library /deterministic+ "/pathmap:$out=/_/out,$ui=/_/ui" "/out:$out/HerosAdventureCoop.GameUi.dll" "/reference:$out/HerosAdventureCoop.Views.dll" @refs @sources "$out/ViewIdentity.g.cs"
    if($LASTEXITCODE){throw 'Runtime companion compilation failed'}
    (Get-FileHash "$out/HerosAdventureCoop.GameUi.dll").Hash
}
