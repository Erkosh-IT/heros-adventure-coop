$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or
    (Get-Content C:\HeroSmoke\character-release.json -Raw|ConvertFrom-Json).Case -cne 'JoinFirst'){throw 'Isolated JoinFirst controller required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External adapter present'}
$cfg=Get-Content 'C:\HeroDual\Host\BepInEx\config\local.herosadventure.coop.diagnostics.cfg'
$line=@($cfg|Where-Object {$_ -cmatch '^SessionToken = [a-f0-9]{32}$'})
if($line.Count -ne 1){throw 'Missing private campaign identity'}
$token=$line[0].Substring('SessionToken = '.Length)
$counter=@{};$socket=$null;$err=$null;$matched=0
try{
    $socket=[net.sockets.socket]::new('InterNetwork','Raw','IP')
    $socket.Bind([net.ipendpoint]::new([net.ipaddress]::Loopback,0))
    [void]$socket.IOControl([net.sockets.IOControlCode]::ReceiveAll,[bitconverter]::GetBytes(1),$null)
    $buf=New-Object byte[] 65535;$end=[datetime]::UtcNow.AddSeconds(8)
    while([datetime]::UtcNow -lt $end){
        if(!$socket.Poll(100000,[net.sockets.SelectMode]::SelectRead)){continue}
        $n=$socket.Receive($buf);$h=($buf[0] -band 15)*4
        if($n -le $h+8 -or $buf[9] -ne 17 -or ($buf[12..15] -join '.') -ne '127.0.0.1' -or ($buf[16..19] -join '.') -ne '127.0.0.1'){continue}
        $src=256*[int]$buf[$h]+$buf[$h+1];$dst=256*[int]$buf[$h+2]+$buf[$h+3]
        if(32181 -notin $src,$dst -and 32182 -notin $src,$dst){continue}
        $size=256*[int]$buf[$h+4]+$buf[$h+5]-8
        if($size -le 0 -or $size -gt 512 -or $n -lt $h+8+$size){continue}
        try{$p=[Text.Encoding]::UTF8.GetString($buf,$h+8,$size)|ConvertFrom-Json}catch{continue}
        if($p.Version -ne 2 -or $p.Token -cne $token -or $p.Kind -notin 1,2,3,4){continue}
        $key="$src>$dst/kind=$($p.Kind)/map=$($p.Position.Map)"
        $counter[$key]=1+[int]$counter[$key];$matched++
    }
}catch{$err=$_.Exception.GetBaseException().GetType().FullName}finally{if($socket){$socket.Dispose()}}
@{Utc=[datetime]::UtcNow.ToString('o');Seconds=8;Matched=$matched;Flows=$counter;Error=$err}|
    ConvertTo-Json|Set-Content "C:\HeroResults\pickup-wire-$([guid]::NewGuid().ToString('N')).json" -Encoding UTF8
