$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count){throw 'Offline guest required'}
$run='C:\HeroDual\withdrawal-traffic'
$log='C:\HeroResults\withdrawal-traffic.jsonl'
$loop=[Net.IPAddress]::Loopback
$hash=[Security.Cryptography.SHA256]::Create()
$routes=@()
function Owner([string]$role,[int]$port){
    $ps=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "C:\HeroDual\$role\Wulin.exe")
    if($ps.Count -ne 1){return 0}
    $ep=@(Get-NetUDPEndpoint -LocalPort $port -ErrorAction SilentlyContinue|Where-Object {
        $_.OwningProcess -eq $ps[0].Id -and $_.LocalAddress -in '127.0.0.1','0.0.0.0'
    })
    if($ep.Count -ne 1){return 0}
    $ps[0].Id
}
try{
    foreach($def in @(@(32191,32181),@(32194,32184))){
        $down=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
        $up=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
        $a=[Net.IPEndPoint]::new($loop,$def[1])
        $down.ExclusiveAddressUse=$true
        $down.Client.Bind([Net.IPEndPoint]::new($loop,$def[0]))
        $up.Client.Bind([Net.IPEndPoint]::new($loop,0));$up.Connect($a)
        $routes+=@{Down=$down;Up=$up;Host=$a;Port=$def[1];Join=$null;JoinPID=0;HostPID=0}
    }
    $observed=@{}
    $dropped=@{}
    $duplicated=$false
    $current=''
    [IO.File]::WriteAllText("$run.ready","PID=$PID")
    while(!(Test-Path "$run.stop")){
        foreach($route in $routes){
            foreach($side in 'Join','Host'){
                $socket=if($side -ceq 'Join'){$route.Down}else{$route.Up}
                for($i=0;$i -lt 16 -and $socket.Available;$i++){
                    $sender=[Net.IPEndPoint]::new($loop,0)
                    try{$b=$socket.Receive([ref]$sender)}catch [Net.Sockets.SocketException]{break}
                    if(!$sender.Address.Equals($loop)){continue}
                    if($side -ceq 'Join' -and (!$route.Join -or !$route.Join.Equals($sender))){
                        $route.JoinPID=Owner Join $sender.Port
                        $route.Join=if($route.JoinPID){$sender}else{$null}
                    }
                    if($side -ceq 'Host' -and !$sender.Equals($route.Host)){continue}
                    if(!$route.Join){continue}
                    $app=$route.Port -eq 32184
                    $kind=0
                    if($app){
                        if($b.Length -lt 128 -or $b.Length -gt 1178 -or [Text.Encoding]::ASCII.GetString($b,0,4) -cne 'HAWD' -or $b[4] -ne 96){continue}
                        $kind=[int]$b[5]
                        $session=[guid]::new([byte[]]$b[24..39]).ToString('N')
                        if($side -ceq 'Host' -and ($kind -eq 2 -or !$route.HostPID)){$route.HostPID=Owner Host 32184}
                        if($side -ceq 'Host' -and !$route.HostPID){continue}
                        if($kind -eq 5){$current=$session}
                        if($kind -ge 16){
                            $receipt=[guid]::new([byte[]]$b[80..95]).ToString('N')
                            $meta=[ordered]@{Verb=$kind;Receipt=$receipt;Session=$session;Sender=$side;JoinPID=$route.JoinPID;HostPID=$route.HostPID;
                                Sequence=[Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt64($b,72));
                                SHA256=[BitConverter]::ToString($hash.ComputeHash($b)).Replace('-','');Utc=[datetime]::UtcNow.ToString('o')}
                            if(!$observed.ContainsKey($kind)){$observed[$kind]=@{Bytes=$b;Meta=$meta}}
                            if($kind -in 16,18,19 -and !$dropped.ContainsKey($kind)){
                                $dropped[$kind]=$true;$meta.Action='Drop';($meta|ConvertTo-Json -Compress)|Add-Content $log;continue
                            }
                            $meta.Action='Forward';($meta|ConvertTo-Json -Compress)|Add-Content $log
                        }
                    }
                    if($side -ceq 'Join'){
                        [void]$route.Up.Send($b,$b.Length)
                        if($app -and $kind -eq 16 -and !$duplicated){
                            [void]$route.Up.Send($b,$b.Length);$duplicated=$true;$meta.Action='Duplicate';($meta|ConvertTo-Json -Compress)|Add-Content $log
                        }
                    }else{[void]$route.Down.Send($b,$b.Length,$route.Join)}
                }
            }
        }
        if(Test-Path "$run.replay"){
            $tag=[IO.File]::ReadAllText("$run.replay").Trim()
            $r=$routes[1]
            $req=$observed[16];$permit=$observed[18]
            if($tag -cnotmatch '^\d{3}$' -or !$dropped[16] -or !$dropped[18] -or !$dropped[19] -or
                !$duplicated -or !$req -or !$permit -or !$current -or $req.Meta.Session -ceq $current -or
                $req.Meta.Session -cne $permit.Meta.Session -or $req.Meta.Receipt -cne $permit.Meta.Receipt -or
                $req.Meta.JoinPID -eq $r.JoinPID -or $r.JoinPID -ne (Owner Join $r.Join.Port) -or
                $r.HostPID -ne (Owner Host 32184)){throw 'Missing independent prior-session withdrawal exchange'}
            [IO.File]::Move("$run.replay","$run.replay-$tag")
            [void]$r.Up.Send($req.Bytes,$req.Bytes.Length)
            [void]$r.Down.Send($permit.Bytes,$permit.Bytes.Length,$r.Join)
            @{Tag=$tag;OldSession=$req.Meta.Session;NewSession=$current;OldJoin=$req.Meta.JoinPID;Join=$r.JoinPID;Host=$r.HostPID;
                Receipt=$req.Meta.Receipt;Request=$req.Meta.SHA256;Permit=$permit.Meta.SHA256;DroppedKinds=@(16,18,19);Duplicated=16;
                HostPort=32184;JoinPort=$r.Join.Port;RelayUpstreamPort=$r.Up.Client.LocalEndPoint.Port;RelayDownstreamPort=32194}|
                ConvertTo-Json|Set-Content "C:\HeroResults/withdrawal-case-$tag-H/replay.json"
        }
        Start-Sleep -Milliseconds 8
    }
}catch{$_|Out-String|Set-Content 'C:\HeroResults\withdrawal-traffic-error.txt';throw}
finally{foreach($r in $routes){$r.Up.Dispose();$r.Down.Dispose()};$hash.Dispose()}
