$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Offline guest only'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External networking is up'}
$expected=@(Get-Process Wulin|Where-Object {$_.Path -in 'C:\HeroDual\Host\Wulin.exe','C:\HeroDual\Join\Wulin.exe'})
if($expected.Count -ne 2){throw 'Requires the two local games'}
$rows=[Collections.Generic.List[object]]::new()
$cfg=Get-Content 'C:\HeroDual\Host\BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
$token=($cfg|Where-Object {$_ -match '^SessionToken = [0-9a-fA-F]{32}$'}) -replace '^SessionToken = ',''
$socket=$null;$reason=$null
try{
    $socket=[net.sockets.socket]::new('InterNetwork','Raw','IP')
    $socket.Bind([net.ipendpoint]::new([net.ipaddress]::Loopback,0))
    $null=$socket.IOControl([net.sockets.IOControlCode]::ReceiveAll,[bitconverter]::GetBytes(1),$null)
    $buf=New-Object byte[] 65535;$until=(Get-Date).AddSeconds(90)
    while((Get-Date) -lt $until -and $rows.Count -lt 2000){
        if(!$socket.Poll(100000,[net.sockets.SelectMode]::SelectRead)){continue}
        $n=$socket.Receive($buf);$h=($buf[0] -band 15)*4
        if($n -lt $h+9 -or $buf[9] -ne 17 -or ($buf[12..15] -join '.') -ne '127.0.0.1' -or ($buf[16..19] -join '.') -ne '127.0.0.1'){continue}
        $src=256*[int]$buf[$h]+$buf[$h+1];$dst=256*[int]$buf[$h+2]+$buf[$h+3]
        if(32181 -notin $src,$dst){continue}
        $size=256*[int]$buf[$h+4]+$buf[$h+5]-8
        if($size -lt 1 -or $size -gt 512 -or $h+8+$size -gt $n){continue}
        try{$p=[Text.Encoding]::UTF8.GetString($buf,$h+8,$size)|ConvertFrom-Json}catch{continue}
        if($p.Version -ne 2 -or $p.Token -cne $token -or $p.Kind -notin 3,4){continue}
        $digest=[Security.Cryptography.SHA256]::Create();try{$sid=[BitConverter]::ToString($digest.ComputeHash([Text.Encoding]::ASCII.GetBytes($p.Session))).Replace('-','')}finally{$digest.Dispose()}
        $rows.Add([pscustomobject]@{SourcePort=$src;DestinationPort=$dst;Kind=$p.Kind;Sequence=$p.Sequence;SessionSHA256=$sid;Epoch=$p.Epoch;LocalEpoch=$p.LocalEpoch;Actor=$p.Actor;Position=$p.Position;Door=$p.D})
    }
}catch{$reason=$_.Exception.GetBaseException().Message}finally{if($socket){$socket.Dispose()}}
[pscustomobject]@{Utc=[datetime]::UtcNow.ToString('o');Packets=$rows;Count=$rows.Count;Error=$reason}|ConvertTo-Json -Depth 5|Set-Content "C:\HeroResults\forge-wire-$([datetime]::UtcNow.ToString('HHmmss')).json"
