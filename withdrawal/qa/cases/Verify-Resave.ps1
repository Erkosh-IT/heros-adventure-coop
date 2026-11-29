param([Parameter(Mandatory)][string]$Run,[Parameter(Mandatory)][string]$Before,
      [Parameter(Mandatory)][string]$Saved,[Parameter(Mandatory)][string]$Reload)
$ErrorActionPreference='Stop'
$r=(Resolve-Path $Run).Path
$d="$r/results"
$pin=(Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json).Candidate
$camp=([guid](Get-Content "$r/control/campaign.txt" -Raw)).ToString('N')
function Require($ok,$why){if(!$ok){throw $why}}
function Inspect($tag,$s){
    $q="$d/qa-$tag-$s"
    $b=Get-Content "$q/build.json" -Raw|ConvertFrom-Json
    $p=Get-Content "$d/$tag-$s-process-$($b.Attempt).json" -Raw|ConvertFrom-Json
    Require ($b.CandidateSHA256 -ceq $pin -and $b.PID -eq $p.PID -and $p.Account -ceq "Hero$s" -and $p.Profile -ceq "C:\Users\Hero$s") "$tag process identity differs"
    $text=Get-Content "$d/$tag-$s-LogOutput.log" -Raw
    $obs=[regex]::Matches($text,"COLLECTIBLE QA state [^\r\n]* pid=$($b.PID) [^\r\n]*map=1301 [^\r\n]*item=23204 count=(\d+) [^\r\n]*exact=True picked=(True|False) pills=(\d+) ")
    Require ($obs.Count -gt 0) "Missing native count $tag $s"
    $row=$obs[$obs.Count-1].Groups
    Require ($row[1].Value -ceq $row[3].Value -and $row[2].Value -ceq ($s -ceq 'Host').ToString()) 'Native count/flag disagreement'
    $v=[regex]::Matches($text,"STASH VIEW role=$s [^\r\n]*")
    $labels=[regex]::Matches($text,"STASH DISPLAY role=$s text=[^\r\n]*")
    Require ($v.Count -gt 0 -and $labels.Count -gt 0) "Missing HUD and link observations $tag $s"
    $view=$v[$v.Count-1].Value;$label=$labels[$labels.Count-1].Value
    $valid=$view -cmatch "campaign=$camp session=[a-f0-9]{32} connected=True revision=4 rows=0 fault=\s*$" -and $label -cmatch 'Empty.*rev 4\s*$'
    $slot=Get-Content "$q/slot.json" -Raw|ConvertFrom-Json
    Require ($slot.Count -eq 16) "Missing Save0 files $tag $s"
    $mac=Get-Content "$q/transfer-integrity.json" -Raw|ConvertFrom-Json
    $filename=if($s -ceq 'Host'){'deposit-ledger.bin'}else{'recipient.bin'}
    $digest=(Get-FileHash "$q/$filename").Hash
    Require ($mac.Valid -and $mac.Campaign -ceq $camp -and $mac.SHA256 -ceq $digest) "Missing authenticated $s state $tag"
    $shot="$q/collectible-qa-$tag-$($p.PID).png"
    Require ((Get-Item $shot).Length -gt 1024) "Missing screenshot $tag $s"
    [pscustomobject]@{Tag=$tag;Role=$s;PID=$b.PID;Count=[int]$row[1].Value;Slot=$slot;Digest=$digest;LiveHud=$valid;View=$view;Label=$label;Screenshot=$shot}
}
$both=@(foreach($s in 'Host','Join'){
    $b=Inspect $Before $s
    $a=Inspect $Saved $s
    $fresh=Inspect $Reload $s
    Require ($b.Count -eq 1 -and $b.LiveHud -and $a.PID -eq $b.PID -and $fresh.PID -ne $b.PID) "Not a fresh reload of finalized $s"
    $changed=@(foreach($f in $b.Slot){
        $later=@($a.Slot|Where-Object File -ceq $f.File)
        Require ($later.Count -eq 1) "Missing member $($f.File)"
        if($later[0].SHA256 -cne $f.SHA256){$f.File}
    })
    $req=Get-Content "$d/qa-$Saved-$s/personal-requests.json" -Raw|ConvertFrom-Json
    Require (@($req.Requests|Where-Object Request -ceq 'save 1301').Count -gt 0 -and @($changed|Where-Object {$_ -cne 'SaveObjectRandomBattle.save'}).Count -eq 15) "$s complete native manual save unproven"
    Require (!(Compare-Object $a.Slot $fresh.Slot -Property File,SHA256)) "$s persisted slot differs after fresh load"
    [pscustomobject]@{Role=$s;BeforePID=$b.PID;FreshPID=$fresh.PID;BeforeCount=$b.Count;SavedCount=$a.Count;ReloadedCount=$fresh.Count;
        NativeCountPass=($a.Count -eq 1 -and $fresh.Count -eq 1);RewrittenMembers=$changed;
        TerminalReceiptPreserved=($b.Digest -ceq $a.Digest -and $b.Digest -ceq $fresh.Digest);
        ReceiptSHA256=$fresh.Digest;BeforeHUD=$b.LiveHud;SavedHUD=$a.LiveHud;FreshHUD=$fresh.LiveHud;
        FreshView=$fresh.View;FreshLabel=$fresh.Label;Screenshot=$fresh.Screenshot}
})
$success=@($both|Where-Object {!$_.NativeCountPass -or !$_.TerminalReceiptPreserved -or !$_.FreshHUD}).Count -eq 0
[pscustomobject]@{Result=if($success){'PASS'}else{'FAIL'};Case='S';Scope='Both real roles issue additional ordinary manual saves after finalization and restart';
    Candidate=$pin;Campaign=$camp;Before=$Before;Saved=$Saved;Reload=$Reload;Roles=$both}
