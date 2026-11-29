param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path;$b="$r/results"
$core='247FE3FFF355B6D2FBB21FAEF1DBA4E133B84D4AA141144D5B103E5182506E79'
[xml]$wsb=Get-Content "$r/Dual.wsb" -Raw
if($wsb.Configuration.Networking -cne 'Disable' -or $wsb.Configuration.ClipboardRedirection -cne 'Disable'){throw 'Incorrect test environment'}
function Json($p){Get-Content -LiteralPath $p -Raw -Encoding UTF8|ConvertFrom-Json}
function Need($ok,$why){if(!$ok){throw $why}}
$idx=Json "$b/battle100-primary-index.json"
$duel=Json "$b/battle100-primary-verdict.json"
$pin=Json "$b/battle100-Host-installed.json"
Need ($duel.Candidate -ceq $core -and $duel.ProvenSharedNativeBattle -and $duel.VerifiedIndependentJoinCombatAction -and $duel.HostPID -ne $duel.JoinPID -and $duel.NativeBattleStarts.Join -eq 0 -and $duel.NativeBattleStarts.Host -eq 1) 'Missing two native processes / one authoritative battle'
foreach($side in 'Host','Join'){
 $identity=Json "$b/battle100-$side-installed.json"
 Need ($identity.Pilot -ceq $pin.Pilot -and $identity.Candidate -ceq $core -and $identity.Role -ceq $side) "Unexpected installed $side files"
}
function ReadStage($role,$tag){
 $doc=Json "$b/npc99-$tag-$role/readback.json"
 Need ($doc.Role -ceq $role -and $doc.PID -eq $duel.($role+'PID') -and $doc.Candidate -ceq $core) "Wrong $role sample at $tag"
 $doc
}
function Label($panel,$key){
 $rows=@($panel.Labels|Where-Object Name -ceq $key)
 Need ($rows.Count -eq 1) "Expected one visible $key label"
 return $rows[0].Value
}
function CheckNativeRow($panel,$key,$state,$id){
 $entries=@(foreach($item in $state.actors){if($item[0] -eq $id){Write-Output -NoEnumerate $item}})
 Need ($entries.Count -eq 1) "Missing or duplicate native actor $id"
 $row=$entries[0]
 $line=Label $panel $key
 $hp='{0} / {1} HP' -f $row[6],$row[7]
 $cell='({0}, {1})' -f $row[4],$row[5]
 Need ($line.Contains($hp) -and $line.Contains($cell)) "$key readout disagrees with native cell or HP"
}
$offer=ReadStage Join $idx.Offer
$hostOffer=ReadStage Host $idx.Offer
$confirmed=ReadStage Join $idx.Confirmed
$pre=ReadStage Join $idx.Before
$view=$offer.Battle.JoinPanel
$native=$offer.Battle.RemoteState|ConvertFrom-Json
$gate=$offer.Battle.ActionGate|ConvertFrom-Json
Need (!$hostOffer.Battle.JoinPanel.Visible -and !$pre.Battle.JoinPanel.Visible -and $view.Visible -and (Label $view 'Turn') -ceq 'Your turn') 'Panel scope or current actor incorrect'
Need ($native.turn -eq -1 -and $gate.State -ceq 'Offered' -and $gate.Ticket -ceq $duel.JoinAction.Ticket) 'Offer does not belong to this native turn'
CheckNativeRow $view Host $native 100401
CheckNativeRow $view Join $native -1
CheckNativeRow $view Enemy $native 20047
Need ((Label $view 'Enemy') -match 'Shopkeeper' -and @($view.Buttons|Where-Object {$_.Name -ceq 'CoopBattle101.Wait' -and $_.Enabled}).Count -eq 1 -and $view.Clicks -eq 0) 'Missing actionable displayed turn or named opponent'
Need ($confirmed.Battle.JoinPanel.Clicks -eq 1 -and $confirmed.Battle.JoinPanel.Visible -and (Label $confirmed.Battle.JoinPanel 'Status') -cmatch 'confirmed.*Wait' -and !$confirmed.Battle.JoinPanel.Buttons.Count) 'Clicked widget did not converge to one native confirmation'
Need ($duel.JoinAction.Actor -eq -1 -and $duel.JoinAction.NativeCasts -eq 1 -and $duel.JoinAction.Action -ceq 'Wait' -and $duel.JoinAction.Handler -ceq 'OnWaitButton' -and $duel.HostManualFinish.WholeBattleGuestCasts -eq 1) 'Missing unique recipient native action'
$final="$b/npc99-$($duel.Final)-Join"
$end=Json "$final/panel101-outcome-$($duel.JoinPID).json"
$result=if($duel.NativeOutcome.Count -eq 1 -and $duel.NativeOutcome[0] -ceq 'Lose'){'Defeat'}elseif($duel.NativeOutcome.Count -eq 1 -and $duel.NativeOutcome[0] -ceq 'Win'){'Victory'}else{throw 'Native outcome unavailable'}
Need ($end.PID -eq $duel.JoinPID -and $end.Panel.Visible -and (Label $end.Panel Turn) -ceq $result -and $end.Panel.Clicks -eq 1 -and !$end.Panel.Buttons.Count -and $duel.RemoteAgreesOnNativeOutcome) 'Result text does not match native outcome'
Add-Type -AssemblyName System.Drawing
# Count solid and antialiased text pixels independently of the Unity label reports.
function Pixels($file){
 $img=[Drawing.Bitmap]::new($file)
 try{
    Need ($img.Width -ge 600 -and $img.Height -ge 350) 'Screenshot too small'
    $groups=[ordered]@{}
    foreach($band in @(@('Title',.845,.976),@('Turn',.665,.838),@('Host',.546,.656),@('Join',.426,.536),@('Enemy',.306,.416),@('Status',.025,.136),@('Wait',.165,.273))){
        $bright=0;$gold=0;$background=0;$teal=0;$w=$img.Width;$h=$img.Height
        $left=[int]($w*(.56+.405*.046));$right=[int]($w*(.56+.405*.94))
        if($band[0] -ceq 'Wait'){$right=[int]($w*(.56+.405*.38))}
        $top=[int]($h*(1-(.41+.52*$band[2])));$bottom=[int]($h*(1-(.41+.52*$band[1])))
        for($y=$top;$y -lt $bottom;$y+=2){for($x=$left;$x -lt $right;$x+=2){
            $px=$img.GetPixel($x,$y)
            if($px.R -gt 155 -and $px.G -gt 150 -and $px.B -gt 120 -and [Math]::Abs([int]$px.R-[int]$px.G) -lt 30){$bright++}
            if($px.R -gt 170 -and $px.G -gt 120 -and [int]$px.R-[int]$px.B -gt 45 -and [int]$px.G-[int]$px.B -gt 18){$gold++}
            if($px.R -lt 95 -and $px.G -lt 105 -and $px.B -lt 120){$background++}
            if($px.G -gt 65 -and [int]$px.G-[int]$px.R -gt 23 -and [Math]::Abs([int]$px.G-[int]$px.B) -lt 27){$teal++}
        }}
        $groups[$band[0]]=@{Text=$bright;Gold=$gold;Dark=$background;Accent=$teal}
    }
    $groups
 }finally{$img.Dispose()}
}
$offerShot="$b/npc99-$($idx.Offer)-Join/screen.png"
$endShot="$final/panel101-outcome-$($duel.JoinPID).png"
$offerPixels=Pixels $offerShot
$endPixels=Pixels $endShot
foreach($sample in $offerPixels,$endPixels){
 Need ($sample.Title.Gold -gt 15 -and $sample.Title.Dark -gt 50) 'Panel title pixels missing'
 foreach($name in 'Turn','Host','Join','Enemy','Status'){
    Need ($sample[$name].Text -gt 15 -and $sample[$name].Dark -gt 50) "No rendered $name row"
 }
}
Need ($offerPixels.Wait.Accent -gt 65 -and $offerPixels.Wait.Text -gt 8 -and $endPixels.Wait.Accent -lt $offerPixels.Wait.Accent/4) 'Action button appearance/disappearance missing in screenshots'
$verdict=[ordered]@{Status='PASS';Scope='Join combat panel with one stock Wait';Core=$core;Pilot=$pin.Pilot;HostPID=$duel.HostPID;JoinPID=$duel.JoinPID;Encounter=$duel.Encounter;Before=$idx.Before;Offer=$idx.Offer;Clicked=$idx.JoinRest;Confirmed=$idx.Confirmed;Final=$duel.Final;Action=$duel.JoinAction.Action;NativeEvent=$duel.JoinAction.NativeEvent;NativeOutcome=$duel.NativeOutcome;ButtonClicks=$confirmed.Battle.JoinPanel.Clicks;NativeJoinCasts=$duel.HostManualFinish.WholeBattleGuestCasts;OfferScreenshotSHA256=(Get-FileHash $offerShot).Hash;OutcomeScreenshotSHA256=(Get-FileHash $endShot).Hash;OfferPixels=$offerPixels;OutcomePixels=$endPixels;GuestAttackVerified=$false;CooperativeVictoryVerified=$false}
$verdict|ConvertTo-Json -Depth 6|Set-Content "$b/battle101-panel-verdict.json" -Encoding UTF8
Write-Output 'PASS real Join HUD pixels, native actor readbacks, one actual button selection, recipient cast and terminal result'
