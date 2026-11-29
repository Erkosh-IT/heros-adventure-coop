param([switch]$ReplaceGenerated)
$ErrorActionPreference='Stop'
if($PSScriptRoot -ne 'C:\HeroSmoke' -or $env:USERNAME -ne 'WDAGUtilityAccount'){throw 'Sandbox only'}
try{
    if(@(Get-Process -Name Wulin -ErrorAction SilentlyContinue|Where-Object Path -eq 'C:\HeroDual\Join\Wulin.exe').Count){throw 'Stop the guest Join first'}
    $hostRoot='C:\Users\HeroHost\AppData\LocalLow\DefaultCompany\Wulin'
    $joinRoot='C:\Users\HeroJoin\AppData\LocalLow\DefaultCompany\Wulin'
    $started=[DateTimeOffset]::Parse((Get-Content 'C:\HeroDual\Host\process-1.json' -Raw|ConvertFrom-Json).StartedUtc).UtcDateTime
    $slots=@(Get-ChildItem -LiteralPath $hostRoot -Directory -Recurse|Where-Object Name -eq 'Save0')
    if($slots.Count -ne 1){throw "Expected exactly one manual Save0 in the test Host profile, found $($slots.Count)"}
    $src=$slots[0].FullName;$rel=$src.Substring($hostRoot.Length+1);$target=Join-Path $joinRoot $rel
    if(Test-Path -LiteralPath $target){
        if(!$ReplaceGenerated){throw 'Join already has that slot'}
        . "$PSScriptRoot\SlotFiles.ps1"
        $old=Get-Content 'C:\HeroResults\qa-saves\manifest.json' -Raw|ConvertFrom-Json
        foreach($f in GetSlotMembers $target){
            $entry=@($old.Members|Where-Object {$_.Role -ceq 'Join' -and $_.File -ceq $f.Name})
            if($entry.Count -ne 1 -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne $entry[0].SHA256){throw 'Existing Join slot differs from verified guest QA checkpoint'}
        }
    }
    $all=@(Get-ChildItem -LiteralPath $src -Recurse -Force)
    if(@($all|Where-Object { $_.Attributes -band [IO.FileAttributes]::ReparsePoint }).Count){throw 'Unexpected link'}
    $files=@($all|Where-Object {!$_.PSIsContainer})
    if($files.Count -lt 2 -or @($files|Where-Object {$_.LastWriteTimeUtc -lt $started -or $_.Extension -eq '.tmp'}).Count -or !$files.Where({$_.Name -eq 'SaveObjectGame.save'})){throw 'Expected completed fresh manual slot'}
    $before=@{};foreach($file in $files){$before[$file.FullName]=(Get-FileHash -LiteralPath $file.FullName).Hash}
    [void][IO.Directory]::CreateDirectory((Split-Path $target))
    $pending=Join-Path (Split-Path $target) 'HeroSandboxSeed.pending'
    if(Test-Path $pending){throw 'Pending slot exists'}
    Copy-Item -LiteralPath $src -Destination $pending -Recurse
    foreach($f in $files){$dst=Join-Path $pending $f.FullName.Substring($src.Length+1);if((Get-FileHash -LiteralPath $dst).Hash -ne $before[$f.FullName] -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne $before[$f.FullName]){throw 'Save changed or copy mismatched'}}
    if(Test-Path -LiteralPath $target){
        $backup="C:\HeroDual\previous-Join-Save0-$([guid]::NewGuid().ToString('N'))"
        [IO.Directory]::Move($target,$backup)
        try{[IO.Directory]::Move($pending,$target)}catch{[IO.Directory]::Move($backup,$target);throw}
    }else{Move-Item -LiteralPath $pending -Destination $target}
    [pscustomobject]@{Source=$src;Target=$target;Files=$files.Count;GameSHA256=(Get-FileHash (Join-Path $target 'SaveObjectGame.save')).Hash;SourceSessionStartUtc=$started.ToString('o');CopiedUtc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content 'C:\HeroResults\seed-Join.json'
}catch{$_|Out-String|Set-Content 'C:\HeroResults\seed-error.txt';exit 1}
