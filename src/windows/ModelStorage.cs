using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32.SafeHandles;

namespace VoiceDesktop
{
    // The recorder and Capture.exe read the same pointer after a move.
    // Only catalog files belong to this operation. Never move a whole data
    // directory or overwrite a GGUF that another application owns.
    internal static class ModelStorage
    {
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern bool MoveFileEx(string from,string to,uint flags);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        private static extern uint GetFinalPathNameByHandle(SafeFileHandle file,StringBuilder path,uint size,uint flags);

        internal static string Normalize(string path)
        {
            if(String.IsNullOrWhiteSpace(path)||path.Length<3||path[1]!=':'||path[2]!='\\'||!Char.IsLetter(path[0])||
                path.Substring(2).IndexOfAny(new[]{':','*','?','"','|','<','>'})>=0)
                throw new IOException("Choose a local folder on a drive.");
            path=Path.GetFullPath(path).TrimEnd('\\');
            if(path.Length==2)path+=@"\Zarez Models";
            if(path.Length>155||path.EndsWith(".")||path.EndsWith(" "))
                throw new IOException("Choose a shorter folder name.");
            return path;
        }
        internal static bool Same(string a,string b)=>String.Equals(Normalize(a),Normalize(b),StringComparison.OrdinalIgnoreCase);
        private static string Location(FileStream f)
        {
            var value=new StringBuilder(1024);
            uint count=GetFinalPathNameByHandle(f.SafeFileHandle,value,(uint)value.Capacity,0);
            return count>0&&count<value.Capacity?value.ToString():null;
        }
        private static bool Valid(FileStream file,Model model,CancellationToken stop)
        {
            if(file.Length!=model.bytes||String.IsNullOrEmpty(model.sha))return false;
            using(var sha=SHA256.Create())
            {
                byte[] buffer=new byte[1024*1024];
                int count;
                while((count=file.Read(buffer,0,buffer.Length))!=0)
                {
                    stop.ThrowIfCancellationRequested();
                    sha.TransformBlock(buffer,0,count,buffer,0);
                }
                sha.TransformFinalBlock(buffer,0,0);
                return String.Equals(BitConverter.ToString(sha.Hash).Replace("-",""),model.sha,StringComparison.OrdinalIgnoreCase);
            }
        }
        private static string FileIn(string root,Model model)=>
            Path.Combine(model.IsSpeech?root:Path.Combine(root,"Writing"),model.file);
        private static void CheckName(Model model)
        {
            if(String.IsNullOrEmpty(model.file)||Path.GetFileName(model.file)!=model.file||
               !model.file.EndsWith(".gguf",StringComparison.OrdinalIgnoreCase))
                throw new IOException("Invalid model file name.");
        }
        private static void Stage(string from,string to,Model m,CancellationToken stop)
        {
            if(File.Exists(to))
            {
                using(var existing=File.OpenRead(to))
                    if(!Valid(existing,m,stop))throw new IOException("A different file named "+m.file+" is already there. Choose another folder.");
                return;
            }
            if(!File.Exists(from))throw new IOException("Reconnect the drive containing "+m.file+" and try again.");
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            string temp=to+"."+Guid.NewGuid().ToString("N")+".partial";
            try
            {
                using(var input=File.OpenRead(from))
                using(var dest=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] buffer=new byte[1024*1024];
                    int count;
                    while((count=input.Read(buffer,0,buffer.Length))!=0)
                    {
                        stop.ThrowIfCancellationRequested();
                        dest.Write(buffer,0,count);
                    }
                    dest.Flush(true);
                }
                using(var copy=File.OpenRead(temp))
                    if(!Valid(copy,m,stop))throw new IOException("Could not verify "+m.file+". Your original files are unchanged.");
                stop.ThrowIfCancellationRequested();
                File.Move(temp,to);
            }
            finally {TryDelete(temp);}
        }
        private static bool TryDelete(string file)
        {
            try{File.Delete(file);return true;}
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException){return false;}
        }
        private static bool RemoveOriginal(string from,string to,Model m)
        {
            try
            {
                if(!File.Exists(from))return true;
                using(var target=File.OpenRead(to))
                {
                    using(var original=File.OpenRead(from))
                    {
                        string a=Location(original),b=Location(target);
                        if(a==null||b==null)return false;
                        if(String.Equals(a,b,StringComparison.OrdinalIgnoreCase))return true;
                        // A file on another drive can be replaced after staging.
                        // Recheck both copies before removing either name.
                        if(!Valid(target,m,CancellationToken.None)||!Valid(original,m,CancellationToken.None))return false;
                    }
                    return TryDelete(from);
                }
            }
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException){return false;}
        }
        internal static int Move(string dataFolder,string source,string target,IEnumerable<Model> catalog,
            CancellationToken stop,Action<string> progress)
        {
            source=Normalize(source);target=Normalize(target);
            if(Same(source,target))return 0;
            stop.ThrowIfCancellationRequested();
            foreach(string folder in new[]{target,Path.Combine(target,"Writing")})
            {
                Directory.CreateDirectory(folder);
                // A pre-existing folder may be readable but not writable.
                using(new FileStream(Path.Combine(folder,".zarez-"+Guid.NewGuid().ToString("N")),
                    FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
            }
            var files=catalog.Where(m=>m.Local).ToArray();
            foreach(var m in files)
            {
                CheckName(m);
                progress("Copying and checking "+m.name+"…");
                Stage(FileIn(source,m),FileIn(target,m),m,stop);
            }
            // A cancelled copy leaves the previous path active. Completed files
            // may be reused on a retry. The old copies are removed only after
            // the pointer has been flushed and replaced on the data drive.
            string pointer=Path.Combine(dataFolder,"ModelFolder.txt");
            string draft=pointer+"."+Guid.NewGuid().ToString("N");
            try
            {
                using(var f=new FileStream(draft,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                {
                    byte[] value=new UTF8Encoding(false,true).GetBytes(target);
                    f.Write(value,0,value.Length);f.Flush(true);
                }
                stop.ThrowIfCancellationRequested();
                if(!MoveFileEx(draft,pointer,1|8))throw new IOException("The new location could not be saved. Your original files are unchanged.");
            }
            finally {TryDelete(draft);}
            progress("Finishing the move…");
            return files.Count(m=>!RemoveOriginal(FileIn(source,m),FileIn(target,m),m));
        }
    }

    internal sealed partial class Desk
    {
        private TaskCompletionSource<string> toolRequest;
        private bool toolBusy=>toolRequest!=null;
        private async Task<bool> ReserveTool(string kind="")
        {
            if(busy||SessionActive||preparing||transfer.Length!=0||LabBusy){Notify("Finish the current task first.");return false;}
            toolRequest=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            Send("beginTool",kind);
            string result=await toolRequest.Task;
            if(result=="ok")return true;
            toolRequest=null;
            if(pipe.Ended&&!closing)_=Dispatcher.BeginInvoke(new Action(Close));
            else Notify(result);
            return false;
        }
        private void ReleaseTool()
        {
            if(!toolBusy)return;
            if(!pipe.Ended)Send("endTool");
            toolRequest=null;
            if(pipe.Ended&&!closing)Dispatcher.BeginInvoke(new Action(Close));
        }
        private string ModelPath=>String.IsNullOrEmpty(data.speech.folder)?Places.Data:data.speech.folder.TrimEnd('\\');
        private FrameworkElement StorageSetting(bool settings=true)
        {
            var change=Act("Change folder",PickModelFolder,"hard-drive");
            if(settings)meters.Add(()=>change.IsEnabled=CanChangeModels&&transfer.Length==0);
            return Item("Model folder",change,ModelPath,"Speech files live here. Writing models use its Writing subfolder.");
        }
        private void PickModelFolder()
        {
            try
            {
                string choice=Folders.Pick(new WindowInteropHelper(this).Handle,ModelPath,"Choose where Zarez stores models");
                if(String.IsNullOrEmpty(choice))return;
                string next=ModelStorage.Normalize(choice);
                if(ModelStorage.Same(next,ModelPath)){Notify("This is already your model folder.");return;}
                if(ModelStorage.Same(next,AppDomain.CurrentDomain.BaseDirectory)||
                    ModelStorage.Same(next,Path.GetDirectoryName(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'))))
                    throw new IOException("Choose a folder outside the program files.");
                var files=data.speech.models.Concat(data.lab.models).Where(m=>m.Local).ToArray();
                string description=files.Length==0?"New downloads will go here.":"Zarez will copy and verify "+FileSize(files.Sum(m=>m.bytes))+
                    " before removing the old model copies. Settings and recordings stay where they are.";
                Dialog("moveModels","Use this model folder?",Stack(Reading(next),Space(12),Note(description),Space(20),
                    Pair(Link("Cancel",Dismiss),Act(files.Length>0?"Move models":"Use folder",()=>MoveModels(next,files),null,true))),538);
            }
            catch(Exception e) when(e is IOException||e is COMException||e is UnauthorizedAccessException||e is ArgumentException)
            {Notify(e is IOException?e.Message:"Could not open the selected folder.");}
        }
        private async void MoveModels(string next,Model[] files)
        {
            if(!await ReserveTool())return;
            var text=Note("Preparing the move…");
            using(var stop=new CancellationTokenSource())
            {
                var cancel=Act("Cancel",()=>stop.Cancel());
                Dialog("movingModels","Moving models",Stack(text,Space(20),cancel),499);
                holdSheet=()=>true;
                try
                {
                    string old=ModelPath;
                    int left=await Task.Run(()=>ModelStorage.Move(Places.Data,old,next,files,stop.Token,
                        status=>Dispatcher.InvokeAsync(()=>{text.Text=status;if(status.StartsWith("Finishing"))cancel.IsEnabled=false;})));
                    Notify(left==0?"Model folder changed.":"Model folder changed. Some original files could not be removed.");
                }
                catch(OperationCanceledException){Notify("Move cancelled. Your previous model folder is still active.");}
                catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||ex is ArgumentException||
                    ex is NotSupportedException||ex is CryptographicException)
                {Notify(ex is IOException?ex.Message:"Could not move the models. Check free space and folder permissions.");}
                finally{Dismiss();ReleaseTool();}
            }
        }
    }
}
