param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$FinalPair)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
$e=[ordered]@{Status='RUNNING';AfterBattle=$FinalPair}
$pin=Get-Content "$r/control/battle100-pilot.json" -Raw|ConvertFrom-Json
$e.Pilot=$pin.Pilot;$e.Core=$pin.Candidate
$out="$b/battle101-release-save.json"
if((Test-Path $out) -or (Test-Path "$b/done.txt")){throw 'Expected fresh native save test'}
function WriteIndex{$e|ConvertTo-Json -Depth 8|Set-Content $out -Encoding UTF8}
function Step($l){& "$PSScriptRoot/Send101.ps1" -Run $r -Lines $l -Wait}
function Read($t,$role){Get-Content "$b/npc99-$t-$role/readback.json" -Raw|ConvertFrom-Json}
function Disk($t,$role){Get-Content "$b/npc99-$t-$role/slot.json" -Raw|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
try{
 WriteIndex
 $sourceMap=(Read $FinalPair Host).Native.Map
 foreach($side in 'Host','Join'){
  $v=Read $FinalPair $side
  Need ($v.Native.Map -eq $sourceMap -and $sourceMap -in 20507,2250 -and $v.Native.Control -and !$v.Native.Dialogue -and !$v.Native.Story -and $v.Battle.Registry.Count -gt 0 -and $v.Battle.Bag -and $v.Candidate -ceq $pin.Candidate) 'Expected two usable survivors on verified build'
 }
 $current=$FinalPair
 foreach($side in 'Host','Join'){
   $other=if($side -eq 'Host'){'Join'}else{'Host'};$start=Read $current $side;$idle=Read $current $other;$moved=$false
   foreach($vk in 68,87,65,83){
     $t=Step "$side key $vk 390,Host npc99 pair";$v=Read $t $side;$o=Read $t $other
     Need ($v.PID -eq $start.PID -and $v.Native.Control -and $o.Native.Control -and $v.Native.Map -eq $sourceMap -and $o.Native.Map -eq $sourceMap -and ($o.Native.Grid -join ',') -ceq ($idle.Native.Grid -join ',')) 'Unexpected roaming input or map transition'
     if(($v.Native.Grid -join ',') -cne ($start.Native.Grid -join ',')){
       $first=[IO.File]::ReadAllText("$b/npc99-$current-$other/BepInEx.log")
       $last=[IO.File]::ReadAllText("$b/npc99-$t-$other/BepInEx.log")
       $sawRemote=$false;$animated=$false
       if($last.StartsWith($first,[StringComparison]::Ordinal)){
         $delta=$last.Substring($first.Length)
         $dest=[regex]::Escape('('+($v.Native.Grid -join ', ')+')')
         $idleGrid=[regex]::Escape('('+($o.Native.Grid -join ', ')+')')
         $sawRemote=$delta -cmatch "NETWORK REMOTE map=$sourceMap localGrid=$idleGrid remoteGrid=$dest"
         foreach($walk in [regex]::Matches($delta,"CHARACTER POSE gen=(\d+) map=$sourceMap pose=walk [^\r\n]*?clip=\w+_walk")){
           if($delta.Substring($walk.Index) -cmatch "CHARACTER POSE gen=$($walk.Groups[1].Value) map=$sourceMap pose=idle [^\r\n]*?clip=\w+_stand\d+ grid=$dest"){$animated=$true;break}
         }
       }
       $e[$side+'Step']=@{Before=$current;Tag=$t;From=$start.Native.Grid;To=$v.Native.Grid;StationaryPeer=$o.Native.Grid;RemotePositionObserved=$sawRemote;WalkAndIdleObserved=$animated}
       $current=$t;$moved=$true;WriteIndex;break
     }
   }
   Need $moved "$side native position did not change on ordinary input"
 }
 # Reuse the known native save/load adapter at the supported grocery without adding another gameplay hook.
 $e.Travel=Step 'Host npc99 twoshop'
 $e.Before=Step 'Host npc99 pair'
 foreach($side in 'Host','Join'){
  $v=Read $e.Before $side;$a=Read $FinalPair $side
  Need ($a.PID -eq $v.PID -and $v.Native.Map -eq 20310 -and $v.Native.Control -and !$v.Native.Dialogue -and !$v.Native.Story) 'Native grocery arrival missing'
 }
 $e.Save=Step 'Host npc99 save_20310,Join npc99 save_20310'
 $e.Saved=Step 'Host wait 3500,Host npc99 pair';WriteIndex
 foreach($side in 'Host','Join'){
  $orig=Disk $e.Before $side;$save=Disk $e.Saved $side
  Need ($orig.Count -eq 16 -and $save.Count -eq 16 -and (Compare-Object $orig $save -Property File,SHA256)) 'Native Save0 was not replaced'
 }
 $e.Fresh=Step 'Host close,Join close,Host restart,Join restart,Host npc99 load_20310,Join npc99 load_20310'
 $e.After=Step 'Host npc99 pair'
 foreach($side in 'Host','Join'){
  $before=Read $e.Before $side;$again=Read $e.After $side;$saved=Disk $e.Saved $side;$loaded=Disk $e.After $side
  Need ($again.PID -ne $before.PID -and $again.Native.Map -eq 20310 -and $again.Native.Control -and !$again.Native.Dialogue -and !$again.Native.Story -and $again.Candidate -ceq $pin.Candidate) 'Fresh native game did not return to usable grocery'
  Need ($saved.Count -eq 16 -and $loaded.Count -eq 16 -and !(Compare-Object $saved $loaded -Property File,SHA256)) 'Reloaded Save0 differs from saved checkpoint'
  $writer=Read $e.Save $side;$loadedRole=Read $e.Fresh $side
  foreach($name in 'Bag','Registry'){
    Need (($writer.Battle.$name|ConvertTo-Json -Compress -Depth 8) -ceq ($loadedRole.Battle.$name|ConvertTo-Json -Compress -Depth 8)) "$side $name at the native save differs from the first fresh-process readback"
  }
  Need ($before.Native.Pills -eq $again.Native.Pills -and $before.Personal.FactionDigest -ceq $again.Personal.FactionDigest) 'Personal inventory or faction differs'
  $e[$side]=@{Prior=$before.PID;Fresh=$again.PID;NativePills=$again.Native.Pills;Registry=$again.Battle.Registry;Files=$loaded.Count}
 }
 WriteIndex
 & "$PSScriptRoot/Verify-SavedReturn.ps1" -Run $r -Index $out
 $e.Status='PASS';WriteIndex
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;WriteIndex;throw}
