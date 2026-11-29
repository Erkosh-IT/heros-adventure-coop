$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Disposable guest required'}
$lab=Get-Content "$PSScriptRoot/recovery-lab.json" -Raw|ConvertFrom-Json
if($lab.Scope -cne 'TheLastGame GSE 0.9.5 disposable host deposit' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count){throw 'Offline deposit lab required'}
$hostGame='C:\HeroDual\Host'
$dll="$hostGame/BepInEx/plugins/HerosAdventureCoop.Diagnostics.dll"
if((Get-FileHash $dll).Hash -cne $lab.Candidate){throw 'Unexpected installed candidate'}
$game=@(Get-Process Wulin -ErrorAction Stop|Where-Object Path -ceq "$hostGame\Wulin.exe")
if($game.Count -ne 1){throw 'Exactly one lab Host required'}
& "$env:windir/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -WindowStyle Hidden -ExecutionPolicy Bypass -File "$PSScriptRoot/Focus.ps1" -Role Host
if($LASTEXITCODE){throw 'Host focus helper failed'}
. "$PSScriptRoot/UI.ps1"
$null=GameWindow $game[0]
$pressed=[Collections.Generic.List[byte]]::new()
try{
    foreach($k in [byte[]](0xa2,0xa4,0x2d)){
        if([HeroDualUI]::GetForegroundWindow() -ne $game[0].MainWindowHandle){throw 'Host focus lost'}
        [HeroDualUI]::keybd_event($k,[byte][HeroDualUI]::MapVirtualKey($k,0),0,[UIntPtr]::Zero)
        $pressed.Add($k)
        Start-Sleep -Milliseconds 200
    }
}finally{
    $pressed.Reverse()
    foreach($k in $pressed){[HeroDualUI]::keybd_event($k,[byte][HeroDualUI]::MapVirtualKey($k,0),2,[UIntPtr]::Zero)}
}
