param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$xml=[xml](Get-Content "$r/Dual.wsb" -Raw)
$c=(Resolve-Path "$r/control").Path
$inputMap=@($xml.Configuration.MappedFolders.MappedFolder|Where-Object SandboxFolder -ceq 'C:\HeroSmoke')
if($xml.Configuration.Networking -ine 'Disable' -or $xml.Configuration.ClipboardRedirection -ine 'Disable' -or
    $inputMap.Count -ne 1 -or $inputMap[0].ReadOnly -ine 'true' -or [IO.Path]::GetFullPath($inputMap[0].HostFolder) -ine $c -or !(Test-Path "$c/collectible-lab.json")){throw 'Expected isolated dual control mapping'}
$dll=(Get-FileHash "$c/candidate/HerosAdventureCoop.Diagnostics.dll").Hash
$scriptPath="$PSScriptRoot/ShrineRange.ps1";$scriptHash=(Get-FileHash $scriptPath).Hash
if($dll -cne '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350' -or (Test-Path "$r/results/shrine-range.jsonl")){throw 'Fresh pinned candidate probe required'}
$dest="$c/ShrineRange.ps1"
if(!(Test-Path $dest)){Copy-Item -LiteralPath $scriptPath -Destination $dest}
if((Get-FileHash $dest).Hash -cne $scriptHash){throw 'Different range helper already staged'}
$spec="$c/shrine-range.json"
if(!(Test-Path $spec)){[ordered]@{Candidate=$dll;Script=$scriptHash}|ConvertTo-Json|Set-Content $spec}
$actual=Get-Content $spec -Raw|ConvertFrom-Json
if($actual.Candidate -cne $dll -or $actual.Script -cne $scriptHash){throw 'Different range specification already staged'}
$actual
