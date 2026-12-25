using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal static class Entry
    {
        [STAThread] public static int Main(string[] args)
        {
#if WINDOW_TESTS
            return WindowTests.Run(args);
#else
            if(args.Length==2&&args[0]=="--check-updates"&&Int32.TryParse(args[1],out int owner))
                return AppUpdate.Tray(owner);
            if (args.Length<1 || args.Length>3 || args[0]!="--desktop"&&args[0]!="--answer")return 0;
            if(args.Length>=2&&Int32.TryParse(args[1],out int initial))Theme.Apply(initial);
            if(args[0]=="--answer")return AnswerCard.Run();
            var app=new Application();
            var window=new Desk();
            if(args.Last()=="--minimized")
            {
                // CenterScreen can be evaluated against the minimized icon.
                // Position the window once, on the first user restore.
                double width=window.Width,height=window.Height;
                void Restore(object sender,EventArgs argsChanged)
                {
                    if(window.WindowState!=WindowState.Normal)return;
                    window.StateChanged-=Restore;
                    window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>{
                        if(!window.IsVisible || window.WindowState!=WindowState.Normal)return;
                        var work=SystemParameters.WorkArea;
                        window.Width=Math.Min(width,work.Width);
                        window.Height=Math.Min(height,work.Height);
                        window.Left=work.Left+(work.Width-window.Width)/2;
                        window.Top=work.Top+(work.Height-window.Height)/2;
                    }));
                }
                window.StateChanged+=Restore;
                window.ShowActivated=false;
                window.WindowState=WindowState.Minimized;
            }
            return app.Run(window);
#endif
        }
    }

    internal sealed partial class Desk : Surface
    {
        private readonly Bridge pipe;
        private readonly Grid root=new Grid(), layout=new Grid();
        private readonly Border rail=new Border(), content=new Border();
        private readonly ScrollViewer scroll;
        private readonly Border shade=Box(null,"#59211D19",0);
        private readonly Border toast=Box(null,"#282725",11,Pad(17,11));
        private readonly DispatcherTimer toastTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3.3)};
        private readonly List<Action> meters=new List<Action>();
        private Action sheetMeter, afterClose;
        private IInputElement beforeSheet;
        private string sheet, route="home", part="", tentative="", tab="General", query="";
        private State data;
        private Prefs pref => data.settings;
        private Message live=new Message{live="idle"};
        private bool busy => toolBusy || live.live!="idle" && live.live!="testing";
        private bool recording => live.live=="recording" || live.live=="learning" || live.live=="waiting";
        private bool first => String.IsNullOrEmpty(data.speech.selected);
        private bool narrow => ActualWidth<934;
        private bool compact => ActualWidth<749;
        private bool motion => SystemParameters.ClientAreaAnimation;
        private int layoutKind=-1;
        private TextBox search;
        private Action<string> filter;
        private BrandMark mark;
        private bool closing;

        internal Desk()
        {
            pipe=new Bridge(this,Receive);
            var work=SystemParameters.WorkArea;
            Width=Math.Min(work.Width-24,1090);
            Height=Math.Min(work.Height-36,782);
            MinWidth=Math.Min(630,work.Width); MinHeight=Math.Min(535,work.Height);
            rail.BorderThickness=M(0,0,1,0);
            content.MaxWidth=1020;
            content.HorizontalAlignment=HorizontalAlignment.Stretch;
            scroll=Scroll(content);
            layout.ColumnDefinitions.Add(new ColumnDefinition{Width=GridLength.Auto});
            layout.ColumnDefinitions.Add(new ColumnDefinition());
            layout.Children.Add(rail);
            Grid.SetColumn(scroll,1);
            layout.Children.Add(scroll);
            root.Children.Add(layout);
            shade.Visibility=Visibility.Collapsed;
            shade.Padding=All(22);
            shade.MouseLeftButtonDown+=(s,e)=>{if(e.OriginalSource==shade)Leave();};
            root.Children.Add(shade);
            toast.Margin=All(22);
            toast.HorizontalAlignment=HorizontalAlignment.Center;
            toast.VerticalAlignment=VerticalAlignment.Bottom;
            toast.IsHitTestVisible=false;
            toast.Visibility=Visibility.Collapsed;
            toast.MaxWidth=500;
            root.Children.Add(toast);
            toastTimer.Tick+=(s,e)=>{toastTimer.Stop();toast.Visibility=Visibility.Collapsed;};
            PaintWindow();
            Content=root;
            content.Child=Center(new BrandMark(48,false));
            Loaded+=(s,e)=>{
#if WINDOW_TESTS
                OnTestLoaded?.Invoke();
#else
                pipe.Attach();
#endif
            };
            SizeChanged+=(s,e)=>{
                // A transcript can finish while the window is minimized. Resize
                // the same editor on restore, preserving selection and undo.
                if(route=="recordings" && HasRecordingDraft && editRecording && recordingEditor!=null)
                    recordingEditor.Height=RecordingEditorHeight;
                var kind=compact?0:narrow?1:2;
                if(data==null || layoutKind==kind)return;
                layoutKind=kind;
                Render();
            };
            PreviewKeyDown+=Keys;
#if !WINDOW_TESTS
            Activated+=(s,e)=>RefreshMemory(true);
            memoryTimer.Tick+=(s,e)=>RefreshMemory(false);
            memoryTimer.Start();
            Loaded+=(s,e)=>StartUpdates();
#endif
            Closing+=(s,e)=>{
                if(pipe.Ended&&toolBusy)
                {
                    toolRequest.TrySetResult("The recorder closed.");
                    CancelTool();
                }
                if(toolBusy){Notify("Finish or cancel the current task first.");e.Cancel=true;return;}
                if(!MayCloseRecordings()||!MayClosePrompts()){e.Cancel=true;return;}
                closing=true;updates.Stop();updateJob?.Cancel();memoryTimer.Stop();toastTimer.Stop();CloseRecordings();
            };
        }
#if WINDOW_TESTS
        internal Action OnTestLoaded;
        internal Action<object[]> TestSend;
#endif
        private void Send(params object[] fields)
        {
#if WINDOW_TESTS
            TestSend?.Invoke(fields);
#else
            pipe.Send(fields);
#endif
        }
        private void Set(string key,object value)
        {
            if(busy){Notify("Finish the current task first.");return;}
            Send("setting",key,value is bool b?(b?1:0):value);
        }
        private static long N(object value) => Convert.ToInt64(value, Inv);
        private static string S(object value) => Convert.ToString(value, Inv)??"";
        private static string T(long ms) => ms<1000?ms+" ms":(ms/1000d).ToString("0.00",Inv)+" s";
        private static string SizeOf(long bytes) => bytes>=1000000000?
            (bytes/1e9).ToString("0.00",Inv)+" GB":Math.Ceiling(bytes/1e6)+" MB";
        private static string Clock(long ms) => ms/60000+":"+((ms/1000)%60).ToString("00");
        private static string ShortTime(object value)
        {
            var v=S(value);
            return v.Length==8&&v[2]==':'?v.Substring(0,5):v;
        }
        private void Notify(string text)
        {
            if(String.IsNullOrWhiteSpace(text))return;
            toast.Child=Label(text,13,OnFill,500,true);
            toast.Visibility=Visibility.Visible;
            ShowIn(toast,4);
            toastTimer.Stop();toastTimer.Start();
        }
        private void Keys(object sender, KeyEventArgs e)
        {
            if(data==null)return;
            if(e.Key==Key.Escape && sheet!=null){Leave();e.Handled=true;return;}
            if(preparing)return;
            if(sheet==null&&started&&e.Key==Key.F&&Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift))
            {KnowledgeSearch();e.Handled=true;return;}
            if(sheet==null&&e.Key==Key.B&&Keyboard.Modifiers==ModifierKeys.Control&&
                (recordStage==RecordStage.Listening||recordStage==RecordStage.Paused)){AddBookmark();e.Handled=true;return;}
            if(route=="recordings"&&sheet==null&&RecordingKeys(e))return;
            if(sheet=="commandMenu"&&e.Key==Key.K&&Keyboard.Modifiers==ModifierKeys.Control){Dismiss();e.Handled=true;return;}
            if(sheet!=null || Keyboard.Modifiers!=ModifierKeys.Control)return;
            int digit=e.Key>=Key.D1&&e.Key<=Key.D9?e.Key-Key.D1:e.Key>=Key.NumPad1&&e.Key<=Key.NumPad9?e.Key-Key.NumPad1:-1;
            if(digit>=0&&digit<pages.Length&&started){OpenPage(pages[digit]);e.Handled=true;return;}
            switch(e.Key)
            {
                case Key.OemComma: Go("settings");break;
                case Key.K: if(!started)return; CommandMenu();break;
                case Key.M:
                    if(first)OpenGuide();
                    else if(started){Go("models");search?.Focus();search?.SelectAll();}
                    break;
                case Key.F: if(search==null)return; search.Focus();search.SelectAll();break;
                case Key.Enter: if(route!="writing")return; TryPrompt();break;
                case Key.S: if(route!="writing")return; SavePrompt();break;
                default:return;
            }
            e.Handled=true;
        }
        private void Go(string dest,bool refresh=true,int trial=0)
        {
            if(toolBusy)return;
            if(dest.StartsWith("auto-meet-",StringComparison.Ordinal))dest=dest.Substring(5);
            if(dest.StartsWith("meet-",StringComparison.Ordinal)){OpenMeetPage(dest);return;}
            if(preparing)return;
            // Recording continues on every page. Only a review of a call that
            // has not started belongs to the Recordings page.
            if(dest!="recordings" && LinkedNow && !AutomaticMeet && !SessionActive)DetachMeet();
            if(sheet=="details")Dismiss();
            if(sheet!=null)Dismiss();
            if(route=="mic")Send("stopMeter");
            if(dest=="googleMeet"){dest="settings";tab="Meetings";openMeetSetup=true;}
            if(dest=="buttons"){tab="Controls";dest="settings";}
            if(dest=="teach"){dest="book";openRule=true;}
            if(dest=="commands"){dest="book";commandList=true;}
            else commandList=false;
            if(dest!="models"||trial!=trialMode){choosingStream=false;catalogQuery="";requestedMode=0;}
            trialMode=trial;
            if(trial!=0){trialOrder=0;started=true;}
            route=dest;
            query="";
            if(data==null)return;
            if(dest=="home" && first && !started)route="models";
            if(route!="models")started=true;
            if(route=="models")PickDefaults();
            if(route=="recordings")EnterRecordings();
            Render(true);
            if(refresh&&route=="models")RefreshMemory(true);
            if(refresh && (route=="mic" || route=="models" || route=="recordings"))Send("refresh");
        }
        private TextBlock navRecording,navDownload,navSession;
        private string lastNav;
        private int lastSlot=-1;
        private Button Nav(string title,string icon,string dest,int slot)
        {
            bool selected=dest==route||dest=="settings"&&(route=="mic"||route=="stats");
            var text=Label(title,14,selected?"@railInk":"@railText",selected?630:510);
            var glyph=new Glyph(icon,19.5,selected?"@railActive":"@railIcon",selected?2.15:1.85);
            TextBlock liveLabel=null;
            if(dest=="home"||dest=="models"||dest=="recordings")
            {
                liveLabel=Label("",narrow?14:11.5,"@railActive",610);
                liveLabel.Visibility=Visibility.Collapsed;
                liveLabel.HorizontalAlignment=HorizontalAlignment.Right;
                if(dest=="home")navRecording=liveLabel;
                else if(dest=="recordings")navSession=liveLabel;
                else navDownload=liveLabel;
            }
            var row=narrow?CanvasOf(Center(glyph),liveLabel==null?null:MarginOf(liveLabel,0,0,-5,14)):
                Row((MarginOf(glyph,0,0,12),0),(text,-1),(liveLabel,0));
            bool strip=Theme.Crisp;
            var stripe=selected&&strip?new Border {Background=B(Pack.Signal),Width=4,HorizontalAlignment=HorizontalAlignment.Left}:null;
            var shade=Box(stripe,selected?"@railItem":Clear,strip?0:11,null,selected&&!strip?Edge:null);
            var item=CanvasOf(shade,MarginOf(row,narrow?10:strip?19:13,0,narrow?10:strip?26:12));
            item.Height=42;
            var b=Touch(item,()=>OpenPage(dest),title,Clear,selected?Clear:"#EBE9E4",strip?0:11);
            b.Height=42;
            b.Margin=M(0,2,0,2);
            int number=Array.IndexOf(pages,dest);
            Help(b,(narrow?title+"   ·   ":"")+(number>=0?"Ctrl+"+(number+1):dest=="knowledge"?"Ctrl+Shift+F":"Ctrl+,"));
            if(selected)
            {
                AutomationProperties.SetItemStatus(b,"Current");
                if(lastSlot>=0 && lastSlot/10==slot/10 && lastSlot!=slot)
                    Slide(shade,0,(lastSlot-slot)*46,174);
                lastSlot=slot;
            }
            return b;
        }
        private void Sidebar()
        {
            if(route=="models"&&!started)
            {
                rail.Visibility=Visibility.Collapsed;
                return;
            }
            rail.Visibility=Visibility.Visible;
            string key=route+(narrow?"-small":"")+"-"+Theme.Id;
            if(lastNav==key)return;
            lastNav=key;
            rail.Width=narrow?74:204;
            rail.Padding=narrow?Pad(11,12):Theme.Crisp?M(8,22,0,22):Pad(14,22);
            var body=new DockPanel();
            mark=new BrandMark(narrow?29:33,false);
            var top=Touch(narrow?(UIElement)Center(mark):Inline(mark,MarginOf(new BrandType(77,"@railInk"),8)),
                ()=>Go("home"),Pack.Name,Clear,Clear,8,Pad(narrow?0:Theme.Crisp?17:11,4));
            top.MouseEnter+=(s,e)=>mark.Sound();
            DockPanel.SetDock(top,Dock.Top);
            body.Children.Add(MarginOf(top,0,0,0,narrow?15:24));
            var divider=Rule();
            divider.Background=B("@railRule");
            var bottom=Stack(MarginOf(divider,Theme.Crisp?16:10,6,Theme.Crisp?24:10,12),
                Nav("Models","models","models",11),Nav("Settings","settings","settings",12));
            DockPanel.SetDock(bottom,Dock.Bottom);
            body.Children.Add(bottom);
            var links=Stack(Nav("Dictate","audio-lines","home",0),Nav("Recordings","headphones","recordings",1),
                Nav("History","history","history",2),Nav("Writing","pen-line","writing",3),
                Nav("Dictionary","book-open","book",4),Nav("Search","search","knowledge",5));
            body.Children.Add(Scroll(links));
            rail.Child=body;
        }
        private void UpdateSidebar()
        {
            if(rail.Visibility!=Visibility.Visible)return;
            void Readout(TextBlock label,string value)
            {
                var visibility=value==null?Visibility.Collapsed:Visibility.Visible;
                if(label.Visibility!=visibility)label.Visibility=visibility;
                if(value!=null&&label.Text!=value)label.Text=value;
            }
            if(navRecording!=null)
            {
                string session=!SessionActive||asking||route=="recordings"?null:recordStage==RecordStage.Listening||recordStage==RecordStage.Paused?
                    Clock(elapsedSession):"Working";
                bool show=recording&&route!="home";
                Readout(navRecording,!show?null:narrow?"•":Clock(live.ms));
                Readout(navSession,session!=null?narrow?"•":session:route=="recordings"||!HasUnsavedRecordings?null:narrow?"•":"Draft");
            }
            if(navDownload!=null)
            {
                var m=transfer.Length==0||route=="models"?null:data.Find(transfer);
                Readout(navDownload,m==null?null:narrow?"•":Math.Min(100,Math.Floor(transferred*100d/Math.Max(1,m.bytes)))+"%");
            }
        }
        private bool started;
        private void Render(bool change=false)
        {
            if (data==null || closing)return;
            CloseHelp();
            if(route!="settings"||tab!="General")focusTheme=-1;
            var previous=scroll.VerticalOffset;
            bool restoreSearch=!change&&route=="models"&&search?.IsKeyboardFocusWithin==true;
            int caret=restoreSearch?search.SelectionStart:0,length=restoreSearch?search.SelectionLength:0;
            meters.Clear();search=null;filter=null;
            Sidebar();
            bool setup=route=="models" && !started;
            content.Padding=setup?Pad(compact?16:25,18):compact?Pad(19,route=="models"?15:19):Pad(34,27);
            content.VerticalAlignment=setup?VerticalAlignment.Center:VerticalAlignment.Top;
            FrameworkElement view;
            switch(route)
            {
                case "home":view=Home();break;
                case "recordings":view=RecordingsPage();break;
                case "history":view=History();break;
                case "writing":view=Writing();break;
                case "book":view=DictionaryPage();break;
                case "stats":view=Statistics();break;
                case "settings":view=SettingsPage();break;
                case "mic":view=Microphones();break;
                default:route="models";view=setup?Guide():Models();break;
            }
            content.Child=view;
            if(restoreSearch&&search!=null){search.Focus();search.Select(caret,length);}
            scroll.ScrollToVerticalOffset(change?0:previous);
            if(change)ShowIn(view);
            LiveUI();
            if(sheet=="hardware")ViewHardware();
            else if(sheet=="details")refreshFacts?.Invoke();
            if(openRule){openRule=false;RuleEditor(null,true);}
            if(openMeetSetup){openMeetSetup=false;GoogleMeetSetup();}
        }
        private FrameworkElement Header(string title,FrameworkElement action=null)
            => MarginOf(Pair(Label(title,compact?25:29,Ink,660),action),0,0,0,21);
        private static Border ListPanel(UIElement child,double radius,Thickness padding)
        {
            var box=Box(child,Paper,Theme.Crisp?0:radius,padding,Edge);
            if(Theme.Crisp)box.BorderThickness=M(0,1,0,1);
            if(Theme.Id==Theme.Frost)box.Background=Paint.RawFade("#FFFFFF","#F3F7FE",65);
            return box;
        }
        private static Border Group(params FrameworkElement[] items)
        {
            var list=Stack();
            foreach(var child in items)
            {
                if(child==null)continue;
                if(list.Children.Count!=0)list.Children.Add(Rule());
                list.Children.Add(child);
            }
            return ListPanel(list,16,Pad(Theme.Crisp?6:17,3));
        }
        private static FrameworkElement Section(string title) => MarginOf(Label(title,13,Muted,600),2,17,0,9);
        private static FrameworkElement Item(string label,FrameworkElement action,string detail=null,string hint=null,string icon=null)
        {
            var lines=Stack(Label(label,14,Ink,550),detail==null?null:MarginOf(Label(detail,12.5,Muted,400,true),0,3));
            lines.VerticalAlignment=VerticalAlignment.Center;
            var row=Row((icon==null?null:new Glyph(icon,17,Muted),29),(MarginOf(lines,0,0,11),-1),(action,0));
            row.MinHeight=detail==null?48:58;
            row.Background=B(Clear);row.Margin=Pad(0,3);
            if(hint!=null)Help(action,hint);
            return Help(row,hint);
        }
        // Escape, the close button and a click outside. A dialog with typed text
        // can hold once and say so.
        private Func<bool> holdSheet;
        private void Leave()
        {
            if(holdSheet?.Invoke()!=true)Dismiss();
        }
        private void Dismiss()
        {
            if(sheet==null)return;
            CloseHelp();
            var finished=afterClose;
            sheet=null;sheetMeter=null;afterClose=null;holdSheet=null;
            shade.Child=null;shade.Visibility=Visibility.Collapsed;
            layout.IsEnabled=true;
            if(beforeSheet!=null)Keyboard.Focus(beforeSheet);
            beforeSheet=null;
            finished?.Invoke();
            if(themePending&&sheet==null)Dispatcher.BeginInvoke(new Action(ApplyPendingTheme));
        }
        private void Dialog(string key,string title,FrameworkElement body,double width=510,Action cleanup=null,bool redraw=false,FrameworkElement pinned=null)
        {
            if(!redraw && sheet!=null)Dismiss();
            if(sheet==null)beforeSheet=Keyboard.FocusedElement;
            sheet=key;afterClose=cleanup;
            var close=Tool("x","Close",Leave);
            close.ToolTip=null;
            var upper=MarginOf(Pair(Label(title,21,Ink,650),close),0,0,0,14);
            var frame=new DockPanel();
            DockPanel.SetDock(upper,Dock.Top);frame.Children.Add(upper);
            if(pinned!=null)
            {
                DockPanel.SetDock(pinned,Dock.Top);frame.Children.Add(pinned);
                frame.Height=Math.Max(180,Math.Min(564,ActualHeight-148));
            }
            frame.Children.Add(Scroll(body));
            // Keep keyboard focus indicators in the same animation space as
            // the controls, including when the content scrolls.
            var card=Box(new System.Windows.Documents.AdornerDecorator{Child=frame},Paper,21,All(22),Edge);
            card.MaxWidth=width;card.VerticalAlignment=VerticalAlignment.Center;
            card.HorizontalAlignment=HorizontalAlignment.Stretch;
            KeyboardNavigation.SetTabNavigation(card,KeyboardNavigationMode.Cycle);
            layout.IsEnabled=false;
            shade.Visibility=Visibility.Visible;
            shade.Child=card;
            if(!redraw)ShowIn(card,12);
            if(InputManager.Current.MostRecentInputDevice is KeyboardDevice)close.Focus();
            else
            {
                // The card only receives initial focus to keep Tab inside the dialog.
                card.FocusVisualStyle=null;
                card.Focusable=true;
                KeyboardNavigation.SetIsTabStop(card,false);
                card.Focus();
            }
        }
        private void Confirm(string title,string message,string label,Action action)
            => Dialog("confirm",title,Stack(Note(message),Space(22),Pair(Link("Cancel",Dismiss),
                Act(label,()=>{Dismiss();action();},null,true,true))),427);
        private void LiveUI()
        {
            if(data==null)return;
            UpdateSidebar();
            foreach(var refresh in meters.ToArray())refresh();
            sheetMeter?.Invoke();
        }
        private bool themePending;
        private void PaintWindow()
        {
            StyleWindow();
            root.Background=Theme.Id==Theme.Frost?Paint.RawFade("#F2F6FC","#DEEBFA",61):(Brush)B(Back);
            rail.Background=Theme.Id==Theme.Frost?Paint.RawFade("#EDF2FA","#DEE9F6",64):(Brush)B("#F5F4F0");
            rail.BorderBrush=B(Theme.Crisp?"#F5F4F0":"@railRule");
            shade.Background=B("#59211D19");
            toast.Background=B("#282725");
            lastNav=null;
        }
        private void ApplyPendingTheme()
        {
            // Don't replace the visual tree under an open confirmation, file
            // picker or rule editor. A delayed change uses the latest setting.
            if(closing||!themePending||data==null||sheet!=null)return;
            themePending=false;
            if(!Theme.Apply(pref.theme))return;
            bool editing=editorFocused();
            var field=editing?sourceText:search;
            var focus=field!=null&&field.IsKeyboardFocusWithin;
            int start=focus?field.SelectionStart:0, length=focus?field.SelectionLength:0;
            PaintWindow();
            Render();
            var target=editing?sourceText:search;
            if(focus&&target!=null){target.Focus();target.Select(start,length);}
        }
        private void Receive(Message m)
        {
            if(closing)return;
            if(m.updateReady!=0)CheckUpdates(false);
            if(m.toolNotice!=null)typingNotice?.Invoke(m.toolNotice);
            if(m.toolPermit!=null)toolRequest?.TrySetResult(m.toolPermit);
            if(m.sessionPermit!=null)RecordingPermit(m.sessionPermit);
            if(m.sessionControl!=null)
            {
                if(m.sessionControl=="lock")CancelTool();
                if(m.sessionControl=="finish"&&currentTool!=null){FinishTool();return;}
                RecordingControl(m.sessionControl);
            }
            if(m.themeChanged!=0 && data!=null && pref.theme==0)
            {
                themePending=true;
                ApplyPendingTheme();
            }
            if(m.page!=null)
            {
                // A first automatic call may have created this window minimized.
                // Restore it on the UI thread when the user explicitly opens it.
                if(!m.page.StartsWith("auto-meet-",StringComparison.Ordinal) && WindowState==WindowState.Minimized)
                {
                    ShowActivated=true;
                    WindowState=WindowState.Normal;
                    Activate();
                }
                Go(m.page,false);
            }
            if(m.state!=null)
            {
                var old=data;
                bool released=old!=null&&WeightsInMemory;
                data=m.state;
                if(released&&!WeightsInMemory&&machine!=null)machine.ModelsPresent=true;
                if(old!=null && (old.settings.continuous!=pref.continuous||old.settings.writing!=pref.writing))
                {
                    requestedMode=0;activateModel="";
                    if(pref.continuous!=0)choosingStream=false;
                }
                if(old==null || old.settings.theme!=pref.theme)
                {
                    themePending=sheet!=null;
                    if(!themePending&&Theme.Apply(pref.theme))PaintWindow();
                }
                if(old!=null && !first && data.speech.selected!=old.speech.selected)
                {
                    if(speechKey!=data.speech.selected)setupChoices?.Save(true,null);
                    speechKey=data.speech.selected;
                }
                SyncDrafts(old);
                if(old==null)
                {
                    started=!first;
#if !WINDOW_TESTS
                    RestoreChoices(new ModelChoices(Places.Data));
                    OpenLibrary(System.IO.Path.Combine(Places.Data,"Recordings"));
#endif
                    PickDefaults();
                    layoutKind=compact?0:narrow?1:2;
                }
                if(!String.IsNullOrEmpty(data.speech.preparing))
                {
                    if(!preparing)speechLanguage=data.speech.language;
                    if(data.speech.pair!=0)switchRequest=true;
                    preparing=true;started=false;route="models";
                    speechKey=data.speech.preparing;
                    writerKey=data.speech.extra??ModelChoices.None;
                    speechPicked=writerPicked=true;
                }
                if(first && !started && route=="home")route="models";
                if(!WeightsInMemory&&machine?.ModelsPresent==true)RefreshMemory(false);
                // Paint the first frame at full contrast, even when launched without focus.
                if(old==null || !EditingRecording && (route!="writing" || !editorFocused()))Render();
            }
            if(m.partial!=null){part=m.partial;tentative=m.tentative??"";LiveUI();}
            if(m.live!=null)
            {
                if(m.live=="idle")part=tentative="";
                if(m.live=="recording" && live.live!="recording")mark?.Sound();
                live=m; LiveUI();
            }
            if(m.toast!=null)Notify(m.toast);
            if(data==null)return;
            if(pendingMeet!=0)
            {
                int pid=pendingMeet;pendingMeet=0;
                MeetLink.Connect(pid,Dispatcher,AcceptMeet,MeetReceived,MeetLost);
            }
            ReceiveModel(m);
            RecordingDownload(m);
            ReceiveWriter(m);
            ReceiveLibrary(m);
            RefreshResult(m);
            ReceiveBinding(m);
        }
    }
}
