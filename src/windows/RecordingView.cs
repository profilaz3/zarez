using System;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private bool sessionTransferShown;
        private TextBlock sessionTimer,levelHint,recordingCost;
        private InputMeter playbackMeter,recordingMicMeter;
        private AudioRibbon sessionRibbon;
        private int sessionOutputHeard,sessionMicHeard;
        private string SessionName=>meetingMode?(meetRecording?"Google Meet":"Meeting"):"Long dictation";
        private FrameworkElement RecordingsPage()
        {
            sessionTimer=levelHint=recordingCost=meetDisplay=null;playbackMeter=recordingMicMeter=null;sessionRibbon=null;
            sessionTransferShown=false;
            if(asking)return LibraryPage();
            switch(recordStage)
            {
                case RecordStage.Setup:return ShowsSetup?RecordingSetup():LibraryPage();
                case RecordStage.Listening:case RecordStage.Paused:return RecordingLive();
                case RecordStage.Review:return RecordingReview();
                default:return RecordingStatus();
            }
        }
        private FrameworkElement RecordingSetup()
        {
            if(AutomaticMeet)
                return Stack(Header("Google Meet",Link("Cancel",()=>StopLinkedCall(false),"x")),
                    Reading("Checking the call and your audio devices…"));
            var modes=Segment(new[]{"Meeting","Long dictation"},meetingMode?0:1,i=>SelectRecording(i==0),"session");
            modes.Width=compact?259:287;
            var refresh=Tool("refresh-cw","Refresh devices",()=>{RefreshEndpoints();CheckHardware(true);});
            refresh.IsEnabled=!readingDevices;
            var model=RecordingModel;
            var input=RecordingDevice(false);
            var output=meetingMode?RecordingDevice(true):null;
            var toggle=meetingMode?Toggle(meetingMic,"Include microphone",enabled=>{
                meetingMic=enabled;sessionNotice="";Render();
            }):null;
            if(meetingMode&&meetingMic)input.MaxWidth=compact?180:narrow?251:316;
            FrameworkElement micChoice=meetingMode?Inline(meetingMic?MarginOf(input,0,0,14):null,toggle):input;
            var microphone=Group(
                !meetingMode?null:Item("Computer audio",output,library?.Options.browserOnly==true?"Only the browser, when Windows supports it":"All sound from this output, including other apps",null,"headphones"),
                Item(meetingMode?"Include microphone":"Microphone",micChoice,
                    !meetingMode?"Only this input is recorded.":meetingMic?(meetLink!=null?
                        "Meet’s mute button does not mute this track.":"Use headphones to reduce echo."):"Computer audio only",null,"mic"));
            var sourceTools=meetingMode?Inline(MeetOption(),MarginOf(refresh,7)):Inline(refresh);
            var devices=Stack(Pair(Label("Audio sources",16,Ink,610),sourceTools),Space(6),microphone);
            var choose=Link("Change",()=>RecordingModelAction(true),"chevron-down");
            var facts=Link("Details",()=>RecordingModelAction(false),"info");
            var title=Label(ModelName(model),15,Ink,620,true);
            var description=Label(meetingMode?SpeechModels.HasSpeakers(model)?"English · Speaker labels per 15-minute section":
                SpeechModels.Coverage(model)+" · No speaker separation":
                model.key=="speech-multi"?"English · Single speaker":ModelNotes.For(model),13,Muted,450,true);
            var modelRow=Pair(Stack(title,Space(4),description),MarginOf(Inline(facts,choose),10));
            var language=CaptureLanguage(model);
            bool explicitLanguage=!SpeechModels.ImplicitLanguage(model);
            var plan=PlanFor(model.key);
            var disk=model.Local?"Installed":FileSize(model.bytes)+" download";
            var fit=plan==null?(ModelFit?)null:Cost(plan,model);
            recordingCost=Label(disk+"   ·   "+(fit.HasValue?fit.Value.Cost+"   ·   "+fit.Value.Status:"Checking memory…"),
                13,fit.HasValue&&!fit.Value.Fits?Warn:Muted,500,true);
            var picker=explicitLanguage?Dropdown(language=="auto"?"Auto-detect":SpeechModels.Language(language),
                null,"Recording language",()=>RecordingLanguages(model)):null;
            if(picker!=null)picker.MaxWidth=compact?155:210;
            var speech=ListPanel(Stack(modelRow,Space(12),Pair(recordingCost,picker)),15,Pad(compact?14:18,15));
            var action=RecordingAction(model);
            string message=meetingMode?"Get permission from everyone before recording.":library?.Options.autosave==true?"The transcript is saved in Recordings.":"Review and save the text after recording.";
            string problem=sessionNotice;
            if(problem==""&&!readingDevices)
            {
                if(meetingMode&&sessionOutput==null)problem="Choose a computer audio output or refresh devices.";
                else if(SessionMic&&sessionInput==null)problem="Choose a microphone or refresh devices.";
            }
            var privacy=Touch(Inline(Label("Up to 2 hours   ·   "+AudioPolicy,13.5,Ink,560),MarginOf(new Glyph("info",15,Muted),7)),
                RecordingHelp,"Recording details",Clear,Soft,7,Pad(5,3));
            privacy.HorizontalAlignment=HorizontalAlignment.Left;
            Help(privacy,"Audio, memory and recording limits");
            var summary=Stack(MarginOf(privacy,-5),
                Space(4),Label(problem!=""?problem:message,13,problem!=""?Warn:Muted,450,true));
            var drafts=keptDrafts.Count>0 && !LinkedNow?DraftButton():null;
            if(drafts!=null)drafts.HorizontalAlignment=HorizontalAlignment.Left;
            var back=library!=null&&!LinkedNow?Link("All recordings",()=>{recordSetup=false;sessionNotice="";Render(true);},"arrow-left"):null;
            return Stack(Header(library==null?"Recordings":"New recording",Inline(back,MarginOf(modes,back==null?0:9))),drafts,devices,Space(compact?12:19),
                MarginOf(Label("Speech model",16,Ink,610),0,0,0,10),speech,
                SessionTransfer(),Space(20),Pair(MarginOf(summary,0,0,13),action));
        }
        private FrameworkElement RecordingAction(Model model)
        {
            if(data.speech.vc==0)return Act("Check runtime",RuntimeHelp,"info");
            if(data.speech.runtime==0)return Label("Run Setup to restore missing files.",13,Warn,510,true);
            if(!model.Local)
            {
                var download=Act("Download model",()=>DownloadRecordingModel(model),"arrow-down-to-line",true);
                download.IsEnabled=!busy&&!AnyDownload;
                meters.Add(()=>download.IsEnabled=!busy&&!AnyDownload);
                return download;
            }
            var expected=meetLink;
            var start=Act(expected!=null?"Start recording":meetingMode?"Start meeting":"Start dictation",
                ()=>{if(expected==meetLink)BeginRecording();},meetingMode?"headphones":"mic",true);
            start.MinHeight=44;
            meters.Add(()=>start.IsEnabled=ReadyToRecord);
            return start;
        }
        private FrameworkElement SessionTransfer()
        {
            if(!AnyDownload)return null;
            var current=data.Find(transfer.Length>0?transfer:pending);
            if(current==null)return null;
            sessionTransferShown=transfer.Length>0;
            string status=transfer.Length==0?"Preparing download…":"Downloading "+ModelName(current);
            var cancel=Link("Cancel download",()=>Send("cancelModel"),"x");
            cancel.IsEnabled=transfer.Length>0&&!cancelling;
            return MarginOf(Stack(Pair(Label(status,13,Ink,520,true),cancel),
                transfer.Length>0?Progress(current):null),1,10);
        }
        private string AudioPolicy=>!Autosave||!(library.Options.protect||library.Options.keepAudio)?"Audio stays in memory":
            library.Options.keepAudio?"Audio is kept on this PC":"Audio is removed after transcription";
        private void RecordingHelp()
        {
            FrameworkElement Fact(string heading,string body)=>Stack(Label(heading,15,Ink,620,true),Space(5),
                Reading(body),Space(17));
            var memory=meetingMode&&meetingMic?"440 MiB for two tracks":"220 MiB for one track";
            Dialog("recordInfo","Recording details",Stack(
                Fact("Audio and memory","Two hours takes up to "+memory+" in RAM, plus model memory during transcription. "+
                    (Autosave&&library.Options.keepAudio?"The audio is also saved in the Zarez folder so you can play it later.":
                    Autosave&&library.Options.protect?"A copy on this PC protects the recording from a crash. Zarez removes it after transcription.":
                    "Audio is discarded as sections finish.")+(Autosave?" Transcripts are saved automatically.":" Export the text to keep it after closing.")),
                Fact("Pause and resume","Pausing releases the devices and stops the clock. Zarez pauses if Windows locks and continues when you unlock it. If a device disconnects, recording ends and Zarez transcribes the audio captured so far."),
                meetingMode?Fact("Speaker labels","Parakeet Multitalker separates voices in English. Other models add times but no speaker labels, except names shown by Google Meet. The microphone has its own label. Overlapping speech may be grouped incorrectly. Speaker numbers restart in each section of up to 15 minutes."):
                    Fact("Long dictation","Only your microphone is recorded. Zarez looks for a quiet point about every three minutes and joins the text into one document."),
                Fact("After recording",meetingMode?"Review the transcript and name speakers yourself. The recap shows original quotes. An optional local writer picks better ones.":
                    "The transcript opens here for review. Zarez leaves the active app, History and your dictation model unchanged.")),574);
        }
        private Button RecordingDevice(bool output)
        {
            var selected=output?sessionOutput:sessionInput;
            var devices=output?sessionOutputs:sessionInputs;
            var button=Dropdown(readingDevices?"Checking devices…":selected?.Name??(devices.Length==0?"No devices":"Choose device"),
                null,output?"Choose computer audio":"Choose recording microphone",()=>RecordingDevices(output));
            button.MaxWidth=compact?229:narrow?300:390;
            button.IsEnabled=!readingDevices&&devices.Length!=0;
            return button;
        }
        private void RecordingDevices(bool output)
        {
            var rows=Stack();
            foreach(var device in output?sessionOutputs:sessionInputs)
            {
                bool selected=device==(output?sessionOutput:sessionInput);
                var label=Stack(Label(device.Name,14,Ink,560,true),device.Default?MarginOf(Label("Windows default",12.5,Muted,450),0,4):null);
                var line=Pair(label,selected?MarginOf(new Glyph("check",17,Main),13):null);
                rows.Children.Add(Touch(line,()=>{
                    if(output)sessionOutput=device;else sessionInput=device;
                    sessionNotice="";Dismiss();Render();
                },device.Name,selected?Tint:Clear,Soft,10,Pad(13,12)));
            }
            Dialog("recordDevice",output?"Computer audio":"Microphone",rows,546);
        }
        private void RecordingLanguages(Model model)=>LanguageDialog("recordLanguage","Recording language",model,CaptureLanguage(model),code=>{
            if(meetingMode&&library!=null){library.Options.language=code;library.SaveOptions();}
            else sessionLanguage=code;
            Render();
        });
        private void LanguageDialog(string key,string title,Model model,string selected,Action<string> choose)
        {
            var rows=Stack();
            foreach(var code in new[]{"auto"}.Concat(SpeechModels.Codes(model).OrderBy(SpeechModels.Language)))
            {
                string name=code=="auto"?"Auto-detect":SpeechModels.Language(code);
                var item=Touch(Pair(Label(name,14,Ink,530),selected==code?new Glyph("check",16,Main):null),
                    ()=>{Dismiss();choose(code);},name,selected==code?Tint:Clear,Soft,8,Pad(13,10));
                rows.Children.Add(item);
            }
            Dialog(key,title,rows,430);
        }

        private void RecordingModelAction(bool choose)
        {
            if(machine==null)
            {
                Dialog(choose?"scanRecordingModels":"scanRecordingDetails","Speech model",Scanning(),420);
                CheckHardware();
                return;
            }
            if(choose)RecordingModelPicker();
            else Details(RecordingModel,language:"all");
        }
        private void RecordingHardwareReady()
        {
            // A new estimate can also change the first suggestion on a PC
            // with no installed models. Refresh the action and label together.
            Render();
            var line=recordingCost;
            if(line!=null)
            {
                if(motion)ShowIn(line,0);
                else Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ContextIdle,
                    new Action(line.InvalidateVisual));
            }
            if(sheet=="scanRecordingModels"||sheet=="scanRecordingDetails")
            {
                bool choose=sheet=="scanRecordingModels";
                Dismiss();
                RecordingModelAction(choose);
            }
        }
        private void RecordingModelPicker()
        {
            // This is an independent choice. Neither the regular dictation
            // profile nor a pending first-run selection is touched.
            var field=Input("","Search recording models");
            var list=Stack();var empty=MarginOf(Note("No matching speech models"),12,20);
            var plan=Plan;
            var selected=RecordingModel;
            var buttons=new System.Collections.Generic.List<Button>();
            var items=new System.Collections.Generic.List<(Grid row,string words)>();
            foreach(var m in data.speech.models.Where(x=>x.Offered||x.Local)
                .OrderByDescending(x=>x==selected).ThenByDescending(x=>meetingMode&&SpeechModels.HasSpeakers(x)).ThenByDescending(x=>x.Local)
                .ThenByDescending(x=>plan==null||plan.Fits(x)).ThenBy(x=>x.bytes))
            {
                var description=meetingMode?SpeechModels.HasSpeakers(m)?"Separates speakers":"No speaker separation":
                    m.key=="speech-multi"?"Single-speaker transcript in this mode":ModelNotes.For(m);
                var coverage=SpeechModels.Coverage(m);
                var name=Stack(Label(ModelName(m),14,Ink,610,true),Space(4),Label(description+" · "+coverage,13,Muted,430,true));
                string usage=plan==null?"":MemoryPlan.Approx(plan.Usage(m))+" "+plan.Unit;
                var size=Label(m.Local?"Installed":FileSize(m.bytes),13,m.Local?Good:Ink,560);
                size.HorizontalAlignment=HorizontalAlignment.Right;
                var cost=Stack(size,Space(4),Label(usage,12.5,plan!=null&&!plan.Fits(m)?Warn:Muted,500));
                var row=Row((ChoiceMark(selected==m),25),(MarginOf(name,8,0,10),-1),(cost,0));
                var pick=Touch(row,()=>{
                    if(!meetingMode){sessionKey=m.key;sessionLanguage=null;}
                    else if(library!=null){library.Options.model=m.key;library.SaveOptions();}
                    sessionNotice="";
                    Dismiss();Render();
                },"Choose "+ModelName(m),selected==m?Tint:Clear,Soft,10,Pad(11,11));
                var line=InfoRow(pick,m,language:"all");
                buttons.Add(pick);items.Add((line,m.name+" "+m.file+" "+description+" "+SpeechModels.LanguageList(m)));
                list.Children.Add(MarginOf(line,0,2));
            }
            empty.Visibility=Visibility.Collapsed;list.Children.Add(empty);
            field.TextChanged+=(s,e)=>{
                bool any=false;
                foreach(var it in items)
                {
                    bool match=it.words.IndexOf(field.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
                    it.row.Visibility=match?Visibility.Visible:Visibility.Collapsed;any|=match;
                }
                empty.Visibility=any?Visibility.Collapsed:Visibility.Visible;
                list.BringIntoView(new Rect(0,0,1,1));
            };
            ListKeys(field,field,buttons.ToArray);ListKeys(list,field,buttons.ToArray);
            Dialog("recModels",meetingMode?"Meeting model":"Long dictation model",list,688,pinned:Stack(
                Field(field,"Search by model, task or language"),Space(9),
                Note(meetingMode?"Only Parakeet Multitalker tells voices apart. Other models cover more languages.":"This choice applies only to long dictation."),Space(10)));
            field.Focus();
        }

        private FrameworkElement RecordingLive()
        {
            bool paused=recordStage==RecordStage.Paused;
            var state=Inline(new Ellipse{Width=8,Height=8,Fill=B(paused?Muted:Warn)},
                MarginOf(Label(paused?"Paused":"Recording",14,paused?Muted:Warn,610),8));
            sessionTimer=Label(SessionTime(elapsedSession),compact?39:50,Ink,600);
            Typography.SetNumeralAlignment(sessionTimer,FontNumeralAlignment.Tabular);
            sessionRibbon=new AudioRibbon(true){Height=compact?65:98};
            var stop=Act("Finish",()=>RecordingControl("finish"),"square",true);
            var pause=Act(paused?"Resume":"Pause",()=>RecordingControl(paused?"resume":"pause"),paused?"play":"pause");
            pause.IsEnabled=!(sessionPausing||sessionResuming);
            pause.MinHeight=stop.MinHeight=43;pause.MinWidth=119;stop.MinWidth=119;
            var controls=Center(Inline(pause,Space(1),MarginOf(stop,10)));
            if(meetRecording)meetDisplay=Label(paused?"Speaker matching paused":meetTalker!=""?meetTalker:"Waiting for a speaker",
                15,paused?Muted:Ink,570,true);
            var hero=ListPanel(Stack(Pair(state,Label("2 hour limit",13,Muted,530)),Space(13),Center(sessionTimer),
                meetDisplay==null?null:Center(meetDisplay),
                sessionRibbon,Space(7),controls,Space(8)),18,Pad(20,17));
            FrameworkElement Level(string label,string icon,string name,InputMeter meter)
            {
                meter.Width=compact?143:narrow?203:285;
                meter.VerticalAlignment=VerticalAlignment.Center;
                var detail=Stack(Label(label,14,Ink,560),Space(4),Label(name,13,Muted,460));
                detail.VerticalAlignment=VerticalAlignment.Center;
                var line=Row((new Glyph(icon,18,Muted),30),(MarginOf(detail,0,0,18),-1),(meter,0));
                line.MinHeight=62;
                return line;
            }
            var reading=Group(meetingMode?Level("Computer audio","headphones",sessionOutput.Name,playbackMeter=new InputMeter()):null,
                SessionMic?Level("Microphone","mic",sessionInput.Name,recordingMicMeter=new InputMeter()):null);
            levelHint=Label("",13,Muted,460,true);
            var view=Stack(Header(SessionName,Link("Discard recording",DiscardRecording,"trash-2")),hero,Space(14),reading,
                Space(11),levelHint,Space(16),LiveNotes());
            UpdateRecordingLevels();
            return view;
        }
        // Notes taken during a call are saved with the recording. A bookmark
        // keeps the moment, so its lines are easy to find in the transcript.
        private void AddBookmark()
        {
            if(recordStage!=RecordStage.Listening&&recordStage!=RecordStage.Paused)return;
            recordingMarks.Add(new SavedMark{at=elapsedSession});
            recordingDirty=true;
            Notify("Bookmark added at "+SessionTime(elapsedSession)+".");
            UpdateRecording();
        }
        private FrameworkElement LiveNotes()
        {
            var notes=Input(recordingNotes,"My notes",true,84);
            notes.MaxLength=0;notes.MaxHeight=190;
            recordingEditor=notes;
            notes.TextChanged+=(s,e)=>{recordingNotes=notes.Text;recordingDirty=true;};
            var mark=Act("Bookmark",AddBookmark,"bookmark");
            Help(mark,"Mark this moment   ·   Ctrl+B");
            return Stack(Pair(Label("My notes",16,Ink,610),mark),Space(8),Field(notes,"Type while you listen."),
                recordingMarks.Count==0?null:MarginOf(MarkList(false),0,10));
        }
        private void UpdateRecordingLevels()
        {
            UpdateSidebar();
            if(sessionTimer==null||route!="recordings")return;
            var time=SessionTime(elapsedSession);
            bool active=recordStage==RecordStage.Listening;
            string caption=(active?"Recording ":"Paused ")+time+" · "+Pack.Name;
            if(sessionTimer.Text!=time)sessionTimer.Text=time;
            if(Title!=caption)Title=caption;
            if(outputPeak>30)sessionOutputHeard=elapsedSession;
            if(micPeak>30)sessionMicHeard=elapsedSession;
            playbackMeter?.Feed(outputPeak,active,elapsedSession);
            recordingMicMeter?.Feed(micPeak,active,elapsedSession);
            sessionRibbon?.Feed(Math.Max(outputPeak,micPeak),active);
            const int checkAfter=15000;
            bool silentOutput=meetingMode&&sessionOutputHeard==0&&elapsedSession>checkAfter;
            bool silentMic=SessionMic&&sessionMicHeard==0&&elapsedSession>checkAfter;
            var hint=!active?"Audio devices are off. Resume when you’re ready.":
                silentOutput&&silentMic?"No sound on either input. Check the selected devices.":
                silentOutput?"No recent computer audio. Check the call’s playback device.":
                silentMic?"No recent microphone audio. Check the selected input.":
                "You can minimize Zarez. Transcription starts when you finish.";
            if(hint!=levelHint.Text)
            {
                levelHint.Text=hint;
                levelHint.Foreground=B(active&&(silentOutput||silentMic)?Gold:Muted);
            }
        }
        private FrameworkElement RecordingStatus()
        {
            bool notes=recordStage==RecordStage.Drafting||recordStage==RecordStage.Reserving&&reservingNotes;
            bool decoding=recordStage==RecordStage.Decoding||recordStage==RecordStage.Retry;
            bool retry=recordStage==RecordStage.Retry;
            bool partial=recordingParts.Count>0&&decoding;
            string title=notes?"Drafting the recap…":retry?"Transcription paused":decoding?"Transcribing…":
                recordStage==RecordStage.Stopping?"Finishing recording…":"Opening audio devices…";
            string info=notes?draftSections.Length>1?"Selecting quotes   ·   Section "+draftingNumber+" of "+draftSections.Length:
                "Selecting quotes from the transcript":decoding&&sectionEnd==0&&jobVerb=="Import"?"Reading the file   ·   "+SessionTime(loadedAudio)+(totalAudio>0?" of "+SessionTime(totalAudio):""):decoding&&sectionEnd!=0?
                SessionTime(sectionStart)+" – "+SessionTime(sectionEnd)+"   of   "+SessionTime(elapsedSession):ModelName(RecordingModel);
            var cancel=Link(notes?"Cancel draft":jobVerb=="Restore"?"Cancel":"Discard recording",()=>{
                if(notes)AbortRecording("",true);else DiscardRecording();
            },"x");
            var keep=partial&&jobVerb!="Restore"?Act("Keep completed text",()=>ConfirmRecording("recordDiscard","Stop transcription?",
                currentRecord!=null&&library.Spooled(currentRecord)?"Completed sections are kept. You can finish the rest later from Recordings.":
                    "Only completed sections will be kept. The remaining audio will be discarded.","Keep text",()=>AbortRecording("",true))):null;
            var primary=retry?MarginOf(Act("Retry",()=>RecordingControl("retry"),"rotate-ccw",true),9):null;
            var actions=Center(Inline(keep,primary));
            var complete=notes&&draftSections.Length>1?(double)(draftingNumber-1)/draftSections.Length:
                decoding&&sectionEnd==0&&totalAudio>0?(double)loadedAudio/totalAudio:
                decoding&&elapsedSession>0?(double)sectionStart/elapsedSession:0;
            var track=Box(Row((Box(null,Main,5),-Math.Max(.0001,complete)),(Space(1),-Math.Max(.0001,1-complete))),Track,5);
            track.Height=5;track.MaxWidth=440;track.Visibility=complete>0?Visibility.Visible:Visibility.Collapsed;
            var ribbon=new AudioRibbon(true){Height=81,MaxWidth=491};
            ribbon.Feed(0,false,!retry);
            return Stack(Header(SessionName,cancel),ListPanel(Stack(Space(31),Center(Label(title,22,Ink,620,true)),Space(7),
                Center(Label(info,14,Muted,500,true)),ribbon,track,Space(18),
                retry?MarginOf(Reading(sessionNotice),8,0,8,22):null,actions,Space(23)),18,Pad(20,18)),
                sessionWarning.Length==0?null:MarginOf(Reading(sessionWarning),0,15));
        }
    }
}
