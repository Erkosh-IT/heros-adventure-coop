param([Parameter(Mandatory)][string]$Run,
    [Parameter(Mandatory)][ValidateSet('Stove','Bush')][string]$Object,
    [Parameter(Mandatory)][ValidateSet('Host','Join')][string]$FirstRole,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$First,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Both,
    [ValidatePattern('^\d{3}$')][string]$Repeated,
    [ValidatePattern('^\d{3}$')][string]$Saved,
    [ValidatePattern('^\d{3}$')][string]$Reload)
$ErrorActionPreference='Stop'
$dir=Join-Path (Resolve-Path $Run) results
$pin='D26F4D9B0A098BA1BF9164A8F01FA1F3114B82D8B465CB4F7D79769018976D4E'
if($Object -ceq 'Stove'){$map=1301;$building=11;$item=23204;$qty=2;$name='xianglu1_2_2'}
else{$map=1400;$building=6;$item=27103;$qty=1;$name='guanmu2_34_5'}
$tags=@($Before,$First,$Both,$Repeated,$Saved,$Reload)|Where-Object {$_}
if(($tags -join ',') -cne (($tags|Sort-Object -Unique) -join ',') -or [bool]$Saved -ne [bool]$Reload){throw 'Unexpected capture order'}
function Slot($tag,$role){
    $files=@((Get-Content "$dir/qa-$tag-$role/slot.json" -Raw|ConvertFrom-Json)|Sort-Object File)
    if($files.Count -ne 16 -or @($files.File|Select-Object -Unique).Count -ne 16 -or
        @($files|Where-Object {$_.File -cnotmatch '^SaveObject[A-Za-z]+\.save$' -or $_.SHA256 -cnotmatch '^[A-F0-9]{64}$'}).Count){throw 'Invalid slot manifest'}
    $files
}
$rows=foreach($role in 'Host','Join'){
    $previous='';$start=$null
    foreach($tag in $tags){
        $id=Get-Content "$dir/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
        $proc=Get-Content "$dir/$tag-$role-process-$($id.Attempt).json" -Raw|ConvertFrom-Json
        if($id.CandidateSHA256 -cne $pin -or $id.Role -cne $role -or $id.Tag -cne $tag -or
            $proc.PID -ne $id.PID -or $proc.Account -cne "Hero$role" -or $proc.Profile -cne "C:\Users\Hero$role"){throw "Wrong process $tag $role"}
        if(!$start){$start=$id}
        $fresh=$tag -ceq $Reload
        if($fresh){
            if($id.PID -eq $start.PID -or $id.Attempt -le $start.Attempt){throw 'Expected fresh game'}
            $previous=''
        }elseif($id.PID -ne $start.PID){throw 'Process changed during pickup'}
        $log=[IO.File]::ReadAllText("$dir/$tag-$role-LogOutput.log")
        if(!$log.Contains('PERSONAL LOOT native local interactions') -or !$log.StartsWith($previous,[StringComparison]::Ordinal)){throw 'Missing continuous candidate evidence'}
        $delta=$log.Substring($previous.Length);$previous=$log
        $sampleText=if($tag -ceq $Saved){$log}else{$delta}
        $reads=[regex]::Matches($sampleText,"COLLECTIBLE QA state utc=\S+ pid=$($id.PID) frame=\d+ map=$map grid=\([^)]+\) item=$item count=(\d+) story=False control=True building=$building name=$name exact=True picked=(True|False)")
        $expect=$tag -ne $Before -and ($tag -ne $First -or $role -eq $FirstRole)
        $count=if($expect){$qty}else{0}
        if(!$reads.Count -or $reads[$reads.Count-1].Groups[1].Value -ne "$count" -or
            $reads[$reads.Count-1].Groups[2].Value -cne $expect.ToString()){throw "Unexpected native readback $tag $role"}
        $award=($tag -ceq $First -and $role -ceq $FirstRole) -or ($tag -ceq $Both -and $role -cne $FirstRole)
        if($tag -ceq $Repeated -and ($delta -notmatch "PERSONAL BOT selecting native target map=$map building=$building grid=\([^)]+\) picked=True" -or
            $delta -notmatch "PERSONAL BOT dispatch native InteractiveWithCachedTarget map=$map building=$building ")){throw "Missing genuine repeat input for $role"}
        $boundary="pid=$($id.PID) frame=(\d+) map=$map building=$building item=$item"
        $marks=[regex]::Matches($delta,"COLLECTIBLE QA after-mark $boundary count=$qty picked=True")
        if($award){
            $pre=[regex]::Matches($delta,"COLLECTIBLE QA before-mark $boundary count=$qty picked=False")
            if($pre.Count -ne 1 -or $marks.Count -ne 1 -or $pre[0].Groups[1].Value -cne $marks[0].Groups[1].Value -or $pre[0].Index -ge $marks[0].Index){throw "No distinct native reward and mark $tag $role"}
        }elseif($delta -match "COLLECTIBLE QA before-mark $boundary count=\d+ picked=False"){throw 'Unexpected new native collection'}
        [pscustomobject]@{Role=$role;Tag=$tag;PID=$id.PID;Count=$count;Picked=$expect}
    }
    if($Reload){
        $pre=@(Slot $Before $role);$written=@(Slot $Saved $role);$restored=@(Slot $Reload $role)
        if(Compare-Object $written $restored -Property File,SHA256){throw "Reloaded slot changed for $role"}
        foreach($file in 'SaveObjectPlayerTeam.save','SaveObjectMapManager.save'){
            $a=@($pre|Where-Object File -ceq $file);$b=@($written|Where-Object File -ceq $file)
            if($a.Count -ne 1 -or $b.Count -ne 1 -or $a[0].SHA256 -ceq $b[0].SHA256){throw "$role missing native write $file"}
        }
    }
}
foreach($tag in $tags){if(@($rows|Where-Object Tag -ceq $tag|Select-Object -ExpandProperty PID -Unique).Count -ne 2){throw 'Expected two independent games'}}
[pscustomobject]@{Result='PASS';Object=$Object;NativeItem=$item;CombinedAfterBoth=2*$qty;FreshReloadChecked=[bool]$Reload;Observations=$rows}
