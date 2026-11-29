param([Parameter(Mandatory)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
$dest=(Resolve-Path $OutputDirectory).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files=@(Get-ChildItem $PSScriptRoot -File -Recurse | Where-Object {
    $rel=$_.FullName.Substring($PSScriptRoot.Length+1)
    $rel -notmatch '(^|[\\/])(bin(?:-[^\\/]+)?|obj|gen|release|reproduction|check-core-pins)([\\/]|$)' -and $_.Extension -in '.cs','.csproj','.ps1'
}|Sort-Object FullName)
$temp=Join-Path $dest ("workflow-"+[guid]::NewGuid().ToString('N')+'.tmp')
$zip=[IO.Compression.ZipFile]::Open($temp,'Create')
try{
    foreach($f in $files){
        $rel=$f.FullName.Substring($PSScriptRoot.Length+1).Replace('\','/')
        $entry=$zip.CreateEntry("battle100/$rel")
        $entry.LastWriteTime=[DateTimeOffset]::new(2000,1,1,0,0,0,[TimeSpan]::Zero)
        $stream=$entry.Open()
        try{
            $source=[IO.File]::OpenRead($f.FullName)
            try{$source.CopyTo($stream)}finally{$source.Dispose()}
        }finally{$stream.Dispose()}
    }
}finally{$zip.Dispose()}
$hash=(Get-FileHash $temp).Hash
$file=Join-Path $dest ("workflow-source-"+$hash.Substring(0,12).ToLowerInvariant()+'.zip')
if(Test-Path $file){if((Get-FileHash $file).Hash -cne $hash){throw 'Archive hash conflict'};Remove-Item -LiteralPath $temp}
else{[IO.File]::Move($temp,$file)}
$file
