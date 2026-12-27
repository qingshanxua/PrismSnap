using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

namespace PrismSnap;

public partial class Artboard
{
    private struct SampleBin
    {
        public long B, G, R;
        public int N;
        public int Value(int c) => (int)((c == 0 ? B : c == 1 ? G : R) / N);
    }

    // Weighted median cut in a 5:5:5 histogram. Each bin retains the original 8-bit sums.
    internal static BitmapSource Reduce(BitmapSource source, int limit, bool diffuse)
    {
        if (limit < 2 || limit > 256) throw new ArgumentOutOfRangeException(nameof(limit));
        static int KeyOf(int b, int g, int r) => (b >> 3) | ((g >> 3) << 5) | ((r >> 3) << 10);
        var pixels = Pixels(source);
        var bins = new SampleBin[32768];
        var original = new HashSet<int>();
        for (int i=0; i<pixels.Length; i+=4)
        {
            if (pixels[i+3] == 0) continue;
            int b=pixels[i], g=pixels[i+1], r=pixels[i+2];
            if(original.Count<=limit) original.Add(b | g<<8 | r<<16);
            ref var bin = ref bins[KeyOf(b,g,r)];
            bin.B+=b; bin.G+=g; bin.R+=r; bin.N++;
        }
        if(original.Count<=limit) return source;
        var sets = new List<(int[] ids,int count,int channel,long score)>();
        void Push(int[] ids)
        {
            int count=ids.Sum(i=>bins[i].N);
            int ch=0, span=0;
            for(int c=0;c<3;c++)
            {
                int d=ids.Max(i=>bins[i].Value(c))-ids.Min(i=>bins[i].Value(c));
                if(d>span){span=d; ch=c;}
            }
            sets.Add((ids,count,ch,(long)span*span*count));
        }
        Push(Enumerable.Range(0,bins.Length).Where(i=>bins[i].N>0).ToArray());
        while(sets.Count<limit)
        {
            int k=0;
            for(int i=1;i<sets.Count;i++) if(sets[i].score>sets[k].score) k=i;
            var (ids,n,ch,score)=sets[k]; if(score==0) break;
            sets.RemoveAt(k);
            Array.Sort(ids,(a,b)=>bins[a].Value(ch).CompareTo(bins[b].Value(ch)));
            int midpoint=0,split=0;
            do {midpoint+=bins[ids[split++]].N;} while(split<ids.Length-1 && midpoint<n/2);
            Push(ids[..split]);Push(ids[split..]);
        }
        var table=sets.Select(set=>new[] {
            (int)(set.ids.Sum(i=>bins[i].B)/set.count),
            (int)(set.ids.Sum(i=>bins[i].G)/set.count),
            (int)(set.ids.Sum(i=>bins[i].R)/set.count)}).ToArray();
        var cache=new int[32768]; Array.Fill(cache,-1);
        int w=source.PixelWidth, h=source.PixelHeight;
        var err=new int[(w+2)*3];var next=new int[err.Length];
        for(int y=0;y<h;y++)
        {
            for(int x=0;x<w;x++)
            {
                int p=(y*w+x)*4,e=(x+1)*3;
                if(pixels[p+3]==0) continue;
                int b=Math.Clamp(pixels[p]+err[e]/16,0,255),
                    g=Math.Clamp(pixels[p+1]+err[e+1]/16,0,255),
                    r=Math.Clamp(pixels[p+2]+err[e+2]/16,0,255);
                ref var index=ref cache[KeyOf(b,g,r)];
                if(index<0)
                {
                    int best=int.MaxValue;
                    for(int j=0;j<table.Length;j++)
                    {
                        int db=b-table[j][0],dg=g-table[j][1],dr=r-table[j][2];
                        int distance=db*db*2+dg*dg*4+dr*dr*3;
                        if(distance<best){index=j;best=distance;}
                    }
                }
                for(int k=0;k<3;k++)
                {
                    int output=table[index][k];
                    pixels[p+k]=(byte)output;
                    if(!diffuse) continue;
                    int delta=(k==0?b:k==1?g:r)-output;
                    err[e+k+3]+=delta*7; next[e+k-3]+=delta*3;
                    next[e+k]+=delta*5; next[e+k+3]+=delta;
                }
            }
            (err,next)=(next,err);Array.Clear(next);
        }
        return Pixels(pixels,w,h);
    }

    private void PaletteDialog()
    {
        var panel = new StackPanel();
        var sheet = Sheet("减少颜色数量",panel,Window.GetWindow(this));
        var options=new ComboBox {IsEditable=true, ItemsSource=new[]{2,4,8,16,32,64,128,256},Text="256",Margin=new Thickness(0,8,0,12)};
        var diffuse = new CheckBox {Content="使用误差扩散抖动，平滑渐变",IsChecked=true};
        panel.Children.Add(Label("目标颜色数（2 至 256）"));
        panel.Children.Add(options);panel.Children.Add(diffuse);
        Buttons(sheet,panel,"应用",()=>int.TryParse(options.Text,out int n)&&n is >=2 and <=256);
        if(sheet.ShowDialog()==true) FilterSelection(b=>Reduce(b,int.Parse(options.Text),diffuse.IsChecked==true));
    }
}

