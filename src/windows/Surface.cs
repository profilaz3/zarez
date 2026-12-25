using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal abstract partial class Surface : Window
    {
        protected const string Ink="#1C1C1B", Muted="#676661", Soft="#F1F0EC", Edge="#E6E4DE",
            Main="#BD3814", Dark="#922707", Tint="#FDEBE3", Purple="#68559D", Lilac="#F0ECFC",
            Warn="#BB2829", Paper="#FFFFFF", Back="#FBFAF8", Clear="#00000000", Gold="#8C5615";
        protected const string Graphite="#474846", Track="#ECEBE7", Subtle="#F8F8F6", Good="#147452", Sage="#E5F4ED";
        protected const string OnFill="#FFFEFB", ActionFill="#222220", WarningFill="#B22C26";
        protected static readonly CultureInfo Inv=CultureInfo.InvariantCulture;
        protected static SolidColorBrush B(string color) => Paint.Brush(color);
        protected static Thickness M(double x=0, double y=0, double r=0, double b=0) => new Thickness(x,y,r,b);
        protected static Thickness Pad(double h,double v) => new Thickness(h,v,h,v);
        protected static Thickness All(double n) => new Thickness(n);
        protected static T MarginOf<T>(T node, double left=0, double top=0, double right=0, double bottom=0) where T:FrameworkElement
        { node.Margin=M(left,top,right,bottom);return node; }
        protected static T Center<T>(T node) where T:FrameworkElement
        { node.HorizontalAlignment=HorizontalAlignment.Center;node.VerticalAlignment=VerticalAlignment.Center;return node; }
        protected static TextBlock Label(string value, double size=14, string color=Ink, int weight=400, bool wrap=false)
        {
            return new TextBlock { Text=value??"", Foreground=B(color), FontSize=size,
                FontWeight=FontWeight.FromOpenTypeWeight(weight),
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=wrap?TextTrimming.None:TextTrimming.CharacterEllipsis,
                TextWrapping=wrap?TextWrapping.Wrap:TextWrapping.NoWrap };
        }
        protected static TextBlock Note(string value) => Label(value,13,Muted,400,true);
        // A keyboard action may replace the control under a stationary mouse.
        // Close the old popup before its owner leaves the visual tree.
        private static ToolTip openHelp;
        protected static void CloseHelp()
        {
            var tip=openHelp;
            openHelp=null;
            if(tip!=null)tip.IsOpen=false;
        }
        protected static T Help<T>(T target,string text) where T:FrameworkElement
        {
            if(String.IsNullOrWhiteSpace(text))return target;
            var tip=new ToolTip {Content=new TextBlock {Text=text,MaxWidth=365,
                TextWrapping=TextWrapping.Wrap,FontSize=14,LineHeight=21,Foreground=B(Ink)},
                Background=B(Paper),BorderBrush=B(Muted),Padding=Pad(14,10)};
            tip.Opened+=(s,e)=>openHelp=tip;
            tip.Closed+=(s,e)=>{if(openHelp==tip)openHelp=null;};
            target.ToolTip=tip;
            ToolTipService.SetInitialShowDelay(target,540);
            ToolTipService.SetShowDuration(target,20000);
            ToolTipService.SetShowOnDisabled(target,true);
            AutomationProperties.SetHelpText(target,text);
            return target;
        }
        // Visible text and accessible descriptions don't need a second
        // floating copy, especially while moving through a long list.
        protected static T Describe<T>(T target,string description) where T:FrameworkElement
        {
            target.ToolTip=null;
            AutomationProperties.SetHelpText(target,description??"");
            return target;
        }
        protected static FrameworkElement Brand(double size=34)
            =>Inline(new BrandMark(size,false),MarginOf(new BrandType(size*2.28,Ink),size*.22));
        protected static StackPanel Stack(params UIElement[] children)
        {
            var s=new StackPanel();
            foreach (var child in children) if(child!=null)s.Children.Add(child);
            return s;
        }
        protected static StackPanel Inline(params UIElement[] children)
        {
            var s=Stack(children);
            s.Orientation=Orientation.Horizontal; s.VerticalAlignment=VerticalAlignment.Center;
            return s;
        }
        protected static Grid CanvasOf(params UIElement[] children)
        {
            var g=new Grid();
            foreach(var c in children)if(c!=null)g.Children.Add(c);
            return g;
        }
        protected static Grid Row(params (UIElement node, double width)[] cells)
        {
            var g=new Grid();
            foreach(var cell in cells)
            {
                if(cell.node==null)continue;
                Grid.SetColumn(cell.node,g.ColumnDefinitions.Count);
                g.ColumnDefinitions.Add(new ColumnDefinition {Width=cell.width<0?
                    new GridLength(-cell.width,GridUnitType.Star):cell.width==0?GridLength.Auto:new GridLength(cell.width)});
                g.Children.Add(cell.node);
            }
            return g;
        }
        protected static Grid Pair(FrameworkElement left, FrameworkElement right)
            => Row((left??Space(1),-1),(right,0));
        protected static Border Box(UIElement child,string color=Paper,double radius=14,Thickness? padding=null,string stroke=null)
            => new Border { Child=child, Background=B(color),CornerRadius=new CornerRadius(stroke==null?radius:Theme.Radius(radius)),
                Padding=padding??All(0), BorderThickness=All(stroke==null?0:1),BorderBrush=B(stroke??Clear) };
        protected static Border Rule() => new Border{Height=1,Background=B(Edge)};
        protected static Border Space(double height) => new Border{Height=height,IsHitTestVisible=false};
        protected static Border Pill(string text, string bg=Tint, string fg=Main)
            => Box(Label(text,12,fg,600),bg,14,Pad(10,4));
        protected static void NameOf(FrameworkElement node,string label)
        {
            AutomationProperties.SetName(node,label??"");
            if(!String.IsNullOrEmpty(label)&&node.ToolTip==null)Help(node,label);
        }
        protected static void ShowIn(UIElement node,double offset=5)
        {
            if(!SystemParameters.ClientAreaAnimation)return;
            var t=new TranslateTransform();
            node.RenderTransform=t;
            var duration=TimeSpan.FromMilliseconds(160);
            t.BeginAnimation(TranslateTransform.YProperty,new DoubleAnimation(offset,0,duration) {
                EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop });
            node.BeginAnimation(OpacityProperty,new DoubleAnimation(.72,1,duration){FillBehavior=FillBehavior.Stop});
        }
        private static readonly Dictionary<double,ControlTemplate> buttonStyles=new Dictionary<double,ControlTemplate>();
        private static ControlTemplate ButtonSkin(double radius)
        {
            if(buttonStyles.TryGetValue(radius,out var style))return style;
            var frame=new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.CornerRadiusProperty,new CornerRadius(radius));
            frame.SetValue(Border.BackgroundProperty,new TemplateBindingExtension(Control.BackgroundProperty));
            frame.SetValue(Border.BorderBrushProperty,new TemplateBindingExtension(Control.BorderBrushProperty));
            frame.SetValue(Border.BorderThicknessProperty,new TemplateBindingExtension(Control.BorderThicknessProperty));
            frame.SetValue(Border.PaddingProperty,new TemplateBindingExtension(Control.PaddingProperty));
            var body=new FrameworkElementFactory(typeof(ContentPresenter));
            body.SetValue(VerticalAlignmentProperty,VerticalAlignment.Center);
            body.SetValue(HorizontalAlignmentProperty,new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            frame.AppendChild(body);
            style=new ControlTemplate(typeof(Button)){VisualTree=frame};
            var disabled=new Trigger {Property=IsEnabledProperty,Value=false};
            disabled.Setters.Add(new Setter(OpacityProperty,.46));
            style.Triggers.Add(disabled);
            var pressed=new Trigger {Property=ButtonBase.IsPressedProperty,Value=true};
            pressed.Setters.Add(new Setter(OpacityProperty,.8));
            style.Triggers.Add(pressed);
            buttonStyles.Add(radius,style);
            return style;
        }
        protected static Button Touch(UIElement content,Action click,string accessible, string bg=Clear,
            string over=Soft, double radius=10, Thickness? padding=null, string border=null)
        {
            var idle=B(bg==Clear?over:bg).Color;
            if(bg==Clear)idle.A=0;
            var hover=B(over).Color;
            var color=new SolidColorBrush(idle);
            var button=new Button {Content=content,Template=ButtonSkin(radius>=25?radius:Theme.Radius(radius)),Background=color,
                BorderBrush=B(border??Clear),BorderThickness=All(border==null?0:1),Padding=padding??All(0),
                HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Center,
                Cursor=Cursors.Hand,IsTabStop=true};
            AutomationProperties.SetName(button,accessible??"");
            button.Click+=(s,e)=> { e.Handled=true; CloseHelp(); click?.Invoke(); };
            Action<Color> tint=end=>{
                var start=color.Color;
                color.BeginAnimation(SolidColorBrush.ColorProperty,null);
                color.Color=end;
                if(start!=end && SystemParameters.ClientAreaAnimation && button.IsVisible)
                    color.BeginAnimation(SolidColorBrush.ColorProperty,
                        new ColorAnimation(start,end,TimeSpan.FromMilliseconds(115)){FillBehavior=FillBehavior.Stop});
            };
            button.MouseEnter+=(s,e)=>tint(hover);
            button.MouseLeave+=(s,e)=>tint(button.IsKeyboardFocused?hover:idle);
            button.GotKeyboardFocus+=(s,e)=>tint(hover);
            button.LostKeyboardFocus+=(s,e)=>tint(button.IsMouseOver?hover:idle);
            return button;
        }
        protected static Button Act(string text,Action click,string icon=null,bool primary=false,bool danger=false)
        {
            var fg=primary?(danger?OnFill:"@onAction"):danger?Warn:Ink;
            var contents=Inline(icon==null?null:MarginOf(new Glyph(icon,16,fg),0,0,8),Label(text,13.5,fg,600));
            var b=Touch(Center(contents),click,text,primary?(danger?WarningFill:ActionFill):Paper,
                primary?(danger?"#94221F":"#393834"):"#F6F5F2",10,Pad(15,8),primary?null:Edge);
            b.MinHeight=38;
            b.VerticalAlignment=VerticalAlignment.Center;
            return b;
        }
        protected static Button Tool(string icon,string label,Action run,string color=Muted,double size=34)
        {
            var b=Touch(Center(new Glyph(icon,17,color)),run,label);
            b.Width=b.Height=size; b.VerticalAlignment=VerticalAlignment.Center;
            NameOf(b,label);
            return b;
        }
        protected static Button Link(string text, Action run, string icon=null)
        {
            var b=Touch(Center(Inline(icon==null?null:MarginOf(new Glyph(icon,16,Main),0,0,7),
                Label(text,13,Main,600))),run,text,Clear,Tint,9,Pad(9,7));
            b.VerticalAlignment=VerticalAlignment.Center;
            b.HorizontalAlignment=HorizontalAlignment.Left;
            return b;
        }
        // When a segment changes, its selection follows the click. The next
        // view can arrive asynchronously from the recorder, so keep one origin.
        private string segmentKey;
        private int segmentFrom,segmentTo,segmentTime;
        private bool segmentFocus;
        protected Border Segment(string[] labels,int active,Action<int> onSelect,string side="")
        {
            var key=side+"\n"+String.Join("\n",labels);
            var group=new UniformGrid{Rows=1};
            var track=new Grid();
            var thumb=Box(null,"@segment",Theme.Crisp?5:8,null,Theme.Crisp?null:Edge);
            if(Theme.Id==Theme.Graphite)thumb.Background=Paint.RawFade("#FFFFFF","#D7DADB");
            void Select(int index,bool keyboard)
            {
                segmentKey=key;segmentFrom=active;segmentTo=index;segmentTime=Environment.TickCount;
                segmentFocus=keyboard;
                onSelect(index);
            }
            for(int i=0;i<labels.Length;i++)
            {
                track.ColumnDefinitions.Add(new ColumnDefinition());
                var index=i;
                var selected=index==active;
                var b=Touch(Center(Label(labels[i],13,selected?"@segmentInk":Muted,selected?610:500)),
                    ()=>Select(index,group.IsKeyboardFocusWithin&&InputManager.Current.MostRecentInputDevice is KeyboardDevice),
                    labels[i],Clear,selected?Clear:Theme.Night?"#12FFFFFF":"#0F000000",8,Pad(13,7));
                b.PreviewKeyDown+=(s,e)=>{
                    if(Keyboard.Modifiers!=ModifierKeys.None)return;
                    int next;
                    switch(e.Key)
                    {
                        case Key.Left: next=(index+labels.Length-1)%labels.Length;break;
                        case Key.Right: next=(index+1)%labels.Length;break;
                        case Key.Home: next=0;break;
                        case Key.End: next=labels.Length-1;break;
                        default:return;
                    }
                    e.Handled=true;
                    var target=(Button)group.Children[next];
                    if(target.IsEnabled && target.Focus() && next!=active)Select(next,true);
                };
                b.MinHeight=33;
                AutomationProperties.SetItemStatus(b,selected?"Selected":"");
                group.Children.Add(b);
            }
            Grid.SetColumn(thumb,Math.Max(0,Math.Min(active,labels.Length-1)));
            track.Children.Add(thumb);
            if(key==segmentKey && active==segmentTo && unchecked((uint)(Environment.TickCount-segmentTime))<500)
            {
                int diff=segmentFrom-active;
                segmentKey=null;
                if(segmentFocus)group.Loaded+=(s,e)=>{
                    if(group.IsVisible&&group.IsEnabled)((Button)group.Children[active]).Focus();
                };
                if(diff!=0&&SystemParameters.ClientAreaAnimation)thumb.Loaded+=(s,e)=>Slide(thumb,diff*thumb.ActualWidth,0,185);
            }
            var segment=Box(CanvasOf(track,group),"#EEEDE9",Theme.Radius(11),All(3));
            segment.VerticalAlignment=VerticalAlignment.Center;
            return segment;
        }
        protected static void Slide(UIElement target,double x,double y,double ms)
        {
            if(!SystemParameters.ClientAreaAnimation || x==0 && y==0)return;
            var move=new TranslateTransform();
            target.RenderTransform=move;
            var easing=new CubicEase{EasingMode=EasingMode.EaseOut};
            void From(DependencyProperty axis,double n)
            {
                if(n!=0)move.BeginAnimation(axis,new DoubleAnimation(n,0,TimeSpan.FromMilliseconds(ms)){
                    EasingFunction=easing,FillBehavior=FillBehavior.Stop});
            }
            From(TranslateTransform.XProperty,x);
            From(TranslateTransform.YProperty,y);
        }
        protected static Button Toggle(bool on,string name,Action<bool> changed)
        {
            var knob=new Ellipse {Width=16,Height=16,Fill=B("@knob"),HorizontalAlignment=HorizontalAlignment.Left};
            var position=new TranslateTransform(on?18:0,0);
            knob.RenderTransform=position;
            var track=Box(knob,on?"#DA4017":"#90908D",13,All(3));
            track.Width=40;track.Height=22;
            Button b=null;
            b=Touch(track,()=>{
                on=!on;
                track.Background=B(on?"#DA4017":"#90908D");
                double origin=position.X;
                position.BeginAnimation(TranslateTransform.XProperty,null);
                position.X=on?18:0;
                if(SystemParameters.ClientAreaAnimation)position.BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(origin,position.X,TimeSpan.FromMilliseconds(145)){
                        EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
                AutomationProperties.SetItemStatus(b,on?"On":"Off");
                changed(on);
            },name,Clear,Soft,14,All(4));
            b.VerticalAlignment=VerticalAlignment.Center;
            AutomationProperties.SetItemStatus(b,on?"On":"Off");
            return b;
        }
        protected static TextBox Input(string value,string hint,bool multi=false,double min=38,bool copyOnly=false)
        {
            var text=new TextBox{
                Text=value??"",FontSize=14,Foreground=B(Ink),Background=B(Paper),MaxLength=40000,
                CaretBrush=B(Main),SelectionBrush=B("#F99C72"),BorderThickness=All(0),
                VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center,
                Padding=multi?All(12):Pad(10,7),MinHeight=min,AcceptsReturn=multi,
                IsReadOnly=copyOnly, IsUndoEnabled=!copyOnly,
                TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,
                VerticalScrollBarVisibility=multi?ScrollBarVisibility.Auto:ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Hidden};
            // The default disabled brush is white even in a dark dialog.
            text.Resources[SystemColors.ControlBrushKey]=B(Paper);
            text.Resources[SystemColors.GrayTextBrushKey]=B(Muted);
            AutomationProperties.SetName(text,hint);
            return text;
        }
        protected static Border Field(TextBox text,string placeholder="")
        {
            var ghost=Label(placeholder,14,"#777571",400,true);
            ghost.IsHitTestVisible=false;
            ghost.Margin=Pad(12,10);
            ghost.VerticalAlignment=text.AcceptsReturn?VerticalAlignment.Top:VerticalAlignment.Center;
            ghost.Visibility=text.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            text.Background=Brushes.Transparent;
            text.TextChanged+=(s,e)=>ghost.Visibility=text.Text.Length==0?Visibility.Visible:Visibility.Collapsed;
            var b=Box(CanvasOf(ghost,text),Paper,10,All(1),Edge);
            text.GotKeyboardFocus+=(s,e)=>b.BorderBrush=B(Main);
            text.LostKeyboardFocus+=(s,e)=>b.BorderBrush=B(Edge);
            return b;
        }
        protected static ScrollViewer Scroll(UIElement content)
            => new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Focusable=false,
                PanningMode=PanningMode.VerticalOnly,CanContentScroll=false};
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attr,ref int val,int length);
        protected void StyleWindow()
        {
            Background=B(Back); Foreground=B(Ink);
            Resources["BodyInk"]=B(Ink); Resources["SheetColor"]=B(Paper);
            Resources["MutedInk"]=B(Muted); Resources["ScrollInk"]=B("#C5C3BD");
            Resources["Hairline"]=B(Edge);Resources["FocusInk"]=B(Main);
            var hwnd=new WindowInteropHelper(this).Handle;
            if(hwnd==IntPtr.Zero)return;
            var c=B(Back).Color;
            int corner=2, dark=Theme.Night?1:0, caption=c.R|(c.G<<8)|(c.B<<16);
            DwmSetWindowAttribute(hwnd,20,ref dark,4);
            DwmSetWindowAttribute(hwnd,33,ref corner,4);
            DwmSetWindowAttribute(hwnd,35,ref caption,4);
        }
        protected Surface()
        {
            Title=Pack.Name;
            using(var stream=typeof(Surface).Assembly.GetManifestResourceStream("Controls.xaml"))
                if(stream!=null)Resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream));
            StyleWindow();
            var fonts=System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Fonts");
            FontFamily=System.IO.Directory.Exists(fonts)?
                new FontFamily(new Uri(fonts+System.IO.Path.DirectorySeparatorChar),
                    "./#Inter, Segoe UI Variable Text, Segoe UI, Noto Sans, DejaVu Sans, Tahoma"):
                new FontFamily("Segoe UI Variable Text, Segoe UI, Noto Sans, Tahoma");
            FontSize=14;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
            UseLayoutRounding=true;
            SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Display);
            SourceInitialized+=(s,e)=>StyleWindow();
        }
    }
}
