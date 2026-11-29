param()
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$wrapper="$mod/../offline-inspector/interop"
$b="$mod/playable98/qa/Build-Bot.ps1";$source=[IO.File]::ReadAllText($b)
if($source -notmatch '\$sources=@\("\$PSScriptRoot/StashActions.cs","\$PSScriptRoot/StockDialogs.cs"\)'){throw 'Base compiler contract changed'}
$source=$source.Replace('HerosAdventureCoop.QA.StashActions.dll','HerosAdventureCoop.QA.NpcActions.dll').Replace('"$PSScriptRoot/StashActions.cs","$PSScriptRoot/StockDialogs.cs"','"$PSScriptRoot/NpcActions.cs" , "$PSScriptRoot/../native/NpcProbe.cs","$PSScriptRoot/../native/NpcFixture.cs","$PSScriptRoot/../native/NpcSaveProbe.cs"')
$source=$source.Replace("'UnityEngine.CoreModule',","'UnityEngine.Physics2DModule','UnityEngine.InputLegacyModule','UnityEngine.AnimationModule','UnityEngine.CoreModule',")
$file="$PSScriptRoot/.compile99.generated.ps1"
[IO.File]::WriteAllText($file,$source)
try{& $file}finally{[IO.File]::Delete($file)}
