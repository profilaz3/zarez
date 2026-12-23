using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace VoiceDesktop
{
    // The miniatures share the recorder's geometry and colour table. Drawing a
    // different theme here never changes the live theme or starts an audio clock.
    internal sealed class ThemeSample : FrameworkElement
    {
        private readonly int id;
        internal ThemeSample(int id,double height)
        {
            this.id=id;
            Height=height;
            IsHitTestVisible=false;
        }
        protected override void OnRender(DrawingContext dc)
        {
            double w=ActualWidth,h=ActualHeight;
            if(w<42||h<30)return;
            Brush Ink(string token)=>Paint.Raw(Theme.Color(token,id));
            bool strip=id==Theme.Contrast;
            double r=strip?4:7,rail=Math.Round(w*.214);
            var frame=new Rect(.5,.5,w-1,h-1);
            var clip=new RectangleGeometry(frame,r,r);
            dc.PushClip(clip);
            dc.DrawRectangle(Ink("#FBFAF8"),null,new Rect(0,0,w,h));
            dc.DrawRectangle(Ink("#F5F4F0"),null,new Rect(0,0,rail,h));
            dc.DrawRectangle(Ink("@railRule"),null,new Rect(rail-1,0,1,h));
            double unit=Math.Min(w/146,h/77);
            void Line(Brush color,double x,double y,double length,double stroke)
                =>dc.DrawRoundedRectangle(color,null,new Rect(x,y,length,stroke),stroke/2,stroke/2);
            // Wordmark and the current section, then the navigation rows.
            dc.PushTransform(new TranslateTransform(rail*.12,4*unit));
            dc.PushTransform(new ScaleTransform(.2*unit,.2*unit));
            foreach(var path in Pack.SmallLogo)dc.DrawGeometry(Paint.Raw(Pack.Signal),null,Paint.Shape(path));
            dc.Pop();dc.Pop();
            Line(Ink("@railInk"),rail*.51,h*.113,rail*.3,2.6*unit);
            dc.DrawRoundedRectangle(Ink("@railItem"),null,
                new Rect(strip?0:rail*.09,h*.25,strip?rail:rail*.82,h*.128),strip?0:2,strip?0:2);
            if(strip)dc.DrawRectangle(Ink("#F54B22"),null,new Rect(0,h*.25,1.7*unit,h*.128));
            for(int i=0;i<4;i++)
            {
                double y=h*(.30+.133*i);
                dc.PushOpacity(i==0?1:.52);
                Line(Ink(i==0?"@railActive":"@railIcon"),rail*.2,y,2.5*unit,2.5*unit);
                Line(Ink(i==0?"@railInk":"@railText"),rail*.37,y,rail*(i==2?.28:.4),2*unit);
                dc.Pop();
            }
            double x=rail+7*unit,width=w-rail-14*unit,center=x+width/2,mid=h*.477;
            Line(Ink("#1C1C1B"),x,h*.11,width*.27,3.3*unit);
            Line(Ink("#EEEDE9"),x+width*.69,h*.093,width*.31,5.6*unit);
            Line(Ink("@segment"),x+width*.70,h*.105,width*.14,3.9*unit);
            var card=new Rect(x,h*.23,width,h*.50);
            dc.DrawRoundedRectangle(Ink(strip?"#F7F6F3":"#FFFFFF"),new Pen(Ink("#E6E4DE"),.72),card,r*.66,r*.66);
            var signal=Ink("@wave");
            foreach(int side in new[]{-1,1})
            {
                dc.PushTransform(new TranslateTransform(center,mid));
                dc.PushTransform(new ScaleTransform(side*width/100,h/77));
                if(strip)
                {
                    for(int j=0;j<14;j++)
                    {
                        double len=1.3+7*Math.Exp(-Math.Pow((j-5)/2.3,2))+2*Math.Exp(-Math.Pow(j-10,2));
                        Line(j<2?Ink("@record"):signal,14+2.42*j,-len,1.15,2*len);
                    }
                }
                else for(int k=0;k<3;k++)
                {
                    dc.PushOpacity(.96-k*.22);
                    dc.PushTransform(new ScaleTransform(1,1-k*.36));
                    dc.DrawGeometry(null,new Pen(signal,1.12),Paint.Shape("M12 0 C19 -1 19 -9 25 -8 S32 10 39 6 S43 0 47 0"));
                    dc.Pop();dc.Pop();
                }
                dc.Pop();dc.Pop();
            }
            dc.DrawEllipse(null,new Pen(Ink(strip?"@record":"@ticks"),.85),new Point(center,mid),11*unit,11*unit);
            dc.DrawEllipse(Ink("@mic"),null,new Point(center,mid),9.4*unit,9.4*unit);
            dc.PushTransform(new TranslateTransform(center-5.2*unit,mid-5.2*unit));
            dc.PushTransform(new ScaleTransform(10.4*unit/36,10.4*unit/36));
            MicrophoneSymbol.Draw(dc,Ink("@micInk"));
            dc.Pop();dc.Pop();
            for(int i=0;i<3;i++)
            {
                double start=x+i*width*.35;
                Line(Ink("#E6E4DE"),start,h*.817,width*.24,2*unit);
                Line(Ink("@plot"),start,h*.879,width*(.10+i*.028),2.3*unit);
            }
            dc.Pop();
            dc.DrawRoundedRectangle(null,new Pen(Paint.Brush("#E6E4DE"),1),frame,r,r);
        }
    }

    internal sealed partial class Desk
    {
        private int focusTheme=-1;
        private void ChooseTheme(int id)
        {
            if(busy||id==(focusTheme>=0?focusTheme:pref.theme))return;
            focusTheme=id;
            Set("theme",id);
        }
        private FrameworkElement Appearance()
        {
            var follow=Toggle(pref.theme==Theme.SystemDefault,"Follow Windows",
                on=>ChooseTheme(on?Theme.SystemDefault:Theme.Id));
            Help(follow,"Use the Windows light or dark app setting. Choose a theme to switch it off.");
            var heading=Pair(Label("Appearance",14,Ink,610),
                Inline(MarginOf(Label("Follow Windows",13,Muted,530),0,0,6),follow));
            var grid=new UniformGrid {Rows=1,Columns=Theme.Names.Length-1};
            double space=compact?2:4;
            int selected=Theme.Id;
            // A single tab stop for the group. Return focus after the tray
            // acknowledges the setting and the controls have been rebuilt.
            AutomationProperties.SetAutomationId(follow,"FollowWindows");
            var previous=Keyboard.FocusedElement as Button;
            string focused=previous==null?"":AutomationProperties.GetAutomationId(previous);
            bool selecting=focusTheme>=0&&focusTheme==pref.theme;
            // Settings can arrive twice (the command reply and a tray refresh).
            // Keep focus even if the next reply precedes this view's Loaded event.
            Button restore=selecting?(focusTheme==0?follow:null):
                focused=="FollowWindows"?follow:null;
            for(int n=Theme.Light;n<Theme.Names.Length;n++)
            {
                int id=n;
                bool current=selected==id;
                string name=Theme.Names[id];
                var sample=new ThemeSample(id,compact?55:76);
                var title=Center(Inline(current?MarginOf(new Glyph("check",14,Main,2.45),0,0,4):null,
                    Label(name,compact?12:13,current?Main:Ink,current?650:530)));
                var tile=Touch(Stack(sample,MarginOf(title,0,7,0,2)),()=>ChooseTheme(id),name+" theme",
                    current?Paper:Clear,current?Paper:Soft,12,All(4),current?Main:Clear);
                tile.Margin=Pad(space,0);
                tile.BorderThickness=All(2);
                tile.IsTabStop=current;
                AutomationProperties.SetAutomationId(tile,"Theme"+name);
                AutomationProperties.SetItemStatus(tile,current?(pref.theme==0?"Selected by Windows":"Selected"):"");
                tile.PreviewKeyDown+=(s,e)=>{
                    if(Keyboard.Modifiers!=ModifierKeys.None)return;
                    int target;
                    switch(e.Key)
                    {
                        case Key.Right:target=id==Theme.Graphite?Theme.Light:id+1;break;
                        case Key.Left:target=id==Theme.Light?Theme.Graphite:id-1;break;
                        case Key.Home:target=Theme.Light;break;
                        case Key.End:target=Theme.Graphite;break;
                        default:return;
                    }
                    e.Handled=true;
                    if(target!=id&&((Button)grid.Children[target-1]).Focus())ChooseTheme(target);
                };
                if(selecting?id==focusTheme:focused=="Theme"+name)restore=tile;
                grid.Children.Add(tile);
            }
            if(restore!=null)restore.Loaded+=(s,e)=>{
                if(!restore.IsVisible||!restore.IsEnabled||sheet!=null)return;
                if(restore.Focus()&&selecting&&focusTheme==pref.theme)
                {
                    focusTheme=-1;
                    if(restore!=follow)ShowIn(restore,2);
                }
            };
            meters.Add(()=>grid.IsEnabled=follow.IsEnabled=!busy);
            return Stack(MarginOf(heading,2,17,0,7),MarginOf(grid,-space,0,-space));
        }
    }
}
