param([Parameter(Mandatory)][string]$Index,[Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference='Stop'
$capture=Get-Content $Index -Raw -Encoding UTF8|ConvertFrom-Json
$results=Split-Path $Index
$timeline=foreach($role in 'Host','Join'){
    foreach($phase in 'Before','Invited','Volunteer','Trial','Attached','Armed','Finished','After','PreSave','Saved','Post'){
        $tag=$capture.$phase
        $path="$results/npc99-$tag-$role/readback.json"
        if(!(Test-Path $path)){continue}
        $state=Get-Content $path -Encoding UTF8 -Raw|ConvertFrom-Json
        if($state.Role -cne $role -or $state.Candidate -cne $capture.Core -or
            ($phase -ne 'Post' -and $state.PID -ne $capture.($role+'PID'))){throw "Unbound graph observation $tag/$role"}
        $graphs=$state.Personal.GraphEntries
        if(!$graphs -or $graphs.Count -ne $state.Personal.GraphRows){throw "Incomplete graph observation $tag/$role"}
        $rows=@(foreach($raw in $graphs){
            $entry=$raw|ConvertFrom-Json
            if($entry[1] -cin 'B1000-2','R20063-1'){$raw}
        })
        [ordered]@{Role=$role;Phase=$phase;Stage=$tag;PID=$state.PID;Map=$state.Native.Map;Roaming=$state.Native.Roaming;Rows=$rows}
    }
}
$timeline|ConvertTo-Json -Depth 5|Set-Content $OutputFile -Encoding UTF8
