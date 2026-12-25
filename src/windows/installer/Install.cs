using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Threading.Tasks;

namespace VoiceDesktop
{
    // This window runs from the installer's private plug-in directory. After a
    // user click the same setup file applies its fixed manifest in silent mode.
    internal sealed class Install : Surface
    {
        private readonly string installer;
        private readonly TextBox destination;
        private readonly Border body=new Border();
        private Button primary;
        private readonly TextBlock issue=Label("",13,Warn,500,true);
        private readonly TextBlock caption=Label("",15,OnFill,600);
        private bool shortcut,open=true,busy,done;
        private int exitCode=1;
        private static readonly string ProgramFolder=Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),Pack.Name);
        private static readonly string UserFolder=Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs",Pack.Name);
        private static bool SameFolder(string first,string second)=>
            String.Equals(first?.TrimEnd('\\'),second?.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
        // Once the user has chosen the per-user option in a version that
        // supports Program Files, respect it on subsequent updates.
        private static bool ChoseUserFolder()
        {
            try
            {
                using(var key=Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Uninstall\CohereDictation"))
                    return SameFolder(key?.GetValue("InstallLocation") as string,UserFolder)&&
                        Version.TryParse(key.GetValue("DisplayVersion") as string,out var version)&&
                        version>=new Version("2026.12.25.25");
            }
            catch(Exception e) when(e is UnauthorizedAccessException||e is IOException||
                e is System.Security.SecurityException){return false;}
        }
        private readonly string suggested; // where the installed copy is, if there is one
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className,string title);
        private static bool Running()=>FindWindow("CohereDictationStatus",null)!=IntPtr.Zero;
        [StructLayout(LayoutKind.Sequential)]
        private struct Bounds { public int left,top,right,bottom; }
        [StructLayout(LayoutKind.Sequential)]
        private struct ScreenArea { public int size;public Bounds monitor,work;public uint flags; }
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd,uint flags);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor,ref ScreenArea area);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hwnd,out Bounds rect);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd,IntPtr after,int x,int y,int w,int h,uint flags);
        private void FitToScreen(double previousHeight)
        {
            // A validation message can change the window height. Keep
            // the install action reachable on the monitor the user chose.
            if(!IsLoaded || WindowState!=WindowState.Normal)return;
            var handle=new WindowInteropHelper(this).Handle;
            const uint nearest=2,moveOnly=0x0001|0x0004|0x0010;
            var area=new ScreenArea{size=Marshal.SizeOf(typeof(ScreenArea))};
            if(!GetMonitorInfo(MonitorFromWindow(handle,nearest),ref area)||!GetWindowRect(handle,out var rect))return;
            var work=area.work;
            int height=rect.bottom-rect.top;
            double scale=height/Math.Max(1,ActualHeight);
            var maximum=Math.Max(280,(work.bottom-work.top)/scale-28);
            if(Math.Abs(MaxHeight-maximum)>1)MaxHeight=maximum;
            bool centered=Math.Abs(2*rect.top+previousHeight*scale-work.top-work.bottom)<24*scale;
            int top=centered?(work.top+work.bottom-height)/2:rect.top;
            top=Math.Max(work.top,Math.Min(top,work.bottom-height));
            if(top!=rect.top)SetWindowPos(handle,IntPtr.Zero,rect.left,top,0,0,moveOnly);
        }

        [STAThread] public new static int Main(string[] args)
        {
            if(args.Length!=4||args[0]!="--install")return 1;
            try
            {
                var app=new Application();
                var win=new Install(args[1],args[2],args[3]=="1");
                app.Run(win);
                return win.exitCode;
            }
            catch(Exception)
            {
                MessageBox.Show("Couldn’t open Setup. Check that .NET Framework 4.8 is available.",
                    Pack.Name+" Setup",MessageBoxButton.OK,MessageBoxImage.Information);
                return 3;
            }
        }
        private Install(string source,string folder,bool desktop)
        {
            installer=source;
            suggested=folder;
            shortcut=desktop;
            // A normal upgrade may move the previous per-user installation.
            // Preserve custom paths and leave silent updates in place.
            destination=Input(SameFolder(folder,UserFolder)&&!ChoseUserFolder()?ProgramFolder:folder,"Install folder");
            destination.MaxLength=220;
            Title=Pack.Name+" Setup";
            Width=Math.Min(562,SystemParameters.WorkArea.Width-20);
            MaxHeight=Math.Max(280,SystemParameters.WorkArea.Height-28);
            SizeToContent=SizeToContent.Height;
            ResizeMode=ResizeMode.CanMinimize;
            Content=Box(Scroll(body),Back,0,Pad(26,23));
            SizeChanged+=(s,e)=>{
                if(e.HeightChanged && IsLoaded && e.PreviousSize.Height>0)
                    Dispatcher.BeginInvoke(new Action(()=>FitToScreen(e.PreviousSize.Height)));
            };
            Draw();
            Closing+=(s,e)=>e.Cancel=busy;
            PreviewKeyDown+=(s,e)=>{
                if(e.Key!=System.Windows.Input.Key.Escape)return;
                e.Handled=true;
                if(!busy)Close();
            };
        }
        private bool Existing(string folder)=>
            File.Exists(Path.Combine(folder,Pack.Name+".exe"))||
            File.Exists(Path.Combine(folder,"Exaro.exe"))||File.Exists(Path.Combine(folder,"CohereDictation.exe"));
        private static FrameworkElement Setting(string label,FrameworkElement option)
            =>MarginOf(Pair(Label(label,13.5,Ink,500),option),0,6);
        private static FrameworkElement Illustration(bool animated)
        {
            var logo=Center(new BrandMark(54));
            if(animated)logo.Loaded+=(s,e)=>logo.Sound();
            return logo;
        }
        private void Draw()
        {
            primary=Touch(Center(caption),
                Begin,"Install "+Pack.Name,ActionFill,"#393834",12,Pad(18,14));
            primary.IsDefault=true;
            primary.MinHeight=48;
            var browse=Tool("hard-drive","Browse for a folder",Browse,Surface.Main,40);
            var options=Stack(MarginOf(Label("Install folder",13,Muted,600),1,0,0,8),
                Pair(Field(destination),MarginOf(browse,7)),Space(4),
                Inline(Link("Program Files",()=>destination.Text=ProgramFolder),Space(10),
                    Link("My user folder",()=>destination.Text=UserFolder)),Space(8),
                Setting("Desktop shortcut",Toggle(shortcut,"Desktop shortcut",v=>shortcut=v)),
                Setting("Open when ready",Toggle(open,"Open when ready",v=>open=v)),Space(17));
            // Reserve both lines so changing folders does not move the
            // install action or either toggle under the pointer.
            var note=Note("");
            note.MinHeight=36;
            void ActionLabel()
            {
                string target=Validate(destination.Text.Trim());
                bool previous=target!=null && Existing(target);
                bool moving=SameFolder(target,ProgramFolder)&&SameFolder(suggested,UserFolder)&&Existing(suggested);
                caption.Text=(moving?"Move and update ":previous?"Update ":"Install ")+Pack.Name;
                System.Windows.Automation.AutomationProperties.SetName(primary,caption.Text);
                note.Text=(moving?"Setup will move the app to Program Files. ":"")+
                    (SameFolder(target,ProgramFolder)?"Windows will ask for administrator permission. ":"")+
                    "Your settings, models and recordings stay in place.";
            }
            ActionLabel();
            destination.TextChanged+=(s,e)=>{ActionLabel();issue.Text="";issue.Visibility=Visibility.Collapsed;};
            issue.Visibility=Visibility.Collapsed;
            issue.TextAlignment=TextAlignment.Center;
            body.Child=Stack(Brand(34),Space(14),note,Space(21),options,
                MarginOf(issue,0,0,0,13),primary);
        }
        private void Browse()
        {
            try
            {
                string path=Folders.Pick(new WindowInteropHelper(this).Handle,destination.Text);
                if(String.IsNullOrWhiteSpace(path))return;
                if(!Existing(path)&&!String.Equals(Path.GetFileName(path),Pack.Name,StringComparison.OrdinalIgnoreCase))
                    path=Path.Combine(path,Pack.Name);
                destination.Text=path;
                destination.CaretIndex=path.Length;
            }
            catch(Exception ex) when(ex is COMException||ex is IOException||ex is ArgumentException)
            {Fail("Type the folder path instead.");destination.Focus();}
        }
        private void Fail(string message)
        {
            issue.Text=message;
            issue.Visibility=Visibility.Visible;
            ShowIn(issue);
        }
        private static string Validate(string path)
        {
            try
            {
                if(!Path.IsPathRooted(path)||path.Length<4||path[1]!=':'||path[2]!='\\'||
                    path.IndexOfAny(Path.GetInvalidPathChars())>=0||path.Substring(2).Contains(":")||
                    path.IndexOfAny(new[]{'*','?'})>=0)return null;
                string value=Path.GetFullPath(path).TrimEnd('\\');
                if(value.Length<=3||value.Length>190||value.EndsWith(".")||value.EndsWith(" "))return null;
                return value;
            }
            catch(Exception ex) when(ex is IOException||ex is ArgumentException||ex is NotSupportedException)
            {return null;}
        }
        private async void Begin()
        {
            if(busy)return;
            if(done){Close();return;}
            if(Running()){Fail("Quit the running app from the tray, then try again.");return;}
            string folder=Validate(destination.Text.Trim());
            if(folder==null){Fail("Choose a shorter local folder path.");return;}
            bool update=Existing(folder);
            try
            {
                if(!update&&!File.Exists(Path.Combine(folder,"contract.json"))&&!RetainedFiles.OnlyData(folder))
                {Fail("Choose an empty folder or your existing app folder.");return;}
            }
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException)
            {Fail("Choose a folder you can write to.");return;}
            var previous=body.Child;
            busy=true;
            var progress=Stack(Illustration(true),Space(15),
                Center(Label(update?"Updating…":"Installing…",23,Ink,620)));
            progress.VerticalAlignment=VerticalAlignment.Center;
            body.Child=new Border{MinHeight=body.ActualHeight,Child=progress};
            try
            {
                int code=await Task.Run(()=>{
                    var options=new ProcessStartInfo(installer,"/S /DESKTOP="+(shortcut?"1":"0")+" /D="+folder)
                        {UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(installer)};
                    using(var child=Process.Start(options))
                    {
                        child.WaitForExit();
                        return child.ExitCode;
                    }
                });
                if(code!=0||!File.Exists(Path.Combine(folder,Pack.Name+".exe")))
                {
                    body.Child=previous;
                    Fail(code==10?"Quit the app from the tray, then try again.":
                        code==11?"Some app files are in use. Close Chrome, then try again. Nothing was changed.":
                        code==12?"Setup needs 200 MB of free space on this drive. Nothing was changed.":
                        code==13?"Program Files needs administrator permission. Try again or choose My user folder.":"Check free space and folder permissions, then retry.");
                    return;
                }
                exitCode=0;
                done=true;
                if(open)
                    using(Process.Start(new ProcessStartInfo(Path.Combine(folder,Pack.Name+".exe")){
                        WorkingDirectory=folder,UseShellExecute=false})){}
                busy=false;
                Close();
            }
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||ex is System.ComponentModel.Win32Exception)
            {
                if(!done)body.Child=previous;
                if(done)body.Child=Stack(Brand(32),Space(24),Note("Installed. Open "+Pack.Name+" from Start."),
                    Space(20),Act("Close",Close,null,true));
                else Fail("Couldn’t start Setup. Try a different folder.");
                return;
            }
            finally{busy=false;}
        }
    }
}
