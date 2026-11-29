param([Parameter(Mandatory)][ValidateSet('install','cut','remove','cut-new','forest-new')][string]$Mode,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Guest controller required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw | ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Expected offline deposit lab'}
$game='C:\HeroDual\Host'
$be="$game\BepInEx"
$name='HerosAdventureCoop.QA.DepositCut.dll'
$pin='B82531F00D6321045581FEAE32F198C136E39BB45C7777A3D7425E74208E53EA'
$dest="$be\plugins\$name"
if((Get-FileHash "$be\plugins\HerosAdventureCoop.Diagnostics.dll").Hash -cne $lab.Candidate){throw 'Wrong Host candidate'}
$ps=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "$game\Wulin.exe")
if($Mode -ne 'cut'){
    if($ps.Count){throw 'Stop Host before changing QA helper'}
    if($Mode -in 'cut-new','forest-new'){
        if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Both games must be stopped for new campaign'}
        $marker='C:\HeroDual\deposit-test-campaign.txt'
        $old=if(Test-Path $marker){(Get-Content $marker -Raw).Trim()}else{(Get-Content "$PSScriptRoot/campaign.txt" -Raw).Trim()}
        $id=[guid]::NewGuid().ToString('D')
        foreach($role in 'Host','Join'){
            $cfg="C:\HeroDual\$role\BepInEx\config\local.herosadventure.coop.diagnostics.cfg"
            $txt=[IO.File]::ReadAllText($cfg)
            $cfgPattern='(?m)^CampaignId = '+[regex]::Escape($old)+'\r?$'
            if([regex]::Matches($txt,$cfgPattern).Count -ne 1 -or !(Select-String -LiteralPath $cfg -Pattern '^Port = 32181\s*$' -Quiet) -or
                (Test-Path -LiteralPath "$cfg.backup-$Tag")){throw "Unexpected $role existing campaign configuration"}
            if($role -ceq 'Host' -and !(Select-String -LiteralPath $cfg -Pattern '^CreateIfMissing = true\s*$' -Quiet)){throw 'Host bootstrap must be enabled on the disposable control install'}
            Copy-Item -LiteralPath $cfg -Destination "$cfg.backup-$Tag"
            [IO.File]::WriteAllText($cfg,[regex]::Replace($txt,$cfgPattern,"CampaignId = $id"))
        }
        [IO.File]::WriteAllText($marker,$id)
        @{Previous=$old;Campaign=$id;Case=$Mode;Tag=$Tag}|ConvertTo-Json|Set-Content "C:\HeroResults\deposit-case-$Tag.json"
        if($Mode -ceq 'forest-new'){return}
        if(Test-Path 'C:\HeroDual\deposit-preimage'){& "$PSScriptRoot/Retain-PreimageGuest.ps1" -Mode restore -Tag $Tag}
        $Mode='install'
    }
    if($Mode -ceq 'install'){
        $inputFile="$PSScriptRoot\$name"
        if((Get-FileHash $inputFile).Hash -cne $pin -or (Test-Path $dest)){throw 'Unexpected helper or occupied path'}
        Copy-Item -LiteralPath $inputFile -Destination $dest
    }else{
        if((Get-FileHash $dest).Hash -cne $pin){throw 'Unexpected installed helper'}
        Remove-Item -LiteralPath $dest
    }
    return
}
if($ps.Count -ne 1 -or (Get-FileHash $dest).Hash -cne $pin){throw 'Exactly one test Host with the QA helper required'}
$join=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq 'C:\HeroDual\Join\Wulin.exe')
if($join.Count -ne 1){throw 'Live independent Join required'}
$p=$ps[0];$gamePid=$p.Id
$prefix="$be\qa-deposit-cut-$gamePid"
$campaign=[guid](Get-Content 'C:\HeroDual\deposit-test-campaign.txt' -Raw).Trim()
$store="$be\coop-stash-deposit-v1\$($campaign.ToString('N'))\ledger.bin"
if(!(Select-String -LiteralPath "$be\LogOutput.log" -SimpleMatch "DEPOSIT CUT READY pid=$gamePid candidate=$($lab.Candidate)" -Quiet) -or
    !(Select-String -LiteralPath "$be\LogOutput.log" -Pattern 'DEPOSIT BAG .* pills=2 ' -Quiet) -or
    (Select-String -LiteralPath "$be\LogOutput.log" -Pattern 'DEPOSIT INTENT id=' -Quiet) -or
    (Test-Path "$prefix.arm") -or (Test-Path "$prefix.claimed") -or (Test-Path "$prefix.witness")){throw 'Fresh eligible deposit case required'}
$out="C:\HeroResults\deposit-cut-$Tag"
if(Test-Path $out){throw 'Existing evidence directory'}
[void][IO.Directory]::CreateDirectory($out)
function Slot($role){
    $dir="C:\Users\Hero$role\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
    $set=@(Get-ChildItem -LiteralPath $dir -File|Sort-Object Name|ForEach-Object{
        [pscustomobject]@{File=$_.Name;SHA256=(Get-FileHash -LiteralPath $_.FullName).Hash}
    })
    if($set.Count -ne 16){throw "Unexpected $role native slot"}
    $set
}
$hostBefore=@(Slot Host);$joinBefore=@(Slot Join)
$entry=(Get-FileHash $store).Hash
@{PID=$gamePid;Campaign=$campaign;Candidate=$lab.Candidate;Expires=[datetime]::UtcNow.AddSeconds(45).ToString('o')} |
    ConvertTo-Json|Set-Content "$prefix.tmp-arm" -Encoding ascii
Move-Item -LiteralPath "$prefix.tmp-arm" -Destination "$prefix.arm"
& "$PSScriptRoot\Press-Deposit.ps1"
$until=[datetime]::UtcNow.AddSeconds(13)
while(!(Test-Path "$prefix.witness") -and [datetime]::UtcNow -lt $until){Start-Sleep -Milliseconds 200}
if(!(Test-Path "$prefix.witness")){throw 'No durable pre-SaveManual witness; process left running'}
$w=Get-Content "$prefix.witness" -Raw|ConvertFrom-Json
if($w.PID -ne $gamePid -or [guid]$w.Campaign -ne $campaign -or $w.Candidate -cne $lab.Candidate -or
    $w.Pills -ne 1 -or $w.Phase -cne 'Removed' -or $w.Cut -cne 'BeforeNativeManualSave' -or
    $w.Transaction -notmatch '^[0-9a-f-]{36}$' -or $w.BeforeSlot -cnotmatch '^[A-F0-9]{64}$' -or
    $w.AfterBag -cnotmatch '^[A-F0-9]{64}$' -or (Get-Item "$prefix.witness").LastWriteTimeUtc -lt [datetime]::UtcNow.AddSeconds(-10)){
    throw 'Witness mismatch; process left running'
}
if($p.HasExited -or $p.Path -ine "$game\Wulin.exe" -or $join[0].HasExited){throw 'Unexpected process change'}
$p.Kill()
if(!$p.WaitForExit(10000)){throw 'Host did not exit'}
$hostAfter=@(Slot Host);$joinAfter=@(Slot Join)
$pending=(Get-FileHash $store).Hash
if((Compare-Object $hostBefore $hostAfter -Property File,SHA256) -or (Compare-Object $joinBefore $joinAfter -Property File,SHA256) -or
    $entry -ceq $pending -or $p.ExitCode -eq 0 -or $join[0].HasExited){throw 'Stopped process or disk proof disagrees'}
Copy-Item -LiteralPath "$prefix.witness" -Destination "$out\witness.json"
Copy-Item -LiteralPath "$be\LogOutput.log" -Destination "$out\Host.log"
Copy-Item -LiteralPath $store -Destination "$out\pending-ledger.bin"
@{Candidate=$lab.Candidate;Transaction=$w.Transaction;HostPID=$gamePid;JoinPID=$join[0].Id;HostExitCode=$p.ExitCode;
    OriginalLedger=$entry;PendingLedger=$pending;HostSlot=$hostAfter;JoinSlot=$joinAfter}|ConvertTo-Json -Depth 4 |
    Set-Content "$out\stopped.json" -Encoding UTF8
