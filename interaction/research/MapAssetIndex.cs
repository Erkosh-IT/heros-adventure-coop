using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

// Offline index for Unity v22 map prefab GameObjects, transforms and attached
// components. The caller supplies the same bounded UnityFS/LZ4 reader as 0.8.
public sealed class MapAssetIndex {
    public sealed class Entry { public long id, at; public int size, type, cls; public string name; public long owner, parent; public long[] components; }
    public sealed class Field { public string type,name; public int depth,size,flags; public bool array; }
    readonly object bundle;
    readonly MethodInfo read;
    public readonly Dictionary<long,Entry> Entries=new Dictionary<long,Entry>();
    public readonly List<Field[]> Types=new List<Field[]>();
    public readonly List<int> Classes=new List<int>();
    public readonly List<string> Externals=new List<string>();
    static int U32(byte[] b,int p){return BitConverter.ToInt32(b,p);}
    static int BE32(byte[] b,int p){return b[p]<<24|b[p+1]<<16|b[p+2]<<8|b[p+3];}
    static long BE64(byte[] b,int p){return ((long)(uint)BE32(b,p)<<32)|(uint)BE32(b,p+4);}
    static string Z(byte[] b,ref int p){int s=p;while(b[p++]!=0){}return Encoding.UTF8.GetString(b,s,p-s-1);}
    static string Name(byte[] b,int p,int limit){
        if(p+4>b.Length)return "";int n=U32(b,p);
        if(n<0||n>limit||p+4+n>b.Length)return "";return Encoding.UTF8.GetString(b,p+4,n);
    }
    static string TypeString(byte[] b,int pool,int key){if(key<0)return "#"+(key&0x7fffffff);int p=pool+key;return Z(b,ref p);}
    byte[] Read(long pos,int len){return (byte[])read.Invoke(bundle,new object[]{pos,len});}
    public byte[] Raw(Entry e){return Read(e.at,e.size);}
    public byte[] Header(Entry e,int size){return Read(e.at,Math.Min(e.size,size));}
    public Entry[] Samples(){return Entries.Values.GroupBy(x=>x.type).Select(x=>x.First()).ToArray();}
    public static string[] TextWindows(byte[] source,string query,bool wide,int max,int radius){
        var needle=(wide?Encoding.Unicode:Encoding.ASCII).GetBytes(query);
        var rows=new List<string>();int p=0;
        while(rows.Count<max&&(p=Array.IndexOf(source,needle[0],p))>=0){
            int hit=p++;if(hit+needle.Length>source.Length)break;bool same=true;
            for(int i=1;i<needle.Length;i++)if(source[hit+i]!=needle[i]){same=false;break;}
            if(!same)continue;
            int start=Math.Max(0,hit-radius),end=Math.Min(source.Length,hit+needle.Length+radius);
            var sb=new StringBuilder();for(int i=start;i<end;i++){byte b=source[i];sb.Append(b>=32&&b<=126?(char)b:' ');}
            rows.Add(hit.ToString()+" "+sb);
        }return rows.ToArray();
    }
    static string OdinString(byte[] data,ref int p){
        byte wide=data[p++];int n=U32(data,p);p+=4;
        if(wide>1||n<0||n>1000000)throw new InvalidDataException("unexpected localization string");
        int size=wide!=0?2*n:n;
        string s=(wide!=0?Encoding.Unicode:Encoding.ASCII).GetString(data,p,size);p+=size;return s;
    }
    public static string[] LocNames(byte[] data,string key){
        var needle=Encoding.Unicode.GetBytes(key);
        var rows=new List<string>();int pos=0;
        while((pos=Array.IndexOf(data,needle[0],pos))>=0){
            int hit=pos++;if(hit<15||hit+needle.Length+1>data.Length||data[hit-5]!=1||U32(data,hit-4)!=key.Length||data[hit+needle.Length]!=0x27)continue;
            int j=0;while(j<needle.Length&&data[hit+j]==needle[j])++j;if(j!=needle.Length)continue;
            int next=hit+needle.Length;string zh="",en="";
            while(next<data.Length&&data[next]==0x27){next++;string name=OdinString(data,ref next),text=OdinString(data,ref next);
                if(name=="SChinese")zh=text;if(name=="English"){en=text;break;}}
            if(en.Length>0)rows.Add(hit+" | "+key+" | "+zh+" | "+en);
        }return rows.ToArray();
    }
    public static string[] LocValues(byte[] data,string query,int max){
        var pattern=Encoding.Unicode.GetBytes(query);var result=new List<string>();int pos=0;
        while(result.Count<max&&(pos=Array.IndexOf(data,pattern[0],pos))>=0){
            int hit=pos++;if(hit+pattern.Length>data.Length)break;
            int k=1;while(k<pattern.Length&&data[hit+k]==pattern[k])k++;if(k!=pattern.Length)continue;
            for(int p=hit-1;p>=Math.Max(0,hit-40000);p--){
                if(data[p]!=0x27||data[p+1]!=1||U32(data,p+2)!=5||Encoding.Unicode.GetString(data,p+6,10)!="UName")continue;
                int next=p+16;string key=OdinString(data,ref next),en="";
                while(next<data.Length&&data[next]==0x27){next++;string name=OdinString(data,ref next),value=OdinString(data,ref next);
                    if(name=="English"){en=value;break;}}
                if(en.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0)result.Add(hit+" | "+key+" | "+en.Replace("\n"," ").Replace("\r"," "));
                break;
            }
        }return result.Distinct().ToArray();
    }
    public MapAssetIndex(object reader){
        bundle=reader;read=bundle.GetType().GetMethod("Range",BindingFlags.NonPublic|BindingFlags.Instance);
        var head=Read(0,48);if(BE32(head,8)!=22)throw new InvalidDataException("unsupported serialized file");
        var meta=Read(48,BE32(head,20));long data=BE64(head,32);int p=0;Z(meta,ref p);p+=4;
        if(meta[p++]==0)throw new InvalidDataException("missing type trees");
        int types=U32(meta,p);p+=4;
        for(int j=0;j<types;j++){
            int cls=U32(meta,p);Classes.Add(cls);p+=7+(cls==114?16:0)+16;
            int nodes=U32(meta,p),size=U32(meta,p+4);p+=8;
            var fields=new Field[nodes];int pool=p+32*nodes;
            for(int i=0;i<nodes;i++,p+=32)fields[i]=new Field{type=TypeString(meta,pool,U32(meta,p+4)),name=TypeString(meta,pool,U32(meta,p+8)),depth=meta[p+2],size=U32(meta,p+12),flags=U32(meta,p+20),array=(meta[p+3]&1)!=0};
            Types.Add(fields);p=pool+size;int dep=U32(meta,p);p+=4+4*dep;
        }
        int count=U32(meta,p);p+=4;
        for(int i=0;i<count;i++){p=(p+3)&~3;int t=U32(meta,p+20);var e=new Entry{id=BitConverter.ToInt64(meta,p),at=data+BitConverter.ToInt64(meta,p+8),size=U32(meta,p+16),type=t,cls=Classes[t]};Entries.Add(e.id,e);p+=24;}
        int scripts=U32(meta,p);p+=4;
        for(int i=0;i<scripts;i++){p+=4;p=(p+3)&~3;p+=8;}
        int extCount=U32(meta,p);p+=4;
        for(int i=0;i<extCount;i++){Z(meta,ref p);p+=20;Externals.Add(Z(meta,ref p));}
        foreach(var e in Entries.Values.OrderBy(a=>a.at)){
            if(e.cls==1){
                var b=Raw(e);int n=U32(b,0);if(n<0||n>10000||b.Length<8+12*n)throw new InvalidDataException("GameObject layout");
                e.components=new long[n];for(int j=0;j<n;j++)e.components[j]=BitConverter.ToInt64(b,8+12*j);
                e.name=Name(b,8+12*n,512);
            }else if(e.cls==4||e.cls==224){
                var b=Raw(e);e.owner=BitConverter.ToInt64(b,4);int children=U32(b,52);
                if(children<0||68+12*children>b.Length)throw new InvalidDataException("transform layout");
                e.parent=BitConverter.ToInt64(b,60+12*children);
            }else if(e.cls==49||e.cls==115){
                e.name=Name(Read(e.at,Math.Min(e.size,512)),0,500);
            }
        }
    }
    public string PathOf(long gameObject){
        Entry e;var parts=new List<string>();var seen=new HashSet<long>();
        while(Entries.TryGetValue(gameObject,out e)&&e.cls==1&&seen.Add(e.id)){
            parts.Add(e.name);if(e.components==null||e.components.Length==0)break;
            Entry tr,parent;if(!Entries.TryGetValue(e.components[0],out tr)||!Entries.TryGetValue(tr.parent,out parent))break;
            gameObject=parent.owner;
        }parts.Reverse();return string.Join("/",parts.ToArray());
    }
    public IEnumerable<Entry> OfType(int index){return Entries.Values.Where(e=>e.type==index);}
    public IEnumerable<Entry> MapComponents(int index,string map){
        foreach(var go in Entries.Values.Where(e=>e.cls==1)){
            foreach(var id in go.components){
                Entry comp;if(Entries.TryGetValue(id,out comp)&&comp.type==index&&PathOf(go.id).StartsWith(map+"/",StringComparison.Ordinal))yield return comp;
            }
        }
    }
    public IEnumerable<Entry> Descendants(long go){
        var e=Entries[go];yield return e;
        var b=Raw(Entries[e.components[0]]);
        int children=U32(b,52);
        for(int i=0;i<children;i++){
            var tr=Entries[BitConverter.ToInt64(b,60+12*i)];
            foreach(var child in Descendants(tr.owner))yield return child;
        }
    }
    static int Next(Field[] t,int i){int j=i+1;while(j<t.Length&&t[j].depth>t[i].depth)j++;return j;}
    static void Walk(Field[] t,int i,byte[] data,ref int p,string parent,Dictionary<string,string> values,bool include){
        Field f=t[i];int end=Next(t,i);string field=include?parent+"/"+f.name:"";
        if(f.type=="#840"||f.type=="string"){
            int n=U32(data,p);if(n<0||n>data.Length-p-4)throw new InvalidDataException("string size");
            if(include)values[field]=Encoding.UTF8.GetString(data,p+4,n);p=(p+4+n+3)&~3;
        }else if(f.array){
            int count=U32(data,p);p+=4;if(count<0||count>20000000)throw new InvalidDataException("array bounds "+field);
            int elem=Next(t,i+1);
            if(include)values[field]=count.ToString();
            if(!include&&t[elem].size>=0&&(t[elem].flags&16384)==0)p+=checked(count*t[elem].size);
            else for(int k=0;k<count;k++)Walk(t,elem,data,ref p,field+"["+k+"]",values,include);
        }else if(end==i+1){
            if(f.size<0||p+f.size>data.Length)throw new InvalidDataException("invalid leaf "+field);
            if(include){values[field]=f.size==1?data[p].ToString():f.size==2?BitConverter.ToInt16(data,p).ToString():f.size==4?U32(data,p).ToString():f.size==8?BitConverter.ToInt64(data,p).ToString():"...";}
            p+=f.size;
        }else for(int j=i+1;j<end;j=Next(t,j))Walk(t,j,data,ref p,field,values,include);
        if((f.flags&16384)!=0)p=(p+3)&~3;
    }
    public Dictionary<string,string> Fields(Entry e,string[] wanted){
        var t=Types[e.type];var data=Raw(e);int p=0;var values=new Dictionary<string,string>();
        for(int j=1;j<t.Length;j=Next(t,j))Walk(t,j,data,ref p,"",values,Array.IndexOf(wanted,t[j].name)>=0);
        if(p!=data.Length)throw new InvalidDataException("serialized byte count "+p+" expected "+data.Length);
        return values;
    }
}
