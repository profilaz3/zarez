using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VoiceDesktop
{
    // The answer to a question about selected text. It floats beside the text
    // and never takes the focus, so Insert goes to the field in use.
    internal sealed class AnswerCard : Surface
    {
        [StructLayout(LayoutKind.Sequential)] private struct Area { internal int Left,Top,Right,Bottom; }
        [StructLayout(LayoutKind.Sequential)] private struct Monitor { internal int Size; internal Area Screen,Work; internal int Flags; }
        [StructLayout(LayoutKind.Sequential)] private struct Spot { internal int X,Y; }
        [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd,int index);
        [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd,int index,int value);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Spot point,int flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor,ref Monitor info);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Area area);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,int flags);

        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);

        private readonly Bridge pipe;
        private IntPtr target;
        internal Action<string> Insert;
        internal TextBox Answer {get;private set;}
        internal AnswerCard(bool connected=true)
        {
            WindowStyle=WindowStyle.None;ResizeMode=ResizeMode.NoResize;
            WindowStartupLocation=WindowStartupLocation.Manual;
            ShowInTaskbar=false;ShowActivated=false;Topmost=true;
            Width=440;MaxHeight=460;SizeToContent=SizeToContent.Height;
            SourceInitialized+=(s,e)=>{
                var hwnd=new WindowInteropHelper(this).Handle;
                SetWindowLong(hwnd,-20,GetWindowLong(hwnd,-20)|0x08000000|0x00000080); // no activation, no Alt+Tab entry
                HwndSource.FromHwnd(hwnd).AddHook(KeepFocus);
            };
            // Selecting part of the answer does need the focus. Remember who had it.
            PreviewMouseDown+=(s,e)=>{
                var front=GetForegroundWindow();
                if(front!=new WindowInteropHelper(this).Handle)target=front;
            };
            if(!connected)return;
            pipe=new Bridge(this,Receive);
            Insert=text=>GiveBack(()=>pipe.Send("insert",text));
            new WindowInteropHelper(this).EnsureHandle();
            pipe.Attach();
        }
        private static IntPtr KeepFocus(IntPtr hwnd,int message,IntPtr w,IntPtr l,ref bool handled)
        {
            if(message!=0x0021)return IntPtr.Zero; // WM_MOUSEACTIVATE
            handled=true;
            return new IntPtr(3); // MA_NOACTIVATE
        }
        // The text goes to the window in front, so step back first.
        private void GiveBack(Action then)
        {
            var own=new WindowInteropHelper(this).Handle;
            if(GetForegroundWindow()!=own){then();return;}
            SetForegroundWindow(target);
            int left=20;
            var wait=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(40)};
            wait.Tick+=(s,e)=>{
                if(GetForegroundWindow()==own&&--left>0)return;
                wait.Stop();then();
            };
            wait.Start();
        }
        private void Receive(Message message)
        {
            if(message.answer==null||Answer!=null)return;
            Fill(message.request,message.answer);
            Show();
            Place(message.x,message.y);
        }
        internal void Fill(string request,string answer)
        {
            var title=Label(String.IsNullOrWhiteSpace(request)?"Answer":request.Trim(),13,Muted,560);
            var close=Tool("x","Close",Close,Muted,30);
            Help(close,"Close   ·   Esc");
            Answer=Input(answer,"Answer",true,0,true);
            Answer.FontSize=14.5;Answer.Padding=Pad(0,2);Answer.MaxHeight=330;Answer.MaxLength=0;
            Answer.Background=B(Clear);
            TextBlock.SetLineHeight(Answer,22);
            AutomationProperties.SetLiveSetting(Answer,AutomationLiveSetting.Polite);
            var copied=Label("",12.5,Good,560);
            var copy=Act("Copy",()=>{
                try
                {
                    Clipboard.SetText(Answer.SelectionLength>0?Answer.SelectedText:Answer.Text,TextDataFormat.UnicodeText);
                    copied.Foreground=B(Good);copied.Text="Copied";
                }
                catch(ExternalException){copied.Foreground=B(Warn);copied.Text="Clipboard unavailable";}
            },"copy");
            var insert=Act("Insert",()=>Insert?.Invoke(Answer.SelectionLength>0?Answer.SelectedText:Answer.Text),"arrow-down-to-line",true);
            Help(insert,"Types the answer where your cursor is. Selected text is replaced.");
            // A focused button would take the focus from the app behind.
            foreach(var button in new[]{close,copy,insert})button.Focusable=false;
            var top=Pair(title,close);
            top.Background=B(Clear);top.Cursor=Cursors.SizeAll;
            top.MouseLeftButtonDown+=(s,e)=>{if(e.ButtonState==MouseButtonState.Pressed)DragMove();};
            Content=Box(Stack(top,Space(5),Answer,Space(13),Pair(copied,Inline(copy,MarginOf(insert,8)))),Paper,14,Pad(17,14),Edge);
        }
        // The point is in screen pixels. Stay on its monitor, below the text
        // when there is room and above it otherwise.
        private void Place(int x,int y)
        {
            UpdateLayout();
            var hwnd=new WindowInteropHelper(this).Handle;
            var info=new Monitor{Size=Marshal.SizeOf(typeof(Monitor))};
            if(!GetMonitorInfo(MonitorFromPoint(new Spot{X=x,Y=y},2),ref info))return;
            for(int pass=0;pass<2;pass++) // the second pass uses the size at that monitor's scale
            {
                if(!GetWindowRect(hwnd,out var now))return;
                int w=now.Right-now.Left,h=now.Bottom-now.Top;
                int left=Math.Max(info.Work.Left+8,Math.Min(x-w/3,info.Work.Right-w-8));
                int top=y+26+h<=info.Work.Bottom-8?y+26:Math.Max(info.Work.Top+8,y-26-h);
                SetWindowPos(hwnd,IntPtr.Zero,left,top,0,0,0x0001|0x0004|0x0010);
                UpdateLayout();
            }
        }
        internal static int Run()
        {
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            var card=new AnswerCard();
            card.Closed+=(s,e)=>app.Shutdown();
            return app.Run();
        }
    }
}
