using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;

namespace VoiceDesktop
{
    // The first launch shows one named speech model and one named writing
    // model. Both can be changed before anything is downloaded.
    internal sealed partial class Desk
    {
        private bool preparing,setupOriginal;
        private string setupError="";
        private bool EnglishNotes=>SpeechLanguage=="en"||SpeechLanguage=="auto";
        private bool MultipleLanguages=>Pairing.Multilingual(SpeechLanguage);
        private bool CanGuideWriter(Model model)=>model==null||
            (model.Offered&&!model.IsSpeech&&
            (model.key=="spokenly"?MultipleLanguages||EnglishNotes:EnglishNotes));

        private void OpenGuide()
        {
            if(pref.continuous!=0){OpenSwitcher(false,true);return;}
            if(first&&transfer.Length==0&&pending.Length==0&&!busy){started=false;setupError="";}
            Go("models");
        }
        private void LeaveGuide()
        {
            if(preparing)return;
            started=true;
            Go("home",false);
        }
        private FrameworkElement GuideDevice()
        {
            var plan=Plan;
            string name=plan.Cpu?machine.Cpu:machine.Gpu;
            string device=plan.Cpu?"CPU":"GPU";
            string memory=plan.Pool==0?"":MemoryPlan.Size(plan.Pool)+" "+plan.Unit;
            var info=Row((new Glyph(plan.Cpu?"cpu":"gpu",16,Muted),18),
                (MarginOf(Label(compact?device:name,12.5,Muted,510),6),-1),
                (MarginOf(Label(memory,12.5,Muted,550),9),0));
            var button=Touch(info,()=>{
                var disk=data.speech.free.HasValue?FileSize(data.speech.free.Value)+" free":"Storage unknown";
                Dialog("guidePc","This PC",Stack(HardwareLines(Plan,"Data folder",disk,"Free disk space for downloads."),
                    Space(13),Rule(),Space(13),Pair(Note("Suggestions use language, memory and storage."),
                    Act("Refresh",()=>{Dismiss();CheckHardware(true);Send("refresh");},"refresh-cw"))),596);
            },"This PC",Clear,Subtle,8,Pad(6,6));
            button.MaxWidth=compact?190:365;
            button.VerticalAlignment=VerticalAlignment.Center;
            return Help(button,"View hardware and storage");
        }

        private FrameworkElement Guide()
        {
            if(machine==null)
            {
                CheckHardware();
                return Stack(Center(Brand(36)),Space(28),Scanning());
            }
            PickDefaults();
            var voice=data.Find(speechKey);
            var writer=data.Find(writerKey);
            if(preparing)return GuideProgress(voice,writer);
            var plan=Plan;
            double side=compact?9:15,gap=compact?10:14;
            FrameworkElement Choice(string kind,string icon,Model model,string empty,string name,Action change)
            {
                var title=Label(model==null?empty:ModelName(model),compact?15.5:17,Ink,640,true);
                var detail=Label(model==null?"Your words stay as transcribed":ModelNotes.For(model)+
                    (model.IsSpeech?"   ·   "+SpeechModels.Coverage(model):""),13,Muted,430,true);
                var text=Stack(Label(kind,12.5,Muted,570),Space(4),title,Space(4),detail);
                var size=Label(model==null?"":model.Local?"Installed":FileSize(model.bytes),13.5,Ink,570);
                size.VerticalAlignment=VerticalAlignment.Center;
                var pick=Act("Change",change);
                NameOf(pick,name);
                return MarginOf(Row((MarginOf(new Glyph(icon,20,Main),0,0,compact?11:16),compact?31:36),(text,-1),
                    (MarginOf(size,8,0,compact?10:18),0),(pick,0)),side,gap,side,gap);
            }
            var language=Dropdown(SpeechModels.Language(SpeechLanguage),null,"Spoken language",()=>VoiceOptions(true,setup:true));
            var rows=Stack(Choice("Speech","waveform",voice,"","Change speech model",()=>{shownLanguage=null;SpeechDialog();}),Rule(),
                Choice("Writing",writer?.IsCleanup==true?"text-check":"pen-line",writer,"No writing model","Change writing model",TaskDialog),Rule(),
                MarginOf(Pair(Label("Spoken language",13.5,Ink,540),language),side,9,side,writer==null?9:3));
            if(writer!=null)
            {
                string mode=writer.IsCleanup?"Clean up":"Polish";
                var after=Segment(new[]{mode,"Original"},setupOriginal?1:0,i=>{setupOriginal=i==1;Render();},"setup-output");
                rows.Children.Add(MarginOf(Pair(Help(Label("After recording",13.5,Ink,540),
                    mode+" runs the writing model on every dictation. Original types your words as spoken."),after),side,3,side,9));
            }
            bool space=plan.SpaceFor(voice,writer);
            long bytes=MemoryPlan.Download(voice)+MemoryPlan.Download(writer);
            string problem=!space?"Free "+SizeOf(bytes+data.speech.reserve-(data.speech.free??0))+" or choose a smaller model.":
                setupError.Length>0?setupError:plan.Clash(writer,voice)?ModelName(writer)+" doesn't fit in memory with speech.":
                plan.Fits(voice)?"":ModelName(voice)+" may not fit in memory.";
            var download=Act(bytes==0?"Start dictating":"Download   ·   "+FileSize(bytes),()=>BeginSetup(voice,writer),
                bytes==0?"arrow-right":"arrow-down-to-line",true);
            NameOf(download,"Get started");
            download.MinHeight=44;
            meters.Add(()=>download.IsEnabled=space&&!busy&&!preparing);
            var device=GuideDevice();
            device.HorizontalAlignment=HorizontalAlignment.Left;
            var skip=Link(first?"Set up later":"Done",LeaveGuide);
            Help(skip,"Open the app without downloading. You can return from Dictate.");
            var page=Stack(Pair(Brand(30),skip),Space(compact?18:26),Label("Suggested setup",compact?24:29,Ink,660,true),Space(6),
                Label(writer==null?"Speech only. You can add a writing model at any time.":
                    speechPicked||writerPicked?"Your choice for this PC. Change either one now or later.":
                    "Two models that suit this PC. Change either one now or later.",14.5,Muted,430,true),Space(compact?13:18),
                ListPanel(rows,16,All(4)),
                problem.Length==0?null:MarginOf(Pair(Label(problem,13,Warn,500,true),
                    Link("Refresh",()=>{setupError="";Send("refresh");},"refresh-cw")),2,10),
                Space(compact?12:18),Pair(MarginOf(device,-6),download),Space(compact?6:14),Rule(),Space(5),
                Pair(Note("Used "+Pack.Name+" before?"),Link("Bring in your data",BringData,"hard-drive")));
            page.MaxWidth=720;
            return page;
        }

        // The first start finds earlier copies by itself. This covers a copy
        // in a folder that Windows does not know about.
        private void BringData()
        {
            if(busy||preparing||transfer.Length!=0||pending.Length!=0){Notify("Finish the current task first.");return;}
            string folder;
#if WINDOW_TESTS
            if(TestFolder!=null)folder=TestFolder();
            else
#endif
            try{folder=Folders.Pick(new WindowInteropHelper(this).Handle,"","Folder of your earlier "+Pack.Name);}
            catch(System.Runtime.InteropServices.COMException){Notify("Windows could not open the folder window.");return;}
            if(folder==null)return;
            if(first){Send("bringData",folder);return;}
            Dialog("bringData","Use this data?",Stack(Note(folder),Space(12),
                Note("Settings, dictionary, prompts, statistics and history from this folder replace the current ones. Recordings and models are added. "+
                    "The current files are kept in the data folder. "+Pack.Name+" restarts."),Space(18),
                Act("Use this data",()=>{Dismiss();Send("bringData",folder);},"check",true)),500);
        }

        private IEnumerable<Model> TaskModels()
        {
            IEnumerable<string> keys=EnglishNotes?new[]{Catalog.DefaultWriter,"fast","sotto"}:
                MultipleLanguages?new[]{"spokenly"}:Array.Empty<string>();
            if(writerKey!=null&&writerKey!=ModelChoices.None)keys=keys.Concat(new[]{writerKey});
            return keys.Distinct().Select(data.Find).Where(m=>m?.Offered==true);
        }
        private static string TaskTitle(Model m)
        {
            switch(m?.key)
            {
                case null:return "Speech only";
                case "sotto":return "Small corrections";
                case "fast":return "Lists and corrections";
                case "bonsai4":return "General writing";
                case "spokenly":return "Multilingual cleanup";
                default:return m.IsCleanup?"Clean up":"Polish and summarize";
            }
        }
        private void TaskDialog()
        {
            var rows=Stack();
            foreach(var model in TaskModels().Concat(new Model[]{null}))
            {
                string key=model?.key??ModelChoices.None;
                bool active=writerKey==key;
                string name=model==null?"No writing model":ModelName(model);
                string desc=model==null?"Keep the transcript as it is":TaskTitle(model)+"   ·   "+ModelNotes.For(model);
                bool clash=Plan!=null&&Plan.Clash(model,data.Find(speechKey));
                if(clash)desc="Not recommended. Won't fit in memory with speech.";
                var size=Label(model==null?"":model.Local?"Installed":FileSize(model.bytes),13.5,Ink,570);
                size.HorizontalAlignment=HorizontalAlignment.Right;
                var row=Row((ChoiceMark(active),24),(MarginOf(Stack(Label(name,15,Ink,620,true),Space(4),
                    Label(desc,12.5,clash?Warn:Muted,430,true)),12,0,16),-1),(size,88));
                var button=Touch(row,()=>{
                    animateEstimate=writerKey!=key;
                    if(model==null)
                    {
                        writerKey=key;writerPicked=true;
                        if(!first){setupChoices?.Save(false,key);if(pref.writing!=0)Set("writing",0);}
                    }
                    else Pick(model);
                    Dismiss();Render();
                },name,active?Tint:Clear,active?Tint:Subtle,10,Pad(compact?8:14,13));
                AutomationProperties.SetItemStatus(button,(active?"Selected   ":"")+desc+"   "+size.Text);
                rows.Children.Add(MarginOf(model==null?Pair(Describe(button,desc),new Border{Width=37}):InfoRow(button,model),0,1,0,1));
            }
            Dialog("tasks","Writing model",Stack(rows,Space(10),Rule(),Space(10),
                Pair(Link("All writers",()=>ChooseModel(false,false,false),"pen-line"),
                    Link("All cleanup models",()=>ChooseModel(false,false,true),"text-check"))),690);
        }
        private void BeginSetup(Model voice,Model writer)
        {
            if(preparing||busy)return;
            if(SessionActive){Notify("Finish the current recording first.");return;}
            if(data.speech.vc==0){RuntimeHelp();return;}
            if(!Plan.SpaceFor(voice,writer))return;
            preparing=true;setupError="";speechPicked=writerPicked=true;
            if(first)
            {
                setupChoices?.Save(true,voice.key);
                setupChoices?.Save(false,writerKey);
                setupChoices?.SaveLanguage(voice,LanguageFor(voice));
            }
            Render(true);
            if(switchRequest)Send("setupModels",voice.key,writerKey,LanguageFor(voice),"standard");
            else if(setupOriginal&&writer!=null)Send("setupModels",voice.key,writerKey,LanguageFor(voice),"original");
            else Send("setupModels",voice.key,writerKey,LanguageFor(voice));
        }
        private FrameworkElement GuideProgress(Model voice,Model writer)
        {
            var files=Stack();
            foreach(var model in new[]{voice,writer}.Where(m=>m!=null))
            {
                var active=model.key==transfer;
                var ready=model.Local&&!active;
                var status=active?"Downloading":ready?"Ready":"Waiting";
                var line=Row((new Glyph(ready?"check":model.IsSpeech?"waveform":model.IsCleanup?"text-check":"pen-line",
                    17,ready?Good:Muted),28),(Label(ModelName(model),14.5,Ink,600,true),-1),
                    (Label(status,13,ready?Good:Muted,550),0));
                if(files.Children.Count>0)files.Children.Add(Rule());
                files.Children.Add(MarginOf(Stack(line,active?Progress(model):null),0,16,0,16));
            }
            var cancel=Act(cancelling?"Stopping…":"Cancel download",()=>Send("cancelModel"),"x");
            cancel.IsEnabled=!cancelling&&transfer.Length>0;
            var body=Stack(Brand(30),Space(28),Label(switchRequest?"Switching models":"Preparing models",26,Ink,650),Space(18),
                ListPanel(files,16,Pad(20,6)),Space(18),Pair(Label("Checking each file before use",13,Muted),cancel));
            body.MaxWidth=602;
            return body;
        }
        private void SetupResult(string problem)
        {
            bool switched=switchRequest;switchRequest=false;
            preparing=false;pending="";transfer="";queued="";cancelling=false;
            if(problem.Length==0)
            {
                setupChoices?.Save(true,null);
                setupChoices?.Save(false,writerKey);
                speechLanguage=null;speechSearch="";
                started=true;Go("home",false);
                Notify(switched?"Models switched.":"Ready to dictate.");
            }
            else if(switched)
            {
                started=true;speechLanguage=null;
                speechKey=data.speech.selected;speechPicked=!first;
                writerKey=pref.writing==0?ModelChoices.None:data.lab.saved[pref.writing].model;
                Go("home",false);
                Notify(problem);
            }
            else
            {
                setupError=problem=="Download cancelled."?"":problem;
                Render(true);
            }
        }
    }
}
