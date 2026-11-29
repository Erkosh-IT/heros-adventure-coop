param()
$ErrorActionPreference='Stop'
if($env:USERNAME -cne 'WDAGUtilityAccount' -or $PSScriptRoot -cne 'C:\HeroSmoke' -or
    @([Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()|Where-Object {
        $_.OperationalStatus -eq 'Up' -and $_.NetworkInterfaceType -ne 'Loopback' -and $_.GetIPProperties().UnicastAddresses.Count
    }).Count){throw 'Offline guest required'}
$source='C:\HeroDual\deposit-preimage'
$out='C:\HeroResults\predeposit-seed'
if(!(Test-Path $source) -or (Test-Path "$out/manifest.json")){return}
$from=Get-Content 'C:\HeroResults/deposit-native-readback.json' -Raw|ConvertFrom-Json
$retained=@(Get-ChildItem C:\HeroResults -File -Filter 'deposit-preimage-retain-???.json')
if($retained.Count -ne 1){throw 'One retained native preimage required'}
$meta=Get-Content -LiteralPath $retained[0].FullName -Raw|ConvertFrom-Json
if($meta.Operation -cne 'retain' -or $meta.Candidate -cne '1819DBDF5BA8736B9F498F723E3E12A6BCF00239A0D396A7E2862CF13C0BF15A' -or
   $from.Candidate -cne $meta.Candidate -or $meta.MembersPerRole -ne 16 -or $meta.Source -cnotmatch '^\d{3}$' -or $from.Preimage -cnotmatch '^\d{3}$'){throw 'Unqualified retained fixture'}
. "$PSScriptRoot/SlotFiles.ps1"
$members=@(foreach($role in 'Host','Join'){
    $rows=Get-Content "C:\HeroResults/qa-$($from.Preimage)-$role/slot.json" -Raw|ConvertFrom-Json
    $original=@(GetSlotMembers "$source/$role")
    if($original.Count -ne 16 -or $rows.Count -ne 16){throw 'Incomplete native seed'}
    $dest=[IO.Directory]::CreateDirectory("$out/$role/Save0").FullName
    foreach($f in $original){
        $row=@($rows|Where-Object File -ceq $f.Name)
        if($row.Count -ne 1 -or $f.Length -ne $row[0].Bytes -or (Get-FileHash $f.FullName).Hash -cne $row[0].SHA256){throw 'Pre-deposit source differs'}
        Copy-Item -LiteralPath $f.FullName -Destination "$dest/$($f.Name)"
        if((Get-FileHash "$dest/$($f.Name)").Hash -cne $row[0].SHA256){throw 'Pre-deposit copy differs'}
        [pscustomobject]@{Role=$role;File=$f.Name;Bytes=$f.Length;SHA256=$row[0].SHA256}
    }
})
@{Scope='guest-generated TheLastGame QA Save0';SteamDLL='42B8D7211866D060F342E382168F7A7BF660C9E8A294BC5028B15372A3161431';
  Members=$members;Utc=[datetime]::UtcNow.ToString('o');LoadTag=$from.Preimage;Candidate=$from.Candidate}|
    ConvertTo-Json -Depth 4|Set-Content "$out/manifest.json"
