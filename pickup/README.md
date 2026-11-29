# Shared Revival Pills on TheLastGame/GSE

This experimental 0.9.0 build shares the hidden reward in the Dilapidated Temple. The target is map 1301, building SaveID 11 at (2,2). Each client reads its own native party inventory. The stock reward is two units of item 23204, localized as “Revival pill.” [Authored data](research/README.md) · [Native callback and side effects](research/native.md)

The tested binary and the native readbacks from both initiating roles are archived together. [Tested DLL](../build/pickup-0.9.0-2bf42e63/HerosAdventureCoop.Diagnostics.dll) · [Results and screenshots](../build/pickup-0.9.0-2bf42e63/RESULTS.md)

Both games must enable `[SharedPickup] Enabled = true`, choose Host or Join and use the same private 32-hex-digit campaign token. Retain the token and both profiles across restarts. The existing movement connection negotiates a capability specific to this stove. A peer must be connected on the same map before the Host considers either claim. Each client's native character must actually search the stove to claim its contents. With shared pickup enabled, a disconnected player cannot take it locally. [Configuration and defaults](DiagnosticPlugin.cs) · [UDP extension](net/PickupChannel.cs)

Host records the first eligible request and reserves the stove. The winner invokes the game's own search action. Host commits once the winner has read back a two-pill increase and the native collected flag. The other client then calls the game's map-only marking method and verifies its own bag count stayed unchanged. The map object and both inventories remain owned by their respective game instances. [Game integration](SharedPickup.cs) · [Native adapter](ShrineNative.cs)

Each role has a transaction journal beneath its own `BepInEx/coop-pickup` folder. The journal uses the campaign token's digest to associate a pair of profiles. A normal game save is still needed to persist the native bag. Loading an older winner save, or losing power between the bag write and its receipt, can leave the campaign waiting for consistent evidence. Automatic recovery withholds a second award in that case. Keep independent test campaigns on separate tokens and disposable slots. [Journal and recovery](PickupJournal.cs)

## Reproduce the Sandbox trial

Run the build and preparation commands from the repository root. Preparation verifies the 436-file runtime manifest, both archived release pins, the two staged DLLs, and the 16 native save members for each role. It creates a fresh offline Sandbox description and work directories. The original game and personal profiles are outside its writable mappings.

```powershell
$m = (Resolve-Path local/heros-adventure/mod).Path
powershell -NoProfile -ExecutionPolicy Bypass -File "$m/pickup/Build.ps1"
$observer = '66DBC999F5E5485C1EF6D9DA3037B577B58687F70EF51A5F2CC52A88E6F47765'
$pin = '2BF42E633DEF617D29C1314C90092637CACA81F02AC5A9088458524A0A40EB64'
if ((Get-FileHash "$m/pickup/bin/HerosAdventureCoop.Diagnostics.dll").Hash -ne $pin) {
    throw 'The local compilation differs from the tested DLL'
}
$argsForRun = @{
    Checkpoint = "$m/build/thelastgame-dual-62216cf9ff/results/shrine-slot-013"
    UntouchedEvidenceTag = '015'
    PluginFile = "$m/pickup/bin/HerosAdventureCoop.Diagnostics.dll"
    PluginSHA256 = $pin
    ObserverSHA256 = $observer
}
$run = & "$m/pickup/qa/Prepare-PickupDual.ps1" -Case HostFirst @argsForRun
Get-Content "$run/pickup-dual-preflight.json"
Get-Content "$run/Dual.wsb"
```

Open the generated `Dual.wsb` in Windows Sandbox. Each process runs under a separate guest account. The harness restores independent copies of the untouched manual slot. Load that slot in both games. Capture the two pre-click logs while both players can roam, search the stove in the initiating game, and capture both logs again. The observer records the stove's screen coordinates after camera movement. Use each client's current coordinates for repeat clicks. Prepare a fresh run with `-Case JoinFirst` to reverse the roles. Its guest-only loopback relay records the first dropped packet and forwarded retry at four points in the transaction. [Preparation](qa/Prepare-PickupDual.ps1) · [Loss relay](qa/Relay-PickupLoss.ps1)

Run `qa/Verify-DualPickup.ps1 -Run $run -Before <capture tag> -After <capture tag>` against a pair of complete evidence captures. This checks both process identities, the Host's reservation and commit, each party's observed inventory, and the exact native mark boundary. The single-player checkpoint has a separate verifier and uses only the read-only observer. [Two-process verifier](qa/Verify-DualPickup.ps1) · [Single-player verdict](../build/thelastgame-dual-62216cf9ff/results/single-verdict.json)
