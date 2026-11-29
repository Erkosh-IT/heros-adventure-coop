function Need($value,$errorText){if(!$value){throw $errorText}}
function Json($p){
    # Windows PowerShell emits the whole JSON array as one pipeline object.
    # Return the parsed value normally so callers collecting rows get individual members.
    $parsed=Get-Content -LiteralPath $p -Raw|ConvertFrom-Json
    return $parsed
}
function Digest($rows){
    Need ($rows.Count -eq 16 -and @($rows.File|Sort-Object -Unique).Count -eq 16) 'Missing unique native save members'
    [string[]]$lines=foreach($f in $rows){
        Need ($f.File -cmatch '^SaveObject\w+\.save$' -and $f.SHA256 -cmatch '^[A-F0-9]{64}$' -and $f.Bytes -ge 16) 'Malformed native slot evidence'
        "$($f.File) $($f.SHA256)"
    }
    [Array]::Sort($lines,[StringComparer]::Ordinal);$sha=[Security.Cryptography.SHA256]::Create()
    try{[BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::ASCII.GetBytes(($lines -join [char]10)))).Replace('-','')}finally{$sha.Dispose()}
}
function Row($t,$s){
    Need ($t -cmatch '^\d{3}$') 'Invalid evidence tag'
    $dir="$b/stash98-$t-$s";$v=Json "$dir/readback.json";$slot=@(Json "$dir/slot.json")
    Need ($v.Role -ceq $s -and $v.Map -eq 1301 -and $v.Candidate -ceq $CandidateHash -and $v.Campaign -ceq $campaign -and $v.PID -gt 0) 'Wrong game or campaign'
    $png=[IO.File]::ReadAllBytes("$dir/panel.png");Need ($png.Length -gt 1024 -and $png[0] -eq 137 -and $png[1] -eq 80) 'Native panel screenshot missing'
    $book=Json "$dir/book.json";$auth=Json "$dir/book-check.json";$bytes=[IO.File]::ReadAllBytes("$dir/book.bin")
    Need ($auth.Authenticated -and $auth.SHA256 -ceq (Get-FileHash "$dir/book.bin").Hash -and $bytes.Length -gt 32 -and
          [Text.Encoding]::UTF8.GetString($bytes,32,$bytes.Length-32) -ceq [IO.File]::ReadAllText("$dir/book.json")) 'Book differs from authenticated guest export'
    @{V=$v;Slot=$slot;Digest=Digest $slot;Log=[IO.File]::ReadAllText("$dir/BepInEx.log");Book=$book;BookHash=$auth.SHA256}
}
function Pair($tag,$h,$j,$stock,$rev){
    $pair=@{}
    foreach($s in 'Host','Join'){
        $row=Row $tag $s;$p=$row.V.Panel;$want=if($s -ceq 'Host'){$h}else{$j}
        Need ($p.Open -and $p.Ready -and $p.Selected -and !$p.Pending -and $p.Local -eq $want -and $row.V.NativePills -eq $want -and $p.Available -eq $stock -and $p.Revision -eq $rev -and $p.Reserved -eq 0) "Incorrect committed $s state at $tag"
        $pair[$s]=$row
    }
    Need ($pair.Host.V.PID -ne $pair.Join.V.PID) 'Expected two independent native processes'
    $pair
}
