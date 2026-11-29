using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

// Only invoke the pure managed validator from the pinned pilot. No game assembly,
// Unity loader, native DLL or game process is needed by this test.
internal static class Foundation102
{
    static void Main(string[] args)
    {
        var pilot=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
        var method=pilot.GetType("HerosAdventureCoop.LearnedDonor",true)
            .GetMethod("Foundation",BindingFlags.Static|BindingFlags.NonPublic);
        var foundation=method.CreateDelegate<Func<string,string>>();
        var raw=Convert.FromBase64String(args[1].Substring(3));
        if(foundation(args[1])!=args[2])throw new InvalidDataException("Valid donor did not reconstruct the full original native starter");
        void Reject(string label,string specimen)
        {
            if(foundation(specimen)!=null)throw new InvalidDataException("Accepted "+label);
            Console.WriteLine("PASS "+label);
        }
        Console.WriteLine("PASS exact original starter reconstructed from observed donor");
        Reject("unlearned starter supplied as donor",args[2]);
        var hp=(byte[])raw.Clone();hp[4]^=1;
        Reject("otherwise canonical donor with different HP","S2."+Convert.ToBase64String(hp));
        int effective=10+4*raw[9];
        var damage=(byte[])raw.Clone();damage[effective+8]^=1;
        Reject("otherwise canonical donor with different effective attack","S2."+Convert.ToBase64String(damage));
        int count=raw[effective+24];
        int row=effective+25;
        while(count-->0 && raw[row]!=71)row+=5; // kungfu modifier group, attack key
        if(count<0)throw new InvalidDataException("Missing required attack modifier");
        var modifier=(byte[])raw.Clone();modifier[row+1]^=1;
        Reject("altered learned modifier with original effective attack","S2."+Convert.ToBase64String(modifier));
        Reject("malformed donor","S2.!");
    }
}
