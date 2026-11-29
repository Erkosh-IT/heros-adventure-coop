using System;
using System.Drawing;

// Coordinates are top-left image pixels. Align the three screenshots on the
// projected passage before comparing the native door and a nearby control rim.
public sealed class ForgeFrame {
    public string File;
    public int AnchorX,AnchorY,MinX,MinY,MaxX,MaxY,PlayerX,PlayerY,Width,Height;
}
public sealed class ForgeMeasure {
    public bool Pass;
    public int Interior,Changed,Rows,Columns,Rim,RimStable;
}
public static class ForgePixels {
    static int MaxDelta(Color a,Color b) {
        return Math.Max(Math.Abs(a.R-b.R),Math.Max(Math.Abs(a.G-b.G),Math.Abs(a.B-b.B)));
    }
    public static ForgeMeasure Compare(ForgeFrame a,ForgeFrame b,ForgeFrame c) {
        var frames=new[]{a,b,c};
        var result=new ForgeMeasure();
        int x0=1000,y0=1000,x1=-1000,y1=-1000;
        foreach(var f in frames){
            if(f.MinX>=f.MaxX || f.MinY>=f.MaxY) continue;
            x0=Math.Min(x0,f.MinX-f.AnchorX);x1=Math.Max(x1,f.MaxX-f.AnchorX);
            y0=Math.Min(y0,f.MinY-f.AnchorY);y1=Math.Max(y1,f.MaxY-f.AnchorY);
        }
        x0=Math.Max(-96,x0-2);x1=Math.Min(96,x1+2);
        y0=Math.Max(-144,y0-2);y1=Math.Min(72,y1+2);
        if(x0>=x1 || y0>=y1) return result;
        var columns=new System.Collections.Generic.HashSet<int>();
        var rows=new System.Collections.Generic.HashSet<int>();
        using(var first=new Bitmap(a.File))
        using(var second=new Bitmap(b.File))
        using(var third=new Bitmap(c.File)){
            var images=new[]{first,second,third};
            for(int i=0;i<3;i++)
                if(images[i].Width!=frames[i].Width || images[i].Height!=frames[i].Height) return result;
            for(int dy=y0-10;dy<y1+10;dy++)
            for(int dx=x0-10;dx<x1+10;dx++){
                bool inside=dx>=x0 && dx<x1 && dy>=y0 && dy<y1;
                if(!inside && (dx%3!=0 || dy%3!=0)) continue;
                bool valid=true;
                for(int i=0;i<3;i++){
                    var f=frames[i];int x=f.AnchorX+dx,y=f.AnchorY+dy;
                    if(x<0 || x>=f.Width || y<0 || y>=f.Height ||
                        (Math.Abs(x-f.PlayerX)<=14 && y>=f.PlayerY-44 && y<=f.PlayerY+5)){valid=false;break;}
                }
                if(!valid) continue;
                Color p=first.GetPixel(a.AnchorX+dx,a.AnchorY+dy);
                Color q=second.GetPixel(b.AnchorX+dx,b.AnchorY+dy);
                Color r=third.GetPixel(c.AnchorX+dx,c.AnchorY+dy);
                if(!inside){
                    result.Rim++;
                    if(MaxDelta(p,r)<=22 && MaxDelta(p,q)<=22 && MaxDelta(q,r)<=22) result.RimStable++;
                    continue;
                }
                result.Interior++;
                if(MaxDelta(p,r)<=16 && MaxDelta(p,q)>=32 && MaxDelta(q,r)>=32){
                    result.Changed++;columns.Add(dx);rows.Add(dy);
                }
            }
        }
        result.Rows=rows.Count;result.Columns=columns.Count;
        result.Pass=result.Interior>=32 && result.Changed>=24 && result.Rows>=4 && result.Columns>=4 &&
            result.Rim>=24 && result.RimStable>=0.55*result.Rim;
        return result;
    }
}
