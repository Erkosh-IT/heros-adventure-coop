#nullable enable
using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;

// Execute only the managed wire parser in the exact proposed DLL. No game method is called.
string candidate=Path.GetFullPath(args[0]), project=Path.GetFullPath(args[1]);
string expected=args[2];
if(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(candidate)))!=expected) throw new Exception("Wrong candidate");
AssemblyLoadContext.Default.Resolving+=(_,dependency)=>{
    foreach(var dir in new[]{"offline-inspector/interop","test-install/BepInEx/core"})
    {
        string f=Path.Combine(project,dir,dependency.Name+".dll");
        if(File.Exists(f))return AssemblyLoadContext.Default.LoadFromAssemblyPath(f);
    }
    return null;
};
var assembly=AssemblyLoadContext.Default.LoadFromAssemblyPath(candidate);
var type=assembly.GetType("HerosAdventureCoop.GuestStarterLoadout",true)!;
var method=type.GetMethod("Valid",BindingFlags.Static|BindingFlags.NonPublic)!;
var valid=(Func<string,bool>)method.CreateDelegate(typeof(Func<string,bool>));
var format=new[]{(1,100),(7,100),(12,100),(20,100),(117,2)};
byte[] Pack(int template=100401,int force=2,int hp=138,int ep=590,int[]? traits=null,(int,int)[]? entries=null,
    int[]? effective=null,int? count=null)
{
    using var s=new MemoryStream();using var w=new BinaryWriter(s);
    w.Write(template);w.Write((ushort)hp);w.Write((ushort)ep);w.Write((byte)force);
    traits??=[];w.Write((byte)traits.Length);foreach(int id in traits)w.Write(id);
    foreach(int v in effective??new[]{138,590,135,200,120,11})w.Write(v);
    entries??=format;w.Write((byte)(count??entries.Length));foreach(var (key,value) in entries){w.Write((byte)key);w.Write(value);}
    return s.ToArray();
}
string Wire(byte[] data)=>"S1."+Convert.ToBase64String(data);
var canonical=Wire(Pack());
var cases=new List<(string Name,string Input,bool Accept)>{
    ("canonical starter",canonical,true),("bounded sorted traits",Wire(Pack(traits:[2,10],hp:1,ep:0)),true),
    ("wrong version","SX."+canonical[3..],false),("unknown template",Wire(Pack(template:999)),false),
    ("zero hit points",Wire(Pack(hp:0)),false),("unbounded resource",Wire(Pack(ep:20001)),false),
    ("unknown force",Wire(Pack(force:9)),false),("too many traits",Wire(Pack(traits:Enumerable.Range(0,17).ToArray())),false),
    ("duplicate trait",Wire(Pack(traits:[19,19])),false),("unsorted traits",Wire(Pack(traits:[20,2])),false),
    ("negative effective attack",Wire(Pack(effective:[100,100,-1,100,100,100])),false),
    ("unlisted key",Wire(Pack(entries:[..format,(127,1)])),false),
    ("unknown component",Wire(Pack(entries:[..format,(129,1)])),false),
    ("duplicate key",Wire(Pack(entries:[..format,(117,1)])),false),
    ("noncanonical key order",Wire(Pack(entries:format.Reverse().ToArray())),false),
    ("missing required origin",Wire(Pack(entries:format.Skip(1).ToArray())),false),
    ("out-of-range fixed decimal",Wire(Pack(entries:[..format[..4],(116,int.MaxValue),(117,2)])),false),
    ("overdeclared count",Wire(Pack(count:80)),false),("truncated",Wire(Pack()[..^1]),false),
    ("unconsumed tail",Wire([..Pack(),1]),false),("embedded whitespace",canonical.Insert(9," "),false),
    ("bad base64","S1.%",false),("oversize","S1."+new string('A',948),false)};
foreach(var test in cases)
    if(valid(test.Input)!=test.Accept)throw new Exception("Unexpected verdict: "+test.Name);
string Two(byte[] tail) => "S2."+Convert.ToBase64String([..Pack(),..tail]);
byte[] stamina=[18,0x30,0xf8,0x30,0xf8,0x30,0xf8];
if(!valid(Two(stamina)) || valid(Two([])) || valid(Two([17,..stamina[1..]])) ||
    valid(Two([..stamina[..6],0xf7])) || valid(Two([..stamina,0])) || valid(Wire([..Pack(),..stamina])))
    throw new Exception("S2 stamina identity and fixed contributions");
Console.WriteLine($"PASS {cases.Count} S1 and 6 S2 canonical/malformed checks in compiled candidate {expected}");
