using System;
using System.Linq;
using System.Windows;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string speechKey, writerKey, transfer="", queued="", pending="", installError="";
        private bool cancelling;
        private long transferred;
        private bool ForBoth(string key)=>data.lab.saved[1].model==key && data.lab.saved[2].model==key;
        private bool Selected(Model m)=>m.Local && (m.IsSpeech?data.speech.selected==m.key:m.IsCleanup?data.lab.saved[3].model==m.key:ForBoth(m.key));
        private Machine machine;
        private bool scanning,speechPicked,writerPicked;
        private ModelChoices setupChoices;
        private void RestoreChoices(ModelChoices choices)
        {
            setupChoices=choices;
            string voice=choices.Read(true),writer=choices.Read(false);
            if(voice!=null&&data.Find(voice)!=null)
            {
                speechKey=voice;speechPicked=true;
                if(first)speechLanguage=choices.Language(data.Find(voice))??LanguageFor(data.Find(voice));
            }
            if(writer==ModelChoices.None||writer!=null&&data.Find(writer)?.Offered==true)
            {writerKey=writer;writerPicked=true;}
        }
        private MemoryPlan Plan=>PlanFor(speechKey);
        private MemoryPlan PlanFor(string key)=>machine==null?null:new MemoryPlan(machine,data.cpu!=0,data.speech.free,data.speech.reserve,
            data.ready!=0&&key==data.speech.selected?data.writerLimit:null,
            data.ready!=0&&key==data.speech.selected?data.cleanupRamLimit:null,WeightsInMemory);
        private bool WriterLoaded=>!String.IsNullOrEmpty(data.lab.loaded);
        private bool WeightsInMemory=>data.ready!=0 || data.loading!=0 || WriterLoaded;
        private string MemoryStatus=>data.loading!=0?"Loading speech…":
            data.ready!=0?(WriterLoaded?"Speech and writing loaded":"Speech loaded"):
            WriterLoaded?"Writing loaded":"Models unloaded";
        private readonly System.Windows.Threading.DispatcherTimer memoryTimer=
            new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(5)};
        private DateTime lastScan;
        // A running recorder supplies its own limit. With no worker, recheck
        // after returning to the app, releasing weights, or a temporary warning.
        // Avoid starting a hardware probe every few seconds on a healthy PC.
        private void RefreshMemory(bool returning)
        {
            if(closing||data==null||machine==null||scanning||WeightsInMemory||busy||preparing||
                !IsVisible||WindowState==WindowState.Minimized||
                (route!="models"&&(route!="home"||ActiveWriter==null)))return;
            var plan=PlanFor(data.speech.selected);
            var writer=data.Find(inspectedWriter)??(started?ActiveWriter:data.Find(writerKey));
            var speech=started?ActiveVoice:data.Find(speechKey);
            bool low=plan.Clash(writer,speech)&&plan.Possible(writer,speech);
            if(machine.ModelsPresent||low||returning&&(DateTime.UtcNow-lastScan).TotalSeconds>=5)
                CheckHardware(true,true);
        }
#if WINDOW_TESTS
        internal Func<System.Threading.Tasks.Task<Machine>> TestDetect;
#endif
        private async void CheckHardware(bool refresh=false,bool quiet=false)
        {
            if(scanning||machine!=null&&!refresh)return;
            scanning=true;
            bool loaded=WeightsInMemory;
#if WINDOW_TESTS
            if(quiet&&TestDetect==null){scanning=false;return;}
            var detected=await (TestDetect?.Invoke()??Machine.Detect());
#else
            var detected=await Machine.Detect();
#endif
            scanning=false;
            if(closing || data==null)return;
            lastScan=DateTime.UtcNow;
            var old=PlanFor(data.speech.selected);
            machine=detected;
            machine.ModelsPresent=loaded||WeightsInMemory;
            if(quiet&&started&&sheet!="hardware"&&sheet!="details"&&old!=null&&
                old.Clash(ActiveWriter,ActiveVoice)==PlanFor(data.speech.selected).Clash(ActiveWriter,ActiveVoice))return;
            PickDefaults();
            if(route=="models"||route=="home"&&pref.writing!=0&&!busy)Render();
            if(route=="recordings"&&recordStage==RecordStage.Setup)RecordingHardwareReady();
        }
        private Model Suggested(bool speech)
        {
            var plan=Plan;
            if(plan==null)return null;
            return speech?plan.Speech(data.speech.models,null,SpeechLanguage):SuggestedWriter(!EnglishNotes);
        }
        private Model SuggestedWriter(bool cleanup)=>Plan?.Writer(data.lab.models.Where(m=>m.IsCleanup==cleanup),
            data.Find(speechKey)??Suggested(true),cleanup&&pref.automatic!=0);
        private long Shortage(Model m,bool waiting=false)
        {
            if(!data.speech.free.HasValue || m.Local)return 0;
            long other=waiting?Math.Max(0,(data.Find(transfer)?.bytes??0)-data.speech.written):0;
            return Math.Max(0,m.bytes+other+data.speech.reserve-data.speech.free.Value);
        }
        private Model DefaultWriter()
        {
            // Offer a compatible file already on disk before another download.
            // Only an explicit action changes the saved prompts or output mode.
            var plan=Plan;
            var voice=data.Find(speechKey);
            Model Saved(int mode)=>data.Find(data.lab.saved[mode].model);
            if(pref.writing!=0&&Saved(pref.writing)?.Local==true)return Saved(pref.writing);
            var saved=new[]{Saved(1),Saved(3)}.FirstOrDefault(m=>m?.Local==true&&plan?.Clash(m,voice)!=true);
            if(saved!=null)return saved;
            if(plan==null||voice==null)return data.Find(Catalog.DefaultWriter);
            var local=data.lab.models.Where(m=>m.Local&&!plan.Limited(voice,m)).ToArray();
            if(local.Length!=0)
                return plan.Writer(local.Any(m=>!m.IsCleanup)?local.Where(m=>!m.IsCleanup):local,voice,pref.automatic!=0);
            var offer=Suggested(false);
            return CanGuideWriter(offer)&&plan.SpaceFor(voice,offer)&&!plan.Clash(offer,voice)?offer:null;
        }
        private void PickDefaults()
        {
            // An installed choice or explicit selection wins over a new recommendation.
            if(!speechPicked || data.Find(speechKey)==null)
                speechKey=first?Suggested(true)?.key:data.speech.selected;
            if(!writerPicked || (writerKey!=ModelChoices.None && data.Find(writerKey)?.Offered!=true))
                writerKey=DefaultWriter()?.key??ModelChoices.None;
        }
        private void Pick(Model m)
        {
            if(m==null||!m.Offered)return;
            // A later choice in Models supersedes any deferred setup selection.
            if(setupChoices!=null && (m.IsSpeech?speechKey:writerKey)!=m.key)
                setupChoices.Save(m.IsSpeech,null);
            if(m.IsSpeech){speechKey=m.key;speechPicked=true;}
            else {writerKey=m.key;writerPicked=true;}
        }
        private void Install(Model m,string command,bool quick=false)
        {
            if(m==null || !m.Offered || pending.Length!=0)return;
            if(busy){Notify("Finish the current task first.");return;}
            if(data.speech.vc==0){RuntimeHelp();return;}
            if(m.IsSpeech?data.speech.runtime==0:data.lab.runtime==0)
            {Notify("Some files are missing. Run Setup again.");return;}
            if(!m.IsSpeech && !m.IsCleanup && data.lab.readable==0 && command!="installModel")
            {Notify("Check WritingPrompts.tsv before changing writers.");return;}
            var missing=Shortage(m,command=="queueModel");
            if(missing>0){Notify("Free "+SizeOf(missing)+" or choose a smaller download.");return;}
            pending=m.key;installError="";
            // The selected or downloading file moves to the top of the list.
            if(route=="models")scroll.ScrollToTop();
            if(quick)quickRequest=m.key;
            if(m.IsSpeech)Send(command,m.key,LanguageFor(m));
            else Send(command,m.key);
            LiveUI();
        }
        private void RuntimeHelp()=>Dialog("vc","One more component",
            Stack(Note("Install Microsoft Visual C++ for Windows x64. Then refresh this page."),
                Space(18),Act("Get from Microsoft",()=>{Dismiss();Send("vcRuntime");},"external-link",true)),434);
        private void ReceiveModel(Message m)
        {
            if(m.setupResult!=null){SetupResult(m.setupResult);return;}
            if(m.labDownload!=null)
            {
                bool changed=transfer!=m.labDownload||queued!=m.queued||cancelling!=(m.stopping!=0)||pending.Length!=0;
                transfer=m.labDownload;queued=m.queued??"";cancelling=m.stopping!=0;
                transferred=m.bytes;pending="";
                if(transfer.Length==0){quickRequest="";pendingDraft=null;}
                if(activateModel!=transfer&&activateModel!=queued)activateModel="";
                if(changed && (route=="models" || route=="writing"&&!editorFocused()))Render();
                else LiveUI();
                return;
            }
            if(m.labInstalled==null && m.labInstallError==null)return;
            pending="";transfer="";queued="";
            bool quick=m.labInstalled==quickRequest && m.selected!=0;
            quickRequest="";
            if(m.labInstallError!=null)
            {
                pendingDraft=null;
                activateModel="";
                installError=m.labInstallError=="Download cancelled."?"":m.labInstallError;
                if(route!="models"||installError.Length==0)Notify(m.labInstallError);
                else scroll.ScrollToTop();
            }
            else
            {
                var model=data.Find(m.labInstalled);
                if(model==null)return;
                model.installed=1;
                installError="";
                if(m.selected!=0)Pick(model);
                if(m.selected!=0&&model.key==activateModel&&pref.continuous==0&&WriterReady(activateMode)
                    &&data.lab.saved[activateMode].model==model.key)
                {
                    activateModel="";
                    requestedMode=0;
                    Set("writing",activateMode);
                    Notify(ModelName(model)+" selected for "+ModeName(activateMode)+".");
                }
                else if(quick)
                {
                    if(route=="models" && sheet==null)Go("home",false);
                    speechLanguage=null;
                    Notify(pref.continuous!=0?"Continuous dictation is ready.":"Dictation is ready.");
                }
                else if(m.selected!=0 && model.IsSpeech)Notify("Dictation is ready.");
                else if(m.selected!=0&&model.IsCleanup)
                {
                    writeMode=3;
                    Notify(pref.continuous!=0?"Cleanup model saved for Standard.":
                        pref.writing==3?"Cleanup model selected.":"Ready. Choose Clean up under After recording.");
                }
                else if(m.selected!=0)Notify(pref.writing==1||pref.writing==2?"Selected for Polish and Summarize.":
                    "Writer saved. Choose Polish or Summarize under After recording.");
                else if(m.labInstalled==sessionDownload)Notify(model.IsSpeech?"Speech model installed. Ready to record.":"Writer installed. You can now draft notes.");
                else Notify("Download complete. Ready to try in Writing.");
                if(m.selected==0 && pendingDraft==model.key)
                {
                    drafts[pendingMode].model=model.key;
                    pendingDraft=null;
                    if(route=="models"&&trialMode==pendingMode&&sheet==null)Go("writing",false);
                }
            }
            if(route=="models" || route=="writing"&&!editorFocused())Render();
            if(sheet=="benchmark" && !Timing)CompareWriters(true);
        }
        private FrameworkElement Progress(Model model)
        {
            var bar=Box(null,model.IsSpeech?Pack.Signal:Ink,4);
            var track=Box(bar,Soft,4);
            track.Height=6;bar.HorizontalAlignment=HorizontalAlignment.Left;
            var percent=Label("",12,Muted,600);
            var counter=Label("",12,Muted);
            Action tick=()=>{
                double ratio=Math.Max(0,Math.Min(1,transferred/(double)model.bytes));
                bar.Width=track.ActualWidth*ratio;
                percent.Text=Math.Floor(ratio*100)+"%";
                counter.Text=cancelling?"Stopping…":transferred==0?"Connecting…":transferred>=model.bytes?"Verifying…":
                    FileSize(transferred)+" / "+FileSize(model.bytes);
            };
            track.SizeChanged+=(s,e)=>tick();
            meters.Add(tick);
            return Stack(Space(13),track,Space(5),Pair(counter,percent));
        }
    }
}
