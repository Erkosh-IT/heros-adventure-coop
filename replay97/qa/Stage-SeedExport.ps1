param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$c="$r/control"
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or !(Test-Path "$c/recovery-lab.json")){throw 'Unexpected lab'}
$path="$c/Recovery-Guest.ps1"
$s=[IO.File]::ReadAllText($path)
$anchor='& "$PSScriptRoot/Loot-Guest.ps1"'
if(!$s.Contains($anchor) -or $s.Contains('Export-FundingSeedGuest')){throw 'Unknown export dispatcher'}
Copy-Item "$PSScriptRoot/Export-FundingSeedGuest.ps1" $c
$addition=@'
if($Mode -ceq 'export' -and $Role -ceq 'Host' -and !(Test-Path "$out/predeposit-seed/manifest.json")){
    try{& "$PSScriptRoot/Export-FundingSeedGuest.ps1"}catch{$_|Out-String|Set-Content "$out/seed-export-error.txt"}
}
'@
[IO.File]::WriteAllText($path,$s.Replace($anchor,$addition+[Environment]::NewLine+$anchor),[Text.UTF8Encoding]::new($true))
