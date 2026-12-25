using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string catalogQuery="",activateModel="";
        private int requestedMode,activateMode,trialMode,trialOrder;
        private void BrowseWriters()
        {
            if(busy||LabBusy||preparing)return;
            Go("models",trial:writeMode);
        }
        private void TrialFile(Model m)
        {
            if(LabBusy||transfer.Length!=0||m.IsSpeech||m.IsCleanup!=(trialMode==3))return;
            if(!m.Local)
            {
                Install(m,"installModel");
                if(pending==m.key){pendingDraft=m.key;pendingMode=trialMode;}
                return;
            }
            drafts[trialMode].model=m.key;
            OpenLab(String.IsNullOrWhiteSpace(sample)?trialMode==3?Checks.CleanupSample:Checks.Short:sample,trialMode);
        }
        // A trial reuses the same catalog. The only write is to the open draft.
        // Reference scores are useful here but unnecessary on the main page.
        private bool TrialCpu(Model m)=>Plan.Cpu||Plan.SeparateCpu(m,ActiveVoice);
        private IEnumerable<Model> TrialWriters(IEnumerable<Model> models)
        {
            var matching=models.Where(m=>m.IsCleanup==(trialMode==3));
            if(trialOrder==0)return matching;
            if(trialOrder==1)return matching.OrderBy(m=>m.bytes);
            if(trialMode!=3)return matching.OrderByDescending(m=>trialOrder==2?
                Checks.PolishKept(m.key):Checks.SummaryKept(m.key)).ThenBy(m=>m.bytes);
            if(trialOrder==4)return matching.OrderByDescending(m=>Checks.CleanupKept(m.key));
            return matching.OrderBy(m=>trialOrder==2?Checks.First(m.key,TrialCpu(m)):Checks.Warm(m.key,TrialCpu(m)));
        }
        private string TrialDetail(Model m)
        {
            if(m.IsCleanup)
            {
                bool cpu=TrialCpu(m);
                return (cpu?"CPU":"GPU")+"  ·  "+CleanerTiming(m.key,cpu)+"  ·  "+
                    Checks.CleanupKept(m.key)+"/"+Checks.CleanupCount+" checks";
            }
            return trialOrder==2?Checks.PolishKept(m.key)+" / "+Checks.PolishCount+" Polish checks":
                trialOrder==3?Checks.SummaryKept(m.key)+" / "+Checks.SummaryCount+" summary checks":ModelNotes.For(m);
        }
        private Model ActiveWriter=>pref.continuous!=0||pref.writing==0||!WriterReady(pref.writing)?
            null:data.Find(data.lab.saved[pref.writing].model);
        private bool CanChangeModels=>!busy&&!preparing&&!SessionActive&&pending.Length==0;
        private void SelectOutput(int mode)
        {
            if(!CanChangeModels||transfer.Length!=0||StreamSelection)return;
            if(WriterReady(mode))
            {
                requestedMode=0;
                if(pref.writing!=mode)Set("writing",mode);
                else Render();
                return;
            }
            // Show the relevant files in place. Keep the saved setting until
            // the user chooses a file and the recorder confirms activation.
            requestedMode=mode;
            catalogQuery="";
            Render(true);
        }
        private void SelectFile(Model m)
        {
            if(!CanChangeModels||cancelling)return;
            if(trialMode!=0){TrialFile(m);return;}
            bool queue=transfer.Length!=0;
            if(queue&&(StreamSelection||queued.Length!=0||m.Local||data.Find(transfer)?.IsSpeech==m.IsSpeech))return;
            if(StreamSelection)
            {
                if(Catalog.Streams(m.key))Install(m,"streamModel",true);
                return;
            }
            Install(m,m.Local?"useModel":queue?"queueModel":"getAndUse");
            if(pending==m.key&&!m.IsSpeech&&requestedMode!=0&&m.IsCleanup==(requestedMode==3))
            {
                activateModel=m.key;
                activateMode=requestedMode;
            }
        }
        private void ViewHardware()
        {
            if(machine==null)return;
            bool opening=sheet!="hardware";
            var plan=PlanFor(data.speech.selected);
            long installed=data.speech.models.Concat(data.lab.models).Where(m=>m.Local).Sum(m=>m.bytes);
            string free=data.speech.free.HasValue?FileSize(data.speech.free.Value)+" free":"Storage unknown";
            var rows=HardwareLines(plan,FileSize(installed)+" installed",free,"Free disk space in the model folder.");
            var refresh=Act("Refresh",()=>{CheckHardware(true);Send("refresh");},"refresh-cw");
            var release=Act("Unload models",()=>Send("sleep"));
            var storage=StorageSetting(false);
            var memory=Note(MemoryStatus);
            Dialog("hardware","This PC",Stack(rows,Space(15),Rule(),Space(15),
                ActiveVoice==null?null:Estimates(plan,ActiveVoice,ActiveWriter),Space(15),
                Group(storage),Space(12),Pair(memory,Inline(release,MarginOf(refresh,8)))),646,redraw:!opening);
            sheetMeter=()=>{
                memory.Text=MemoryStatus;
                release.IsEnabled=WeightsInMemory&&!busy&&!preparing&&live.sleep==0;
                storage.IsEnabled=CanChangeModels&&transfer.Length==0;
                refresh.IsEnabled=!busy&&!preparing;
            };
            sheetMeter();
            if(opening&&(DateTime.UtcNow-lastScan).TotalSeconds>=5)CheckHardware(true,true);
        }

        private FrameworkElement Models()
        {
            if(machine==null)
            {
                CheckHardware();
                return Stack(Space(75),Scanning());
            }
            PickDefaults();
            bool trial=trialMode!=0,stream=!trial&&StreamSelection;
            var voice=ActiveVoice;var writer=ActiveWriter;
            var field=search=Input(catalogQuery,"Find a model");
            var find=Field(field,"Find a model");
            find.Width=compact?147:220;
            var pc=compact?Tool("cpu","This PC",ViewHardware):Act("This PC",ViewHardware,"cpu");
            var compare=compact?Tool("mic","Test with your voice",VoiceTest):Act("Test with your voice",VoiceTest,"mic");
            meters.Add(()=>compare.IsEnabled=CanChangeModels&&transfer.Length==0);
            var head=Header("Models",Inline(find,trial?null:MarginOf(compare,10),MarginOf(pc,10)));
            var page=Stack(head);
            if(trial)
            {
                page.Children.Add(Pair(Label("Try a model for "+ModeName(trialMode),16,Ink,610),
                    Link("Back to Writing",()=>Go("writing"),"arrow-left")));
                page.Children.Add(MarginOf(Note("Only this draft changes until you save it in Writing."),0,6,0,14));
                string[] order=trialMode==3?new[]{"Installed","File size","First edit","Warm edit","Checks"}:
                    new[]{"Installed","File size","Polish","Summary"};
                var sort=Segment(order,trialOrder,i=>{trialOrder=i;Render();},"trial-sort");
                page.Children.Add(compact?sort:Pair(Label("Sort by",13,Muted),sort));
                if(trialMode==3)page.Children.Add(MarginOf(Describe(Note("Reference timings for 25 English words on an RTX 3050 Laptop or Ryzen 5 5600H."),ClockInfo+" "+CleanerReview),0,10));
                else if(trialOrder>=2)page.Children.Add(MarginOf(Note("Details retained in a small sample scored by one AI reviewer."),0,10));
            }
            else if(stream)
            {
                var back=Link(choosingStream?"Cancel":"Use Standard",()=>{
                    if(choosingStream)Go("home");else SelectDictationMode(0);
                },"arrow-left");
                meters.Add(()=>back.IsEnabled=CanChangeModels&&transfer.Length==0);
                page.Children.Add(Pair(Label("Continuous dictation",16,Ink,610),back));
                page.Children.Add(MarginOf(Note("Choose a streaming speech model. Text is typed as you speak."),0,5,0,12));
            }
            else
            {
                int[] modes={0,3,1,2};
                int current=requestedMode!=0?requestedMode:WriterReady(pref.writing)?pref.writing:0;
                var output=Segment(modes.Select(ModeName).ToArray(),Array.IndexOf(modes,current),
                    i=>SelectOutput(modes[i]),"output");
                output.Width=compact?Double.NaN:440;
                meters.Add(()=>output.IsEnabled=CanChangeModels&&transfer.Length==0);
                var after=Label("After recording",14,Ink,580);
                page.Children.Add(compact?Stack(after,Space(6),output):Pair(after,output));
                if(requestedMode!=0)
                    page.Children.Add(MarginOf(Note("Choose a writing model below to turn on "+ModeName(requestedMode)+"."),0,10));
                var plan=PlanFor(data.speech.selected);
                if(plan.Clash(writer,voice))
                    page.Children.Add(MarginOf(Label(Crowded(plan,writer,voice),13,Warn,520,true),0,10));
            }
            if(data.speech.vc==0)
                page.Children.Add(Pair(Note("Microsoft Visual C++ is required."),Act("Install",RuntimeHelp,"external-link")));
            else if(data.speech.runtime==0||data.lab.runtime==0)
                page.Children.Add(Note("Some files are missing. Run Setup again."));
            if(installError.Length!=0)
                page.Children.Add(MarginOf(Label(installError,13,Warn,500,true),0,10));

            var items=new List<(Button button,FrameworkElement row,string terms,bool speech,bool downloading)>();
            var noVoices=MarginOf(Note("No matching speech models"),12,12,8,12);
            var noWriters=MarginOf(Note("No matching writing models"),12,12,8,12);
            FrameworkElement Column(bool speech)
            {
                var list=Stack();
                var models=(speech?data.speech.models:data.lab.models).Where(m=>m.Offered)
                    .Where(m=>!stream||Catalog.Streams(m.key))
                    .Where(m=>speech||requestedMode==0||m.IsCleanup==(requestedMode==3)||m.key==transfer||m.key==queued)
                    .OrderByDescending(m=>m.key==transfer||m.key==queued)
                    .ThenByDescending(m=>m==voice||m==writer)
                    .ThenByDescending(Selected).ThenByDescending(m=>m.Local)
                    .ThenBy(m=>speech?VoiceRank(m):m.key==Catalog.DefaultWriter?0:1)
                    .ThenBy(m=>m.bytes);
                foreach(var m in trial?TrialWriters(models):models)
                {
                    bool downloading=m.key==transfer,waiting=m.key==queued;
                    bool active=m.Local&&(speech?m==voice:m==writer);
                    bool selected=trial?m.Local&&drafts[trialMode].model==m.key:(active||Selected(m))&&!choosingStream;
                    bool canQueue=!trial&&!stream&&transfer.Length!=0&&queued.Length==0&&!m.Local&&data.Find(transfer)?.IsSpeech!=speech;
                    bool shortOnSpace=Shortage(m,canQueue)>0;
                    string action=downloading?cancelling?"Stopping…":"Cancel":waiting?"Unqueue":
                        selected?(trial?"In draft":active?"In use":"Saved"):m.Local?(trial?"Try":"Use"):
                        shortOnSpace?"Low disk space":canQueue?"Queue":"Download";
                    string role=speech?SpeechModels.Coverage(m):m.IsCleanup?"Clean up":"Polish & summarize";
                    if(!speech&&!m.IsCleanup&&!trial&&m.Local&&!ForBoth(m.key))
                    {
                        if(m.key==data.lab.saved[1].model)role="Polish";
                        if(m.key==data.lab.saved[2].model)role="Summarize";
                    }
                    string detail=FileSize(m.bytes)+"  ·  "+role;
                    string title=ModelName(m);
                    var name=Label(title,14,Ink,610,true);
                    var info=Label(detail,12.5,Muted,450,true);
                    var text=Stack(name,Space(4),info);
                    if(trial)text.Children.Add(MarginOf(Label(TrialDetail(m),12.5,Muted,450,true),0,4));
                    var mark=selected?"check":downloading||waiting?"x":m.Local?"arrow-right":canQueue?"plus":"arrow-down-to-line";
                    string color=selected?Good:shortOnSpace&&!downloading&&!waiting?Warn:Main;
                    var command=Inline(new Glyph(mark,15,color,2),
                        compact&&!stream&&!trial?null:MarginOf(Label(action,12.5,color,570),5));
                    var body=Pair(MarginOf(text,0,0,8),command);
                    var button=Touch(body,()=>{
                        if(downloading||waiting)Send(waiting?"unqueueModel":"cancelModel");
                        else if(!selected)SelectFile(m);
                    },action+" · "+title,selected?Sage:Clear,selected?Sage:Soft,10,Pad(compact?8:11,11));
                    AutomationProperties.SetItemStatus(button,detail+" · "+action);
                    if(compact)Help(button,action+" · "+title);
                    if(selected)button.IsHitTestVisible=button.Focusable=false;
                    else meters.Add(()=>button.IsEnabled=!cancelling&&(downloading||waiting||
                        CanChangeModels&&!shortOnSpace&&(transfer.Length==0||canQueue)));
                    var line=InfoRow(button,m,stream,language:"all");
                    var row=MarginOf(downloading?Stack(line,MarginOf(Progress(m),12,0,12,10)):(FrameworkElement)line,0,1,0,1);
                    list.Children.Add(row);
                    items.Add((button,row,title+" "+m.name+" "+m.file+" "+role+" "+ModelNotes.For(m)+
                        (speech?" "+SpeechModels.LanguageList(m):" "+ModelNotes.Languages(m))+(speech&&Catalog.Streams(m.key)?" streaming continuous":"")+
                        (m.Local?" installed":""),speech,downloading||waiting));
                }
                list.Children.Add(speech?noVoices:noWriters);
                var titleRow=Inline(new Glyph(speech?"waveform":"pen-line",17,Muted),
                    MarginOf(Label(speech?"Speech":"Writing",16,Ink,620),8));
                return Stack(MarginOf(titleRow,2,20,0,10),ListPanel(list,15,All(compact?5:8)));
            }
            var columns=trial?Column(false):stream?Column(true):Row((Column(true),-1),(Space(1),compact?10:16),(Column(false),-1));
            page.Children.Add(columns);
            void Filter()
            {
                catalogQuery=field.Text;
                var words=catalogQuery.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                bool speech=false,writing=false;
                foreach(var item in items)
                {
                    bool visible=item.downloading||words.All(w=>item.terms.IndexOf(w,StringComparison.CurrentCultureIgnoreCase)>=0);
                    item.row.Visibility=visible?Visibility.Visible:Visibility.Collapsed;
                    if(visible){if(item.speech)speech=true;else writing=true;}
                }
                noVoices.Visibility=speech?Visibility.Collapsed:Visibility.Visible;
                noWriters.Visibility=writing?Visibility.Collapsed:Visibility.Visible;
            }
            Filter();
            field.TextChanged+=(s,e)=>{Filter();scroll.ScrollToTop();};
            var actions=items.Select(i=>i.button).Where(b=>b.Focusable).ToArray();
            ListKeys(field,field,()=>actions);ListKeys(columns,field,()=>actions);
            return page;
        }
    }
}
