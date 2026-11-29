# Test only known complete native inventory shapes against the two archived canonical bag digests.
# An unmatched shape yields no conclusion about item ownership.
$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @"
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Collections.Generic;
public static class StarterBagShapes {
  static string Digest(long[] fields){var data=new byte[fields.Length*8];Buffer.BlockCopy(fields,0,data,0,data.Length);using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");}
  public static string Check(string host,string join){
    var currencyForms=new List<long[]> { new long[]{0} };
    foreach(int key in new[]{0,1,100}) foreach(int count in new[]{0,10,20,50,100,200,500,1000}) currencyForms.Add(new long[]{1,key,count});
    foreach(var cash in currencyForms) foreach(int length in Enumerable.Range(-1,22)) foreach(int slot in new[]{-1,0}) {
       var prefix=new List<long>{0};prefix.AddRange(cash);prefix.Add(length);
       for(int i=0;i<length;i++)prefix.Add(slot);
       var empty=prefix.Concat(new long[]{0,23204,2}).ToArray();
       if(Digest(empty)!=host) continue;
       empty[empty.Length-1]=0;
       if(Digest(empty)==join)return "MATCH. Native Host has only two pills; Join has no bag items. Capacity/currencies/shortcuts/count fields = "+string.Join(",",empty);
    }
    return "UNVERIFIED: no matching empty-bag representation among the tested native shapes.";
  }
}
"@
$src=(Resolve-Path "$PSScriptRoot/../../../build/thelastgame-dual-4f494ded87/results").Path
$digests=@()
foreach($role in 'Host','Join'){
 $log=Get-Content "$src/npc99-044-$role/BepInEx.log"
 $line=@($log|Where-Object {$_ -cmatch 'STASH98 LOADED .* bag=[A-F0-9]{64}$'})[-1]
 if($line -cnotmatch ' bag=([A-F0-9]{64})$'){throw 'Missing native digest'}
 $digests+=$Matches[1]
}
[StarterBagShapes]::Check($digests[0],$digests[1])
