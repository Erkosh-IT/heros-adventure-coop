param([Parameter(Mandatory)][ValidateSet('start','arm','stop','relay')][string]$Mode)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or !(Test-Path "$PSScriptRoot/collectible-lab.json")){throw 'Dedicated collectible Sandbox required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'External guest networking active'}
$pin=Get-Content "$PSScriptRoot/shrine-range.json" -Raw|ConvertFrom-Json
if((Get-FileHash $PSCommandPath).Hash -cne $pin.Script -or $pin.Candidate -cne '6BF4432035263E46CD59B362B23318CC0796A45DCD4E85E5FD18831B586DE350'){throw 'QA range pin mismatch'}
$run='C:\HeroDual';$ready="$run/shrine-range.ready";$stop="$run/shrine-range.stop";$log='C:\HeroResults\shrine-range.jsonl'
$arm="$run/shrine-range.arm"
$cfg="$run/Join/BepInEx/config/local.herosadventure.coop.diagnostics.cfg"
function Record($row){$row.Utc=[datetime]::UtcNow.ToString('o');[IO.File]::AppendAllText($log,($row|ConvertTo-Json -Depth 4 -Compress)+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))}
function Hash([byte[]]$b){[BitConverter]::ToString($sha.ComputeHash($b)).Replace('-','')}
function Owner($role,$port){
    $o=@(Get-NetUDPEndpoint -LocalPort $port -ErrorAction SilentlyContinue|Where-Object {$_.LocalAddress -in '127.0.0.1','0.0.0.0'})
    foreach($row in $o){$p=Get-Process -Id $row.OwningProcess -ErrorAction SilentlyContinue;if($p -and $p.Path -ieq "$run\$role\Wulin.exe"){return $p.Id}}
    return 0
}
if($Mode -eq 'arm'){
    if(!(Test-Path $ready) -or (Test-Path $stop) -or (Test-Path $arm)){throw 'Active unused range relay required'}
    foreach($role in 'Host','Join'){
        $process=@(Get-Process Wulin|Where-Object Path -ieq "$run\$role\Wulin.exe")
        if($process.Count -ne 1){throw "Missing $role"}
        $state=Select-String -LiteralPath "$run/$role/BepInEx/LogOutput.log" -Pattern "COLLECTIBLE QA state .*pid=$($process[0].Id) .*map=1301 .*story=False control=True building=11 name=xianglu1_2_2 exact=True picked=False"|Select-Object -Last 1
        if(!$state){throw "Missing native before readback for $role"}
    }
    [IO.File]::WriteAllText($arm,'ready');return
}
if($Mode -ne 'relay'){
    if(Get-Process Wulin -ErrorAction SilentlyContinue){throw 'Close both games normally first'}
    $text=[IO.File]::ReadAllText($cfg)
    if($Mode -eq 'start'){
        if((Test-Path $log) -or (Test-Path $ready) -or (Test-Path $stop) -or (Test-Path $arm) -or [regex]::Matches($text,'(?m)^Port = 32181\r?$').Count -ne 1){throw 'Fresh direct configuration required'}
        [IO.File]::WriteAllText($cfg,[regex]::Replace($text,'(?m)^Port = 32181(?=\r?$)','Port = 32183'))
        try{
            $worker=Start-Process "$env:windir/System32/WindowsPowerShell/v1.0/powershell.exe" -ArgumentList '-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\ShrineRange.ps1 -Mode relay' -WindowStyle Hidden -PassThru
            $limit=[datetime]::UtcNow.AddSeconds(30)
            while(!(Test-Path $ready)){if($worker.HasExited -or [datetime]::UtcNow -gt $limit){throw 'Range fixture failed to start'};Start-Sleep -Milliseconds 150}
        }catch{[IO.File]::WriteAllText($stop,'stop');[IO.File]::WriteAllText($cfg,$text);throw}
    }else{
        if([regex]::Matches($text,'(?m)^Port = 32183\r?$').Count -ne 1){throw 'Range relay configuration missing'}
        [IO.File]::WriteAllText($stop,'stop')
        $limit=[datetime]::UtcNow.AddSeconds(12)
        while((Get-Content -LiteralPath $log -Tail 1|ConvertFrom-Json).Event -cne 'stopped'){if([datetime]::UtcNow -gt $limit){throw 'Relay has not flushed its trace'};Start-Sleep -Milliseconds 150}
        [IO.File]::WriteAllText($cfg,[regex]::Replace($text,'(?m)^Port = 32183(?=\r?$)','Port = 32181'))
    }
    return
}
foreach($role in 'Host','Join'){
    $d="$run/$role/BepInEx";$lines=Get-Content "$d/config/local.herosadventure.coop.diagnostics.cfg"
    $port=if($role -ceq 'Host'){32181}else{32183}
    if((Get-FileHash "$d/plugins/HerosAdventureCoop.Diagnostics.dll").Hash -cne $pin.Candidate -or "Port = $port" -cnotin $lines -or "Mode = $role" -cnotin $lines -or 'IPv4 = 127.0.0.1' -cnotin $lines){throw 'Unexpected runtime configuration'}
    $setting=@($lines|Where-Object {$_ -cmatch '^SessionToken = [a-f0-9]{32}$'})
    if($setting.Count -ne 1){throw 'Missing private guest token'}
    if($role -ceq 'Host'){$token=$setting[0].Substring(15)}elseif($token -cne $setting[0].Substring(15)){throw 'Campaigns differ'}
}
$local=[Net.IPAddress]::Loopback;$server=[Net.IPEndPoint]::new($local,32181)
$socket=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork);$sha=[Security.Cryptography.SHA256]::Create()
$join=$null;$hostId=0;$joinId=0;$sent=$false;$acked=$false;$hSession='';$hEpoch=0;$jEpoch=0;$hStamp=[datetime]::MinValue
try{
    $socket.ExclusiveAddressUse=$true;$socket.Client.Bind([Net.IPEndPoint]::new($local,32183))
    Record ([ordered]@{Event='ready';Bind='127.0.0.1:32183';Host='127.0.0.1:32181';Script=$pin.Script;Candidate=$pin.Candidate;Target='1301/11/23204/2';Reach=2})
    [IO.File]::WriteAllText($ready,'ready')
    while(!(Test-Path $stop)){
        if(!$socket.Client.Poll(100000,[Net.Sockets.SelectMode]::SelectRead)){continue}
        $peer=[Net.IPEndPoint]::new($local,0)
        try{$bytes=$socket.Receive([ref]$peer)}catch{if($_.Exception.GetBaseException().SocketErrorCode -in 'ConnectionReset','ConnectionRefused'){continue};throw}
        if(!$peer.Address.Equals($local) -or $bytes.Length -gt 512){continue}
        try{$p=[Text.Encoding]::UTF8.GetString($bytes)|ConvertFrom-Json}catch{continue}
        if($p.Version -ne 2 -or $p.Token -cne $token){continue}
        $fromHost=$peer.Equals($server)
        if($fromHost){
            if(!$join -or $p.Actor -ne 0 -or $p.Kind -notin 2,4){continue}
            if(!$hostId){if($p.Kind -ne 2){continue};$hostId=Owner 'Host' 32181;if(!$hostId){continue}}
            $destination=$join
        }else{
            if($p.Actor -ne 1 -or $p.Kind -notin 1,3){continue}
            if(!$join){if($p.Kind -ne 1){continue};$joinId=Owner 'Join' $peer.Port;if(!$joinId){continue};$join=$peer}
            if(!$join.Equals($peer)){continue};$destination=$server
        }
        $d=$p.D;$position=$p.Position
        if($d -and $position -and $position.Map -eq 1301 -and $position.Z -eq 0 -and $d.M -eq 1301 -and $d.B -eq 11 -and $d.T -eq 23204 -and $d.Q -eq 2 -and $d.N -and $d.P -eq 0 -and $d.W -eq -1 -and $d.R -eq 0 -and $d.G -eq 0 -and $d.L -eq 0){
            if($fromHost -and $p.Kind -eq 4){
                if(!$sent -and $d.I -eq 0 -and $d.A -eq 0){$hStamp=[datetime]::UtcNow;$hSession=$p.Session;$hEpoch=$p.Epoch;$jEpoch=$p.LocalEpoch}
                if($sent -and !$acked -and $d.I -eq 1 -and $d.A -eq 2 -and $p.Session -ceq $hSession -and $p.Epoch -eq $hEpoch -and $p.LocalEpoch -eq $jEpoch){
                    Record ([ordered]@{Event='out-of-range-rejected';HostPID=$hostId;JoinPID=$joinId;SessionSHA256=(Hash ([Text.Encoding]::ASCII.GetBytes($p.Session)));Sequence=$p.Sequence;Request=$d.I;Ack=$d.A;Winner=$d.W;Phase=$d.P;Receipt=$d.R;HostEpoch=$hEpoch;JoinEpoch=$jEpoch;PacketSHA256=(Hash $bytes)})
                    $acked=$true
                }
            }elseif(!$fromHost -and !$sent -and $p.Kind -eq 3 -and $d.I -eq 0 -and $d.A -eq 0 -and $p.Session -ceq $hSession -and $p.Epoch -eq $hEpoch -and $p.LocalEpoch -eq $jEpoch -and ([datetime]::UtcNow-$hStamp).TotalSeconds -lt 1.5){
                $distance=[math]::Abs([long]$position.X-2)+[math]::Abs([long]$position.Y-2)
                if($distance -gt 2 -and (Test-Path $arm)){
                    $original=Hash $bytes;$d.I=1;$bytes=[Text.Encoding]::UTF8.GetBytes(($p|ConvertTo-Json -Depth 6 -Compress))
                    if($bytes.Length -gt 512){throw 'Oversized QA probe'}
                    [void]$socket.Send($bytes,$bytes.Length,$server)
                    Record ([ordered]@{Event='out-of-range-sent';HostPID=$hostId;JoinPID=$joinId;JoinPort=$join.Port;Map=$d.M;Building=$d.B;Item=$d.T;Quantity=$d.Q;X=$position.X;Y=$position.Y;Z=$position.Z;Distance=$distance;Request=1;HostEpoch=$hEpoch;JoinEpoch=$jEpoch;SessionSHA256=(Hash ([Text.Encoding]::ASCII.GetBytes($p.Session)));Sequence=$p.Sequence;OriginalSHA256=$original;PacketSHA256=(Hash $bytes)})
                    $sent=$true;continue
                }
            }
        }
        [void]$socket.Send($bytes,$bytes.Length,$destination)
    }
}catch{Record ([ordered]@{Event='relay-error';ErrorType=$_.Exception.GetBaseException().GetType().FullName;Line=$_.InvocationInfo.ScriptLineNumber});throw}
finally{$socket.Close();$sha.Dispose();Record ([ordered]@{Event='stopped';Sent=$sent;Rejected=$acked})}
