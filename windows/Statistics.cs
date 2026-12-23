using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static string Number(long n)=>n.ToString("N0",System.Globalization.CultureInfo.CurrentCulture);
        private static string Wpm(long words,long ms)=>ms==0?"—":Number((long)Math.Round(words*60000d/ms))+" wpm";
        private static string Stamp(long[] row)
        {
            string stamp=row[0].ToString("00000000")+row[1].ToString("000000");
            return DateTime.TryParseExact(stamp,"yyyyMMddHHmmss",Inv,System.Globalization.DateTimeStyles.None,out var dt)?
                dt.ToString("MMM d · HH:mm:ss"):"—";
        }
        private static long Median(long[] sorted)
        {
            if(sorted.Length==0)return 0;
            int i=sorted.Length/2;
            return sorted.Length%2==1?sorted[i]:(sorted[i]+sorted[i-1])/2;
        }
        private static FrameworkElement Blank(string title,string hint)
            =>Help(Box(Center(Label(title,14,Muted,500)),Paper,14,Pad(15,35),Edge),hint);
        // One sample per dictation, oldest first. A single recording has no trend.
        private enum Series { Words, Pace, Delay }
        private static FrameworkElement Trend(double[] series,Series type)
        {
            const double w=72,h=30;
            if(series.Length<2)return null;
            double low=series.Min(),delta=series.Max()-low;
            Point At(int i)=>new Point(2+(w-6)*i/(series.Length-1),
                delta==0?h/2:h-5-(h-10)*(series[i]-low)/delta);
            Geometry Trace(bool fill)
            {
                var shape=new StreamGeometry();
                using(var line=shape.Open())
                {
                    line.BeginFigure(At(0),fill,fill);
                    for(int i=1;i<series.Length;i++)
                    {
                        var from=At(i-1);var to=At(i);
                        double mid=(to.X+from.X)/2;
                        line.BezierTo(new Point(mid,from.Y),new Point(mid,to.Y),to,true,true);
                    }
                    if(fill)
                    {
                        line.LineTo(new Point(w-4,h),false,false);
                        line.LineTo(new Point(2,h),false,false);
                    }
                }
                shape.Freeze();
                return shape;
            }
            var art=new DrawingGroup();
            var accent=B("@plot");
            var shade=Paint.Fade("#3BFF6824","#00FF6824");
            using(var dc=art.Open())
            {
                dc.DrawRectangle(Brushes.Transparent,null,new Rect(0,0,w,h));
                if(type==Series.Words)
                {
                    double span=w/series.Length,peak=Math.Max(1,series.Max());
                    double width=Math.Min(6,span*.62);
                    for(int i=0;i<series.Length;i++)
                    {
                        double height=Math.Max(2,series[i]/peak*(h-4));
                        dc.PushOpacity(i==series.Length-1||Theme.Crisp?1:Theme.Id==Theme.Graphite?.91:.55);
                        dc.DrawRoundedRectangle(Theme.Crisp&&i==series.Length-1?B(Pack.Signal):accent,null,new Rect(span*(i+.5)-width/2,h-height-2,width,height),1.7,1.7);
                        dc.Pop();
                    }
                }
                else
                {
                    if(type==Series.Pace)dc.DrawGeometry(shade,null,Trace(true));
                    var stroke=type==Series.Delay&&!Theme.Crisp?B(Theme.Id==Theme.Graphite?Graphite:Muted):accent;
                    dc.DrawGeometry(null,new Pen(stroke,Theme.Crisp?1.85:1.55){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},Trace(false));
                    dc.DrawEllipse(Theme.Crisp?B(Pack.Signal):accent,null,At(series.Length-1),2.5,2.5);
                }
            }
            art.Freeze();
            return new Image {Source=new DrawingImage(art),Width=w,Height=h,IsHitTestVisible=false,
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=HorizontalAlignment.Right};
        }
        private FrameworkElement Highlights()
        {
            var r=data.stats;
            long words=r.Sum(v=>v[2]),time=r.Sum(v=>v[4]);
            var delays=r.Select(row=>row[7]).OrderBy(ms=>ms).ToArray();
            var last=r.Take(14).Reverse().ToArray();
            bool graphs=!compact&&last.Length>=2;
            FrameworkElement Metric(Series type,string name,string value,string hint,Func<long[],double> sample)
            {
                var caption=Label(name,12.5,Muted,500);
                var number=Label(value,compact?18:22,Ink,650);
                var lines=Stack(caption,Space(4),number);
                var graph=graphs?Trend(last.Select(sample).ToArray(),type):null;
                var face=Row((lines,-1),(graph,0));
                if(graph!=null)face.SizeChanged+=(s,e)=>graph.Visibility=
                    face.ActualWidth>=Math.Max(179,number.DesiredSize.Width+86)?Visibility.Visible:Visibility.Collapsed;
                var space=Pad(compact?12:19,13);
                if(graphs)hint+="\nTrend over the last "+last.Length+" dictations";
                if(route=="stats")
                {
                    var cell=Box(face,Clear,12,space);
                    return Help(cell,hint);
                }
                var action=Touch(face,()=>Go("stats"),name+" "+value,Clear,"#FFF7F2",12,space);
                return Help(action,hint);
            }
            var count=Metric(Series.Words,"Words dictated",Number(words),r.Length==1?"Last dictation":"Across the last "+r.Length+" dictations",v=>v[2]);
            var pace=Metric(Series.Pace,"Speaking pace",Wpm(words,time),"Words per minute including pauses",
                v=>v[4]>0?v[2]*60000d/v[4]:0);
            var delay=Metric(Series.Delay,"Median delay",r.Length==0?"—":T(Median(delays)),"From stop to text delivery",v=>v[7]);
            // Typing takes about 40 words per minute for most people.
            long saved=Math.Max(0,words*1500-time-r.Sum(v=>v[7]));
            var won=Metric(Series.Delay,"Time saved",r.Length==0?"—":Spare(saved),"Compared with typing 40 words per minute",
                v=>Math.Max(0,v[2]*1500-v[4]-v[7]));
            Border Divider()=>new Border{Background=B(Edge),Margin=Pad(0,15)};
            return ListPanel(Row((count,-1),(Divider(),1),(pace,-1),(Divider(),1),(route=="stats"?delay:won,-1)),16,All(2));
        }
        private static string Spare(long ms)=>ms<60000?ms/1000+" s":ms<3600000?ms/60000+" min":
            ms/3600000+" h "+ms/60000%60+" min";
        private FrameworkElement DelayChart(long[][] rows)
        {
            var last=rows.Take(30).Reverse().ToArray();
            var sorted=rows.Select(row=>row[7]).OrderBy(n=>n).ToArray();
            var p95=sorted[(int)Math.Ceiling(.95*rows.Length)-1];
            long longest=Math.Max(1,last.Max(row=>row[7]));
            var unit=Math.Pow(10,Math.Floor(Math.Log10(longest)))/2;
            double peak=Math.Ceiling(longest/unit)*unit;
            const double height=116;
            var plot=new Grid{Height=height,VerticalAlignment=VerticalAlignment.Bottom};
            const string caption="From stop to text delivery";
            var note=Label(caption,13,Muted);
            Border Dot()=>Center(Box(null,Gold,4));
            var dot=Dot();dot.Width=dot.Height=7;
            for(int i=0;i<last.Length;i++)
            {
                var row=last[i];
                bool cold=row[8]>0,latest=i==last.Length-1;
                string tone=latest?Pack.Signal:Graphite;
                var bar=Box(null,tone,3);
                bar.Opacity=latest?1:.48;
                bar.Height=Math.Max(3,height*row[7]/peak);
                bar.VerticalAlignment=VerticalAlignment.Bottom;
                bar.MaxWidth=36;
                bar.CornerRadius=new CornerRadius(4,4,1,1);
                var point=cold?Dot():null;
                if(cold)
                {
                    point.Width=point.Height=6;
                    point.VerticalAlignment=VerticalAlignment.Bottom;
                    point.Margin=M(0,0,0,bar.Height+5);
                }
                var cell=CanvasOf(bar,point);cell.Height=height+13;
                string label=Stamp(row)+"   ·   "+T(row[7])+(cold?"   ·   Cold start":"");
                var action=Touch(cell,()=>StatsDetail(row),label,Clear,Clear,4,Pad(compact?1.6:3,0));
                Help(action,label);
                void Update()
                {
                    bool focus=action.IsKeyboardFocused||action.IsMouseOver;
                    bar.Background=B(focus?Main:tone);
                    bar.Opacity=focus||latest?1:.48;
                    if(focus || note.Text==label)note.Text=focus?label:caption;
                }
                action.MouseEnter+=(s,e)=>Update();
                action.MouseLeave+=(s,e)=>Update();
                action.GotKeyboardFocus+=(s,e)=>Update();
                action.LostKeyboardFocus+=(s,e)=>Update();
                Grid.SetColumn(action,i);
                plot.ColumnDefinitions.Add(new ColumnDefinition());
                plot.Children.Add(action);
            }
            if(SystemParameters.ClientAreaAnimation)
            {
                var scale=new ScaleTransform();
                plot.RenderTransformOrigin=new Point(.5,1);
                plot.RenderTransform=scale;
                plot.Loaded+=(sender,args)=>scale.BeginAnimation(ScaleTransform.ScaleYProperty,
                    new DoubleAnimation(.58,1,TimeSpan.FromMilliseconds(230)){
                        EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
            }
            FrameworkElement Tick(double value,double offset)
            {
                var label=Label(value==0?"0":T((long)Math.Round(value)),11.5,Muted);
                var line=Rule();line.VerticalAlignment=VerticalAlignment.Center;
                var tick=Row((label,55),(line,-1));
                tick.Height=18;
                tick.VerticalAlignment=VerticalAlignment.Bottom;
                tick.Margin=M(0,0,0,offset);
                return tick;
            }
            var area=CanvasOf(Tick(0,0),Tick(peak/2,height/2),Tick(peak,height),MarginOf(plot,55,0,0,9));
            var legend=last.Any(v=>v[8]>0)?Inline(dot,MarginOf(Label("Cold start",12,Muted),6)):null;
            var percentile=Help(Pill("95th percentile   "+T(p95),Soft,Muted),"95% of these "+rows.Length+" recordings finished within "+T(p95)+".");
            return Box(Stack(Pair(Label("Delivery time",17,Ink,620),percentile),Space(5),note,Space(13),
                area,Space(4),MarginOf(Pair(legend,Label("Latest",12,Muted)),55)),Paper,16,All(19),Edge);
        }
        private FrameworkElement Statistics()
        {
            var reset=Act("Reset",()=>Confirm("Reset statistics?","This clears all recording measurements.","Reset",()=>Send("resetStats")),"rotate-ccw");
            var r=data.stats;
            meters.Add(()=>reset.IsEnabled=r.Length!=0&&!busy);
            var column=Stack(SettingsBack("General"),Header("Statistics",reset),
                data.saved==0?MarginOf(Note("Couldn’t save statistics to disk."),0,0,0,12):null,
                r.Length==0?null:Highlights(),Space(14));
            if(r.Length==0)
            {
                column.Children.Add(Blank("No timings yet","Your next dictation will appear here."));
                return column;
            }
            column.Children.Add(DelayChart(r));
            column.Children.Add(Section("Last "+r.Length+(r.Length>1?" recordings":" recording")));
            var table=Stack();
            FrameworkElement Cells(long[] row)
            {
                var header=row==null;
                var tone=header?Muted:Ink;
                var size=header?12:13;
                return Row((Label(header?"Recorded":Stamp(row),size,tone),-1.5),
                    (Label(header?"Length":Clock(row[4]),size,tone),-.8),
                    (Label(header?"Words":Number(row[2]),size,tone),-.7),
                    (Label(header?"Processing":T(row[6]),size,tone),-1),
                    (Label(header?"Delay":T(row[7]),size,header?Muted:Main,600),-.9),
                    (header?(UIElement)Space(1):new Glyph("chevron-right",15,Muted),16));
            }
            table.Children.Add(MarginOf(Cells(null),11,9,11,10));
            foreach(var row in r)
            {
                table.Children.Add(Rule());
                table.Children.Add(Touch(Cells(row),()=>StatsDetail(row),Stamp(row),Clear,Soft,8,Pad(11,14)));
            }
            column.Children.Add(Box(table,Paper,15,Pad(8,5),Edge));
            return column;
        }
        private void StatsDetail(long[] row)
        {
            var list=Stack(Note(Stamp(row)+(row[10]!=0?"   ·   Continuous":"   ·   Standard")+(row[11]!=0?"   ·   CPU":"   ·   Vulkan")),Space(12));
            void Line(string name,string value)
            {
                list.Children.Add(MarginOf(Pair(Label(name,13.5,Muted),Label(value,14,Ink,600)),0,6,0,6));
            }
            Line("Recording",T(row[4]));
            Line("Words",Number(row[2]));Line("Characters",Number(row[3]));Line("Speaking pace",Wpm(row[2],row[4]));
            list.Children.Add(MarginOf(Rule(),0,6,0,6));
            Line("Audio processed",T(row[5]));Line(row[10]!=0?"Live updates":"Passes",Number(row[9]));
            Line("Model startup",row[8]==0?"Warm":T(row[8]));
            Line("Processing",T(row[6]));Line("Processing rate",Wpm(row[2],row[6]));
            Line("Audio speed",row[6]==0?"—":(row[5]/(double)row[6]).ToString("0.0",Inv)+"×");
            if(row[12]!=0)
            {
                Line(row[13]==3?"Cleaning up":row[13]==2?"Summarizing":row[13]==1?"Polishing":"Writing skipped",T(row[12]));
                Line("Output words",Number(row[14]));
            }
            list.Children.Add(MarginOf(Rule(),0,6,0,6));
            Line("Finish delay",T(row[7]));Line("Start to output",T(row[4]+row[7]));
            Dialog("timings","Recording details",list,440);
        }
    }
}
