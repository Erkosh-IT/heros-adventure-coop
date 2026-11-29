# Exercises the recorded-evidence verifier with synthetic readbacks. No game is launched.
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$root=Join-Path ([IO.Path]::GetTempPath()) ('hero-npc99-verifier-'+[guid]::NewGuid().ToString('N'))
$null=[IO.Directory]::CreateDirectory($root)
$verify=Join-Path $PSScriptRoot 'Verify-DialogueWalk.ps1'
try{
    $walk='CHARACTER POSE gen=1 map=1301 pose=walk face=right flipX=False clip=A100_walk grid=(4, 3, 0) localGrid=(2, 3, 0)'
    $stop='CHARACTER POSE gen=1 map=1301 pose=idle face=right flipX=False clip=A100_stand1 grid=(4, 3, 0) localGrid=(2, 3, 0)'
    foreach($side in 'Host','Join'){
        $log=@()
        foreach($n in 1,2){
            $tag='{0:000}' -f $n
            $dir=[IO.Directory]::CreateDirectory("$root/results/npc99-$tag-$side").FullName
            $speaker=$side -ceq 'Host'
            $x=if($speaker){2}else{2+$n}
            $rolePid=if($speaker){1111}else{2222}
            $nonce=[guid]::NewGuid().ToString('N')
            $data=@{Role=$side;Nonce=$nonce;PID=$rolePid;Campaign='fixture';Candidate=('A'*64);Frame=$n;Native=@{
                Grid=@($x,3,0);Map=1301;Width=64;Height=48;Control=!$speaker;Dialogue=$speaker;Target=@{Id=3;Template=4};Closes=0;OptionsBuilt=0;Selections=0}}
            $data|ConvertTo-Json -Depth 4|Set-Content "$dir/readback.json"
            if($speaker -and $n -eq 2){$log+=@('NETWORK REMOTE map=1301 localGrid=(2, 3, 0) remoteGrid=(4, 3, 0) remoteWorld=(4, 3, 0)',$walk,$stop)}
            $log+="NPC99 OBSERVED role=$side frame=$n nonce=$nonce"
            [IO.File]::WriteAllLines("$dir/BepInEx.log",$log)
            $bitmap=[Drawing.Bitmap]::new(64,48)
            try{$bitmap.Save("$dir/screen.png",[Drawing.Imaging.ImageFormat]::Png)}finally{$bitmap.Dispose()}
        }
    }
    $params=@{Run=$root;Talker='Host';Before='001';After='002'}
    $verdict=& $verify @params -RequireAnimation
    if($verdict.RemoteAnimation -cne 'PASS'){throw 'Animation interval not recognized'}
    $file="$root/results/npc99-002-Host/BepInEx.log"
    $full=[IO.File]::ReadAllText($file)
    [IO.File]::WriteAllText($file,$full.Replace($walk,'').Replace($stop,''))
    if((& $verify @params).RemoteAnimation -cne 'UNVERIFIED'){throw 'Position-only interval accepted for animation'}
    [IO.File]::WriteAllText($file,$full.Replace($walk,'CHARACTER CLEANED gen=1 map=1301 object=-700'))
    $rejected=$false
    try{& $verify @params|Out-Null}catch{if($_.Exception.Message -like '*interrupted*'){$rejected=$true}else{throw}}
    if(!$rejected){throw 'Disappearing remote accepted'}
    'PASS synthetic verifier checks for continuous dialogue, position-only motion and interrupted presentation'
}finally{
    $tempBase=[IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($root)) -ceq $tempBase -and (Split-Path -Leaf $root) -cmatch '^hero-npc99-verifier-[0-9a-f]{32}$'){
        Remove-Item -LiteralPath $root -Recurse -Force
    }
}
