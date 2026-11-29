param([Parameter(Mandatory)][string[]]$LogFile)
$ErrorActionPreference = 'Stop'
$seen = @{}
foreach ($file in $LogFile) {
    $source = Get-Item -LiteralPath $file
    foreach ($line in [IO.File]::ReadLines($source.FullName)) {
        if ($line -notmatch 'SHRINE QA (?<event>state|before-mark|after-mark) .*?pid=(?<pid>\d+) frame=(?<frame>\d+) map=1301\b') {continue}
        $event = $Matches.event
        $process = [int]$Matches.pid
        $frame = [int]$Matches.frame
        if ($line -notmatch '\bbuilding=11\b' -or $line -notmatch '\bitem=23204\b' -or
            ($event -eq 'state' -and $line -notmatch '\bexact=True\b')) {continue}
        if ($line -notmatch '\bcount=(?<count>\d+)\b') {continue}
        $count = [int]$Matches.count
        if ($line -notmatch '\bpicked=(?<picked>True|False)\b') {continue}
        $picked = $Matches.picked -eq 'True'
        $key = "$process/$frame/$event/$count/$picked"
        if ($seen.ContainsKey($key)) {continue}
        $seen[$key] = $true
        [pscustomobject]@{Source=$source.Name;Process=$process;Frame=$frame;Event=$event;
            Map=1301;Building=11;Item=23204;Count=$count;HiddenItemsPicked=$picked}
    }
}
