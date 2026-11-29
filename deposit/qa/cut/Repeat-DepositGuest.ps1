param([ValidatePattern('^\d{3}$')][string]$Tag)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Isolated guest required'}
$root='C:\HeroResults'
$be='C:\HeroDual\Host\BepInEx'
$game=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ieq 'C:\HeroDual\Host\Wulin.exe')
$proofs=@(Get-ChildItem $root -Filter 'deposit-cut-*' -Directory|Where-Object {Test-Path "$($_.FullName)/stopped.json"})
if($game.Count -ne 1 -or $proofs.Count -ne 1){throw 'Expected one fresh Host and one interrupted campaign'}
$stop=Get-Content "$($proofs[0].FullName)/stopped.json" -Raw|ConvertFrom-Json
$witness=Get-Content "$($proofs[0].FullName)/witness.json" -Raw|ConvertFrom-Json
$campaign=([guid]$witness.Campaign).ToString('N')
$ledger="$be/coop-stash-deposit-v1/$campaign/ledger.bin"
$log="$be/LogOutput.log"
function ReadLog{
    $stream=[IO.File]::Open($log,[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
    try{$reader=[IO.StreamReader]::new($stream);try{$reader.ReadToEnd()}finally{$reader.Dispose()}}finally{$stream.Dispose()}
}
$before=ReadLog
if($game[0].Id -eq $stop.HostPID -or (Get-FileHash $ledger).Hash -cne $stop.PendingLedger -or
   $before -notmatch 'DEPOSIT READY process=\S+ phase=Removed'){throw 'Interrupted receipt or fresh Host proof differs'}
function Delta([string]$start){
    $content=ReadLog
    if(!$content.StartsWith($start,[StringComparison]::Ordinal)){throw 'Host log changed generation'}
    $content.Substring($start.Length)
}
function AwaitRefusal([string]$start){
    $limit=[datetime]::UtcNow.AddSeconds(12)
    do{
        $tail=Delta $start
        if($tail -match 'DEPOSIT (INTENT|REMOVED|SAVED|COMMITTED) id='){throw 'Unexpected native action during held retry'}
        if($tail -match 'DEPOSIT REFUSED OR HELD [^\r\n]+'){return $Matches[0]}
        Start-Sleep -Milliseconds 200
    }while([datetime]::UtcNow -lt $limit)
    throw 'No new refusal'
}
& "$PSScriptRoot/Press-Deposit.ps1"
$qa=AwaitRefusal $before
$base=ReadLog
$evidence=[ordered]@{Tag=$Tag;HostPID=$game[0].Id;Transaction=$witness.Transaction;QARetry=$qa;Key='Ctrl+Alt+Insert';Status='UNVERIFIED'}
try{
    & "$PSScriptRoot/Press-DepositShortcut.ps1"
    $evidence.KeyResponse=AwaitRefusal $base
    if((Delta $base) -match 'DEPOSIT INPUT dispatch' -or (Get-FileHash $ledger).Hash -cne $stop.PendingLedger){throw 'Separate keyboard input or receipt not proven'}
    $evidence.Status='RESPONSE_CAPTURED'
}catch{$evidence.Error=$_.Exception.Message}
$evidence|ConvertTo-Json|Set-Content "$root/deposit-held-shortcut-$Tag.json" -Encoding UTF8
