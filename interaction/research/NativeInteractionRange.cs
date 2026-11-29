using System;
using System.Collections.Generic;
using System.IO;
using Iced.Intel;
public class BranchReader {
 public readonly byte[] Bytes;
 public BranchReader(string file){Bytes=File.ReadAllBytes(file);}
 public int At(int rva){return rva-3444736+3439104;}
 public IEnumerable<string> Decode(int start,int length){int at=At(start);var d=Decoder.Create(64,new ByteArrayCodeReader(Bytes,at,length));d.IP=(uint)start;while(d.IP<(uint)(start+length)){Instruction i;d.Decode(out i);if(i.IsInvalid)yield break;yield return i.IP.ToString("X")+" "+i;}}
 public string[] Xrefs(int[] targets){var wanted=new HashSet<int>(targets);var found=new List<string>();for(int p=3439104;p<3439104+42068188-4;p++){if(Bytes[p]!=232&&Bytes[p]!=233)continue;int from=p-3439104+3444736;int to=from+5+BitConverter.ToInt32(Bytes,p+1);if(wanted.Contains(to))found.Add(from.ToString("X8")+" -> "+to.ToString("X8"));}return found.ToArray();}
}
public class Program { public static void Main(string[] args) {var input=new BranchReader(args[0]); foreach(var line in input.Decode(Convert.ToInt32(args[1],16),Convert.ToInt32(args[2],16))) Console.WriteLine(line);}}

