using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private Task exportWork=Task.CompletedTask;
        private bool exportWarned;
        private readonly List<SavedRecording> exporting=new List<SavedRecording>();
        private bool ExportsMeetings=>library!=null&&library.Options.exportMeetings&&!String.IsNullOrEmpty(library.Options.exportFolder);
        // "finished" creates the file. Later saves only update one that exists.
        private void ExportMeeting(SavedRecording item,bool finished)
        {
            if(!ExportsMeetings||item==null||!item.meeting||item.parts.Length==0)return;
            bool known=!String.IsNullOrEmpty(item.exported);
            if(!known&&!finished&&!item.exportWaiting||known&&String.IsNullOrEmpty(item.exportHash))return;
            AutoExport.Job job;
            try{job=AutoExport.Prepare(item,library.Options);}
            catch(InvalidDataException){return;}
            exporting.Add(item);
            // One at a time, in order. Two saves can follow each other closely.
            exportWork=exportWork.ContinueWith(t=>{
                if(job.Path.Length==0&&!String.IsNullOrEmpty(item.exported)){job.Path=item.exported;job.Hash=item.exportHash??"";}
                else if(job.Path.Length>0)job.Hash=item.exportHash??"";
                AutoExport.Run(job);
                bool changed=job.Result==AutoExport.Result.Written||job.Result==AutoExport.Result.Yours||
                    item.exportWaiting!=(job.Result==AutoExport.Result.Failed);
                item.exportWaiting=job.Result==AutoExport.Result.Failed;
                if(job.Result==AutoExport.Result.Written){item.exported=job.Path;item.exportHash=job.Hash;}
                if(job.Result==AutoExport.Result.Yours)item.exportHash="";
                if(!Dispatcher.HasShutdownStarted)Dispatcher.BeginInvoke(new Action(()=>MeetingExported(item,job,finished&&!known,changed)));
            },TaskScheduler.Default);
        }
        private void MeetingExported(SavedRecording item,AutoExport.Job job,bool fresh,bool changed)
        {
            exporting.Remove(item);
            if(changed&&library.Items.Contains(item)&&!(SessionActive&&item==currentRecord))library.Save(item);
            if(closing)return;
            if(job.Result==AutoExport.Result.Written)
            {
                exportWarned=false;
                if(fresh)Notify("Exported to "+Path.GetFileName(job.Path)+".");
            }
            else if(job.Result==AutoExport.Result.Yours&&File.Exists(job.Path))
                Notify("You changed "+Path.GetFileName(job.Path)+", so Zarez leaves it as it is.");
            else if(job.Result==AutoExport.Result.Failed&&!exportWarned)
            {
                exportWarned=true;
                const string text="The export folder is not available. Zarez tries again later.";
                Notify(text);Send("sessionAlert","Meeting not exported",text);
            }
        }
        // Meetings that finished while the folder was offline.
        private void ExportWaiting()
        {
            if(!ExportsMeetings)return;
            foreach(var item in library.Items.Where(i=>i.exportWaiting&&i.Done).ToArray())ExportMeeting(item,true);
        }
        private void FinishExports()
        {
            if(library==null)return;
            // Everything needed is in memory already. Give a slow folder a moment.
            try{exportWork.Wait(4000);}catch(AggregateException){}
            // The window no longer handles results, so note the files here.
            foreach(var item in exporting.Distinct().Where(library.Items.Contains).ToArray())library.Save(item);
            exporting.Clear();
        }
        private IEnumerable<FrameworkElement> ExportChoices()
        {
            var options=library.Options;
            void Store()
            {
                if(!library.SaveOptions())Notify("The setting could not be saved. Check the Zarez folder.");
                Render();
            }
            bool Choose()
            {
                string picked;
#if WINDOW_TESTS
                if(TestFolder!=null)picked=TestFolder();
                else
#endif
                try{picked=Folders.Pick(new WindowInteropHelper(this).Handle,options.exportFolder??"","Folder for finished meetings");}
                catch(System.Runtime.InteropServices.COMException){Notify("Windows could not open the folder window.");return false;}
                if(picked==null)return false;
                options.exportFolder=picked;exportWarned=false;
                return true;
            }
            yield return Item("Export finished meetings",Toggle(options.exportMeetings,"Export finished meetings",on=>{
                options.exportMeetings=on&&(!String.IsNullOrEmpty(options.exportFolder)||Choose());
                Store();
                if(options.exportMeetings)ExportWaiting();
            }),"Adds a file to a folder you choose, such as an Obsidian vault.");
            if(!options.exportMeetings)yield break;
            yield return Item("Export folder",Act("Change",()=>{if(Choose()){Store();ExportWaiting();}}),options.exportFolder);
            int kind=Math.Max(0,Array.IndexOf(AutoExport.Kinds,options.exportKind));
            var names=new[]{"Markdown","Word","Text"};
            yield return Item("Format",Dropdown(names[kind],null,"Export format",()=>{
                var list=Stack();
                for(int i=0;i<names.Length;i++)
                {
                    int index=i;
                    list.Children.Add(MarginOf(Touch(Pair(Label(names[i],14,i==kind?Main:Ink,i==kind?600:500),i==kind?new Glyph("check",17,Main):null),()=>{
                        Dismiss();options.exportKind=AutoExport.Kinds[index];Store();
                    },names[i],i==kind?Tint:Clear,Soft,9,Pad(14,12)),0,1,0,1));
                }
                Dialog("exportKind","Export format",list,385);
            }),"Notes, recap and names stay up to date until you edit the file.");
        }
#if WINDOW_TESTS
        internal Func<string> TestFolder;
#endif
    }
}
