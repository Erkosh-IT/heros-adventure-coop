param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$CandidateHash,[switch]$AlreadyLoading)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
if((Get-Content "$r/control/qa98.json" -Raw|ConvertFrom-Json).Candidate -cne $CandidateHash){throw 'Stage candidate pin differs'}
$qa="$PSScriptRoot/Step-Lab.ps1"
$index=[ordered]@{Candidate=$CandidateHash;Initial='';Transfers=@();Reload='';Result='RUNNING'}
function WriteIndex {$index |ConvertTo-Json -Depth 8|Set-Content "$r/results/sequence98-index.json" -Encoding UTF8}
function Read98($tag,$role){Get-Content "$r/results/stash98-$tag-$role/readback.json" -Raw|ConvertFrom-Json}
function Pair($h,$j,$s,$v){
    for($n=0;$n -lt 4;$n++){
        $tag=& $qa -Run $r -HostAction open -JoinAction open
        $p=Read98 $tag Host;$q=Read98 $tag Join
        $ok=$p.NativePills -eq $h -and $q.NativePills -eq $j -and $p.Campaign -ceq $q.Campaign
        foreach($z in $p,$q){$ok=$ok -and $z.Candidate -ceq $CandidateHash -and $z.Panel.Ready -and $z.Panel.Open -and $z.Panel.Selected -and !$z.Panel.Pending -and $z.Panel.Available -eq $s -and $z.Panel.Reserved -eq 0 -and $z.Panel.Revision -eq $v -and $z.Panel.Local -eq $z.NativePills}
        if($ok){return $tag}
    }
    throw "No stable pair at h=$h j=$j stock=$s rev=$v"
}
try{
    if($AlreadyLoading){
        $last=Get-ChildItem "$r/commands" -Filter '???.txt'|Sort-Object Name|Select-Object -Last 1
        $until=[datetime]::UtcNow.AddMinutes(8)
        while(!(Test-Path "$r/results/$($last.BaseName).status")){if([datetime]::UtcNow -gt $until){throw 'Earlier load timed out'};Start-Sleep 2}
        if((Get-Content "$r/results/$($last.BaseName).status" -Raw).Trim() -cne 'OK'){throw 'Earlier load failed'}
    }else{$null=& $qa -Run $r -HostAction load -JoinAction load}
    $index.Initial=Pair 2 0 0 1;WriteIndex
    $seen=@()
    foreach($x in @(@('Host','deposit',1,0,1,3),@('Join','withdraw',1,1,0,5),@('Join','deposit',1,0,1,7),@('Host','withdraw',2,0,0,9))){
        $actor=$x[0];$op=$x[1];$arg=@{Run=$r};$arg[$actor+'Action']=$op
        $apply=& $qa @arg;$writer=$apply;$id=$null
        for($n=0;$n -lt 4;$n++){
            $log=Get-Content "$r/results/stash98-$writer-$actor/BepInEx.log" -Raw
            $match=[regex]::Matches($log,'STASH98 SAVED receipt=([a-f0-9]{32}) slot=([A-F0-9]{64}) pills=(\d+)') |Where-Object {$_.Groups[1].Value -notin $seen}|Select-Object -Last 1
            if($match){$id=$match.Groups[1].Value;break}
            if($log -match 'STASH98 (FAILED|HOLD)'){throw "Rejected $actor $op at $apply; native logs retained"}
            $arg[$actor+'Action']='snapshot';$writer=& $qa @arg
        }
        if(!$id){throw "No saved $actor $op receipt at $writer"}
        $seen+=$id;$arg[$actor+'Action']='load';$arg.Restart=$actor
        $fresh=& $qa @arg
        $final=Pair $x[2] $x[3] $x[4] $x[5]
        $index.Transfers+=@(@{Role=$actor;Action=$op;Apply=$apply;Writer=$writer;Id=$id;Fresh=$fresh;Final=$final})
        WriteIndex
    }
    $null=& $qa -Run $r -Restart Both -HostAction load -JoinAction load
    $index.Reload=Pair 2 0 0 9;$index.Result='CAPTURED';WriteIndex
    & "$PSScriptRoot/Verify-Sequence.ps1" -Run $r -CandidateHash $CandidateHash
}catch{$index.Result='FAIL';$index.Error=$_.Exception.Message;WriteIndex;throw}
