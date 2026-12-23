using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Automation;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string speechKey, writerKey, transfer="", queued="", pending="", installError="", failedKey="";
        private bool cancelling;
        private bool StreamSelection=>pref.continuous!=0 || (quickRequest.Length!=0 && switchLive);
        private long transferred;
        private readonly string[] featured={Catalog.DefaultWriter,"bonsai2","mini2","qwen2"};
        private bool ForBoth(string key)=>data.lab.saved[1].model==key && data.lab.saved[2].model==key;
        private bool Selected(Model m)=>m.Local && (m.IsSpeech?data.speech.selected==m.key:m.IsCleanup?data.lab.saved[3].model==m.key:ForBoth(m.key));
        private Machine machine;
        private bool scanning,speechPicked,writerPicked,probeSpeech,probeEditor;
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
            data.ready!=0&&key==data.speech.selected?data.cleanupRamLimit:null);
        private bool WeightsInMemory=>data.ready!=0 || data.loading!=0 || !String.IsNullOrEmpty(data.lab.loaded);
        private async void CheckHardware(bool refresh=false)
        {
            if(scanning||machine!=null&&!refresh)return;
            scanning=true;
            bool loaded=WeightsInMemory;
            machine=await Machine.Detect();
            scanning=false;
            if(closing || data==null)return;
            machine.ModelsPresent=loaded||WeightsInMemory;
            PickDefaults();
            if(route=="models"||route=="home"&&pref.writing!=0&&!busy)Render();
            if(route=="recordings"&&recordStage==RecordStage.Setup)RecordingHardwareReady();
            if(sheet=="probe")SelectModel(probeSpeech,probeEditor);
            if(sheet=="checkSwitcher")ShowSwitcher();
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
            if(quick)
            {
                switchLive=command=="streamModel";
                quickRequest=m.key;
                if(!m.Local){Pick(m);Go("models",false);}
            }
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
                if(transfer.Length==0)quickRequest="";
                if(!preparing&&sessionDownload.Length==0){Pick(data.Find(transfer));Pick(data.Find(queued));}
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
                failedKey=m.modelKey;
                installError=m.labInstallError=="Download cancelled."?"":m.labInstallError;
                if(route!="models"||installError.Length==0)Notify(m.labInstallError);
            }
            else
            {
                var model=data.Find(m.labInstalled);
                if(model==null)return;
                model.installed=1;
                installError="";
                if(m.selected!=0)Pick(model);
                if(quick)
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
                else if(m.selected!=0)Notify("Selected for Polish and Summarize.");
                else if(m.labInstalled==sessionDownload)Notify(model.IsSpeech?"Speech model installed. Ready to record.":"Writer installed. You can now draft notes.");
                else Notify("Download complete. Ready to try in Writing.");
                if(m.selected==0 && pendingDraft==model.key)
                {
                    drafts[pendingMode].model=model.key;
                    pendingDraft=null;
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
        private FrameworkElement ModelCard(Model m)
        {
            var speech=m.IsSpeech;
            var active=m.key==transfer;
            var waiting=m.key==queued;
            var selected=Selected(m);
            var canQueue=transfer.Length!=0 && queued.Length==0 && !m.Local && data.Find(transfer)?.IsSpeech!=speech;
            string state=active?"Downloading":waiting?"In queue":selected?"Selected":m.Local?"Installed":
                speech?"":"Optional";
            var kind=Inline(new Glyph(speech?"waveform":m.IsCleanup?"text-check":"pen-line",15,speech?Main:Muted,2.0),
                MarginOf(Label(speech?"Speech":m.IsCleanup?"Clean up":"Polish & summarize",12.5,Muted,550),6),state==""?null:
                MarginOf(Label("·   "+state,12.5,selected?Good:Muted,500),7));
            var name=Label(ModelName(m),compact?14.5:16,Ink,620);
            var option=Row((name,-1),(MarginOf(new Glyph("chevron-down",15,Muted),7),0));
            option.HorizontalAlignment=HorizontalAlignment.Left;
            var summary=Label(ModelNotes.For(m),12.5,Muted,400,true);
            var text=Stack(kind,Space(5),option,Space(4),summary);
            var pick=Touch(text,()=>{if(speech)ChooseModel(true,false);else TaskDialog();},speech?"Choose speech model":"Choose writer",
                Clear,Subtle,10,Pad(9,8));
            pick.IsHitTestVisible=pick.Focusable=!active&&!waiting;
            Describe(pick,ModelNotes.For(m));
            Button action;
            if(active||waiting)
                action=Act(waiting?"Unqueue":"Cancel",()=>Send(waiting?"unqueueModel":"cancelModel"),"x");
            else if(selected)
                action=speech?Act("Dictate",()=>{started=true;Go("home");},"arrow-right",true):
                    Act("Try it",()=>{started=true;OpenLab(null,m.IsCleanup?3:pref.writing==2?2:1);},m.IsCleanup?"text-check":"pen-line");
            else
            {
                string label=m.Local?(speech||m.IsCleanup?"Use":"Use for both"):canQueue?"Queue":"Download";
                action=Act(label,()=>Install(m,m.Local?"useModel":canQueue?"queueModel":"getAndUse"),
                    m.Local?"check":canQueue?"plus":"arrow-down-to-line",speech);
                Help(action,m.Local?(speech?"Switch speech model":m.IsCleanup?"Use for Clean up":"Use for Polish and Summarize"):
                    speech?"Download and select this speech model":m.IsCleanup?"Download and use for cleanup":"Download and use for Polish and Summarize");
                meters.Add(()=>action.IsEnabled=!busy && pending.Length==0 && (transfer.Length==0||canQueue));
            }
            var info=Tool("info","About "+m.name,()=>Details(m),Muted,34);
            Help(info,"Details and comparison");
            pick.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.F1){e.Handled=true;Details(m);}};
            NameOf(action,AutomationProperties.GetName(action)+" · "+ModelName(m));
            var size=Help(Label(FileSize(m.bytes),13,Muted,500),m.Local?"Installed file size":"Download size");
            size.VerticalAlignment=VerticalAlignment.Center;
            action.MinWidth=compact?112:128;
            var row=Row((pick,-1),(MarginOf(size,6,0,compact?9:24),0),(action,0),(MarginOf(info,6),0));
            var column=Stack(row);
            if(active)column.Children.Add(Progress(m));
            if(!active&&!waiting && !m.Local && Shortage(m,canQueue)>0)
                column.Children.Add(MarginOf(Label("Free "+SizeOf(Shortage(m,canQueue))+" or choose a smaller file.",13,Warn,500,true),8,6));
            if(installError.Length!=0 && failedKey==m.key)
                column.Children.Add(MarginOf(Pair(Label(installError,13,Warn,500,true),Link("Details",()=>Details(m))),8,6));
            if(!speech && pref.continuous==0)
                column.Children.Add(MarginOf(Pair(Label("After recording",13,Muted),OutputChoice()),8,8));
            return MarginOf(column,0,compact?3:6,0,compact?3:6);
        }

        private FrameworkElement StreamingModels(Button refresh)
        {
            if(machine==null){CheckHardware();return Stack(Space(75),Scanning());}
            var standard=Act("Switch to Standard",()=>SelectDictationMode(0));
            meters.Add(()=>standard.IsEnabled=pref.continuous!=0&&!busy&&pending.Length==0&&transfer.Length==0);
            var controls=Inline(standard,MarginOf(Tool("hard-drive","Open data folder",()=>Send("modelsFolder")),9),refresh);
            var header=Header("Models",controls);
            var plan=PlanFor(null);
            string free=data.speech.free.HasValue?FileSize(data.speech.free.Value)+" free":"Storage unknown";
            var hardware=HardwareLines(plan,"Data folder",free,"Free space for speech downloads.");
            var rows=Stack();
            SwitchVoices(null,rows,true,true);
            var choices=Stack(MarginOf(hardware,8,0,8),Space(13),Rule(),Space(17),
                MarginOf(Label("Continuous dictation",16,Ink,620),7,0,0,12),rows);
            return Stack(header,Box(choices,Paper,20,Pad(compact?10:18,compact?15:21),Edge));
        }
        private FrameworkElement Models()
        {
            var refresh=Tool("refresh-cw","Check hardware and storage again",()=>{CheckHardware(true);Send("refresh");});
            refresh.IsEnabled=!scanning;
            if(StreamSelection)return StreamingModels(refresh);
            var pairs=Act("Suggested pairs",()=>OpenSwitcher(true,false));
            Help(pairs,"Suggested speech and writing models for this PC.");
            meters.Add(()=>pairs.IsEnabled=transfer.Length==0&&pending.Length==0&&!busy&&machine!=null);
            var controls=Inline(pairs,
                MarginOf(Tool("hard-drive","Open data folder",()=>Send("modelsFolder")),9),refresh);
            var header=Header("Models",controls);
            if(machine==null)
            {
                CheckHardware();
                return Stack(Space(75),Scanning());
            }
            PickDefaults();
            var plan=Plan;
            var voice=data.Find(speechKey)??data.speech.models[0];
            var writer=writerKey==ModelChoices.None?null:data.Find(writerKey);
            long download=MemoryPlan.Download(voice)+MemoryPlan.Download(writer);
            var free=data.speech.free.HasValue?FileSize(data.speech.free.Value)+" free":"Storage unknown";
            var storageHint="Free disk space in the data folder.\n"+(download==0?"Selected files are installed.":
                "Selected downloads   "+FileSize(download))+"\nWriting is optional.";
            var disk=Describe(Label(free,12.5,Muted),storageHint);
            FrameworkElement alert=null;
            if(data.speech.vc==0)
                alert=Box(Pair(Note("Microsoft Visual C++ is required."),Act("Install",RuntimeHelp,"external-link")),"#FFF5E4",12,All(12));
            else if(data.speech.runtime==0||data.lab.runtime==0)
                alert=Box(Note("Some files are missing. Run Setup again."),"#FFF5E4",12,All(13));
            bool suggested=!speechPicked&&!writerPicked&&first&&Suggested(true)==voice&&Suggested(false)==writer;
            bool constrained=plan.DiskConstrained(data.speech.models,data.lab.models);
            bool fits=plan.SpaceFor(voice,writer)&&!plan.Limited(voice,writer);
            bool showTitle=suggested&&fits;
            string heading=suggested&&fits?constrained?"Suggested for available space":"Suggested for this PC":"Models";
            long installed=data.speech.models.Concat(data.lab.models).Where(m=>m.Local).Sum(m=>m.bytes);
            var hardware=showTitle?HardwareLines(plan):HardwareLines(plan,
                installed>0?FileSize(installed)+" installed":"No models installed",free,storageHint);
            var title=Pair(Help(Label(heading,17,Ink,620),constrained?
                "Disk space limits the suggested pair. Files you already have are counted once.":
                "Suggestions use GPU memory first, then system RAM, CPU and free disk space."),disk);
            var optional=writer==null?MarginOf(Pair(Note("Speech only"),
                Act("Add a writing model",TaskDialog,"plus")),9,9,8,9):null;
            var choices=Stack(showTitle?MarginOf(title,9,0,0,5):null,ModelCard(voice),Rule(),
                optional??ModelCard(writer));
            var card=Box(Stack(MarginOf(hardware,8,0,8),Space(compact?10:16),Rule(),Space(showTitle?(compact?9:16):4),choices,
                Rule(),MarginOf(Estimates(plan,voice,writer,animateEstimate),8,compact?8:15,8)),Paper,20,
                Pad(compact?10:18,compact?15:21),Edge);
            animateEstimate=false;
            var page=Stack(header,alert==null?null:MarginOf(alert,0,0,0,14),card);
            return page;
        }
        private bool animateEstimate,cleanerList;
        private string modelQuery="";
        private enum WriterOrder { Suggested, Size, Polish, Summary }
        private WriterOrder writerOrder;
        private void ChooseModel(bool speech,bool editor,bool cleanup=true)
        {
            cleanerList=!speech&&(editor?writeMode==3:cleanup);
            modelQuery="";writerOrder=WriterOrder.Suggested;
            cleanupOrder=languageFilter=0;
            if(machine==null)
            {
                probeSpeech=speech;probeEditor=editor;
                Dialog("probe",speech?"Speech":"Writing",Scanning(),405);
                CheckHardware();
                return;
            }
            SelectModel(speech,editor);
        }
        private void SelectModel(bool speech,bool editor,bool sorting=false)
        {
            if(speech){shownLanguage=null;SpeechDialog();return;}
            if(cleanerList){SelectCleaner(editor,sorting);return;}
            sheetMeter=null;
            var list=Stack();
            var chosen=editor?drafts[writeMode].model:writerKey;
            var suggestion=SuggestedWriter(false);
            var plan=Plan;
            IEnumerable<Model> options=data.lab.models.Where(m=>!m.IsCleanup&&m.Offered)
                .OrderBy(m=>m==suggestion?-1:Array.IndexOf(featured,m.key)<0?m.Local||chosen==m.key?4:5:Array.IndexOf(featured,m.key))
                .ThenBy(m=>m.bytes);
            bool scored=writerOrder==WriterOrder.Polish||writerOrder==WriterOrder.Summary;
            int Kept(Model model)=>writerOrder==WriterOrder.Polish?Checks.PolishKept(model.key):Checks.SummaryKept(model.key);
            int trials=writerOrder==WriterOrder.Polish?Checks.PolishCount:Checks.SummaryCount;
            string review="Examples that kept the requested details. One AI reviewer checked a small local sample. Results can vary.";
            if(writerOrder==WriterOrder.Size)options=options.OrderBy(m=>m.bytes);
            if(scored)options=options.OrderByDescending(Kept).ThenBy(m=>m.bytes);
            // Search the catalog without opening a second screen or querying the network.
            var all=new List<(Model item,FrameworkElement row)>();
            var filterBox=Input(modelQuery,"Search writers");
            var nothing=MarginOf(Note("No writers match that search."),10,14,0,12);

            FrameworkElement pinned;
            {
                filterBox.MaxLength=160;
                var field=Field(filterBox,"Search writers or tasks");
                field.BorderThickness=All(0);
                var clear=Tool("x","Clear search",()=>{filterBox.Clear();filterBox.Focus();});
                var search=Box(Row((new Glyph("search",17,Muted),18),(field,-1),(clear,0)),Paper,11,M(12,0,4),Edge);
                filterBox.GotKeyboardFocus+=(s,e)=>search.BorderBrush=B(Main);
                filterBox.LostKeyboardFocus+=(s,e)=>search.BorderBrush=B(Edge);
                void ClearState()=>clear.Visibility=filterBox.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
                ClearState();
                filterBox.TextChanged+=(s,e)=>ClearState();
                var order=Segment(new[]{"Suggested","File size","Polish","Summary"},(int)writerOrder,index=>{
                    if(writerOrder==(WriterOrder)index)return;
                    writerOrder=(WriterOrder)index;
                    SelectModel(false,editor,sorting:true);
                });
                var sort=Row((Label("Sort by",12.5,Muted,500),59),(order,-1));
                var context=scored?MarginOf(Describe(Label("Key details kept   ·   "+trials+
                    " examples reviewed by one AI judge",13,Muted,470,true),review),1,10):null;
                pinned=MarginOf(Stack(WriterTabs(editor),search,Space(10),sort,context),0,0,0,11);
                Help(filterBox,"Search by name, task or file format.");
                filterBox.TextChanged+=(s,e)=>{modelQuery=filterBox.Text;UpdateList();};
            }
            foreach(var m in options)
            {
                bool selected=chosen==m.key;
                bool suggested=m==suggestion&&plan!=null&&plan.Fits(m)&&plan.SpaceFor(m,data.Find(speechKey));
                bool clash=plan!=null&&plan.Clash(m,data.Find(speechKey));
                suggested&=!clash;
                var name=ModelName(m);
                string status=Selected(m)?"Selected":m.Local?"Installed":suggested?"Suggested":"";
                string detail=plan==null?"":MemoryPlan.Approx(plan.Usage(m))+" "+(plan.Shared?"shared":plan.Unit);
                bool over=clash||plan!=null&&!plan.Fits(m);
                var check=selected?new Glyph("check",17,Main,2.3):null;
                var title=Row((Label(name,14.5,selected?Dark:Ink,600,true),-1),
                    (status==""?null:MarginOf(Label(status,11.5,m.Local?Good:Main,550),9),0));
                title.HorizontalAlignment=HorizontalAlignment.Left;
                var text=Stack(title,Space(4),Label(ModelNotes.For(m),12.5,Muted,400,true),
                    clash?MarginOf(Label("Not recommended. Won't fit in memory with speech.",12.5,Warn,500,true),0,3):null);
                var amount=Label(FileSize(m.bytes),13,Ink,550);
                amount.HorizontalAlignment=HorizontalAlignment.Right;
                var memory=Label(detail,12,over?Warn:Muted,450);
                memory.HorizontalAlignment=HorizontalAlignment.Right;
                var sizes=MarginOf(Stack(amount,Space(4),memory),12);
                sizes.MinWidth=86;
                string score=scored&&Kept(m)>=0?Kept(m)+" / "+trials:"";
                var grade=score==""?null:Describe(MarginOf(Label(score,13,Ink,600),7),review);
                var button=Touch(Row((check??(UIElement)Space(1),24),(text,-1),(grade,0),(sizes,0)),()=>{
                    if(editor)
                    {
                        if(m.Local){drafts[writeMode].model=m.key;Dismiss();Render();}
                        else OfferWriter(m);
                    }
                    else {animateEstimate=chosen!=m.key;Pick(m);Dismiss();Render();}
                },name,selected?Tint:Clear,selected?"#F9DACB":Soft,11,Pad(12,11));
                AutomationProperties.SetItemStatus(button,selected?"Chosen":status);
                var row=MarginOf(InfoRow(button,m),0,0,0,4);
                all.Add((m,row));
                list.Children.Add(row);
            }
            void UpdateList()
            {
                int visible=0;
                foreach(var entry in all)
                {
                    var m=entry.item;
                    bool match=(ModelName(m)+" "+m.name+" "+m.file+" "+ModelNotes.For(m))
                        .IndexOf(modelQuery.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
                    entry.row.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                    if(match)visible++;
                }
                nothing.Visibility=visible==0?Visibility.Visible:Visibility.Collapsed;
            }
            UpdateList();
            list.Children.Add(nothing);
            Dialog("choose",editor?ModeName(writeMode)+" writer":"Writing models",list,718,
                redraw:sheet=="choose",pinned:pinned);
            if(!sorting){filterBox.Focus();filterBox.CaretIndex=filterBox.Text.Length;}
        }
        private void OfferWriter(Model m)
        {
            if(!m.Offered){ChooseModel(false,true);return;}
            var action=Act("Download",()=>{
                Dismiss();
                pendingDraft=m.key; pendingMode=writeMode;
                Install(m,"installModel");
                if(pending!=m.key)pendingDraft=null;
            },"arrow-down-to-line",true);
            action.IsEnabled=transfer.Length==0 && pending.Length==0 && !busy;
            Dialog("offer",m.IsCleanup?"Download cleanup model?":"Download writer?",Stack(
                Label(ModelName(m),16,Ink,600,true),Space(5),Note(ModelNotes.For(m)),Space(5),Note(SizeOf(m.bytes)+"   ·   "+m.license),
                m.IsCleanup?MarginOf(Note(ModelNotes.Languages(m)),0,5):null,
                Plan!=null&&Plan.Clash(m,data.Find(speechKey))?MarginOf(Label(Crowded(m,data.Find(speechKey)),13,Warn,540,true),0,9):null,
                Space(12),Note("Use it in this draft. Save to make it your default."),
                Space(20),Pair(Link("Back",()=>SelectModel(false,true),"arrow-left"),action)),460);
        }
    }
}
