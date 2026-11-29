param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][string]$Before,[Parameter(Mandatory)][string]$First,
    [Parameter(Mandatory)][string]$Saved,[Parameter(Mandatory)][string]$Reload)
$ErrorActionPreference='Stop'
$dir=(Resolve-Path "$Run/results").Path
$candidate='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
$requests=Get-Content "$dir/asymmetric-consumed-$Saved.json" -Raw|ConvertFrom-Json
$rows=foreach($role in 'Host','Join'){
    $prePid=0;$postPid=0
    foreach($tag in $Before,$First,$Saved,$Reload){
        $b=Get-Content "$dir/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
        if($b.CandidateSHA256 -cne $candidate -or $b.Profile -cne "C:\Users\Hero$role"){throw 'Unexpected build or role'}
        if($tag -ceq $Before){$prePid=$b.PID}
        if($tag -ceq $Reload){$postPid=$b.PID;if($postPid -eq $prePid){throw 'Expected fresh process'}}
        elseif($b.PID -ne $prePid){throw 'Changed process before save'}
        $q=if($role -ceq 'Host' -and $tag -cne $Before){2}else{0}
        $flag=if($q){'True'}else{'False'}
        $log="$dir/$tag-$role-LogOutput.log"
        $sample=(Select-String -LiteralPath $log -Pattern "COLLECTIBLE QA state .* pid=$($b.PID) .*map=1301 " |Select-Object -Last 1).Line
        if($sample -cnotmatch "item=23204 count=$q story=False control=True building=11 name=xianglu1_2_2 exact=True picked=$flag pills=$q "){throw "Bad native sample $tag $role"}
    }
    $request=@($requests|Where-Object {$_.Role -ceq $role -and $_.PID -eq $prePid}|ForEach-Object {$_.Requests}|Where-Object Request -ceq 'save 1301')
    if($request.Count -ne 1 -or $request[0].File -notmatch "^qa-personal-$prePid\.request\.[a-f0-9]{32}\.consumed$"){throw "No unique consumed stock save request $role"}
    $t=[datetimeoffset]::Parse($request[0].ModifiedUtc)
    $pre=Get-Content "$dir/qa-$Before-$role/slot.json" -Raw|ConvertFrom-Json
    $save=Get-Content "$dir/qa-$Saved-$role/slot.json" -Raw|ConvertFrom-Json
    $reloadFiles=Get-Content "$dir/qa-$Reload-$role/slot.json" -Raw|ConvertFrom-Json
    if($pre.Count -ne 16 -or $save.Count -ne 16 -or $reloadFiles.Count -ne 16 -or (Compare-Object $save $reloadFiles -Property File,SHA256)){throw 'Incomplete or changed manual slot'}
    foreach($name in 'SaveObjectPlayerTeam.save','SaveObjectMapManager.save'){
        $a=@($pre|Where-Object File -ceq $name);$b=@($save|Where-Object File -ceq $name)
        if($a.Count -ne 1 -or $b.Count -ne 1 -or $a[0].SHA256 -ceq $b[0].SHA256 -or [datetimeoffset]::Parse($b[0].ModifiedUtc) -le $t){throw "Missing new post-request $name"}
    }
    [pscustomobject]@{Role=$role;BeforePID=$prePid;FreshPID=$postPid;Pills=$q;Picked=$flag;MatchingSlotMembers=16;ChangedSlotMembers=@(Compare-Object $pre $save -Property File,SHA256|Where-Object SideIndicator -eq '=>').Count}
}
if($rows[0].BeforePID -eq $rows[1].BeforePID -or $rows[0].FreshPID -eq $rows[1].FreshPID){throw 'Expected distinct role processes'}
[pscustomobject]@{Result='PASS';Start=$Before;HostOnly=$First;Saved=$Saved;FreshReload=$Reload;HostPills=2;JoinPills=0;Rows=$rows}|ConvertTo-Json -Depth 4|Set-Content "$dir/asymmetric-stove-$Reload.json"
