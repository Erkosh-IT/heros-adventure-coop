param([Parameter(Mandatory)][string]$Run)
$ErrorActionPreference='Stop'
$mod=(Resolve-Path "$PSScriptRoot/../..").Path
$r=(Resolve-Path $Run).Path
if((Split-Path $r) -cne "$mod\build" -or
   (Get-Content "$r/control/recovery-lab.json" -Raw|ConvertFrom-Json).Scope -cne 'TheLastGame GSE 0.9.3 disposable personal loot'){
    throw 'Expected a staged personal-loot lab'
}
$dest="$r/control/forest"
$backup="$r/unused-forest-entrance"
if(Test-Path $backup){throw 'Forest approach already staged'}
$previous="$mod/build/thelastgame-dual-c4959f85f9/results"
$source="$previous/approach-052-Join"
$manifest=Get-Content "$source/manifest.json" -Raw|ConvertFrom-Json
$digest=(Get-Content "$previous/053-B-bush-approach.json" -Raw|ConvertFrom-Json).Digest
if($digest -cne '045B5F1B39A405BB71BDA28F834DA4EB894E465AB41CB913D239C7C8EF9371FE'){throw 'Unexpected archived slot identity'}
$rows=foreach($file in $manifest|Sort-Object File){
    if($file.File -cnotmatch '^SaveObject[A-Za-z]+\.save$' -or
       (Get-FileHash "$source/Save0/$($file.File)").Hash -cne $file.SHA256){throw 'Archived native slot differs'}
    "$($file.File) $($file.SHA256)"
}
$sha=[Security.Cryptography.SHA256]::Create()
try{$actual=[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($rows -join "`n")))).Replace('-','')}finally{$sha.Dispose()}
if($rows.Count -ne 16 -or $actual -cne $digest){throw 'Incomplete native approach slot'}
$staged=[IO.Directory]::CreateDirectory("$r/forest-approach").FullName
$newManifest=Get-Content "$dest/manifest.json" -Raw|ConvertFrom-Json
$newManifest.Members=@(foreach($role in 'Host','Join'){
    $side=[IO.Directory]::CreateDirectory("$staged/$role").FullName
    Copy-Item "$source/Save0" "$side/Save0" -Recurse
    foreach($f in $manifest){
        if((Get-FileHash "$side/Save0/$($f.File)").Hash -cne $f.SHA256){throw 'Staged file differs'}
        [pscustomobject]@{Role=$role;File=$f.File;Bytes=$f.Bytes;SHA256=$f.SHA256}
    }
})
$newManifest.Utc=[datetime]::UtcNow.ToString('o')
$newManifest|ConvertTo-Json -Depth 4|Set-Content "$staged/manifest.json" -Encoding UTF8
$forestTarget="$r/control/personal-forest"
if(Test-Path $forestTarget){throw 'Personal approach already staged'}
Copy-Item -LiteralPath $staged -Destination $forestTarget -Recurse
$selector=(Resolve-Path "$r/control/Select-Seed.ps1").Path
$code=[IO.File]::ReadAllText($selector)
$search='if($Seed -eq ''forest''){''forest''}'
if(!$code.Contains($search)){throw 'Unexpected seed selector'}
Copy-Item -LiteralPath $selector -Destination "$r/Select-Seed-before-personal.ps1"
[IO.File]::WriteAllText($selector,$code.Replace($search,'if($Seed -eq ''forest''){''personal-forest''}'))
Write-Output "Staged role-separated forest checkpoint $digest"