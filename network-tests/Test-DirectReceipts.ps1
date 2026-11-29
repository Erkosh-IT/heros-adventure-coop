$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/../direct/Direct-Evidence.ps1"
$now = [DateTimeOffset]::UtcNow
$probes = @{}
$builds = @{}
foreach ($role in 'Host','Join') {
    $local,$peer = if ($role -eq 'Host') { '192.0.2.10','192.0.2.11' } else { '192.0.2.11','192.0.2.10' }
    $localPort,$peerPort = if ($role -eq 'Host') { 32181,57891 } else { 57891,32181 }
    $id = [guid]::NewGuid().ToString('D')
    $probes[$role] = [pscustomobject]@{
        Schema=1; Status='PASS'; Scope='DIRECT_WINDOWS'; Role=$role; MachineId=$id
        Port=32181; LocalIPv4=$local; PeerIPv4=$peer; LocalEndpoint="${local}:$localPort"; PeerEndpoint="${peer}:$peerPort"
        StartedUtc=$now.AddSeconds(-5).ToString('O'); CompletedUtc=$now.ToString('O')
        LocalNonce=[guid]::NewGuid().ToString('N'); PeerNonce=$null; Error=$null
        InterfaceAlias='test-vpn'; InterfaceIndex=3; InterfaceDescription='Radmin VPN test fixture'
    }
    $builds[$role] = [pscustomobject]@{ Scope='DIRECT_WINDOWS'; Role=$role; Status='PASS'; MachineId=$id
        CheckedUtc=$now.ToString('O'); GameRoot='C:\HeroCoop070\game'
        StageHash='E37A90614C37D79BA42F4C523E91B01F2CA0821F536E0C7088D1E5744E48F281'
        PluginHash='82D253B086A03CA6ABB79708C4650BB3335B40DC5D61E1B06C708F0AD5976566' }
}
$probes.Host.PeerNonce = $probes.Join.LocalNonce
$probes.Join.PeerNonce = $probes.Host.LocalNonce
foreach ($side in 'Host','Join') {
    $own = $probes[$side]
    $p = Confirm-DirectReceipts $probes $builds $side $own.LocalIPv4 $own.PeerIPv4 32181 $own $now
    if ($p.Status -ne 'PASS' -or $p.HostIPv4 -ne $probes.Host.LocalIPv4 -or $p.LocalBuild.Role -ne $side) { throw 'Unexpected result.' }
}
Write-Output 'PASS synthetic matching physical receipt schema for both roles'
function Expect-Rejection($Object,[string]$Field,$Value,[string]$Reason) {
    $saved = $Object.$Field
    $Object.$Field = $Value
    try {
        try { $null = Confirm-DirectReceipts $probes $builds 'Host' '192.0.2.10' '192.0.2.11' 32181 $probes.Host $now }
        catch { Write-Output "PASS rejected $Reason"; return }
        throw "Accepted $Reason"
    } finally { $Object.$Field = $saved }
}
Expect-Rejection $probes.Join 'Scope' 'LOOPBACK_ONLY' 'loopback receipt'
Expect-Rejection $probes.Host 'PeerNonce' ([guid]::NewGuid().ToString('N')) 'cross-run nonce'
Expect-Rejection $probes.Host 'PeerEndpoint' '192.0.2.11:57777' 'wrong Join source port'
Expect-Rejection $probes.Join 'Status' 'FAIL' 'failed probe'
Expect-Rejection $probes.Join 'StartedUtc' ($now.AddDays(-2).ToString('O')) 'stale exchange'
Expect-Rejection $probes.Host 'InterfaceDescription' 'Ethernet' 'non-VPN adapter'
Expect-Rejection $builds.Join 'MachineId' $probes.Host.MachineId 'wrong build machine'
Expect-Rejection $builds.Join 'StageHash' ('A' * 64) 'different full stage'
Expect-Rejection $builds.Host 'PluginHash' ('A' * 64) 'different plugin'
Expect-Rejection $builds.Host 'GameRoot' 'D:\example\game' 'non-deployment build root'
