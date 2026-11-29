$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Offline disposable guest required'}
if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
    $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
}).Count){throw 'Guest has an external adapter'}
$root='C:\HeroDual'
$out='C:\HeroResults'
$loop=[Net.IPAddress]::Loopback
$hostAddress=[Net.IPEndPoint]::new($loop,32182)
$down=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
$up=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
$sha=[Security.Cryptography.SHA256]::Create()
$guestAddress=$null
$guestPID=0
$hostPID=0
$history=[Collections.Specialized.OrderedDictionary]::new()
$current=$null
function GameOwner([string]$role,[int]$port){
    $procs=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "C:\HeroDual\$role\Wulin.exe")
    if($procs.Count -ne 1){return 0}
    $ends=@(Get-NetUDPEndpoint -LocalPort $port -ErrorAction SilentlyContinue|Where-Object {
        $_.OwningProcess -eq $procs[0].Id -and $_.LocalAddress -in '127.0.0.1','0.0.0.0'
    })
    if($ends.Count -ne 1){return 0}
    return $procs[0].Id
}
function Frame([byte[]]$bytes){
    if($bytes.Length -lt 96 -or $bytes.Length -gt 512 -or
        [Text.Encoding]::ASCII.GetString($bytes,0,4) -cne 'HAST' -or $bytes[4] -ne 1){return}
    $length=([int]$bytes[6])*256+$bytes[7]
    if($length+96 -ne $bytes.Length){return}
    $session=[guid]::new([byte[]]$bytes[40..55])
    $client=[guid]::new([byte[]]$bytes[24..39])
    $sequence=[Net.IPAddress]::NetworkToHostOrder([BitConverter]::ToInt64($bytes,56))
    [pscustomobject]@{Kind=$bytes[5];Session=$session.ToString('N');Client=$client.ToString('N');Sequence=$sequence}
}
function Record([byte[]]$bytes,$frame){
    if($frame.Kind -notin 3,4){return}
    $s=$frame.Session
    if(!$history.Contains($s)){
        if($history.Count -ge 8){$history.RemoveAt(0)}
        $history.Add($s,@{Session=$s;Client=$frame.Client;Read=$null;State=$null})
    }
    $row=$history[$s]
    if($frame.Client -cne $row.Client){return}
    $kind=if($frame.Kind -eq 3){'Read'}else{'State'}
    $row[$kind]=@{Bytes=$bytes;Sequence=$frame.Sequence;Sha256=[BitConverter]::ToString($sha.ComputeHash($bytes)).Replace('-','')}
    if($kind -ceq 'State'){$row.HostPID=$hostPID;$row.JoinPID=$guestPID}
}
try{
    $down.ExclusiveAddressUse=$true
    $down.Client.Bind([Net.IPEndPoint]::new($loop,32183))
    $up.Client.Bind([Net.IPEndPoint]::new($loop,0))
    $up.Connect($hostAddress)
    [IO.File]::WriteAllText("$root/stash-relay-ready","loopback relay pid=$PID upstream=$($up.Client.LocalEndPoint.Port)")
    while(!(Test-Path "$root/stash-relay-stop")){
        if($down.Available){
            $sender=[Net.IPEndPoint]::new($loop,0)
            $bytes=$down.Receive([ref]$sender)
            $f=Frame $bytes
            if($f -and $f.Kind -in 1,3 -and $sender.Address.Equals($loop)){
                if(!$guestAddress -or !$guestAddress.Equals($sender) -or $f.Kind -eq 1){
                    $guestPID=GameOwner Join $sender.Port
                    $guestAddress=if($guestPID){$sender}else{$null}
                }
                if($guestAddress){
                    Record $bytes $f
                    [void]$up.Send($bytes,$bytes.Length)
                }
            }
        }
        if($up.Available){
            $sender=[Net.IPEndPoint]::new($loop,0)
            try{$bytes=$up.Receive([ref]$sender)}catch [Net.Sockets.SocketException]{continue}
            $f=Frame $bytes
            if($guestAddress -and $sender.Equals($hostAddress) -and $f -and $f.Kind -in 2,4){
                if(!$hostPID -or $f.Kind -eq 2){$hostPID=GameOwner Host 32182}
                if($hostPID){
                    Record $bytes $f
                    [void]$down.Send($bytes,$bytes.Length,$guestAddress)
                    if($f.Kind -eq 4){$current=$f.Session}
                }
            }
        }
        $request="$root/stash-relay-replay"
        if(Test-Path $request){
            $tag=(Get-Content $request -Raw).Trim()
            if($tag -cnotmatch '^\d{3}$'){throw 'Expected numbered replay stage'}
            $old=@($history.Values|Where-Object {$_.Session -cne $current -and $_.Read -and $_.State}|Select-Object -Last 1)
            $new=if($current){$history[$current]}
            if($old.Count -ne 1 -or !$new.Read -or !$new.State -or $new.JoinPID -ne (GameOwner Join $guestAddress.Port) -or
               $new.HostPID -ne (GameOwner Host 32182)){throw 'Two distinct real application exchanges required'}
            $past=$old[0]
            if($past.HostPID -eq $new.HostPID -and $past.JoinPID -eq $new.JoinPID){throw 'Expected a restarted native peer'}
            [IO.File]::Move($request,"$request-$tag.consumed")
            [void]$up.Send($past.Read.Bytes,$past.Read.Bytes.Length)
            [void]$down.Send($past.State.Bytes,$past.State.Bytes.Length,$guestAddress)
            [ordered]@{Stage=$tag;Utc=[datetime]::UtcNow.ToString('o')
                OldSession=$past.Session;CurrentSession=$current;OldClient=$past.Client;CurrentClient=$new.Client
                PreviousHostPID=$past.HostPID;PreviousJoinPID=$past.JoinPID;HostPID=$new.HostPID;JoinPID=$new.JoinPID
                ReadSeq=$past.Read.Sequence;ReadSHA256=$past.Read.Sha256;ReadLength=$past.Read.Bytes.Length
                StateSeq=$past.State.Sequence;StateSHA256=$past.State.Sha256;StateLength=$past.State.Bytes.Length
                HostPort=32182;JoinPort=$guestAddress.Port;UpstreamSourcePort=$up.Client.LocalEndPoint.Port;DownstreamSourcePort=32183
            }|ConvertTo-Json|Set-Content "$out/stash-relay-replay-$tag.json" -Encoding UTF8
        }
        Start-Sleep -Milliseconds 15
    }
}catch{$_|Out-String|Set-Content "$out/stash-relay-error.txt";throw}
finally{$down.Dispose();$up.Dispose();$sha.Dispose()}
