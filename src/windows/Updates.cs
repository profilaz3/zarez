using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VoiceDesktop
{
    internal sealed class AppUpdate
    {
        internal const string Repository="profilaz3/zarez";
        internal const string Setup="Zarez-Setup-Windows-x64.exe",Portable="Zarez-Portable-Windows-x64.zip";
        internal const string Feed="https://api.github.com/repos/"+Repository+"/releases/latest";
        internal const string Release="https://github.com/"+Repository+"/releases/download/";
        private const int MaxBytes=256*1024*1024;
        [DataContract] private sealed class Metadata
        {
            [DataMember] public string tag_name {get;set;}
            [DataMember] public bool draft {get;set;}
            [DataMember] public bool prerelease {get;set;}
            [DataMember] public Asset[] assets {get;set;}
        }
        [DataContract] private sealed class Asset
        {
            [DataMember] public string name {get;set;}
            [DataMember] public string digest {get;set;}
            [DataMember] public long size {get;set;}
            [DataMember] public string browser_download_url {get;set;}
        }
        internal readonly Version Version;
        internal readonly string Url,Hash,Name;
        internal readonly long Size;
        internal bool IsSetup=>Name==Setup;
        internal string Folder=>Path.Combine(Places.Data,"Updates","v"+Version);
        internal string FilePath=>Path.Combine(Folder,Name);
        private AppUpdate(Version version,Asset file)
        {
            Version=version;Url=file.browser_download_url;Hash=file.digest.Substring(7);
            Name=file.name;Size=file.size;
        }
        internal static AppUpdate Parse(Stream json,Version current,bool installed)
        {
            var metadata=(Metadata)new DataContractJsonSerializer(typeof(Metadata)).ReadObject(json);
            if(metadata==null||metadata.tag_name==null||!metadata.tag_name.StartsWith("v",StringComparison.Ordinal)
                ||!System.Version.TryParse(metadata.tag_name.Substring(1),out var version)||version.Revision<0||
                metadata.tag_name!="v"+version)throw new InvalidDataException();
            if(metadata.draft||metadata.prerelease||version<=current)return null;
            string expected=installed?Setup:Portable;
            var matching=metadata.assets?.Where(a=>a?.name==expected).ToArray();
            if(matching==null||matching.Length!=1)throw new InvalidDataException();
            var asset=matching[0];
            if(asset.size<=0||asset.size>MaxBytes||asset.browser_download_url!=Release+metadata.tag_name+"/"+expected||
                asset.digest==null||asset.digest.Length!=71||!asset.digest.StartsWith("sha256:",StringComparison.Ordinal)||
                !asset.digest.Skip(7).All(Uri.IsHexDigit))throw new InvalidDataException();
            return new AppUpdate(version,asset);
        }
        internal static bool Trusted(Uri uri)=>uri!=null&&uri.IsAbsoluteUri&&uri.Scheme=="https"&&uri.IsDefaultPort&&
            uri.UserInfo.Length==0&&(uri.Host=="github.com"||uri.Host=="api.github.com"||
            uri.Host=="release-assets.githubusercontent.com"||uri.Host=="objects.githubusercontent.com");

        private static void Fetch(string url,Stream dest,long maximum,CancellationToken stop)
        {
            Uri location=new Uri(url);
            for(int redirect=0;redirect<=5;redirect++)
            {
                stop.ThrowIfCancellationRequested();
                if(!Trusted(location))throw new InvalidDataException();
                var request=(HttpWebRequest)WebRequest.Create(location);
                request.AllowAutoRedirect=false;
                request.UserAgent="Zarez-Update/"+typeof(AppUpdate).Assembly.GetName().Version;
                request.Timeout=request.ReadWriteTimeout=20000;
                request.Accept=url==Feed?"application/vnd.github+json":"application/octet-stream";
                using(stop.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    if((int)response.StatusCode>=300&&(int)response.StatusCode<400)
                    {
                        if(!Uri.TryCreate(location,response.Headers["Location"],out location))throw new InvalidDataException();
                        continue;
                    }
                    if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>maximum)throw new InvalidDataException();
                    using(var source=response.GetResponseStream())
                    {
                        int n;long length=0;
                        var buffer=new byte[65536];
                        while((n=source.Read(buffer,0,buffer.Length))>0)
                        {
                            stop.ThrowIfCancellationRequested();
                            length+=n;
                            if(length>maximum)throw new InvalidDataException();
                            dest.Write(buffer,0,n);
                        }
                    }
                    return;
                }
            }
            throw new InvalidDataException();
        }
        internal static AppUpdate Latest(Version current,bool installed,CancellationToken stop)
        {
            using(var json=new MemoryStream())
            {
                Fetch(Feed,json,1024*1024,stop);
                json.Position=0;
                return Parse(json,current,installed);
            }
        }
        internal bool Verify(Stream input)
        {
            if(input.Length!=Size)return false;
            using(var digest=SHA256.Create())
                return String.Equals(BitConverter.ToString(digest.ComputeHash(input)).Replace("-",""),Hash,StringComparison.OrdinalIgnoreCase);
        }
        internal void Download(CancellationToken stop)
        {
            Directory.CreateDirectory(Folder);
            if(File.Exists(FilePath))
            {
                using(var saved=File.OpenRead(FilePath))if(Verify(saved))return;
                File.Delete(FilePath);
            }
            string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".partial";
            try
            {
                using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {Fetch(Url,output,Size,stop);output.Flush(true);}
                using(var read=File.OpenRead(temp))if(!Verify(read))throw new InvalidDataException();
                stop.ThrowIfCancellationRequested();
                File.Move(temp,FilePath);
            }
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal bool Open()
        {
            // Keep the file open for reading only until process creation.
            using(var verified=File.Open(FilePath,FileMode.Open,FileAccess.Read,FileShare.Read))
            {
                if(!Verify(verified))throw new InvalidDataException();
                if(!IsSetup){Process.Start(new ProcessStartInfo(Folder){UseShellExecute=true});return false;}
                using(var child=Process.Start(new ProcessStartInfo(FilePath){UseShellExecute=false,WorkingDirectory=Folder}))
                    return child!=null;
            }
        }
        internal static bool Automatic=>UserOptions.Read("AutoUpdates","1")=="1";
        internal static bool Due(Version current,bool window,long now)
        {
            if(!Automatic)return false;
            // Revalidate a previously downloaded update against GitHub when
            // reopening the window. Never launch from a trusted local flag.
            if(window&&Version.TryParse(UserOptions.Read("PendingUpdate"),out var pending)&&pending>current)return true;
            if(!Int64.TryParse(UserOptions.Read("LastUpdateCheck"),out long last))return true;
            return last<=0||now<last||now-last>=TimeSpan.TicksPerDay;
        }
        internal static AppUpdate Check(Version current,bool manual,CancellationToken stop,Action<Version> downloading)
        {
            // A window can open while the tray helper is checking the same
            // release. Serialize them without blocking the recorder thread.
            using(var guard=new Mutex(false,@"Local\Zarez-ReleaseCheck"))
            {
                bool held=false;
                try
                {
                    try{held=WaitHandle.WaitAny(new WaitHandle[]{guard,stop.WaitHandle})==0;}
                    catch(AbandonedMutexException){held=true;}
                    stop.ThrowIfCancellationRequested();
                    if(!manual&&!Automatic)return null;
                    var next=Latest(current,Installed(),stop);
                    if(next!=null)
                    {
                        stop.ThrowIfCancellationRequested();
                        if(!manual&&!Automatic)return null;
                        downloading(next.Version);
                        next.Download(stop);
                    }
                    stop.ThrowIfCancellationRequested();
                    UserOptions.Set("PendingUpdate",next?.Version.ToString()??"");
                    UserOptions.Set("LastUpdateCheck",DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
                    return next;
                }
                finally{if(held)guard.ReleaseMutex();}
            }
        }
        internal static bool Failure(Exception e)=>e is WebException||e is IOException||e is SerializationException||
            e is System.Xml.XmlException||e is UnauthorizedAccessException||e is CryptographicException||
            e is InvalidDataException||e is OperationCanceledException||e is System.Security.SecurityException||
            e is UriFormatException||e is InvalidOperationException||e is Win32Exception||e is ArgumentException;
        // Startup can be tray-only for days. Use the same verifier in a
        // short-lived process, with no UI, microphone, or installation.
        internal static int Tray(int parentId)
        {
            if(parentId<=0)return 0;
            try
            {
                var version=typeof(AppUpdate).Assembly.GetName().Version;
                if(!Due(version,false,DateTime.UtcNow.Ticks))return 0;
                using(var owner=Process.GetProcessById(parentId))
                using(var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(6)))
                {
                    owner.EnableRaisingEvents=true;
                    owner.Exited+=(s,e)=>{try{timeout.Cancel();}catch(ObjectDisposedException){}};
                    if(owner.HasExited)return 0;
                    // WaitAny on multiple handles requires a worker thread.
                    return Task.Run(()=>Check(version,false,timeout.Token,v=>{})).GetAwaiter().GetResult()!=null?25:0;
                }
            }
            catch(Exception e) when(Failure(e)){return 1;}
        }
        internal static bool Installed()
        {
            const string key=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\CohereDictation";
            using(var entry=Registry.CurrentUser.OpenSubKey(key))
            {
                var folder=entry?.GetValue("InstallLocation") as string;
                return !String.IsNullOrEmpty(folder)&&String.Equals(folder.TrimEnd('\\'),Path.GetDirectoryName(
                    AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\')),StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    internal sealed partial class Desk
    {
        private readonly DispatcherTimer updates=new DispatcherTimer{Interval=TimeSpan.FromHours(2)};
        private CancellationTokenSource updateJob;
        private AppUpdate availableUpdate;
        private string updateStatus="";
        private bool AutoUpdates=>AppUpdate.Automatic;
        private void StartUpdates()
        {
            updates.Tick+=(s,e)=>CheckUpdates(false);
            updates.Start();
            CheckUpdates(false);
        }
        private void PaintUpdate()
        {
            if(!closing&&data!=null&&route=="settings"&&tab=="Advanced"&&sheet==null)Render();
        }
        private async void CheckUpdates(bool manual)
        {
            if(closing||updateJob!=null)return;
            var version=typeof(Desk).Assembly.GetName().Version;
            if(!manual&&(availableUpdate!=null||!AppUpdate.Due(version,true,DateTime.UtcNow.Ticks)))return;
            using(var job=updateJob=new CancellationTokenSource(TimeSpan.FromMinutes(6)))
            {
                try
                {
                    updateStatus="Checking GitHub…";PaintUpdate();
                    var next=await Task.Run(()=>AppUpdate.Check(version,manual,job.Token,v=>Dispatcher.BeginInvoke(new Action(()=>{
                        if(updateJob==job){updateStatus="Downloading "+v+"…";PaintUpdate();}
                    }))));
                    job.Token.ThrowIfCancellationRequested();
                    availableUpdate=next;
                    updateStatus=next==null?"You’re up to date.":"Version "+next.Version+" is ready.";
                    if(!closing&&(manual||next!=null))Notify(next==null?updateStatus:updateStatus+" Open Settings > Advanced.");
                }
                catch(Exception e) when(AppUpdate.Failure(e))
                {
                    updateStatus=job.IsCancellationRequested&&!manual?"":e is InvalidDataException?
                        "Could not verify this update. Nothing was installed.":"Could not check or download the update. Try again later.";
                    if(manual&&!closing)Notify(updateStatus);
                }
                finally{updateJob=null;PaintUpdate();}
            }
        }
        private void OpenUpdate()
        {
            if(availableUpdate==null)return;
            if(busy||preparing||SessionActive||HasUnsavedRecordings||transfer.Length>0||LabBusy||
                Enumerable.Range(1,3).Any(n=>drafts[n]!=null&&!data.lab.saved[n].Same(drafts[n])))
            {Notify("Finish your current work and save any drafts first.");return;}
            try
            {
                if(availableUpdate.Open())Send("quit");
            }
            catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is UnauthorizedAccessException||
                ex is CryptographicException||ex is Win32Exception)
            {
                availableUpdate=null;
                updateStatus="Could not open a verified update. Check again.";
                PaintUpdate();Notify(updateStatus);
            }
        }
        private FrameworkElement UpdateSettings()
        {
            var auto=Toggle(AutoUpdates,"Automatic updates",value=>{
                if(!UserOptions.Set("AutoUpdates",value?"1":"0")){Notify("Couldn't save this setting.");PaintUpdate();return;}
                if(!value)updateJob?.Cancel();else CheckUpdates(false);
            });
            var button=availableUpdate==null?Act("Check now",()=>CheckUpdates(true),"refresh-cw"):
                Act(availableUpdate.IsSetup?"Quit and run Setup":"Show ZIP",OpenUpdate,"arrow-down-to-line",true);
            button.IsEnabled=updateJob==null;
            return Group(Item("Automatic updates",auto,"Check GitHub daily and download verified updates. You choose when to install."),
                Item("Version "+typeof(Desk).Assembly.GetName().Version,button,updateStatus.Length==0?"Check for a new release.":updateStatus));
        }
    }
}
