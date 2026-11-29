# Native game plus one simulated peer on the main laptop

Use only the Ryzen laptop. The game runs as Host at **127.0.0.1:32181**. The simulator uses the 0.7.0 Join transport and a loopback socket that can retain and replay the previous movement report. Both run under the dedicated local standard account. This test needs no VPN, second machine, downloads or shared credentials.

## 1. Build and test before launching

Open 64-bit Windows PowerShell on the main laptop. Start a session with `powershell.exe -NoProfile -ExecutionPolicy RemoteSigned` if needed. From your workspace:

~~~powershell
Set-Location "$env:USERPROFILE\Desktop\coop-anything-main"
$mod = (Resolve-Path 'local\heros-adventure\mod').Path
& "$mod\direct\Deploy-TestCopy.ps1" -Action CheckSource
dotnet build "$mod\simulator\Simulator.csproj" -c Release --configfile "$mod\mock\NuGet.Config"
if ($LASTEXITCODE -ne 0) { throw 'Simulator build failed' }
powershell -NoProfile -ExecutionPolicy RemoteSigned -File "$mod\simulator-tests\run.ps1" -SimulatorPath "$mod\simulator\bin\Release\net10.0\Simulator.dll"
if ($LASTEXITCODE -ne 0) { throw 'Simulator regression failed' }
& "$mod\loopback\Set-LoopbackFirewall.ps1" -Action Plan | Format-List
~~~

The expected test result is **8/8**. This test starts the simulator as a separate process and hosts its peer with the networking class from the **archived plugin DLL** under .NET. It exercises the wire protocol without loading Unity. Close this test before starting Wulin; both use port 32181.

## 2. Stage the game and simulator on the main laptop

Use an elevated administrator PowerShell **only for setup, policy and rollback**. Keep Defender and UAC enabled. If the previous direct-Windows procedure has already staged a healthy copy, reuse it. Otherwise create the dedicated account; use a fresh local profile without personal accounts or saves.

~~~powershell
$ErrorActionPreference = 'Stop'
$workspace = Read-Host 'Absolute path of coop-anything-main on the main laptop'
$mod = (Resolve-Path (Join-Path $workspace 'local\heros-adventure\mod')).Path
if (!(Get-LocalUser -Name HeroCoopPlayer -ErrorAction SilentlyContinue)) {
    $p = New-LocalUser -Name HeroCoopPlayer -Password (Read-Host 'Local test account password' -AsSecureString)
    $users = Get-LocalGroup -SID 'S-1-5-32-545'
    if ($p.SID.Value -notin @(Get-LocalGroupMember -Group $users | ForEach-Object { $_.SID.Value })) {
        Add-LocalGroupMember -Group $users -Member $p
    }
}
& "$mod\direct\Deploy-TestCopy.ps1" -Action Preflight
if (!(Test-Path -LiteralPath C:\HeroCoop070)) { & "$mod\direct\Deploy-TestCopy.ps1" -Action Stage }
& "$mod\loopback\Install-LoopbackTools.ps1"
~~~

Preflight should show the test account SID, the pinned plugin and enabled protections. Staging reads the reviewed loader/game tree, verifies the installed copy and gives the test account its own writable logs, generated files and config. Sign in to the local desktop as `.\HeroCoopPlayer` once to initialize its profile. Leave the game closed. Switch back to the administrator.

## 3. Restrict the machine to loopback

Keep both Wi-Fi and wired Internet disconnected for the entire game run. Unplug Ethernet and USB tethering, disconnect other uplinks and take Radmin VPN offline. Use a local console so disconnecting cannot lock you out. The inspection command lists adapters, addresses and routes and reports anything that prevents this test. It is read-only. Resolve active uplinks before launch and retain enough information to restore any adapter you deliberately disabled.

Elevated Windows PowerShell:

~~~powershell
Set-Location C:\HeroCoop070\loopback-tools
.\Set-LoopbackFirewall.ps1 -Action Plan | Format-List
.\Start-LoopbackGame.ps1 -Action InspectNetwork
~~~

If a named Radmin or Wi-Fi adapter stays Up after you disconnect it, the administrator can temporarily disable **that specific adapter** from the local desktop. Use the exact name the inspection reported. Record its name for rollback and repeat InspectNetwork. For example, if it reports an active adapter named `Radmin VPN`:

~~~powershell
Get-NetAdapter -Name 'Radmin VPN' | Format-Table Name,Status
Disable-NetAdapter -Name 'Radmin VPN' -Confirm
.\Start-LoopbackGame.ps1 -Action InspectNetwork
~~~

After reviewing the plan, run these commands yourself. Four Windows Firewall block rules cover inbound/outbound traffic for the staged game and crash handler. The game’s external-address blocks cover every IPv4 destination except 127.0.0.1, and all IPv6. No global default or Radmin service setting is changed. Disconnecting the machine also covers traffic a shared OS service might otherwise send on the game's behalf.

~~~powershell
.\Set-LoopbackFirewall.ps1 -Action Apply
.\Set-LoopbackFirewall.ps1 -Action Verify
.\Start-LoopbackGame.ps1 -Action Authorize
~~~

Authorization checks the pinned installation, Defender, UAC and effective firewall policy. If an inspection or rule check fails, keep Wulin closed and inspect the failure. For partial firewall setup use `-Action Rollback` while the game is closed. Keep the adapters offline until the game has exited.

## 4. Launch two programs in the standard test account

Switch to the **HeroCoopPlayer desktop**. Use two ordinary 64-bit Windows PowerShell windows there. In window 1:

~~~powershell
Set-Location C:\HeroCoop070\loopback-tools
.\Start-LoopbackGame.ps1 -Action Check
.\Start-LoopbackGame.ps1 -Action Launch
~~~

Launch explicitly within 15 minutes of Authorize. The launcher generates a fresh token in the private plugin config, sets Host/127.0.0.1/32181 and sets `RemoteVisual.Enabled=false`. Network mode supplies the marker. Leave the window open until Wulin exits. Use a fresh test game in the dedicated profile.

In window 2, after the game starts:

~~~powershell
Set-Location C:\HeroCoop070\loopback-tools
& "$env:ProgramFiles\dotnet\dotnet.exe" .\Simulator.dll
~~~

The simulator reads the active Host config. The token never needs to be copied into a command. In the simulator console, enter the following **one at a time** during normal roaming. The opening area in the verified offline run used map 5006 near (17,13,0). Substitute two nearby on-screen cells on your map if necessary.

~~~text
hold 5006 14 13 0
status
~~~

Wait for a current `HOST grid=5006,...` and a visible cyan diamond. A session can connect while the host grid is unavailable during loading or on a different map. When working with two windows, return focus to Wulin after sending each command and allow a few seconds for roaming updates.

| Test | Actions and expected observation |
|---|---|
| Remote moves, native holds | Keep the native player and camera still. With the simulator held at (14,13,0), capture frame A. Enter `grid 16 13 0`, refocus Wulin, and capture B. The diamond should move across the scenery while the native character stays still. |
| Stale packet | With B still held, enter `stale`. Expect an older sequence and A's coordinates; new reports pause for 500 ms. The diamond should stay at B. The independent integration test also checks the host’s accepted position during this interval. |
| Native moves, remote holds | Leave the simulator at B. Walk in Wulin. The simulator should report the changing **host** grid; the diamond should stay on its own **world tile**. A scrolling camera can move that tile on screen. |
| Continuous remote movement | Enter `path` and refocus Wulin to see a four-cell square. Enter `hold` to stop on the current cell. |
| Map mismatch | Enter `map 1000` while the game stays on 5006. The diamond should disappear. Enter `hold 5006 16 13 0` to restore it. Use any *different* positive ID if the game is actually on 1000. |
| Disconnect and reconnect | Enter `disconnect`, refocus the game and wait at least four seconds. The marker should disappear. While disconnected choose a different location with `grid 15 13 0`, then enter `reconnect`. Only the current location should reappear. |

### Verify pixels and grid logs

For frames A and B use **Alt+Print Screen** with Wulin active, paste each into Paint and save as full-size PNG in `C:\HeroCoop070\logs` with names `A.png` and `B.png`. Keep the same window location, size and camera view; do not crop differently, resize, or move between the two captures. If your keyboard intercepts that shortcut, use Snipping Tool's window capture on the same Wulin window. Use the game window only. Both frames must show normal roaming. Capture them in the order of the two held positions above.

In a third ordinary PowerShell window as HeroCoopPlayer:

~~~powershell
Set-Location C:\HeroCoop070\loopback-tools
.\Measure-RemoteDiamond.ps1 -FirstPng C:\HeroCoop070\logs\A.png -SecondPng C:\HeroCoop070\logs\B.png -Map 5006 -FirstGrid '14,13,0' -SecondGrid '16,13,0'
Select-String -LiteralPath C:\HeroCoop070\game\BepInEx\LogOutput.log -Pattern 'NETWORK READY|NETWORK REMOTE|VISUAL CLEANED|VISUAL DISABLED'
~~~

The verifier requires adjacent remote changes with the same logged native grid, different remote world positions, and a recognizable four-edge cyan diamond in both images with different centers. It compares textured scenery outside the diamond to reject a camera pan. It relies on the operator associating each screenshot with its held position. Record the map, grid, cleanup and reconnect results separately. A completed run provides evidence for a simulated peer driving the renderer; combat, shared story and two independently running games require separate tests.

## 5. Exit and roll back

Type `quit` in the simulator, close Wulin normally, and wait for window 1 to report the exit. Preserve A.png, B.png and a copy of `C:\HeroCoop070\game\BepInEx\LogOutput.log` in the test logs before restarting. In the administrator console:

~~~powershell
Set-Location C:\HeroCoop070\loopback-tools
.\Set-LoopbackFirewall.ps1 -Action Rollback
~~~

Restore only the network connections you disconnected after confirming Wulin and its crash handler are closed. For example, if you disabled the adapter named `Radmin VPN`, run `Enable-NetAdapter -Name 'Radmin VPN' -Confirm`. Keep the staged copy for another run. To retire it, use `C:\HeroCoop070\tools\Deploy-TestCopy.ps1 -Action Retire` from the administrator console. The previous baseline, archived plugin and original saves stay separate.
