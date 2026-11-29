# Case JoinFirst only. A single local socket is visible to both real games.
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount'){throw 'Offline dual Sandbox required'}
$out='C:\HeroResults'
$log="$out\pickup-loss.jsonl"
$stop='C:\HeroDual\stop-pickup-relay'
$ready='C:\HeroDual\pickup-relay-ready'
$handoff=$MyInvocation.MyCommand.Name -ceq 'Relay-PickupLoss-Next.ps1'
if($handoff){$log="$out\pickup-loss-after-handoff.jsonl";$ready='C:\HeroDual\pickup-relay-ready2'}
$names='claim','reservation','winner-receipt','commit'
$seen=@{};$counts=@{}
foreach($name in $names){$seen[$name]=0;$counts[$name]=0}
$total=0;$discard=0;$socket=$null
function Emit($row){
    $row.Utc=[DateTime]::UtcNow.ToString('o')
    [IO.File]::AppendAllText($log,($row|ConvertTo-Json -Depth 4 -Compress)+[Environment]::NewLine,[Text.UTF8Encoding]::new($false))
}
function Hash([byte[]]$bytes){[BitConverter]::ToString($script:sha.ComputeHash($bytes)).Replace('-','')}
function Owner([int]$port,[string]$role){
    foreach($ownerId in [HeroQaUdpTable]::Owners($port)){
        $owner=Get-Process -Id $ownerId -ErrorAction SilentlyContinue
        if($owner -and $owner.Path -ieq "C:\HeroDual\$role\Wulin.exe"){return $owner.Id}
    }
    return 0
}
# A restarted process can receive either its previous ephemeral port or a new one.
# Consult the actual UDP owner on Hello. A recorded PID by itself can be recycled.
function JoinOwner($prior,[int]$priorPid,$source,[int]$kind){
    if($kind -eq 3){
        if($prior -and $prior.Equals($source)){return $priorPid}
        return 0
    }
    if($kind -ne 1){return 0}
    if($prior -and !$prior.Equals($source) -and (Owner $prior.Port 'Join')){return 0}
    return (Owner $source.Port 'Join')
}
function Transient($errorRecord){
    $cause=$errorRecord.Exception.GetBaseException()
    return ($cause -is [Net.Sockets.SocketException] -and $cause.SocketErrorCode -in 'ConnectionReset','ConnectionRefused')
}
$sha=[Security.Cryptography.SHA256]::Create()
try{
    if(@([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Guest networking enabled'}
    $release=Get-Content 'C:\HeroSmoke\character-release.json' -Raw|ConvertFrom-Json
    $relayHash=$release.RelaySHA256
    if($handoff){
        $update=Get-Content 'C:\HeroSmoke\pickup-relay-handoff.json' -Raw|ConvertFrom-Json
        if($update.Previous -cne $relayHash -or $update.Plugin -cne $release.SHA256){throw 'Unexpected relay update pins'}
        $relayHash=$update.Next
    }
    if($release.Case -cne 'JoinFirst' -or (Get-FileHash $PSCommandPath).Hash -cne $relayHash -or
        (Test-Path $log) -or (Test-Path $ready) -or (Test-Path $stop)){throw 'Fresh pinned JoinFirst relay required'}
    foreach($role in 'Host','Join'){
        $cfg=Get-Content "C:\HeroDual\$role\BepInEx\config\local.herosadventure.coop.diagnostics.cfg"
        $port=if($role -eq 'Host'){32181}else{32182}
        $line=@($cfg|Where-Object {$_ -cmatch '^SessionToken = [a-f0-9]{32}$'})
        if($line.Count -ne 1 -or "Mode = $role" -cnotin $cfg -or "Port = $port" -cnotin $cfg -or 'IPv4 = 127.0.0.1' -cnotin $cfg){throw 'Unexpected game network configuration'}
        $credential=$line[0].Substring('SessionToken = '.Length)
        if($role -eq 'Host'){$token=$credential}elseif($token -cne $credential){throw 'Game campaign tokens differ'}
    }
    # Query the IPv4 owner table directly. Calling the NetTCPIP CIM provider on
    # every Hello/Welcome serializes early bursts behind slow WMI queries.
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
public static class HeroQaUdpTable {
    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(IntPtr table, ref int bytes, bool sort, int family, int tableClass, uint reserved);
    public static int[] Owners(int port) {
        const int FamilyV4 = 2, OwnerPid = 1;
        int bytes = 0;
        uint first = GetExtendedUdpTable(IntPtr.Zero, ref bytes, false, FamilyV4, OwnerPid, 0);
        if (first != 122 || bytes < 4 || bytes > 16777216) return new int[0];
        IntPtr ptr = Marshal.AllocHGlobal(bytes);
        try {
            if (GetExtendedUdpTable(ptr, ref bytes, false, FamilyV4, OwnerPid, 0) != 0) return new int[0];
            int count = Marshal.ReadInt32(ptr);
            if (count < 0 || count > (bytes - 4)/12) return new int[0];
            var owners = new List<int>();
            for (int i = 0; i < count; ++i) {
                int row = 4 + i * 12;
                int ip = Marshal.ReadInt32(ptr, row);
                int rowPort = Marshal.ReadByte(ptr, row+4)*256 + Marshal.ReadByte(ptr, row+5);
                if ((ip == 0 || ip == 0x0100007f) && rowPort == port) owners.Add(Marshal.ReadInt32(ptr, row+8));
            }
            return owners.ToArray();
        } finally { Marshal.FreeHGlobal(ptr); }
    }
}
'@
    $local=[Net.IPAddress]::Loopback
    $upstream=[Net.IPEndPoint]::new($local,32181)
    $socket=[Net.Sockets.UdpClient]::new([Net.Sockets.AddressFamily]::InterNetwork)
    $socket.ExclusiveAddressUse=$true
    $socket.Client.Bind([Net.IPEndPoint]::new($local,32182))
    $peer=$null;$joinPid=0;$hostPid=0
    $flows=@(0L,0L,0L,0L,0L);$lastPulse=[datetime]::UtcNow
    Emit ([ordered]@{Event='ready';Bind='127.0.0.1:32182';Upstream='127.0.0.1:32181';SHA256=$relayHash})
    [IO.File]::WriteAllText($ready,'ready')
    while(!(Test-Path -LiteralPath $stop)){
        if(([datetime]::UtcNow-$lastPulse).TotalSeconds -ge 15){
            Emit ([ordered]@{Event='traffic';Hello=$flows[1];Welcome=$flows[2];Report=$flows[3];Snapshot=$flows[4];Rejected=$discard})
            $lastPulse=[datetime]::UtcNow
        }
        if(!$socket.Client.Poll(100000,[Net.Sockets.SelectMode]::SelectRead)){continue}
        $sender=[Net.IPEndPoint]::new($local,0)
        try{$bytes=$socket.Receive([ref]$sender)}catch{
            if(Transient $_){continue};throw
        }
        if(!$sender.Address.Equals($local) -or $bytes.Length -gt 512){$discard++;continue}
        try{$p=[Text.Encoding]::UTF8.GetString($bytes)|ConvertFrom-Json}catch{$discard++;continue}
        if($p.Version -ne 2 -or $p.Token -cne $token){$discard++;continue}
        $fromHost=$sender.Port -eq 32181
        if($fromHost){
            if(!$peer -or $p.Actor -ne 0 -or $p.Kind -notin 2,4){$discard++;continue}
            if(!$hostPid -or $p.Kind -eq 2){
                $nextPid=Owner 32181 'Host'
                if($nextPid -and $nextPid -ne $hostPid){
                    Emit ([ordered]@{Event='host-bound';PID=$nextPid;PreviousPID=$hostPid;Port=32181})
                }
                $hostPid=$nextPid
            }
            if(!$hostPid){$discard++;continue}
            $dest=$peer
        }else{
            if($p.Actor -ne 1 -or $p.Kind -notin 1,3){$discard++;continue}
            $nextPid=JoinOwner $peer $joinPid $sender $p.Kind
            if(!$nextPid){$discard++;continue}
            if(!$peer -or !$peer.Equals($sender) -or $nextPid -ne $joinPid){
                Emit ([ordered]@{Event='join-bound';PID=$nextPid;PreviousPID=$joinPid;Port=$sender.Port})
            }
            $joinPid=$nextPid
            $peer=$sender
            $dest=$upstream
        }
        $total++
        $kind=$null;$d=$p.D
        if($d -and $d.M -eq 1301 -and $d.B -eq 11 -and $d.T -eq 23204 -and $d.Q -eq 2){
            if(!$fromHost -and $p.Kind -eq 3 -and $d.P -eq 0 -and $d.I -gt 0){$kind='claim'}
            elseif($fromHost -and $p.Kind -eq 4 -and $d.P -eq 1 -and $d.W -eq 1 -and $d.R -gt 0){$kind='reservation'}
            elseif(!$fromHost -and $p.Kind -eq 3 -and $d.P -eq 1 -and $d.W -eq 1 -and $d.L -eq 1 -and $d.G -gt 0 -and $d.G -eq $d.R){$kind='winner-receipt'}
            elseif($fromHost -and $p.Kind -eq 4 -and $d.P -eq 2 -and $d.W -eq 1 -and $d.R -gt 0){$kind='commit'}
        }
        if($kind){$seen[$kind]++}
        $drop=$kind -and $seen[$kind] -eq 1
        if(!$drop){
            try{[void]$socket.Send($bytes,$bytes.Length,$dest)}catch{if(Transient $_){continue};throw}
            $flows[[int]$p.Kind]++
            if($kind){$counts[$kind]++}
        }
        if($kind -and ($drop -or $counts[$kind] -eq 1)){
            $event=if($drop){'drop'}else{'forward-retry'}
            Emit ([ordered]@{Event=$event;Stage=$kind;Sequence=$p.Sequence;SessionSHA256=(Hash ([Text.Encoding]::ASCII.GetBytes($p.Session)));
                PacketSHA256=(Hash $bytes);Bytes=$bytes.Length;SourcePort=$sender.Port;DestinationPort=$dest.Port;Actor=$p.Actor;
                Phase=$d.P;Winner=$d.W;Request=$d.I;Receipt=$d.R;Applied=$d.G;AppliedKind=$d.L;Ack=$d.A;HostPID=$hostPid;JoinPID=$joinPid})
        }
    }
}catch{
    Emit ([ordered]@{Event='relay-error';ErrorType=$_.Exception.GetType().FullName;Line=$_.InvocationInfo.ScriptLineNumber})
    exit 1
}finally{
    if($socket){$socket.Close()}
    $complete=@($names|Where-Object {$seen[$_] -lt 2 -or $counts[$_] -lt 1}).Count -eq 0
    Emit ([ordered]@{Event='stopped';AllFourRetried=$complete;AuthenticatedDatagrams=$total;Rejected=$discard;Matching=$seen;Forwarded=$counts})
    $sha.Dispose()
}
