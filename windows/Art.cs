using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal static class Paint
    {
        private static readonly Dictionary<string, SolidColorBrush> cache = new Dictionary<string, SolidColorBrush>();
        internal static SolidColorBrush Brush(string hex)=>Raw(Theme.Color(hex));
        internal static SolidColorBrush Raw(string hex)
        {
            if (!cache.TryGetValue(hex, out var b))
            {
                b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
                b.Freeze();
                cache[hex] = b;
            }
            return b;
        }
        // Only paths from the embedded icon set are used here.
        private static readonly Dictionary<string, Geometry> paths = new Dictionary<string, Geometry>();
        internal static Geometry Shape(string d)
        {
            if(!paths.TryGetValue(d,out var g))
            {
                g=Geometry.Parse(d);
                g.Freeze();
                paths[d]=g;
            }
            return g;
        }
        internal static LinearGradientBrush RawFade(string start,string end,double angle=90)
        {
            var gradient=new LinearGradientBrush(Raw(start).Color,Raw(end).Color,angle);
            gradient.Freeze();
            return gradient;
        }
        internal static LinearGradientBrush Fade(string start, string end, double angle = 90)
            => new LinearGradientBrush(Brush(start).Color, Brush(end).Color, angle);
    }

    internal sealed class Glyph : FrameworkElement
    {
        private static readonly Dictionary<string, Geometry> paths = new Dictionary<string, Geometry>();
        private readonly Geometry shape;
        private readonly Pen ink;
        internal Glyph(string key, double size, string color, double stroke = 1.85)
        {
            Width = Height = size;
            IsHitTestVisible = false;
            VerticalAlignment = VerticalAlignment.Center;
            if (!paths.TryGetValue(key, out shape)) paths[key] = shape = Paint.Shape(Pack.Path(key));
            ink = new Pen(Paint.Brush(color), stroke) {
                StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            ink.Freeze();
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.PushTransform(new ScaleTransform(ActualWidth / 24, ActualHeight / 24));
            dc.DrawGeometry(null, ink, shape);
            dc.Pop();
        }
    }

    // The vector paths also generate the exported SVGs and the Windows ICO.
    internal sealed class BrandType : FrameworkElement
    {
        private readonly Brush ink;
        internal BrandType(double width, string foreground)
        {
            Width=width;
            Height=width*49/176;
            ink=Paint.Brush(foreground);
            IsHitTestVisible=false;
            VerticalAlignment=VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(this,Pack.Name);
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.PushTransform(new ScaleTransform(ActualWidth/176,ActualHeight/49));
            dc.DrawGeometry(ink,null,Paint.Shape(Pack.Lettering));
            dc.Pop();
        }
    }

    internal sealed class BrandMark : FrameworkElement
    {
        public static readonly DependencyProperty PulseProperty =
            DependencyProperty.Register("Pulse",typeof(double),typeof(BrandMark),
                new FrameworkPropertyMetadata(0d,FrameworkPropertyMetadataOptions.AffectsRender));
        public double Pulse { get=>(double)GetValue(PulseProperty);set=>SetValue(PulseProperty,value); }
        private readonly bool tile;
        internal BrandMark(double size,bool tile=true)
        {
            this.tile=tile;
            Width=Height=size;
            VerticalAlignment=VerticalAlignment.Center;
            IsHitTestVisible=false;
        }
        internal void Sound()
        {
            if(!SystemParameters.ClientAreaAnimation)return;
            BeginAnimation(PulseProperty,new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(1050)){
                FillBehavior=FillBehavior.Stop
            });
        }
        protected override void OnRender(DrawingContext dc)
        {
            dc.PushTransform(new ScaleTransform(ActualWidth/64,ActualHeight/64));
            if(tile)dc.DrawRoundedRectangle(Paint.Raw(Pack.Signal),null,new Rect(0,0,64,64),16,16);
            else dc.PushTransform(new ScaleTransform(1.35,1.35,32,32));
            var strokes=ActualWidth<=24?Pack.SmallLogo:Pack.Logo;
            var color=Paint.Raw(tile?Pack.Porcelain:Pack.Signal);
            double t=Pulse;
            for(int i=0;i<strokes.Length;i++)
            {
                double beat=Math.Sin(Math.PI*t);
                if(i<2)
                {
                    double amount=1+(i==0?.65:.39)*beat*Math.Sin(6*Math.PI*t-i*1.33);
                    dc.PushTransform(new ScaleTransform(1,amount,32,26));
                }
                else dc.PushTransform(new RotateTransform(-5*beat*Math.Sin(Math.PI*t*2),37,32));
                dc.DrawGeometry(color,null,Paint.Shape(strokes[i]));
                dc.Pop();
            }
            if(!tile)dc.Pop();
            dc.Pop();
        }
    }

}
