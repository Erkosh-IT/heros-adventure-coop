$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -ReferencedAssemblies 'System.IO.Compression','System.IO.Compression.FileSystem','System.Core' -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.RegularExpressions;
public static class NpcStoryAudit {
 static string Field(string node,string name){return Regex.Match(node,"(?m)^  "+name+@": *(.*)$").Groups[1].Value.Trim().Trim('"');}
 public static string[] Run(string file){
  int[] maps={20507,2250};
  int[] ids={20841,20741};
  var hits=new List<string>();
  var keys=maps.Concat(ids).Select(v=>v.ToString()).ToArray();
  using(var z=ZipFile.OpenRead(file)){
   foreach(var e in z.Entries){
    if(!e.FullName.StartsWith(@"Assets\GameRes\Story\") || !e.FullName.EndsWith(".asset"))continue;
    string body;using(var s=new StreamReader(e.Open()))body=s.ReadToEnd();
    if(!keys.Any(k=>body.Contains(k)))continue;
    foreach(var n in body.Split(new[]{"--- !u!"},StringSplitOptions.None)){
     string reason=null,value=null;
     if(n.Contains("  autoCallFunc:")||n.Contains("  functionType:")){
      string id=Field(n,"partnerID");if(ids.Any(k=>id==k.ToString())){reason="NPC";value=id;}
     }
     if(n.Contains("  TotalMapID:") && n.Contains("  areaString:")){
      string total=Field(n,"TotalMap");string area=Field(n,"areaString");
      string map=Field(n,"TotalMapID");
      var matched=maps.Where(k=>(total=="1" && map==k.ToString())||Regex.IsMatch(area,@"(^|[^0-9])"+k+@"($|[^0-9])")).ToArray();
      if(matched.Length>0){reason="Map";value=string.Join("+",matched);}
     }
     if(reason!=null){
      string label=Regex.Unescape(Field(n,"m_Name"));
      string details=string.Join(";",new[]{"partnerID","autoCallFunc","functionType","TotalMap","TotalMapID","Negate","areaString"}.Select(k=>k+"="+Field(n,k)));
      hits.Add(reason+"\t"+value+"\t"+Path.GetFileNameWithoutExtension(e.FullName)+"\t"+label+"\t"+details);
     }
    }
   }
  }
  hits.Sort(StringComparer.Ordinal);return hits.ToArray();
 }
}
"@
$zip=(Resolve-Path "$PSScriptRoot/../../../test-install/Wulin_Data/StreamingAssets/ModEditor/ModEditor.zip").Path
@("Scope`tValue`tGraph`tNode`tCondition")+[NpcStoryAudit]::Run($zip)|Set-Content "$PSScriptRoot/training-story-index.tsv" -Encoding UTF8
