using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VoiceDesktop
{
    // One segment per dB from -60 dBFS to full scale. The held peak ages
    // using capture timestamps only, so this control never creates a timer.
    internal sealed class InputMeter : FrameworkElement
    {
        private const int Segments=60,HoldMs=750;
        private int lit,held,stamp;
        internal int Reading {get;private set;}=Int32.MinValue;
        internal int Peak=>held;
        internal InputMeter()
        {
            Height=24;
            IsHitTestVisible=false;
        }
        internal void Feed(int sample,bool active,int now)
        {
            int previous=lit,mark=held;
            Reading=!active||sample<=0?Int32.MinValue:
                (int)Math.Round(20*Math.Log10(Math.Min(32768,sample)/32768d));
            lit=Math.Max(0,Segments+Reading);
            if(!active||lit>=held||unchecked((uint)(now-stamp))>=HoldMs){held=lit;stamp=now;}
            if(previous!=lit||mark!=held)InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            double step=ActualWidth/Segments;
            if(step<1)return;
            var normal=Paint.Brush("#147452");
            var loud=Paint.Brush(Theme.Night?"#FFC895":"#C57A28");
            var clip=Paint.Brush(Theme.Night?"#FF918A":"#CE3225");
            var track=Paint.Brush("#ECEBE7");
            double gap=Math.Min(3,step*.28);
            for(int i=0;i<Segments;i++)
            {
                var fill=i>=lit&&i!=held-1?track:i>=Segments-4?clip:i>=Segments-12?loud:normal;
                dc.DrawRoundedRectangle(fill,null,new Rect(i*step+gap/2,0,step-gap,ActualHeight),2.3,2.3);
            }
        }
    }

    // Retain the quiet illustration. Only audio or a request in progress can
    // start the short-lived clock. Real input peaks drive the display.
    internal sealed class AudioRibbon : FrameworkElement
    {
        private const double AudioTickMs=50,DisplayTickMs=34;
        private readonly DispatcherTimer timer=new DispatcherTimer(DispatcherPriority.Background);
        private readonly SolidColorBrush[] shades=new SolidColorBrush[64];
        private Color ink;
        private readonly double[] history=new double[60];
        private readonly bool small;
        private double signal, phase, activity, level;
        private int settledFrames;
        private bool active, thinking, minimized,hasEnvelope;
        private Window host;
        private Drawing quiet;
        private Size builtFor;
        internal bool Running=>timer.IsEnabled;
        internal static readonly DependencyProperty LiftProperty=DependencyProperty.Register("Lift",
            typeof(double),typeof(AudioRibbon),new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
        internal double Lift {get=>(double)GetValue(LiftProperty);set=>SetValue(LiftProperty,value);}
        internal AudioRibbon(bool small=false)
        {
            this.small=small;
            // On a software display, match the rate of the capture stream.
            bool software=(RenderCapability.Tier>>16)==0 ||
                RenderOptions.ProcessRenderMode==System.Windows.Interop.RenderMode.SoftwareOnly;
            timer.Interval=TimeSpan.FromMilliseconds(software?AudioTickMs:DisplayTickMs);
            IsHitTestVisible=false;
            timer.Tick+=(s,e)=>Tick();
            IsVisibleChanged+=(s,e)=>SyncClock();
            Loaded+=(s,e)=>{
                host=Window.GetWindow(this);
                if(host!=null)host.StateChanged+=HostState;
                HostState(null,null);
            };
            Unloaded+=(s,e)=>{
                timer.Stop();
                if(host!=null)host.StateChanged-=HostState;
                host=null;
            };
        }
        private void HostState(object sender,EventArgs e)
        {
            minimized=host?.WindowState==WindowState.Minimized;
            SyncClock();
        }
        private bool ShouldRun=>IsLoaded && IsVisible && !minimized && SystemParameters.ClientAreaAnimation &&
            (thinking || (active?settledFrames<history.Length:activity>.01));
        private void SyncClock()
        {
            if(ShouldRun){if(!timer.IsEnabled)timer.Start();}
            else timer.Stop();
        }
        internal void Touch()
        {
            if(!SystemParameters.ClientAreaAnimation || active||thinking||small)return;
            var bump=new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(210)) {
                AutoReverse=true,FillBehavior=FillBehavior.Stop,EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut}};
            BeginAnimation(LiftProperty,bump);
        }
        internal void Feed(int sample,bool recording,bool processing=false,int? envelope=null)
        {
            if(!recording&&!processing&&!active&&!thinking&&activity<=.01)return;
            hasEnvelope=envelope.HasValue;
            var normalized=hasEnvelope?Math.Max(0,envelope.Value)/1000d:Math.Sqrt(Math.Max(0,sample)/32768d)*1.32;
            var next=recording?Math.Min(1,normalized):0;
            bool changed=recording!=active||processing!=thinking||signal!=next;
            if(changed)settledFrames=0;
            if(recording && !active) {Array.Clear(history,0,history.Length);level=0;}
            active=recording;
            thinking=processing;
            signal=next;
            if(!SystemParameters.ClientAreaAnimation)
            {
                timer.Stop();
                activity=active||thinking?1:0;
                level=signal;
                for(int i=0;i<history.Length;i++)history[i]=level;
                if(changed&&IsVisible&&!minimized)InvalidateVisual();
                return;
            }
            SyncClock();
        }
        private void Tick()
        {
            if(!ShouldRun){timer.Stop();return;}
            if(thinking)phase+=.112*timer.Interval.TotalMilliseconds/DisplayTickMs;
            activity+=((active||thinking?1:0)-activity)*.24;
            double blend=hasEnvelope?(signal>level?.8:.6):(signal>level?.56:.24);
            level+=(signal-level)*blend;
            // When the entire strip holds the same level, wait for a new peak.
            // A quiet microphone does not need a continuous animation clock.
            if(active&&activity>.999&&Math.Abs(signal-level)<.0001)
            {
                level=signal;
                activity=1;
                if(++settledFrames>=history.Length)timer.Stop();
            }
            Array.Copy(history,0,history,1,history.Length-1);
            history[0]=level;
            if(!active&&!thinking&&activity<=.01)
            {
                phase=level=activity=0;
                Array.Clear(history,0,history.Length);
                timer.Stop();
            }
            InvalidateVisual();
        }
        private static Drawing Resting(double w,double h)
        {
            // Fine, stationary lines meet the microphone on either side. They
            // disappear as soon as audio arrives, so silence reads as silence.
            var drawing=new DrawingGroup();
            double span=w/2-58,mid=h*.5;
            if(span<10)return drawing;
            using(var ink=drawing.Open())
            {
                for(int side=-1;side<=1;side+=2)
                {
                    if(Theme.Crisp)
                    {
                        // Dense level marks instead of the continuous ribbon.
                        int count=Math.Max(8,Math.Min(58,(int)Math.Round((span-12)/8.33)));
                        double Peak(double d,double width)=>Math.Exp(-d*d/width);
                        for(int i=0;i<count;i++)
                        {
                            double u=i/(double)(count-1);
                            double ht=1+31*Peak(u-.38,.016)+8*Peak(u-.773,.018)+10*Peak(u-.036,.006);
                            double x=w*.5+side*(60+Math.Max(1,span-19)*u);
                            double width=i<3?2.1:1.45;
                            ink.DrawRoundedRectangle(Paint.Brush(i<3?"@record":"@wave"),null,
                                new Rect(x-width*.5,mid-ht,width,2*ht),.75,.75);
                        }
                        continue;
                    }
                    var tint=Paint.Brush("@wave").Color;
                    var clear=tint;
                    clear.A=0;
                    var fade=new LinearGradientBrush(tint,clear,0);
                    fade.StartPoint=new Point(side==1?0:1,.5);
                    fade.EndPoint=new Point(side==1?1:0,.5);
                    fade.GradientStops.Insert(1,new GradientStop(tint,.43));
                    fade.Freeze();
                    int countLines=Theme.Id==Theme.Graphite?8:10;
                    for(int strand=0;strand<countLines;strand++)
                    {
                        var curve=new StreamGeometry();
                        double k=strand/(countLines-1d);
                        double peak=Math.Min(39,span*.165);
                        using(var path=curve.Open())
                        {
                            Point At(double u)
                            {
                                double x=58+span*u;
                                double taper=Math.Pow(Math.Sin(Math.PI*u),.92)*(1.24-.67*u);
                                double oscillation=Math.Sin((u*(side>0?3.45:3.18)-.18+k*.61)*Math.PI);
                                double y=peak*taper*(.86*oscillation+.38*Math.Cos(Math.PI*(u*5.3+k*.74)));
                                return new Point(w*.5+side*x,mid+y*side);
                            }
                            path.BeginFigure(At(0),false,false);
                            for(int i=1;i<=112;i++)path.LineTo(At(i/112d),true,true);
                        }
                        curve.Freeze();
                        double weight=strand==0||strand==countLines-1?1.28:1.03;
                        var pen=new Pen(fade,weight){LineJoin=PenLineJoin.Round};
                        double opacity=Theme.Id==Theme.Graphite?.86:Theme.Id==Theme.Frost?.92:Theme.Night?.73:.83;
                        ink.PushOpacity(opacity*(.31+.64*Math.Pow(k,1.55)));
                        ink.DrawGeometry(null,pen,curve);
                        ink.Pop();
                    }
                }
            }
            drawing.Freeze();
            return drawing;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if(h<1||w<1)return;
            if(!small&&activity<.995&&!active&&!thinking)
            {
                if(quiet==null||builtFor!=RenderSize){quiet=Resting(w,h);builtFor=RenderSize;}
                dc.PushOpacity(1-activity);
                if(Lift>0)dc.PushTransform(new ScaleTransform(1,1+Lift*.15,w*.5,h*.5));
                dc.DrawDrawing(quiet);
                if(Lift>0)dc.Pop();
                dc.Pop();
            }
            if(activity==0&&!small)return;
            double start=small?3.7:Theme.Crisp?62:70,step=small?7.4:6.4;
            int n=Math.Min(history.Length,(int)((w/2-start-9)/step)+1);
            var tint=Paint.Brush(thinking?"#777571":"@audio").Color;
            if(tint!=ink){ink=tint;Array.Clear(shades,0,shades.Length);}
            bool reduced=!SystemParameters.ClientAreaAnimation;
            for(int i=0;i<n;i++)
            {
                double x=start+i*step;
                double t=i/(double)Math.Max(n-1,1);
                double taper=1-t*t;
                double v=thinking?(reduced?.025:.12+.1*Math.Cos(phase*1.7-i*.29)):history[i];
                double length=Math.Min(h,3.1+activity*h*v*(.86-.42*t));
                double radius=small?1.75:Theme.Crisp?1.13:1.56;
                double alpha=(.22+.78*Math.Min(1,taper*2.35))*(small?.32+.68*activity:activity);
                // Opacity groups force a separate compositing surface per
                // pair of strokes on software WPF. Reuse tinted brushes.
                int index=(int)Math.Round(alpha*(shades.Length-1));
                var brush=shades[index];
                if(brush==null)
                {
                    brush=shades[index]=new SolidColorBrush(ink){Opacity=index/(double)(shades.Length-1)};
                    brush.Freeze();
                }
                if(Theme.Crisp&&!small&&!thinking&&i<3)brush=Paint.Brush("@record");
                dc.DrawRoundedRectangle(brush,null,new Rect(w*.5-x-radius,(h-length)*.5,radius*2,length),radius,radius);
                dc.DrawRoundedRectangle(brush,null,new Rect(w*.5+x-radius,(h-length)*.5,radius*2,length),radius,radius);
            }
        }
    }

    // A passive, resolution-independent face. The button remains a normal
    // Windows control, with a defined keyboard focus ring and accessible name.
    internal sealed class RecorderFace : FrameworkElement
    {
        private bool recording,busy;
        internal RecorderFace()
        {
            Width=Height=126;
            IsHitTestVisible=false;
        }
        internal void SetState(bool live,bool working)
        {
            if(recording==live&&busy==working)return;
            recording=live;busy=working;
            InvalidateVisual();
        }
        protected override void OnRender(DrawingContext dc)
        {
            var middle=new Point(63,63);
            if(Theme.Crisp)
            {
                dc.DrawEllipse(Paint.Brush("@rim"),new Pen(Paint.Brush(busy?"#676661":"@record"),1.65),middle,52,52);
                return;
            }
            if(Theme.Id==Theme.Frost)
            {
                dc.DrawEllipse(Paint.Brush("#0874AEFF"),null,middle,78,78);
                dc.DrawEllipse(Paint.Brush("#0E6AA6FF"),null,middle,70,70);
            }
            bool mint=Theme.Id==Theme.Graphite;
            var ring=Paint.Brush(recording?"#FAD9CA":mint?"#58616A":"#E6E4DE");
            var signal=Paint.Brush(recording&&mint?"@record":"@dial");
            dc.DrawEllipse(Paint.Brush(recording?"#FFF0E9":"@rim"),new Pen(ring,1),middle,52,52);
            dc.DrawEllipse(Paint.Brush("@dialFace"),new Pen(ring,1),middle,46.5,46.5);
            if(mint)dc.DrawGeometry(null,new Pen(Paint.Brush("@wave"),2.7){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round},
                Paint.Shape("M63 9A54 54 0 0 1 110 37"));
            var tick=new Pen(Paint.Brush(recording?"#FF986F":"@ticks"),1.15);
            var accent=new Pen(signal,1.65);
            for(int i=0;i<72;i++)
            {
                double angle=i*Math.PI/36;
                Point At(double r)=>new Point(63+Math.Cos(angle)*r,63+Math.Sin(angle)*r);
                bool major=i%6==0;
                dc.DrawLine(major&&!busy&&(i%18==0||recording)?accent:tick,At(56),At(major?61:58));
            }
        }
    }

    internal sealed class MicrophoneSymbol : FrameworkElement
    {
        internal MicrophoneSymbol()
        {
            Width=Height=36;
            IsHitTestVisible=false;
        }
        protected override void OnRender(DrawingContext dc)
            =>Draw(dc,Paint.Brush("@micInk"));
        internal static void Draw(DrawingContext dc,Brush b)
        {
            var pen=new Pen(b,2.35){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
            dc.DrawRoundedRectangle(b,null,new Rect(12,2.5,12,20),6,6);
            dc.DrawGeometry(null,pen,Paint.Shape("M7.5 15.5V17A10.5 10.5 0 0 0 28.5 17V15.5 M18 27.5V33 M13 33H23"));
        }
    }
}
