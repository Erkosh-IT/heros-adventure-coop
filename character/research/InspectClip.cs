using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Collections.Generic;
using System.Linq;

// Read only the UnityFS directory, serialized object index and small metadata ranges.
public sealed class HeroClipInspector {
    // The supplied Addressables character bundle is gzip-wrapped UnityFS v7.
    // Directory and block headers use big endian; the v22 serialized file uses little endian.
    sealed class Block { public int raw, packed, at, flag; public long start; }
    readonly byte[] bundle;
    readonly List<Block> blocks=new List<Block>();
    readonly Dictionary<int,byte[]> cache=new Dictionary<int,byte[]>();
    long cab;
    static int BE32(byte[] b,int i){return (b[i]<<24)|(b[i+1]<<16)|(b[i+2]<<8)|b[i+3];}
    static long BE64(byte[] b,int i){return ((long)(uint)BE32(b,i)<<32)|(uint)BE32(b,i+4);}
    static string Z(byte[] b,ref int i){int s=i;while(b[i]!=0)i++;return Encoding.UTF8.GetString(b,s,(i++)-s);}
    static byte[] Decode(byte[] input,int at,int length,int size,int codec){
        if(size<0||size>8388608)throw new InvalidDataException("block size");
        var result=new byte[size];if(codec==0){Buffer.BlockCopy(input,at,result,0,size);return result;}
        if(codec!=2&&codec!=3)throw new InvalidDataException("Only LZ4 expected");
        int end=at+length,w=0;
        while(at<end){
            int token=input[at++],lit=token>>4;
            if(lit==15){int v;do{v=input[at++];lit+=v;}while(v==255);}
            Buffer.BlockCopy(input,at,result,w,lit);at+=lit;w+=lit;if(at==end)break;
            int back=input[at]|(input[at+1]<<8);at+=2;if(back==0||back>w)throw new InvalidDataException("offset");
            int count=token&15;if(count==15){int v;do{v=input[at++];count+=v;}while(v==255);}
            count+=4;while(count-->0){result[w]=result[w-back];w++;}
        }
        if(w!=size)throw new InvalidDataException("truncated block");return result;
    }
    public HeroClipInspector(string file){
        using(var fs=File.OpenRead(file))using(var gz=new GZipStream(fs,CompressionMode.Decompress))using(var ms=new MemoryStream()){
            var buf=new byte[32768];int n;while((n=gz.Read(buf,0,buf.Length))>0){if(ms.Length+n>300000000)throw new InvalidDataException("bundle cap");ms.Write(buf,0,n);}bundle=ms.ToArray();}
        int p=0;if(Z(bundle,ref p)!="UnityFS"||BE32(bundle,p)!=7)throw new InvalidDataException("layout");p+=4;Z(bundle,ref p);Z(bundle,ref p);p+=8;
        int packed=BE32(bundle,p),raw=BE32(bundle,p+4),flags=BE32(bundle,p+8);p=(p+12+15)&~15;
        if((flags&128)!=0)throw new InvalidDataException("unexpected directory trailer");
        var info=Decode(bundle,p,packed,raw,flags&63);p+=packed;if((flags&512)!=0)p=(p+15)&~15;
        int count=BE32(info,16),i=20;long start=0;
        for(int j=0;j<count;j++,i+=10){
            var b=new Block{start=start,raw=BE32(info,i),packed=BE32(info,i+4),flag=info[i+9]&63,at=p};blocks.Add(b);start+=b.raw;p+=b.packed;}
        int nodes=BE32(info,i);i+=4;bool found=false;
        for(int j=0;j<nodes;j++){long off=BE64(info,i);i+=20;string name=Z(info,ref i);if(name.StartsWith("CAB-")&&!name.Contains(".")){cab=off;found=true;break;}}
        if(!found)throw new InvalidDataException("no serialized file");
    }
    byte[] Range(long pos,int size){
        // The CAB's resource stream is far larger than the animation metadata. Decode
        // just the blocks that cover the requested bytes, caching a bounded number.
        pos+=cab;var result=new byte[size];int w=0,lo=0,hi=blocks.Count;
        while(lo<hi){int m=(lo+hi)/2;if(blocks[m].start+blocks[m].raw<=pos)lo=m+1;else hi=m;}
        while(w<size){var b=blocks[lo];byte[] data;if(!cache.TryGetValue(lo,out data)){
                if(cache.Count>24)cache.Clear();data=Decode(bundle,b.at,b.packed,b.raw,b.flag);cache[lo]=data;}
            int s=(int)(pos-b.start),n=Math.Min(b.raw-s,size-w);if(n<=0)throw new InvalidDataException("range");
            Buffer.BlockCopy(data,s,result,w,n);w+=n;pos+=n;lo++;}
        return result;
    }
    sealed class Item{public int id,len; public long path,at;}
    sealed class Node{public string name,type; public int depth,flags,size; public bool array; public int end;}
    static string Field(byte[] bytes,int start,uint key){
        if((key&0x80000000u)==0){int s=checked(start+(int)key);return Z(bytes,ref s);}
        return "#"+(key&0x7fffffffu);
    }
    static List<Node> Tree(byte[] m,int p,int n){
        // SerializedType stores its flattened type tree in preorder. Each node is
        // 32 bytes in v22; a high-bit string offset refers to Unity's common table.
        var nodes=new List<Node>();int strings=p+32*n;
        for(int i=0;i<n;i++,p+=32){nodes.Add(new Node{name=Field(m,strings,BitConverter.ToUInt32(m,p+8)),type=Field(m,strings,BitConverter.ToUInt32(m,p+4)),
            depth=m[p+2],array=(m[p+3]&1)!=0,size=BitConverter.ToInt32(m,p+12),flags=BitConverter.ToInt32(m,p+20)});}
        for(int i=0;i<n;i++){int end=i+1;while(end<n&&nodes[end].depth>nodes[i].depth)end++;nodes[i].end=end;}return nodes;
    }
    static void Walk(List<Node> nodes,int i,byte[] data,ref int pos,string path,List<string> lines,Dictionary<string,int> fields=null){
        var v=nodes[i];path=path+"/"+v.name;
        if(fields!=null && (path.EndsWith("/m_StreamedClip/#106/#49") || path.EndsWith("/pptrCurveMapping/#49") ||
           path.EndsWith("/genericBindings/#49") || path.EndsWith("/genericBindings/#49[0]/#106/typeID") ||
           path.EndsWith("/genericBindings/#49[0]/#106/isPPtrCurve") || path.EndsWith("/genericBindings/#49[0]/#106/path")))
            fields[path]=pos;
        if(v.array){
            int count=BitConverter.ToInt32(data,pos);pos+=4;if(count<0||count>100000)throw new InvalidDataException(path+" array="+count);
            if(lines!=null)lines.Add(path+" COUNT "+count);
            int element=nodes[i+1].end;
            for(int k=0;k<count;k++)Walk(nodes,element,data,ref pos,path+"["+k+"]",lines,fields);
        }else if(v.end==i+1){
            if(v.size<0)throw new InvalidDataException("unexpected primitive "+path);
            if(lines!=null){string val=v.size==4? BitConverter.ToUInt32(data,pos)+" float="+BitConverter.ToSingle(data,pos):
                v.size==8?BitConverter.ToInt64(data,pos).ToString():v.size==2?BitConverter.ToUInt16(data,pos).ToString():v.size==1?data[pos].ToString():"size="+v.size;
                lines.Add(path+" "+val);}
            pos+=v.size;
        }else{for(int child=i+1;child<v.end;child=nodes[child].end)Walk(nodes,child,data,ref pos,path,lines,fields);}
        if((v.flags&16384)!=0)pos=(pos+3)&~3;
    }
    public string[] Details;
    public string[] Catalog;
    static bool IsRoamingClip(string name){
        return System.Text.RegularExpressions.Regex.IsMatch(name,@"^[BZ][0-9]+_(stand1|walk)$");
    }
    static string FrameRow(byte[] raw,string name,Dictionary<string,int> fields,Dictionary<long,string> sprites){
        // Accept only an ordinary root SpriteRenderer PPtr curve. Ignore controllers,
        // gameplay behaviours, transform bindings and external-file pointers.
        const string bind="/#55/m_ClipBindingConstant/genericBindings/#49";
        if(!fields.ContainsKey(bind)||BitConverter.ToInt32(raw,fields[bind])!=1)return null;
        string field=bind+"[0]/#106/";
        if(raw[fields[field+"isPPtrCurve"]]!=1 || BitConverter.ToInt32(raw,fields[field+"typeID"])!=212 || BitConverter.ToInt32(raw,fields[field+"path"])!=0)return null;
        int at=fields["/#55/m_ClipBindingConstant/pptrCurveMapping/#49"], n=BitConverter.ToInt32(raw,at);at+=4;
        if(n<1||n>120)return null;
        var frames=new string[n];
        for(int k=0;k<n;k++,at+=12){
            if(BitConverter.ToInt32(raw,at)!=0||!sprites.TryGetValue(BitConverter.ToInt64(raw,at+4),out frames[k]))return null;
            if(frames[k].IndexOfAny(new[]{'|',',','@','\r','\n'})>=0)return null;
        }
        at=fields["/#55/m_MuscleClip/m_Clip/#106/m_StreamedClip/#106/#49"];
        // StreamedClip frames contain a time and key count. Each key has a curve
        // index and four coefficients; its final coefficient indexes pptrCurveMapping.
        // The initial negative sentinel supplies t=0, followed by a terminal +infinity.
        int words=BitConverter.ToInt32(raw,at), end=at+4+4*words;at+=4;
        var keys=new List<string>();float previous=-1;
        while(at+8<=end){
            float t=BitConverter.ToSingle(raw,at);int count=BitConverter.ToInt32(raw,at+4);at+=8;
            if(float.IsPositiveInfinity(t)&&count==0&&at==end)break;
            if(count!=1||at+20>end||BitConverter.ToInt32(raw,at)!=0)return null;
            float index=BitConverter.ToSingle(raw,at+16);at+=20;
            if(index<0||index>=n||index!=(int)index)return null;
            t=Math.Max(0,t);if(t<=previous || float.IsNaN(t)||float.IsInfinity(t))return null;
            previous=t;keys.Add(t.ToString("R",System.Globalization.CultureInfo.InvariantCulture)+"@"+frames[(int)index]);
        }
        if(at!=end||keys.Count==0||!keys[0].StartsWith("0@"))return null;
        return name+"|"+String.Join(",",keys);
    }
    public string[] Inspect(){
        var h=Range(0,48);if(BE32(h,8)!=22)throw new InvalidDataException("expected serialization v22");
        int meta=BE32(h,20);long data=BE64(h,32);if(meta>32000000)throw new InvalidDataException("metadata cap");
        var m=Range(48,meta);int p=0;string unity=Z(m,ref p);p+=4;bool trees=m[p++]!=0;
        int types=BitConverter.ToInt32(m,p);p+=4;var classes=new int[types];
        List<Node> clipTree=null;
        for(int j=0;j<types;j++){
            int cls=BitConverter.ToInt32(m,p);classes[j]=cls;p+=7;if(cls==114)p+=16;p+=16;
            if(trees){int n=BitConverter.ToInt32(m,p),strings=BitConverter.ToInt32(m,p+4);if(cls==74)clipTree=Tree(m,p+8,n);p+=8+32*n+strings;
                int dep=BitConverter.ToInt32(m,p);p+=4+4*dep;}
        }
        int total=BitConverter.ToInt32(m,p);p+=4;
        if(total<1||total>1500000)throw new InvalidDataException("object count "+total);
        var items=new List<Item>();var output=new List<string>{unity+" trees="+trees+" objects="+total};
        for(int j=0;j<total;j++){
            p=(p+3)&~3;var o=new Item{path=BitConverter.ToInt64(m,p),at=data+BitConverter.ToInt64(m,p+8),len=BitConverter.ToInt32(m,p+16),id=classes[BitConverter.ToInt32(m,p+20)]};
            p+=24;if(o.id==74||o.id==213)items.Add(o);}
        var matches=new Dictionary<long,string>();var clips=new List<Item>();var allRoaming=new List<Item>();
        foreach(var o in items.OrderBy(a=>a.at)){
            var prefix=Range(o.at,Math.Min(128,o.len));int l=BitConverter.ToInt32(prefix,0);
            if(l<1||l+4>prefix.Length)continue;var name=Encoding.UTF8.GetString(prefix,4,l);
            if(o.id==213){matches[o.path]=name;}
            if(o.id==74&&IsRoamingClip(name)){allRoaming.Add(o);matches[o.path]=name;}
            if(o.id==74&&(name=="Z100_stand1"||name=="B100_stand1"||name=="B100_walk"||name=="Z100_walk")){clips.Add(o);matches[o.path]=name;}
        }
        output.Add("sprites="+items.Count(o=>o.id==213)+" clips="+items.Count(o=>o.id==74)+" targetClips="+clips.Count);
        var detail=new List<string>();
        foreach(var c in clips){var raw=Range(c.at,c.len);output.Add("CLIP "+matches[c.path]+" bytes="+c.len);
            if(clipTree!=null){detail.Add("CLIP "+matches[c.path]);int off=0;Walk(clipTree,0,raw,ref off,"",detail);if(off!=c.len)throw new InvalidDataException("end="+off+" expected="+c.len);}
            for(int i=0;i+12<=raw.Length;i+=4){string name;long path=BitConverter.ToInt64(raw,i+4);if(BitConverter.ToInt32(raw,i)==0&&matches.TryGetValue(path,out name))output.Add(i+" "+path+" "+name);}
        }
        Details=detail.ToArray();
        var catalog=new List<string>();foreach(var c in allRoaming){
            var fields=new Dictionary<string,int>();var raw=Range(c.at,c.len);int p2=0;Walk(clipTree,0,raw,ref p2,"",null,fields);
            if(p2!=c.len)throw new InvalidDataException("Clip size mismatch");
            string row=FrameRow(raw,matches[c.path],fields,matches);if(row!=null)catalog.Add(row);
        }
        Catalog=catalog.OrderBy(s=>s,StringComparer.Ordinal).ToArray();return output.ToArray();
    }
}
