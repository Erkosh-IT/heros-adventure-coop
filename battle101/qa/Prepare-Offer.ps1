param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Candidate,[ValidatePattern('^\d{3}$')][string]$BoundStage)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results";$e=[ordered]@{Status='RUNNING';Core=$Candidate}
function Step($line){& "$PSScriptRoot/Send101.ps1" -Run $r -Lines $line -Wait}
function Read($t,$side){Get-Content "$b/npc99-$t-$side/readback.json" -Raw|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
function Save{$e|ConvertTo-Json -Depth 6|Set-Content "$b/battle101-first-offer.json" -Encoding UTF8}
try{
 if($BoundStage){$e.Bind=$BoundStage}else{
 $e.Travel=Step 'Host npc99 twoshop'
 $e.Before=Step 'Host npc99 pair';$h=Read $e.Before Host;$j=Read $e.Before Join
 Need ($h.Native.Map -eq 20310 -and $j.Native.Map -eq 20310 -and $h.Native.Control -and $j.Native.Control -and $j.Candidate -ceq $Candidate -and ($j.Battle.Personal|ConvertFrom-Json).Descriptor -ceq '100401:6F2462388B0F8043331BE3807B141AC04A2E3AA1F160B7D1A692BAB993D87DFD') 'Expected the verified native starter at the grocery'
 $e.Start=Step 'Host npc99 duel'
 $e.Consent=Step 'Join npc99 consent'
 $e.Bind=Step 'Join npc99 volunteer,Host npc99 trial'
 }
 $h=Read $e.Bind Host;$trial=$h.Battle.LastTrial|ConvertFrom-Json
 Need ($trial.Status -ceq 'ATTACHED_BOUNDED_MATCH' -and $trial.LocalActorId -eq -1 -and !$trial.isAI) 'Starter authorization did not match; no action submitted'
 if(!@($h.Battle.StockButtons|Where-Object {$_.Name -ceq 'BattleExit_Wait' -and $_.Interactable}).Count){
   Add-Type -AssemblyName System.Drawing
   $reference="$PSScriptRoot/../../build/thelastgame-dual-799fb9d257/results/npc99-168-Host/screen.png"
   Need ((Get-FileHash $reference).Hash -ceq 'F73260784B19D1B50D3228144532DD1C1C88F9373CCE16375BEBB1E2C43E4C95') 'Unknown patch-notes reference'
   $expected=[Drawing.Bitmap]::new((Resolve-Path $reference));$current=[Drawing.Bitmap]::new("$b/npc99-$($e.Bind)-Host/screen.png")
   try{
     Need ($current.Width -eq 1518 -and $current.Height -eq 814 -and $expected.Width -eq 1518) 'Unexpected stock overlay geometry'
     $diff=0;$n=0
     for($y=190;$y -lt 245;$y+=3){for($x=485;$x -lt 1230;$x+=5){$a=$expected.GetPixel($x,$y);$z=$current.GetPixel($x,$y);$diff+=[math]::Abs([int]$a.R-$z.R)+[math]::Abs([int]$a.G-$z.G)+[math]::Abs([int]$a.B-$z.B);$n+=3}}
     Need ($diff/$n -lt 4) 'Inactive Rest with an unrecognized foreground panel'
   }finally{$current.Dispose();$expected.Dispose()}
   $e.NotesDismissed=Step 'Host click 1200 212,Host wait 700,Host npc99 observe'
   $checked=Read $e.NotesDismissed Host
   Need (@($checked.Battle.StockButtons|Where-Object {$_.Name -ceq 'BattleExit_Wait' -and $_.Interactable}).Count -eq 1) 'Stock action still blocked'
 }
 $e.HostFirst=Step 'Host npc99 gueststrike';Save
 for($k=0;$k -lt 7;$k++){
   $t=Step 'Host npc99 pair';$h=Read $t Host;$j=Read $t Join
   $g=$h.Battle.ActionGate|ConvertFrom-Json;$p=$j.Battle.ActionGate|ConvertFrom-Json
   if($g.State -ceq 'Offered' -and $g.Ticket -and $p.Ticket -ceq $g.Ticket -and $p.State -ceq 'Offered'){$e.Status='PAUSED_AT_LIVE_OFFER';$e.Offer=$t;Save;return [pscustomobject]$e}
   Need (!$g.Error -and !$p.Error -and !$g.NativeRequests) 'Unexpected previous guest action'
   $native=$h.Battle.HostState|ConvertFrom-Json
 }
 throw 'Fresh offer missing'
}catch{$e.Status='FAIL';$e.Error=$_.Exception.Message;Save;throw}
