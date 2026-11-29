# 0.7.0 two-laptop validation

The primary build is TheLastGame / GSE. Two real Wulin processes with Co-op 0.7.0 passed bidirectional remote-marker, map mismatch, disconnect, stale-packet and reconnect tests on guest loopback inside one offline Windows Sandbox. Use the [two-client Sandbox procedure](dual/README.md) and [recorded test results](build/thelastgame-dual-dd55a43595/RESULTS.md). The native simulator and two-laptop procedures are historical. The family laptop is outside this workflow.

The [0.8.0 remote-character test](build/thelastgame-dual-7dcf64e941/RESULTS.md) uses the same v2 transport inside the offline guest. The [character staging procedure](character/README.md) prepares that release.

The tested 0.6.0 DLL, source and runtime captures are in
`build/baseline-0.6.0-verified/`. The standalone v1 fixture and the v2 remote
observation endpoints use different messages. Run matching 0.7.0 plugins at both ends.

## Local build and regression

From the repository root in Windows PowerShell:

~~~powershell
$mod = 'local/heros-adventure/mod'
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/build-diagnostics.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/smoke/Test-VisualInterop.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/mock/run-two-process.ps1"
powershell -NoProfile -ExecutionPolicy Bypass -File "$mod/network-tests/run.ps1"
~~~

## Offline game regression

The archived 0.7.0 run is `build/smoke-d45550808a7f4405a2847b235e24a8f1`. Its
`results/offline-smoke.json` records the pinned DLL and both verified real screenshots.
To repeat, from the repo root in Windows PowerShell:

~~~powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
$mod = (Resolve-Path 'local/heros-adventure/mod').Path
$runFile = & "$mod/smoke/Prepare-Sandbox.ps1" -Visual
Start-Process -FilePath $runFile
# After walking at least seven seconds, clicking the visible diamond, and status.txt appearing:
$run = Split-Path $runFile
& "$mod/vm/Confirm-Smoke070.ps1" -RunDirectory $run |
    ConvertTo-Json | Set-Content "$run/results/offline-smoke.json" -Encoding UTF8
~~~

## Two disposable guests

The small VM kit contains the guest tools, verified plugin, game hash pins and
`local/heros-adventure/mod/offline-smoke.json`. Extract the same kit to a new
directory on each physical laptop. Run host commands from its extraction root.
The private game stage, Windows ISO, VPN installer, saves and credentials are
excluded. In the full workspace the finished smoke receipt is under the run
directory listed above. The kit can be rebuilt there with `vm/New-VMKit.ps1
-SmokeRunDirectory <run folder>`.

For compatibility checks the zip alone is sufficient. Before StageGame, each
laptop needs the identical approved `local/heros-adventure/test-install` tree
beside `mod`. If transporting your private reviewed stage between your own
laptops, run CheckStage on the source first. Transfer only its selected items.
For example, after setting `$to` to a fresh destination named `test-install` on
your private removable disk, run the following in the full source workspace.
On the second laptop copy that directory into the extracted kit's
`local/heros-adventure` directory and run CheckStage there too. Disconnect the
removable media before launching the VM. No host drive is mounted in a guest.

~~~powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
$source = (Resolve-Path '.\local\heros-adventure\test-install').Path
& '.\local\heros-adventure\mod\vm\New-TestVM.ps1' -Action CheckStage
$to = Read-Host 'Fresh absolute test-install directory on your private transfer disk'
if (Test-Path -LiteralPath $to) { throw 'Use a fresh destination' }
$null = New-Item -ItemType Directory -Path $to
foreach ($item in 'BepInEx','dotnet','Dlc1','Dlc3','Wulin_Data','Wulin.exe','baselib.dll','GameAssembly.dll',
    'UnityCrashHandler64.exe','UnityPlayer.dll','doorstop_config.ini','winhttp.dll','.doorstop_version') {
    Copy-Item -LiteralPath (Join-Path $source $item) -Destination $to -Recurse -Force
}
~~~

Follow [Hyper-V provisioning, media and checkpoint commands](vm/HYPERV.md) on
**both** laptops. Each guest gets its own Windows installation, Radmin service
and Radmin overlay address. VMConnect Basic Session and PowerShell Direct move
only selected files. Run the game as the local standard user in the guest.
The physical machines' VPN addresses are irrelevant to these commands.

Run the following in elevated **64-bit Windows PowerShell inside each guest**.
Use Host on laptop A and Join on laptop B. Read the two overlay addresses from
the Radmin applications inside the guests. `Find-NetRoute` and the probe validate
that Windows selects that guest's Radmin adapter and source IPv4 for its peer.
If Radmin fails to connect through the VM NAT or the restricted policy, stop
here and retain diagnostics for review.

~~~powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
Set-Location C:\HeroLab\tools
$role = Read-Host 'Host on laptop A, Join on B'
Get-NetAdapter | Format-Table Name,InterfaceDescription,Status,ifIndex
Get-NetIPAddress -AddressFamily IPv4 | Format-Table InterfaceAlias,IPAddress
$vpn = Read-Host 'Guest Radmin adapter alias'
$uplink = Read-Host 'Guest Hyper-V Ethernet adapter alias'
$me = Read-Host 'This guest Radmin IPv4'
$peer = Read-Host 'Other guest Radmin IPv4'
$fw = @{Role=$role; VpnIPv4=$me; PeerIPv4=$peer; VpnAlias=$vpn; UplinkAlias=$uplink}
$ev = 'C:\HeroLab\evidence'
.\Test-GuestBuild.ps1 -Role $role | ConvertTo-Json -Depth 4 |
    Set-Content "$ev/$role-build.json" -Encoding UTF8
.\Set-GuestFirewall.ps1 @fw                   # review plan
.\Set-GuestFirewall.ps1 @fw -Apply            # checkpoint must already exist
.\Set-GuestFirewall.ps1 @fw -VerifyOnly
~~~

Start the next command on Host, then within 40 seconds on Join. Keep the game
closed. A fresh output filename is required on retries; archive any earlier
receipt under a different name first. The evidence directory belongs to the guest.

~~~powershell
.\Test-Peer.ps1 -Role $role -LocalIPv4 $me -PeerIPv4 $peer -Port 32181 -TimeoutSeconds 40 -EvidencePath "$ev/$role-probe.json"
~~~

Both receipts must say `HYPERV_GUEST` and `PASS`. The host listens on 32181
and replies to the guest's ephemeral port. Join sends to the host's port 32181.
For this phase the firewall allows the probe's PowerShell executable on that
specific peer/interface tuple. On **both** guests switch to the game-only rules:

~~~powershell
.\Set-GuestFirewall.ps1 @fw -Apply -GameOnly
.\Set-GuestFirewall.ps1 @fw -VerifyOnly -GameOnly
~~~

All three firewall profiles default to blocking inbound and outbound. Game-only
permits the pinned guest Wulin.exe on the reviewed VPN adapter and peer/port
tuple. The separate uplink rules allow the signed running Radmin service its
own outbound IPv4 TCP/UDP, DHCP if needed, and Windows DNS Client to configured
resolvers on port 53. DNS is a shared service; queries can reach these resolvers.
32181 is the **game** port. Radmin's service allowance has a different scope.
Effective allow rules are audited after application. A policy failure calls for
checkpoint rollback. [Radmin VPN help](https://www.radmin-vpn.com/help/)

## Exchange evidence and start after both sides pass

In elevated Windows PowerShell on each **physical laptop** run:

~~~powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
$mod = (Resolve-Path 'local/heros-adventure/mod').Path
$role = Read-Host 'Host or Join for this laptop'
$out = (New-Item -ItemType Directory "$mod/build/pair-$([guid]::NewGuid().ToString('N'))").FullName
$session = New-PSSession -VMName HeroCoop-Test -Credential (Get-Credential -Message 'Disposable guest administrator')
foreach ($kind in 'probe','build') {
    Copy-Item -FromSession $session -LiteralPath "C:\HeroLab\evidence\$role-$kind.json" -Destination $out
}
~~~

Exchange only the two small role JSON files between the physical laptops using
your chosen transfer method. Put the peer files alongside your own in `$out`.
Place the verified `offline-smoke.json` from the offline run there too. The
launcher compares guest identities, both sets of pins, crossed UDP endpoints
and both nonces. Loopback evidence cannot satisfy this gate. On each host:

~~~powershell
& "$mod/vm/Start-ValidatedGame.ps1" -Role $role -EvidenceDirectory $out -CheckEvidenceOnly
foreach ($name in 'Host-probe','Join-probe','Host-build','Join-build','offline-smoke') {
    Copy-Item -ToSession $session -LiteralPath "$out/$name.json" -Destination "C:\HeroLab\evidence\$name.json" -Force
}
Remove-PSSession $session
~~~

Generate a shared game token with `[guid]::NewGuid().ToString('N')` on a trusted
host; enter it at both guests' masked prompts. In a **non-elevated guest console**
as HeroPlayer, run on Host first, then Join. The firewall read-only audit requests
guest admin credentials; only that check runs elevated.

~~~powershell
Set-ExecutionPolicy -Scope Process Bypass -Force
cd C:\HeroLab\tools
$role = Read-Host 'Host or Join'
$vpn = Read-Host 'Guest Radmin adapter alias'
$uplink = Read-Host 'Guest Hyper-V Ethernet adapter alias'
.\Start-ValidatedGame.ps1 -Role $role -VpnAlias $vpn -UplinkAlias $uplink
~~~

The launcher writes guest-local config with `Network.Mode=Host` or `Join`,
`IPv4=<Host guest's Radmin IPv4>`, `Port=32181`, and the identical session token.
`RemoteVisual.Enabled=false` is correct for both roles. The network code installs
the renderer directly. The separate offline smoke sets `RemoteVisual.Enabled=true`
and `HERO_COOP_VISUAL_SMOKE=1` inside Sandbox. Leave that variable unset in the VMs.

Keep the test on a visible roaming map. Alternate who walks, change one map,
disconnect, and rejoin. Compare both logs' `NETWORK REMOTE` grid coordinates
with the actual characters on the other laptop. If the VM cannot sustain
controllable movement, record its Unity renderer and stop. For rollback,
close Wulin inside both guests and use the powered-off checkpoint restore in
[HYPERV.md](vm/HYPERV.md). This removes the test state without transferring saves.
