param([ValidateSet('Host','Join')][string]$Role,[ValidatePattern('^\d{3}$')][string]$Tag,[switch]$Individual)
$ErrorActionPreference='Stop'
if($PSScriptRoot -cne 'C:\HeroSmoke' -or $env:USERNAME -cne 'WDAGUtilityAccount' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {$_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count}).Count){throw 'Offline guest required'}
$op=Get-Content "$PSScriptRoot/actions98-$Tag.json" -Raw|ConvertFrom-Json
$qa=Get-Content "$PSScriptRoot/qa98.json" -Raw|ConvertFrom-Json
$out="C:\HeroResults"
$dest="$out/stash98-$Tag-$Role"
$be="C:\HeroDual\$Role\BepInEx"
$profile="C:\Users\Hero$Role"
$slot="$profile\AppData\LocalLow\DefaultCompany\Wulin\76561197960287930\Save0"
[void][IO.Directory]::CreateDirectory($dest)
try{
    $a=if($Individual -and $Role -eq 'Host'){$op.PairHost}else{$op.$Role}
    if($a -eq 'parallel'){
        if($Role -cne 'Host'){throw 'Invalid pair controller'}
        $child=Start-Process "$env:windir/System32/WindowsPowerShell/v1.0/powershell.exe" -WindowStyle Hidden -ArgumentList @('-NoProfile','-ExecutionPolicy','Bypass','-File','C:\HeroSmoke\Guest-Action98.ps1','-Tag',$Tag,'-Role','Join') -PassThru
        try{
            $a=$op.PairHost
            & "$env:windir/System32/WindowsPowerShell/v1.0/powershell.exe" -NoProfile -ExecutionPolicy Bypass -File 'C:\HeroSmoke\Guest-Action98.ps1' -Tag $Tag -Role Host -Individual
            if($LASTEXITCODE){throw 'Host parallel observation failed'}
            if(!$child.WaitForExit(265000) -or $child.ExitCode -ne 0){throw 'Join parallel observation failed'}
        }finally{$child.Dispose()}
        return
    }
    if($a -in 'forest','loadforest','temple','search'){
        if($Role -cne 'Join'){throw 'Join required'}
        & "$PSScriptRoot/Guest-Map98.ps1" -Mode $a -Tag $Tag
        return
    }
    if($a -eq 'cut'){
        if($Role -cne 'Join'){throw 'Invalid cut role'}
        $victims=@(Get-Process Wulin|Where-Object Path -ieq 'C:\HeroDual\Join\Wulin.exe')
        if($victims.Count -ne 1){throw 'Missing disposable Join process'}
        $victim=$victims[0];$null=$victim.Handle
        $dir="$profile\AppData\Local\HeroCoopQA98";$nonce=[guid]::NewGuid().ToString('N')
        $mark="$dir/cut98-$($victim.Id).json"
        if(Test-Path $mark){throw 'Existing cut arm'}
        [IO.File]::WriteAllText("$mark.tmp",(@{Candidate=$qa.Candidate;PID=$victim.Id;Expires=[DateTime]::UtcNow.AddMinutes(3).Ticks;Nonce=$nonce}|ConvertTo-Json -Compress))
        [IO.File]::Move("$mark.tmp",$mark)
        try{& "$PSScriptRoot/Send-Action98.ps1" -Role Join -Action withdraw -CandidateHash $qa.Candidate|Out-Null}catch{if(!$victim.WaitForExit(5000)){throw}}
        if(!$victim.WaitForExit(4000) -or !(Test-Path "$dir/$nonce.cut")){throw 'No durable pre-Save0 cut proof'}
        $proof=Get-Content "$dir/$nonce.cut" -Raw|ConvertFrom-Json
        if($proof.Candidate -cne $qa.Candidate -or $proof.NativePills -ne 1 -or $proof.PID -ne $victim.Id -or $proof.Boundary -cne 'DurableApplied'){throw 'Invalid cut proof'}
        $proof|Add-Member -NotePropertyName ExitCode -NotePropertyValue $victim.ExitCode
        $proof|ConvertTo-Json|Set-Content "$dest/cut.json"
        $rows=@(Get-ChildItem $slot -File|Sort-Object Name|ForEach-Object {[pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash}})
        $rows|ConvertTo-Json|Set-Content "$dest/slot.json"
        return
    }
    if($a -eq 'upgrade'){
        if($Role -cne 'Host' -or (Get-Process Wulin -ErrorAction SilentlyContinue)){throw 'Both disposable games must be stopped'}
        $old=$qa.Candidate
        $new=$op.Next
        $dll='HerosAdventureCoop.Diagnostics.dll'
        $src="$PSScriptRoot/repin-$new/$dll"
        if($old -cne $op.Previous -or $new -cnotmatch '^[A-F0-9]{64}$' -or (Get-FileHash $src).Hash -cne $new -or [Reflection.AssemblyName]::GetAssemblyName($src).Version -ne [version]'0.9.8.0'){throw 'Unknown candidate migration'}
        foreach($side in 'Host','Join'){
            $p="C:\HeroDual\$side\BepInEx\plugins\$dll"
            if((Get-FileHash $p).Hash -cne $old){throw 'Unexpected prior installed binary'}
        }
        foreach($side in 'Host','Join'){
            $p="C:\HeroDual\$side\BepInEx\plugins\$dll"
            Copy-Item $src "$p.pending"
            [IO.File]::Replace("$p.pending",$p,"$p.$Tag-$old.previous")
            if((Get-FileHash $p).Hash -cne $new){throw 'Role pin mismatch after change'}
        }
        $cut="$PSScriptRoot/repin-$new/HerosAdventureCoop.QA.StashCut.dll"
        if((Get-FileHash $cut).Hash -ne 'FC7755241B9740381D775D9B895CC675601C64E315EBBA2BCC84A527C81334BA'){throw 'Unexpected cut helper'}
        Copy-Item $cut "C:\HeroDual\Join\BepInEx\plugins\HerosAdventureCoop.QA.StashCut.dll"
        @{Before=$old;After=$new;Stopped=$true}|ConvertTo-Json|Set-Content "$dest/upgrade.json"
        return
    }
    $result=& "$PSScriptRoot/Send-Action98.ps1" -Role $Role -Action $a -CandidateHash $qa.Candidate -TimeoutSeconds 215
    $result|ConvertTo-Json -Depth 6|Set-Content "$dest/readback.json" -Encoding UTF8
    Copy-Item -LiteralPath $result.Screenshot -Destination "$dest/panel.png"
    $bookDir="$be\coop-stash-v098"
    $bookFile="$bookDir\$($result.Campaign).bin"
    if(Test-Path $bookFile){
        $bytes=[IO.File]::ReadAllBytes($bookFile)
        if($bytes.Length -le 32 -or $bytes.Length -gt 1MB){throw 'Unexpected book size'}
        $tok=@(Get-Content "$be/config/local.herosadventure.coop.diagnostics.cfg"|Where-Object {$_ -cmatch '^SessionToken = [A-Fa-f0-9]{32}$'})
        if($tok.Count -ne 1){throw 'Unknown pairing material'}
        $hex=$tok[0].Substring(15)
        [byte[]]$key=@(for($i=0;$i -lt 32;$i+=2){[Convert]::ToByte($hex.Substring($i,2),16)})
        $derive=[Security.Cryptography.HMACSHA256]::new($key)
        try{$authKey=$derive.ComputeHash([Text.Encoding]::UTF8.GetBytes("HAST/098/book/$($result.Campaign)/$(($Role -ceq 'Host').ToString())/$($bookDir.ToUpperInvariant())"))}finally{$derive.Dispose()}
        $mac=[Security.Cryptography.HMACSHA256]::new($authKey)
        try{$actual=$mac.ComputeHash($bytes,32,$bytes.Length-32)}finally{$mac.Dispose()}
        if([Convert]::ToBase64String($actual) -cne [Convert]::ToBase64String($bytes,0,32)){throw 'Invalid durable transaction HMAC'}
        [IO.File]::WriteAllText("$dest/book.json",[Text.Encoding]::UTF8.GetString($bytes,32,$bytes.Length-32))
        [IO.File]::WriteAllBytes("$dest/book.bin",$bytes)
        @{Authenticated=$true;SHA256=(Get-FileHash "$dest/book.bin").Hash}|ConvertTo-Json|Set-Content "$dest/book-check.json"
    }
    $rows=@(Get-ChildItem $slot -File|Sort-Object Name|ForEach-Object {[pscustomobject]@{File=$_.Name;Bytes=$_.Length;SHA256=(Get-FileHash $_.FullName).Hash}})
    $rows|ConvertTo-Json|Set-Content "$dest/slot.json"
}catch{$_|Out-String|Set-Content "$dest/error.txt";throw}
finally{
    $p="$be/LogOutput.log"
    if(Test-Path $p){
        $in=[IO.File]::Open($p,'Open','Read',[IO.FileShare]'ReadWrite,Delete')
        try{$outStream=[IO.File]::Create("$dest/BepInEx.log");try{$in.CopyTo($outStream)}finally{$outStream.Dispose()}}finally{$in.Dispose()}
    }
}
