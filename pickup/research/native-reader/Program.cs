using AsmResolver.DotNet;
using Iced.Intel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

var root = args[0];
var bytes = File.ReadAllBytes(Path.Combine(root,"test-install/GameAssembly.dll"));
if(Convert.ToHexString(SHA256.HashData(bytes))!="B1BC55217BBD30682DA9370C0A8FFEB7A5C8847618E9B529B42CC001996572D7") throw new InvalidDataException("Wrong build");
var metadata = File.ReadAllBytes(Path.Combine(root,"test-install/Wulin_Data/il2cpp_data/Metadata/global-metadata.dat"));
var pe = JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"analysis-tools/GameAssembly.dll.pe.json")));
var sections = pe.RootElement.GetProperty("Sections").EnumerateArray().Select(s=>(r:s.GetProperty("Rva").GetInt32(),o:s.GetProperty("RawOffset").GetInt32(),n:s.GetProperty("RawSize").GetInt32())).ToArray();
int Offset(int r){foreach(var s in sections)if(r>=s.r && r<s.r+s.n)return s.o+r-s.r;return -1;}
var symbols = new SortedDictionary<int,List<(string name,int length)>>();
foreach(var file in Directory.GetFiles(Path.Combine(root,"offline-inspector/output"),"*.dll")){
    var module=ModuleDefinition.FromFile(file);
    foreach(var t in module.GetAllTypes())foreach(var method in t.Methods){
        var a=method.CustomAttributes.FirstOrDefault(x=>x.Constructor?.DeclaringType?.FullName=="Cpp2ILInjected.AddressAttribute");
        if(a==null)continue;
        int Val(string k)=>Convert.ToInt32(a.Signature.NamedArguments.FirstOrDefault(x=>x.MemberName==k)?.Argument.Element?.ToString()??"0",16);
        int rva=Val("RVA");
        if(!symbols.TryGetValue(rva,out var list)) symbols[rva]=list=new();
        list.Add((method.FullName,Val("Length")));
    }
}
var keys=symbols.Keys.ToArray();
void Decode(int r, int length){
    int ix=Array.BinarySearch(keys,r); if(ix<0)ix=~ix-1;
    Console.WriteLine("RVA "+r.ToString("X")+" nearest="+symbols[keys[ix]][0].name);
    var d=Iced.Intel.Decoder.Create(64,new ByteArrayCodeReader(bytes,Offset(r),length)); d.IP=(uint)r;
    while(d.IP<(uint)(r+length)){d.Decode(out var i); if(i.IsInvalid)break;
        var note="";
        if(i.FlowControl is FlowControl.Call or FlowControl.UnconditionalBranch && symbols.TryGetValue((int)i.NearBranchTarget,out var names)) note=" ; "+string.Join(" | ",names.Take(2).Select(x=>x.name))+" aliases="+names.Count;
        if(i.IsIPRelativeMemoryOperand && Offset((int)i.IPRelativeMemoryAddress) is int o && o>0 && o+8<=bytes.Length){
            ulong v=BitConverter.ToUInt64(bytes,o);
            if((v>>29)==5 && (v&1)!=0){
                var id=(int)((v&0x1fffffff)>>1); if(id<BitConverter.ToInt32(metadata,12)/8){
                    int row=BitConverter.ToInt32(metadata,8)+8*id, n=BitConverter.ToInt32(metadata,row), at=BitConverter.ToInt32(metadata,16)+BitConverter.ToInt32(metadata,row+4);
                    note+=" ; literal "+JsonSerializer.Serialize(Encoding.UTF8.GetString(metadata,at,n));
                }
            }
        }
        Console.WriteLine(i.IP.ToString("X")+" "+i+note);
    }
}
foreach(var arg in args.Skip(1)){
    if(arg.StartsWith("xref:")){
        var wanted=Convert.ToInt32(arg[5..],16);var code=sections.Single(s=>s.r==3444736);
        for(int at=code.o;at+5<=code.o+code.n;at++){
            if(bytes[at]!=0xe8 && bytes[at]!=0xe9)continue;
            int from=at-code.o+code.r;
            if(from+5+BitConverter.ToInt32(bytes,at+1)!=wanted)continue;
            int ix=Array.BinarySearch(keys,from); if(ix<0)ix=~ix-1;
            Console.WriteLine($"XREF {from:X} -> {wanted:X} nearest method {keys[ix]:X} {symbols[keys[ix]][0].name}");
        }
    }else if(arg.Contains(":") && !arg.Contains("::")){
        var p=arg.Split(':');Decode(Convert.ToInt32(p[0],16),Convert.ToInt32(p[1],16));
    }else{
        foreach(var p in symbols.Where(kv=>kv.Value.Any(x=>x.name.Contains(arg,StringComparison.Ordinal)))) Decode(p.Key,p.Value[0].length);
    }
}
