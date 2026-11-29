param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$file="$r/control/Guest-Npc99.ps1"
if((Split-Path $r) -cne (Resolve-Path "$PSScriptRoot/../../build").Path -or (Test-Path "$r/results/done.txt")){throw 'Expected private disposable lab'}
$s=[IO.File]::ReadAllText($file)
if($s.Contains('twoloadshop')){return}
foreach($rewrite in @(
 @('pair|twoshop|twotravel','pair|twoloadshop|twoshop|twotravel'),
 @("'pair','twoshop','twotravel'","'pair','twoloadshop','twoshop','twotravel'"),
 @("if(`$Action -ceq 'twoshop'){'enter_20310'}","if(`$Action -ceq 'twoloadshop'){'load_20310'}elseif(`$Action -ceq 'twoshop'){'enter_20310'}")
)){
 if([regex]::Matches($s,[regex]::Escape($rewrite[0])).Count -ne 1){throw 'Unexpected paired native load adapter'}
 $s=$s.Replace($rewrite[0],$rewrite[1])
}
[IO.File]::WriteAllText($file,$s,[Text.UTF8Encoding]::new($true))
