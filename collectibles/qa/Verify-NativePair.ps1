param(
    [Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('1301/11','1400/6')][string]$Key,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After
)
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path -LiteralPath $Run).Path 'results'
if([int]$After -le [int]$Before){throw 'Captures out of order'}
if($Key -eq '1301/11'){
    $map=1301;$building=11;$item=23204;$quantity=2;$name='xianglu1_2_2';$otherBag='centipedes'
}else{
    $map=1400;$building=6;$item=27103;$quantity=1;$name='guanmu2_34_5';$otherBag='pills'
}
function One($s,$pattern,$what){
    $found=[regex]::Matches($s,$pattern)
    if($found.Count -ne 1){throw "Expected exactly one $what, saw $($found.Count)"}
    $found[0]
}
$rows=foreach($role in 'Host','Join'){
    $actor=if($role -eq 'Host'){0}else{1}
    $early=[IO.File]::ReadAllText("$dir/$Before-$role-LogOutput.log")
    $late=[IO.File]::ReadAllText("$dir/$After-$role-LogOutput.log")
    if(!$late.StartsWith($early,[StringComparison]::Ordinal) -or
       $early -notmatch 'Loading \[Hero.s Adventure Co-op Diagnostics 0\.9\.1\]' -or
       $early -notmatch "PICKUP READY actor=$actor map=$map building=$building item=$item quantity=$quantity phase=Free"){
        throw "$role incomplete initial candidate or changed process log"
    }
    $delta=$late.Substring($early.Length)
    $proc=Get-Content "$dir/$After-$role-process-*.json" -Raw|ConvertFrom-Json
    if($proc.Account -cne "Hero$role" -or $proc.Profile -cne "C:\Users\Hero$role"){throw 'Unexpected test account'}
    $id=$proc.PID
    $state="COLLECTIBLE QA state utc=\S+ pid=$id frame=(?<frame>\d+) map=$map grid=\([^\r\n]+?\) item=$item count=(?<count>\d+) story=False control=True building=$building name=$name exact=True picked=(?<picked>True|False) pills=(?<pills>\d+) centipedes=(?<centipedes>\d+)"
    $a=[regex]::Matches($early,$state);$b=[regex]::Matches($delta,$state)
    if(!$a.Count -or !$b.Count){throw "$role missing independent controllable reads"}
    $first=$a[$a.Count-1];$last=$b[$b.Count-1]
    $start=[int]$first.Groups['count'].Value;$end=[int]$last.Groups['count'].Value
    if($first.Groups['picked'].Value -ne 'False' -or $last.Groups['picked'].Value -ne 'True' -or
       $first.Groups[$otherBag].Value -ne $last.Groups[$otherBag].Value){throw "$role unexpected building or unrelated inventory change"}
    $pre=One $delta "COLLECTIBLE QA before-mark pid=$id frame=(\d+) map=$map building=$building item=$item count=$end picked=False" 'native before-mark'
    $post=One $delta "COLLECTIBLE QA after-mark pid=$id frame=(\d+) map=$map building=$building item=$item count=$end picked=True" 'native after-mark'
    if($pre.Groups[1].Value -ne $post.Groups[1].Value -or $pre.Index -ge $post.Index -or
       [regex]::Matches($delta,"COLLECTIBLE QA (?:before|after)-mark pid=$id frame=\d+ map=$map building=$building ").Count -ne 2){
        throw "$role unexpected native boundary count or order"
    }
    $proof=One $delta "PICKUP (?<effect>GRANTED winner=|EMPTY actor=$actor winner=)(?<winner>[01]) receipt=(?<receipt>[1-9]\d*) before=$start after=$end picked=True key=$Key\b" 'verified native application'
    $winner=[int]$proof.Groups['winner'].Value
    if(($proof.Groups['effect'].Value.StartsWith('GRANTED')) -ne ($winner -eq $actor) -or
       $end-$start -ne $(if($actor -eq $winner){$quantity}else{0})){throw "$role wrong winner/quantity"}
    $receipt=$proof.Groups['receipt'].Value
    if($role -eq 'Host'){
        $reserve=One $delta "PICKUP RESERVED winner=$winner request=\d+ receipt=$receipt [^\r\n]+key=$Key\b" 'reservation'
        $commit=One $delta "PICKUP COMMITTED winner=$winner receipt=$receipt key=$Key\b" 'commit'
        if($reserve.Index -ge $commit.Index){throw 'Commit preceded reservation'}
    }
    [pscustomobject]@{Role=$role;PID=$id;Winner=$winner;Receipt=$receipt;Before=$start;After=$end;OtherItemCount=[int]$last.Groups[$otherBag].Value;Picked=$true;NativeMarkFrame=[int]$pre.Groups[1].Value;Log="$After-$role-LogOutput.log"}
}
if($rows[0].PID -eq $rows[1].PID -or $rows[0].Winner -ne $rows[1].Winner -or $rows[0].Receipt -cne $rows[1].Receipt){throw 'Cross-process evidence mismatch'}
[pscustomobject]@{Result='PASS';Key=$Key;Item=$item;Quantity=$quantity;Before=$Before;After=$After;Clients=$rows}
