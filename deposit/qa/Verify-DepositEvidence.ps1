param([Parameter(Mandatory)][string]$Run,
      [Parameter(Mandatory)][ValidatePattern('^[A-F0-9]{64}$')][string]$ExpectedSHA256)
$ErrorActionPreference='Stop'
$r=(Resolve-Path -LiteralPath $Run).Path
$d=Join-Path $r results
function Require($condition,[string]$errorText){if(!$condition){throw $errorText}}
function Json([string]$path){Get-Content -LiteralPath $path -Raw|ConvertFrom-Json}
function Hex([byte[]]$b){[BitConverter]::ToString($b).Replace('-','')}
function Digest([byte[]]$b){$sha=[Security.Cryptography.SHA256]::Create();try{Hex $sha.ComputeHash($b)}finally{$sha.Dispose()}}
$summary=Json "$d/deposit-native-readback.json"
$lab=Json "$r/control/recovery-lab.json"
$campaign=[guid]::ParseExact((Get-Content -LiteralPath "$r/control/campaign.txt" -Raw).Trim(),'D')
Require ($lab.Scope -ceq 'TheLastGame GSE 0.9.5 disposable host deposit' -and $lab.Candidate -ceq $ExpectedSHA256 -and $summary.Candidate -ceq $ExpectedSHA256) 'Unexpected role lab/candidate'
Require ((Get-FileHash -LiteralPath "$r/release/HerosAdventureCoop.Diagnostics.dll").Hash -ceq $ExpectedSHA256) 'Candidate bytes differ'
$names=('Achievement Auction BountyHunter DynamicData Faction Game GameCharacter GameTime MapManager News Pagoda PlayerTeam RandomBattle SchedulData Story TouristData' -split ' ')|ForEach-Object {"SaveObject$_.save"}
function Slot($file){
    $rows=Json $file
    Require ($rows.Count -eq 16) "Incomplete Save0 at $file"
    $members=@{}
    $lines=foreach($n in $names){
        $entry=@($rows|Where-Object File -ceq $n)
        Require ($entry.Count -eq 1 -and $entry[0].SHA256 -cmatch '^[A-F0-9]{64}$' -and $entry[0].Bytes -ge 16 -and $entry[0].Bytes -le 8MB) "Invalid member $n at $file"
        $members[$n]=$entry[0].SHA256
        "$n $($entry[0].SHA256)"
    }
    [pscustomobject]@{Digest=Digest ([Text.Encoding]::ASCII.GetBytes(($lines -join "`n")));Members=$members}
}
function Ledger($directory,$expectedPhase,$storage){
    $file=Join-Path $directory 'deposit-ledger.bin'
    $metadata=@($storage.Files|Where-Object File -ceq 'ledger.bin')
    Require ($storage.HasLedger -and $metadata.Count -eq 1 -and (Test-Path -LiteralPath $file -PathType Leaf)) "Missing Host ledger copy at $directory"
    $image=[IO.File]::ReadAllBytes($file)
    $hash=Digest $image
    $length=if($expectedPhase -eq 0){53}else{213}
    Require ($image.Length -eq $length -and $metadata[0].Bytes -eq $length -and $metadata[0].SHA256 -ceq $hash) "Ledger export mismatch at $directory"
    Require ([BitConverter]::ToUInt32($image,0) -eq 0x02534857 -and [guid]::new([byte[]]$image[4..19]) -eq $campaign -and $image[20] -eq $expectedPhase) "Incorrect schema/campaign/phase at $directory"
    $result=[ordered]@{Phase=$expectedPhase;SHA256=$hash}
    if($expectedPhase){
        $result.Id=[guid]::new([byte[]]$image[21..36]).ToString('N')
        $result.Origin=[guid]::new([byte[]]$image[37..52]).ToString('N')
        $result.BeforeSlot=Hex ([byte[]]$image[53..84])
        $result.BeforeBag=Hex ([byte[]]$image[85..116])
        $result.AfterBag=Hex ([byte[]]$image[117..148])
        $result.SavedSlot=Hex ([byte[]]$image[149..180])
    }
    [pscustomobject]$result
}
function Role($tag,$side,$phase){
    $directory="$d/qa-$tag-$side"
    $build=Json "$directory/build.json"
    $process=Json "$d/$tag-$side-process-$($build.Attempt).json"
    $id=$process.PID
    Require ($build.PID -eq $id -and $build.CandidateSHA256 -ceq $ExpectedSHA256 -and $build.Role -ceq $side -and $process.Account -ceq "Hero$side" -and $process.Profile -ceq "C:\Users\Hero$side") "Role identity mismatch $tag $side"
    $log=[IO.File]::ReadAllText("$d/$tag-$side-LogOutput.log")
    Require ($log.Contains("Loading [Hero's Adventure Co-op Diagnostics 0.9.5]")) "Game loading evidence missing $tag $side"
    $read=@([regex]::Matches($log,"COLLECTIBLE QA state [^`r`n]*? pid=$id [^`r`n]*?map=1301 [^`r`n]*?item=23204 count=(\d+) [^`r`n]*?building=11 [^`r`n]*?exact=True picked=(True|False) pills=(\d+) centipedes=(\d+) "))
    $wanted=if($side -ceq 'Join'){0}elseif($phase -eq 0){2}else{1}
    $picked=($side -ceq 'Host').ToString()
    Require ($read.Count -gt 0 -and $read[-1].Groups[1].Value -ceq "$wanted" -and $read[-1].Groups[2].Value -ceq $picked -and $read[-1].Groups[3].Value -ceq "$wanted") "Native bag/flag differs $tag $side"
    $allViews=[regex]::Matches($log,"STASH VIEW role=$side [^`r`n]*")
    $revision=if($phase -eq 4){2}else{1}
    $rowCount=$revision-1
    Require ($allViews.Count -gt 0 -and $allViews[$allViews.Count-1].Value -cmatch "^STASH VIEW role=$side campaign=$($campaign.ToString('N')) session=([a-f0-9]{32}) connected=True revision=$revision rows=$rowCount fault=\s*$") "Last stash view disagrees at $tag $side"
    $session=$Matches[1]
    Require ($session -cne ('0'*32)) 'Empty session'
    if($revision -eq 2){
        $labels=[regex]::Matches($log,"STASH DISPLAY role=$side text=[^`r`n]*")
        $pillLabel=if($ExpectedSHA256 -ceq '1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'){'Revival Pill'}else{'23204'}
        Require ($labels.Count -gt 0 -and $labels[$labels.Count-1].Value -cmatch ([regex]::Escape($pillLabel)+'\s+\u00D7\s+1\s+[^\r\n]*rev 2\s*$')) "Last HUD value differs at $tag $side"
    }
    $storage=Json "$directory/stash-storage.json"
    Require ($storage.Role -ceq $side -and $storage.Campaign -ceq $campaign.ToString('N')) "Storage namespace differs at $tag $side"
    $ledger=if($side -ceq 'Host'){Ledger $directory $phase $storage}else{
        Require (!$storage.HasLedger -and @($storage.Files).Count -eq 0 -and !(Test-Path "$directory/deposit-ledger.bin")) "Join obtained a ledger $tag"
    }
    $image="$directory/collectible-qa-$tag-$id.png"
    Require ((Test-Path -LiteralPath $image -PathType Leaf) -and (Get-Item -LiteralPath $image).Length -gt 100) "Missing game screenshot $tag $side"
    [pscustomobject]@{ID=$id;Started=$process.StartedUtc;Session=$session;Slot=Slot "$directory/slot.json";Pills=$wanted;Centipedes=$read[-1].Groups[4].Value;Log=$log;Ledger=$ledger;Image=$image}
}
function ExactLog($log,$expr,$name){
    $found=[regex]::Matches($log,$expr)
    Require ($found.Count -eq 1) "Expected one exact $name"
    $found[0].Index
}
$stages=[ordered]@{Preimage=0;Saved=3;Committed=4;Repeated=4;JoinRestart=4;HostRestart=4}
$previous=0
$states=@{}
foreach($name in $stages.Keys){
    $tag=$summary.$name
    Require ($tag -cmatch '^\d{3}$' -and [int]$tag -gt $previous -and (Get-Content "$d/$tag.status" -Raw).Trim() -ceq 'OK') "Invalid stage $name"
    $previous=[int]$tag
    $h=Role $tag Host $stages[$name];$j=Role $tag Join $stages[$name]
    Require ($h.ID -ne $j.ID -and $h.Session -ceq $j.Session) "Stash session differs $tag"
    $states[$name]=[pscustomobject]@{Host=$h;Join=$j;Tag=$tag}
}
$b=$states.Preimage;$a=$states.Saved;$c=$states.Committed
$receipt=$c.Host.Ledger
Require ($receipt.Id -ceq $summary.Transaction -and $receipt.Id -cne ('0'*32) -and $receipt.Origin -cne ('0'*32)) 'Receipt binding differs'
foreach($key in 'Id','Origin','BeforeSlot','BeforeBag','AfterBag','SavedSlot'){
    Require ($receipt.$key -ceq $a.Host.Ledger.$key) "Terminal receipt changed $key"
}
Require ($receipt.BeforeSlot -ceq $b.Host.Slot.Digest -and $receipt.SavedSlot -ceq $a.Host.Slot.Digest -and $receipt.BeforeBag -cne $receipt.AfterBag) 'Native digest differs from durable receipt'
foreach($n in $names|Where-Object {$_ -cne 'SaveObjectRandomBattle.save'}){Require ($b.Host.Slot.Members[$n] -cne $a.Host.Slot.Members[$n]) "Incomplete Host native save $n"}
$id=$receipt.Id;$origin=$receipt.Origin
Require ($b.Host.ID -eq $a.Host.ID -and $b.Host.Started -ceq $a.Host.Started -and $a.Host.Log.StartsWith($b.Host.Log,[StringComparison]::Ordinal)) 'No continuous native removal interval'
$delta=$a.Host.Log.Substring($b.Host.Log.Length)
$i=ExactLog $delta "DEPOSIT INTENT id=$id process=$origin pills=2 bag=$($receipt.BeforeBag) slot=$($receipt.BeforeSlot)" 'intent'
$m=ExactLog $delta "DEPOSIT REMOVED id=$id process=$origin pills=1 bag=$($receipt.AfterBag)" 'removal'
$s=ExactLog $delta "DEPOSIT SAVED id=$id process=$origin pills=1 bag=$($receipt.AfterBag) slot=$($receipt.SavedSlot) freshReloadRequired=True" 'save'
Require ($i -lt $m -and $m -lt $s) 'Deposit phase ordering violated'
$fresh=[regex]::Match($c.Host.Log,"DEPOSIT COMMITTED id=$id process=([a-f0-9]{32}) pills=1 bag=$($receipt.AfterBag) slot=$($receipt.SavedSlot)")
Require ($fresh.Success -and $fresh.Groups[1].Value -cne $origin -and $a.Host.ID -ne $c.Host.ID -and $a.Host.Started -cne $c.Host.Started) 'Missing independent fresh-process proof'
foreach($name in $stages.Keys){
    $pair=$states[$name]
    Require ($pair.Join.Slot.Digest -ceq $b.Join.Slot.Digest -and $pair.Join.Centipedes -ceq $b.Join.Centipedes) "Join inventory checkpoint changed at $name"
    if ($stages[$name] -eq 4){Require ($pair.Host.Ledger.SHA256 -ceq $receipt.SHA256 -and $pair.Host.Slot.Digest -ceq $receipt.SavedSlot) "Unexpected Host bytes after credit $name"}
}
Require ($b.Join.Started -ceq $c.Join.Started -and $states.Repeated.Join.Started -ceq $c.Join.Started -and $states.JoinRestart.Join.Started -cne $c.Join.Started -and $states.HostRestart.Host.Started -cne $c.Host.Started) 'Missing independent reconnect or restart'
[pscustomobject]@{Verified='Real native bag, exported ledger, both client views and native slot comparisons';Candidate=$ExpectedSHA256;Campaign=$campaign;Operation=$id;HostBefore=2;HostAfter=1;JoinBefore=0;JoinAfter=0;Revision=2;Credit=1;BeforeSlot=$receipt.BeforeSlot;SavedSlot=$receipt.SavedSlot;Ledger=$receipt.SHA256;HostScreenshot=$c.Host.Image;JoinScreenshot=$c.Join.Image;ScreenshotContent='Manual visual inspection required'}
