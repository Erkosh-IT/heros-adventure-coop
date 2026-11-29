param(
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Before,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$After,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Repeat,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$Reload,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$FreshSlot,
    [Parameter(Mandatory)][ValidatePattern('^\d{3}$')][string]$CollectedSlot
)
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke'){throw 'Disposable single-game controller only'}
$r='C:\HeroResults'
function GameLog($tag){[IO.File]::ReadAllText("$r/$tag-Host-LogOutput.log")}
function LastNativeState($tag){
    $log=GameLog $tag
    $samples=[regex]::Matches($log,'SHRINE QA state utc=(?<utc>\S+) pid=(?<pid>\d+) frame=(?<frame>\d+) map=1301 grid=\([^)]+\) item=23204 count=(?<count>\d+) story=False control=True building=11 name=xianglu1_2_2 exact=True picked=(?<picked>True|False)')
    if(!$samples.Count){throw "No independent eligible native read at $tag"}
    $m=$samples[$samples.Count-1]
    [pscustomobject]@{Tag=$tag;Process=[int]$m.Groups['pid'].Value;Frame=[int]$m.Groups['frame'].Value;Utc=$m.Groups['utc'].Value;
        Count=[int]$m.Groups['count'].Value;Picked=($m.Groups['picked'].Value -ceq 'True')}
}
function CheckSlot($tag){
    $dir="$r/shrine-slot-$tag"
    $m=Get-Content "$dir/manifest.json" -Raw|ConvertFrom-Json
    if($m.Scope -cne 'offline single-game TheLastGame QA manual Save0' -or $m.Profile -cne 'C:\Users\HeroHost'){throw "Invalid slot source $tag"}
    . "$PSScriptRoot/SlotFiles.ps1"
    $files=@(GetSlotMembers "$dir/Save0")
    if($m.Members.Count -ne $files.Count){throw "Slot member count mismatch $tag"}
    foreach($f in $files){
        $row=@($m.Members|Where-Object File -ceq $f.Name)
        if($row.Count -ne 1 -or $row[0].SHA256 -cne (Get-FileHash $f.FullName).Hash){throw "Slot integrity mismatch $tag"}
    }
    [pscustomobject]@{Tag=$tag;Members=$files.Count;ManifestSHA256=(Get-FileHash "$dir/manifest.json").Hash;Attempt=$m.Attempt}
}
try {
    $initial=LastNativeState $Before; $taken=LastNativeState $After
    $again=LastNativeState $Repeat; $saved=LastNativeState $Reload
    if($initial.Count -ne 0 -or $initial.Picked -or $taken.Count -ne 2 -or !$taken.Picked -or $again.Count -ne 2 -or !$again.Picked -or
        $saved.Count -ne 2 -or !$saved.Picked -or $initial.Process -ne $taken.Process -or $taken.Process -ne $again.Process -or
        $saved.Process -eq $again.Process -or $again.Frame -le $taken.Frame){throw 'Native state transitions or process isolation mismatch'}
    $log=GameLog $Repeat
    $pre=[regex]::Matches($log,'SHRINE QA before-mark pid=(\d+) frame=(\d+) map=1301 building=11 item=23204 count=2 picked=False')
    $post=[regex]::Matches($log,'SHRINE QA after-mark pid=(\d+) frame=(\d+) map=1301 building=11 item=23204 count=2 picked=True')
    if($pre.Count -ne 1 -or $post.Count -ne 1 -or $post[0].Groups[2].Value -ne $pre[0].Groups[2].Value -or
       $taken.Process -ne [int]$pre[0].Groups[1].Value -or $taken.Process -ne [int]$post[0].Groups[1].Value){throw 'Expected exactly one original native custody change'}
    if(@(Get-Content "C:\HeroCommands\$Repeat.txt"|Where-Object {$_ -match '^Host click \d+ \d+$'}).Count -lt 2){throw 'Expected two repeated UI clicks'}
    $fresh=CheckSlot $FreshSlot; $collected=CheckSlot $CollectedSlot
    if($fresh.ManifestSHA256 -ceq $collected.ManifestSHA256 -or $collected.Attempt -le $fresh.Attempt){throw 'Missing distinct save captures'}
    $result=[ordered]@{Status='PASS';Collection='native ordinary single-player pickup';Map=1301;Building=11;Item=23204;
        Initial=$initial;Collected=$taken;AfterRepeat=$again;AfterReload=$saved;NativeMarkFrame=[int]$pre[0].Groups[2].Value;
        UntouchedSlot=$fresh;CollectedSlot=$collected;VerifiedUtc=[DateTime]::UtcNow.ToString('o')}
    $result|ConvertTo-Json -Depth 5|Set-Content "$r/single-verdict.json" -Encoding UTF8
} catch {
    [pscustomobject]@{Status='UNVERIFIED';Error=$_.Exception.Message}|ConvertTo-Json|Set-Content "$r/single-verdict.json" -Encoding UTF8
    throw
}
