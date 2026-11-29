param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,[Parameter(Mandatory)][string]$CandidateHash)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$mod=(Resolve-Path "$PSScriptRoot/../..").Path
if((Split-Path $r) -cne "$mod\build"){throw 'Unexpected lab path'}
$cfg=Get-Content "$r/control/qa98.json" -Raw|ConvertFrom-Json
if((Get-FileHash $Candidate).Hash -cne $CandidateHash -or [Reflection.AssemblyName]::GetAssemblyName((Resolve-Path $Candidate)).Version -ne [version]'0.9.9.0'){throw 'Unknown production candidate'}
$src="$PSScriptRoot/../../playable98/qa"
& "$PSScriptRoot/Build-Observer.ps1"|Out-Host
$temp=[IO.Directory]::CreateDirectory("$PSScriptRoot/compat").FullName
$path="$temp/StashActions.cs"
$baseline=[IO.File]::ReadAllText("$src/StashActions.cs")
if(!$baseline.Contains('new Version(0,9,8,0)')){throw 'Prior test bot requires audit'}
[IO.File]::WriteAllText($path,$baseline.Replace('new Version(0,9,8,0)','new Version(0,9,9,0)'))
$build=[IO.File]::ReadAllText("$src/Build-Bot.ps1")
$build=$build.Replace('"$PSScriptRoot/StashActions.cs","$PSScriptRoot/StockDialogs.cs"','"$PSScriptRoot/compat/StashActions.cs","$PSScriptRoot/../../playable98/qa/StockDialogs.cs"')
$compile="$PSScriptRoot/.compilecompat.generated.ps1"
[IO.File]::WriteAllText($compile,$build)
try{& $compile|Out-Host}finally{[IO.File]::Delete($compile)}
$c="$r/control";$dir=[IO.Directory]::CreateDirectory("$c/npc99").FullName
$dll='HerosAdventureCoop.Diagnostics.dll';$bot='HerosAdventureCoop.QA.StashActions.dll';$obs='HerosAdventureCoop.QA.NpcActions.dll'
Copy-Item -LiteralPath $Candidate -Destination "$dir/$dll" -Force
Copy-Item "$PSScriptRoot/bin/$bot","$PSScriptRoot/bin/$obs" -Destination $dir -Force
Copy-Item "$PSScriptRoot/Guest-Npc99.ps1" -Destination $c -Force
@{Candidate=$CandidateHash;Previous=$cfg.Candidate;Adapter=(Get-FileHash "$dir/$bot").Hash;Observer=(Get-FileHash "$dir/$obs").Hash}|ConvertTo-Json|Set-Content "$c/npc99.json" -Encoding ASCII
$cfg.Candidate=$CandidateHash;$cfg.Adapter=(Get-FileHash "$dir/$bot").Hash
$cfg|ConvertTo-Json|Set-Content "$c/next-qa98.json" -Encoding ASCII
