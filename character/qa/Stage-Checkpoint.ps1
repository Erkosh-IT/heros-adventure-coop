param([Parameter(Mandatory)][string]$Checkpoint,[Parameter(Mandatory)][string]$ControlDirectory)
$ErrorActionPreference='Stop'
. "$PSScriptRoot\SlotFiles.ps1"
$checkpointPath=(Resolve-Path -LiteralPath $Checkpoint).Path
$priorRun=Split-Path (Split-Path $checkpointPath)
$build=(Resolve-Path (Join-Path (Split-Path (Split-Path $PSScriptRoot)) 'build')).Path
if((Split-Path $priorRun) -ne $build -or (Split-Path $priorRun -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$' -or (Split-Path $checkpointPath) -ne (Join-Path $priorRun 'results') -or (Split-Path $checkpointPath -Leaf) -notin 'qa-saves','qa-saves-forest'){throw 'Only a prior isolated TheLastGame character run checkpoint can be staged'}
if(!(Test-Path "$priorRun/control/character-release.json") -or (Get-Content "$priorRun/control/character-release.json" -Raw|ConvertFrom-Json).Version -ne '0.8.0.0'){throw 'Missing 0.8.0 source-run pin'}
if((Get-Item -LiteralPath $checkpointPath).Attributes -band [IO.FileAttributes]::ReparsePoint -or (Get-ChildItem $checkpointPath -Force -Recurse -Attributes ReparsePoint)){throw 'Unexpected link in checkpoint'}
$dir=(Resolve-Path -LiteralPath $ControlDirectory).Path
$testRun=Split-Path $dir
if((Split-Path $testRun) -ne $build -or (Split-Path $testRun -Leaf) -notmatch '^thelastgame-dual-[0-9a-f]{10}$' -or (Split-Path $dir -Leaf) -ne 'control' -or !(Test-Path "$dir/character-release.json")){throw 'Only a prepared 0.8.0 control directory can receive a checkpoint'}
$target=Join-Path $dir 'test-slots'
if(Test-Path $target){throw 'Checkpoint already staged'}
$m=Get-Content "$checkpointPath/manifest.json" -Raw|ConvertFrom-Json
$expectedCount=@(GetSlotMembers "$checkpointPath/Host/Save0").Count+@(GetSlotMembers "$checkpointPath/Join/Save0").Count
if($m.Schema -ne 1 -or $m.Scope -ne 'guest-generated TheLastGame QA Save0' -or $m.SteamDLL -ne '42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431' -or $m.Members.Count -ne $expectedCount){throw 'Unexpected checkpoint manifest'}
foreach($role in 'Host','Join'){
    $to=[IO.Directory]::CreateDirectory("$target/$role/Save0")
    foreach($f in GetSlotMembers "$checkpointPath/$role/Save0"){
        $row=@($m.Members|Where-Object {$_.Role -ceq $role -and $_.File -ceq $f.Name})
        if($row.Count -ne 1 -or $row[0].Bytes -ne $f.Length -or (Get-FileHash -LiteralPath $f.FullName).Hash -ne $row[0].SHA256){throw 'Unverified QA checkpoint member'}
        $dest=Join-Path $to.FullName $f.Name;Copy-Item -LiteralPath $f.FullName -Destination $dest
        if((Get-FileHash -LiteralPath $dest).Hash -ne $row[0].SHA256){throw 'Checkpoint staging error'}
    }
}
Copy-Item -LiteralPath "$checkpointPath/manifest.json" -Destination $target
