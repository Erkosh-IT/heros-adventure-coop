param([Parameter(Mandatory)][string]$Run,[switch]$Register)
$ErrorActionPreference='Stop'
$build=(Resolve-Path "$PSScriptRoot/../../build").Path
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne $build -or (Split-Path $r -Leaf) -cnotmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Expected private QA run'}
$index="$build/replay97-last-native-seed.json"
if($Register){$src=$r}
else{
    if(!(Test-Path $index)){return}
    $pointer=Get-Content $index -Raw|ConvertFrom-Json
    if($pointer.Run -cnotmatch '^thelastgame-dual-[a-f0-9]{10}$'){throw 'Unexpected cached seed path'}
    $src=Join-Path $build $pointer.Run
    if((Test-Path "$r/results/events.txt") -or (Test-Path "$r/funding-seed.json")){throw 'Fresh unlaunched lab required'}
}
$d="$src/results"
$seed="$d/predeposit-seed"
$manifest="$seed/manifest.json"
if($Register -and !(Test-Path $manifest)){return}
$digest=(Get-FileHash $manifest).Hash
if(!$Register -and $digest -cne $pointer.Manifest){throw 'Cached native seed manifest changed'}
$m=Get-Content $manifest -Raw|ConvertFrom-Json
$base=Get-Content "$r/control/test-slots/manifest.json" -Raw|ConvertFrom-Json
$tag=$m.LoadTag
if($m.Scope -cne $base.Scope -or $m.SteamDLL -cne $base.SteamDLL -or $tag -cnotmatch '^\d{3}$' -or $m.Members.Count -ne 32 -or
    $m.Candidate -cne '1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A'){throw 'Unqualified pre-deposit seed'}
foreach($role in 'Host','Join'){
    $rows=@($m.Members|Where-Object Role -ceq $role)
    $allowed=@($base.Members|Where-Object Role -ceq $role)
    $saved=Get-Content "$d/qa-$tag-$role/slot.json" -Raw|ConvertFrom-Json
    $proc=Get-Content "$d/qa-$tag-$role/build.json" -Raw|ConvertFrom-Json
    $count=if($role -ceq 'Host'){2}else{0}
    $line=(Select-String -LiteralPath "$d/$tag-$role-LogOutput.log" -Pattern "COLLECTIBLE QA state .* pid=$($proc.PID) .*map=1301 "|Select-Object -Last 1).Line
    if($proc.CandidateSHA256 -cne $m.Candidate -or $proc.Role -cne $role -or $line -cnotmatch "item=23204 count=$count .*pills=$count " -or
        $rows.Count -ne 16 -or (Compare-Object $rows $allowed -Property File) -or (Compare-Object $saved $rows -Property File,Bytes,SHA256)){throw "Seed disagrees with native $role evidence"}
    foreach($row in $rows){
        if($row.File -cnotmatch '^SaveObject[A-Za-z0-9]+\.save$'){throw 'Invalid save member path'}
        $file=Get-Item -LiteralPath "$seed/$role/Save0/$($row.File)"
        if($file.Length -ne $row.Bytes -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or (Get-FileHash $file.FullName).Hash -cne $row.SHA256){throw 'Cached save member differs'}
    }
}
$record=@{Run=(Split-Path $src -Leaf);Manifest=$digest;LoadTag=$tag;HostPills=2;JoinPills=0}
if($Register){$record|ConvertTo-Json|Set-Content $index;return}
# Only write the generated private seed tree, whose original 32 filenames were checked above.
Copy-Item -LiteralPath "$r/control/test-slots" -Destination "$r/zero-pill-native-seed" -Recurse
foreach($row in $m.Members){
    $tail="$($row.Role)/Save0/$($row.File)"
    Copy-Item -LiteralPath "$seed/$tail" -Destination "$r/control/test-slots/$tail" -Force
    if((Get-FileHash "$r/control/test-slots/$tail").Hash -cne $row.SHA256){throw 'Staged seed mismatch'}
}
Copy-Item -LiteralPath $manifest -Destination "$r/control/test-slots/manifest.json" -Force
$record|ConvertTo-Json|Set-Content "$r/funding-seed.json"
