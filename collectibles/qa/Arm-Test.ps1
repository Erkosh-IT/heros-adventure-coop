param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[string]$Mode)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'QA guest only'}
$d="C:\HeroDual\$Role";$p=@(Get-Process Wulin|Where-Object Path -ieq "$d\Wulin.exe")
if($p.Count -ne 1){throw 'Role process missing'};$processId=$p[0].Id
if($Mode -eq 'cut'){
    $native=Get-Content "$d/BepInEx/LogOutput.log"|Where-Object {$_ -match "COLLECTIBLE QA state .* pid=$processId .*exact=True picked=False"}|Select-Object -Last 1
    if($native -notmatch 'map=(\d+) .*item=(\d+) count=(\d+) story=False control=True building=(\d+)'){throw 'Before-cut native read missing'}
    $map=[int]$Matches[1];$item=[int]$Matches[2];$count=[int]$Matches[3];$building=[int]$Matches[4]
    if($map -eq 1301 -and $building -eq 11 -and $item -eq 23204){$quantity=2}elseif($map -eq 1400 -and $building -eq 6 -and $item -eq 27103){$quantity=1}else{throw 'Unknown crash target'}
    $out="$d/BepInEx/collectible-qa.cut";$payload="$processId $map $building $($count+$quantity)"
}else{
    $out="$d/BepInEx/collectible-qa.action"
    if($Mode -eq 'snapshot'){$payload="snapshot $processId $Tag"}elseif($Mode -match '^walk_(\d+)_(\d+)$'){$payload="walk $processId $($Matches[1]) $($Matches[2])"}else{throw 'Unknown QA input'}
}
if(Test-Path $out){throw 'Another QA request pending'}
$pending="$out.$Tag";[IO.File]::WriteAllText($pending,$payload);[IO.File]::Move($pending,$out)
if($Mode -eq 'cut'){$payload|Set-Content "C:\HeroResults\armed-$Tag-$Role.txt"}
