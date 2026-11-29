using System;
using System.IO;
using System.Linq;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
class Inspect{
 static void Main(string[] args){using var s=File.OpenRead(args[0]);using var pe=new PEReader(s);var r=pe.GetMetadataReader();foreach(var k in r.TypeDefinitions){
 var d=r.GetTypeDefinition(k);var n=r.GetString(d.Name);if(!args.Skip(1).Any(x=>n.Contains(x,StringComparison.OrdinalIgnoreCase)))continue;
 Console.WriteLine("TYPE "+r.GetString(d.Namespace)+"."+n);
 foreach(var h in d.GetProperties()){var f=r.GetPropertyDefinition(h);Console.WriteLine(" PROP "+r.GetString(f.Name));}
 foreach(var h in d.GetMethods()){var f=r.GetMethodDefinition(h);var name=r.GetString(f.Name);if(!name.StartsWith("get_")&&!name.StartsWith("set_")) Console.WriteLine(" METH "+name);}
 }}
}
