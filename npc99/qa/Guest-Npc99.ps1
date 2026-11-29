param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[ValidatePattern('^(install|observe|state|fixture|pair|twotravel|restorej|loadj|manual|stashkey|savehouse|loadhouse|(?:enter|save|load)_(?:110[1345678]|20310)|talk_\d{1,6})$')][string]$Action)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline Windows Sandbox required'}
$cfg=Get-Content "$PSScriptRoot/npc99.json" -Raw|ConvertFrom-Json
$dest=[IO.Directory]::CreateDirectory("C:\HeroResults\npc99-$Tag-$Role").FullName
$be="C:\HeroDual\$Role\BepInEx";$profile="C:\Users\Hero$Role";$slot="$profile\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
function Verify($path,$pin){if($pin -cnotmatch '^[0-9A-F]{64}$' -or (Get-FileHash -LiteralPath $path).Hash -cne $pin){throw "Unexpected hash: $path"}}
function Put($src,$target,$expect){Verify $src $expect;if(Test-Path $target){if((Get-FileHash $target).Hash -ceq $expect){return};[IO.File]::Copy($src,"$target.$Tag.tmp");[IO.File]::Replace("$target.$Tag.tmp",$target,"$target.$Tag.prior")}else{[IO.File]::Copy($src,$target)};Verify $target $expect}
try{
  if($Action -ceq 'manual'){& "$PSScriptRoot/Guest-Manual99.ps1" -Role $Role -Tag $Tag;if($LASTEXITCODE){throw 'Stock manual Save0 failed'};return}
  if($Action -ceq 'loadj'){if($Role -cne 'Join'){throw 'Join only'};& "$PSScriptRoot/Guest-LoadTemple99.ps1";return}
  if($Action -ceq 'restorej'){
    if($Role -cne 'Host'){throw 'Host orchestrator required'}
    & "$PSScriptRoot/Guest-Restore99.ps1" -Tag $Tag
    return
  }
  if($Action -in 'pair','twotravel'){
    if($Role -cne 'Host'){throw 'Host orchestrator required'}
    $individual=if($Action -ceq 'twotravel'){'fixture'}else{'observe'}
    $ps="$env:WINDIR/System32/WindowsPowerShell/v1.0/powershell.exe"
    $other=Start-Process $ps -WindowStyle Hidden -PassThru -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File C:\HeroSmoke\Guest-Npc99.ps1 -Role Join -Tag $Tag -Action $individual"
    try{& "$PSScriptRoot/Guest-Npc99.ps1" -Role Host -Tag $Tag -Action $individual
      if(!$other.WaitForExit(225000) -or $other.ExitCode){throw 'Paired observation failed'}
    }finally{$other.Dispose()}
    return
  }
  if($Action -ceq 'install'){
    if($Role -cne 'Host' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Both game processes must be stopped'}
    $snap=@()
    foreach($s in 'Host','Join'){
      $p="C:\HeroDual\$s\BepInEx\plugins";$dll='HerosAdventureCoop.Diagnostics.dll';$old=(Get-FileHash "$p/$dll").Hash
      if($old -cnotin $cfg.Previous,$cfg.Candidate){throw 'Incorrect previous installation'}
      if($old -cne $cfg.Candidate){Put "$PSScriptRoot/npc99/$dll" "$p/$dll" $cfg.Candidate}
      $qa='HerosAdventureCoop.QA.NpcActions.dll';Put "$PSScriptRoot/npc99/$qa" "$p/$qa" $cfg.Observer
      $bot='HerosAdventureCoop.QA.StashActions.dll';Put "$PSScriptRoot/npc99/$bot" "$p/$bot" $cfg.Adapter
      $snap+=@(@{Role=$s;Candidate=(Get-FileHash "$p/$dll").Hash;Observer=(Get-FileHash "$p/$qa").Hash;Adapter=(Get-FileHash "$p/$bot").Hash;Previous=$old})
    }
    $snap|ConvertTo-Json|Set-Content "$dest/install.json"
    return
  }
  Verify "$be/plugins/HerosAdventureCoop.Diagnostics.dll" $cfg.Candidate
  $startup=[datetime]::UtcNow.AddSeconds(40)
  do{
    $process=@(Get-Process Wulin -ErrorAction SilentlyContinue|Where-Object Path -ieq "C:\HeroDual\$Role\Wulin.exe")
    if($process.Count -or [datetime]::UtcNow -ge $startup){break}
    Start-Sleep -Milliseconds 400
  }while($true)
  if($process.Count -ne 1){throw 'A unique Wulin process is required'}
  $proc=$process[0]
  if($Action -ceq 'stashkey'){
    . "$PSScriptRoot/UI.ps1"
    $foregroundBefore=[HeroDualUI]::GetForegroundWindow().ToInt64()
    $null=GameWindow $proc
    $scan=[byte][HeroDualUI]::MapVirtualKey(17,0)
    [HeroDualUI]::keybd_event(17,$scan,0,[UIntPtr]::Zero)
    try{KeyGame $proc 73 180}finally{[HeroDualUI]::keybd_event(17,$scan,2,[UIntPtr]::Zero)}
    Start-Sleep -Milliseconds 700
    @{Role=$Role;Tag=$Tag;Action=$Action;ForegroundBefore=$foregroundBefore;ForegroundAfter=[HeroDualUI]::GetForegroundWindow().ToInt64();TargetWindow=$proc.MainWindowHandle.ToInt64();Delivered=$true}|
      ConvertTo-Json|Set-Content "C:\HeroResults\ui-keyboard-$Role-$Tag.json"
    return
  }
  if($Action -in 'observe','fixture','savehouse','loadhouse' -or $Action -cmatch '^(enter|save|load|talk)_'){
    $root="$profile/AppData/Local/HeroCoopQA99"; $until=[datetime]::UtcNow.AddSeconds(195)
    $log="$be/LogOutput.log"
    while(!(Test-Path $root) -or !(Test-Path $log) -or !(Select-String -LiteralPath $log -Pattern "NPC99 QA READY role=$Role pid=$($proc.Id) pin=$($cfg.Candidate)" -SimpleMatch -Quiet)){if($proc.HasExited -or [datetime]::UtcNow -gt $until){throw 'No ready native observer'};Start-Sleep -Milliseconds 300}
    $nonce=[guid]::NewGuid().ToString('N')
    $tmp="$root/$nonce.tmp"
    [IO.File]::WriteAllText($tmp,"$($cfg.Candidate)/$($proc.Id)/$($until.Ticks)/$nonce/$Action")
    [IO.File]::Move($tmp,"$root/observe-$($proc.Id).request")
    while(!(Test-Path "$root/$nonce.json") -or !(Test-Path "$root/$nonce.png") -or (Get-Item "$root/$nonce.png" -ErrorAction SilentlyContinue).Length -lt 1024){
      if(Test-Path "$root/$nonce.error"){throw (Get-Content "$root/$nonce.error" -Raw)}
      if($proc.HasExited -or [datetime]::UtcNow -gt $until){throw 'Screenshot or native readback absent'};Start-Sleep -Milliseconds 200
    }
    $v=Get-Content "$root/$nonce.json" -Raw|ConvertFrom-Json
    if($v.PID -ne $proc.Id -or $v.Role -cne $Role -or $v.Nonce -cne $nonce -or $v.Candidate -cne $cfg.Candidate){throw 'Observation binding failure'}
    Copy-Item "$root/$nonce.json" "$dest/readback.json";Copy-Item "$root/$nonce.png" "$dest/screen.png"
  }
  $rows=@(Get-ChildItem $slot -File|Sort-Object Name|ForEach-Object {[pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash}})
  if($rows.Count -ne 16){throw 'Incomplete native slot'};$rows|ConvertTo-Json|Set-Content "$dest/slot.json"
}catch{$_|Out-String|Set-Content "$dest/error.txt";throw}
finally{
 $log="$be/LogOutput.log"
 if(Test-Path $log){$inp=[IO.File]::Open($log,'Open','Read',[IO.FileShare]'ReadWrite,Delete');try{$o=[IO.File]::Create("$dest/BepInEx.log");try{$inp.CopyTo($o)}finally{$o.Dispose()}}finally{$inp.Dispose()}}
}
