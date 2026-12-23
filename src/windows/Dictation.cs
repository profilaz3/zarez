using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static string ModeName(int n)=>n==3?"Clean up":n==2?"Summarize":n==1?"Polish":"Original";
        private static string ModeIcon(int n)=>n==3?"text-check":n==2?"align-left":n==1?"pen-line":"file-text";
        private bool WriterReady(int n)=>n==0||(data.lab.runtime!=0 && data.Find(data.lab.saved[n].model)?.Local==true);
        private Button Dropdown(string value,string icon,string description,Action onClick)
        {
            var text=Label(value,13.5,Ink,550);
            var face=Row((icon==null?null:new Glyph(icon,16,Muted),24),
                (text,-1),(MarginOf(new Glyph("chevron-down",14,Muted),7),0));
            var button=Touch(face,onClick,description,Paper,Soft,9,Pad(12,8),Edge);
            button.VerticalAlignment=VerticalAlignment.Center;
            button.MinHeight=38;
            return Help(button,description);
        }
        private Button OutputChoice()
        {
            int mode=WriterReady(pref.writing)?pref.writing:0;
            var button=Dropdown(ModeName(mode),ModeIcon(mode),"After recording",WritingOptions);
            meters.Add(()=>button.IsEnabled=!busy);
            return button;
        }
        private void WritingOptions()
        {
            if(pref.continuous!=0)return;
            var list=Stack();
            foreach(int n in new[]{0,3,1,2})
            {
                bool selected=pref.writing==n && WriterReady(n);
                string detail=n==3?"Fix restarts, repeats and punctuation":n==2?"Keep decisions and next steps":
                    n==1?"Rewrite a rough draft":SpeechModels.HasStyle(ActiveVoice)&&pref.clean!=0?
                    "Basic filler removal · No extra model":"Keep the transcript · No extra model";
                var model=n==0?null:data.Find(data.lab.saved[n].model);
                var action=Touch(Row((new Glyph(ModeIcon(n),19,Muted),33),
                    (Stack(Label(ModeName(n),14,Ink,550),Space(2),Label(detail,12.5,Muted,400,true)),-1),
                    (WriterReady(n)?selected?new Glyph("check",18,Main):null:new Glyph("arrow-down-to-line",18,Muted),0)),()=>{
                        Dismiss();
                        if(WriterReady(n))Set("writing",n);
                        else
                        {
                            var saved=data.lab.saved[n].model;
                            if(saved!=data.lab.original[n].model)Pick(data.Find(saved));
                            Go("models");
                            ChooseModel(false,false,n==3);
                        }
                    },ModeName(n),selected?Soft:Clear,Soft,9,All(12));
                list.Children.Add(Help(action,model==null?SpeechModels.HasStyle(ActiveVoice)?
                    "Choose Clean or Verbatim under Settings → Text style.":"Use the speech model's own output.":
                    model.Offered?ModelName(model)+(WriterReady(n)?"":" · Choose a model to download"):"Choose a compact writer."));
                list.Children.Add(Space(4));
            }
            list.Children.Add(MarginOf(Rule(),0,9,0,5));
            list.Children.Add(Pair(Link("Model pairs",()=>OpenSwitcher(true,false),"arrow-right"),
                Link("Edit prompts",()=>Go("writing"),"pen-line")));
            Dialog("output","After recording",list,424);
        }
        private static FrameworkElement Keycap(string label)
        {
            var key=Box(Label(label,12,Ink,600),Paper,6,Pad(8,3),Edge);
            if(Theme.Id==Theme.Frost)key.Background=Paint.RawFade("#FFFFFF","#EBF2FC");
            if(Theme.Id==Theme.Graphite)key.Background=Paint.RawFade("#282D32","#1E2125");
            key.BorderThickness=M(1,1,1,2);key.MaxWidth=175;key.VerticalAlignment=VerticalAlignment.Center;
            return key;
        }
        private FrameworkElement Shortcuts()
        {
            var start=data.buttons.FirstOrDefault(row=>N(row[2])==0);
            var finish=data.buttons.FirstOrDefault(row=>N(row[2])!=0);
            if(pref.leftAlt==0 && start==null)return Center(Link("Choose a button",()=>Go("buttons"),"keyboard"));
            string hint=pref.gesture==2&&pref.continuous==0?"Hold":pref.gesture==0&&pref.continuous==0?"Tap or hold":"Tap";
            var line=Inline(Label(pref.leftAlt!=0?hint:"Tap",13,Muted),
                MarginOf(Keycap(pref.leftAlt!=0?"Left Alt":S(start[1])),7));
            if(start!=null&&pref.leftAlt!=0)
            {
                line.Children.Add(MarginOf(Label("or",13,Muted),6,0,6));
                line.Children.Add(Keycap(S(start[1])));
            }
            else if(finish!=null)
            {
                line.Children.Add(MarginOf(Label("·",13,Muted),8,0,8));
                line.Children.Add(Keycap(S(finish[1])));
                line.Children.Add(MarginOf(Label("to finish",13,Muted),6));
            }
            var button=Touch(line,()=>Go("buttons"),"Change dictation buttons",Clear,Soft,9,Pad(10,5));
            button.ToolTip="Change dictation buttons";
            if(pref.selectionKey==0||!data.lab.models.Any(m=>m.Local&&!m.IsCleanup))return Center(button);
            // The second key is easy to miss, so name it once a writer can answer.
            var second=Inline(Keycap("Right Ctrl"),MarginOf(Label("to edit or ask about selected text",13,Muted),7));
            return compact?Stack(Center(button),Center(MarginOf(second,0,3,0,2))):
                Center(Inline(button,MarginOf(second,12)));
        }
        private void Capture()
        {
            if(recording)Send("stop");
            else if(live.live=="writing")Send(live.labTest!=0?"cancelTest":"skipWriting");
            else if(!busy)
            {
                if(pref.paused!=0)Set("paused",false);
                else if(first)OpenGuide();
                else Send("record");
            }
        }
        private FrameworkElement Home()
        {
            var mode=Segment(new[]{"Standard","Continuous"},pref.continuous,SelectDictationMode);
            var status=Label("",13,Main,600);
            var dot=new Ellipse{Width=7,Height=7,Fill=B(Main),VerticalAlignment=VerticalAlignment.Center};
            var indicator=Inline(dot,MarginOf(status,8));
            var mic=Center(new MicrophoneSymbol());
            var stop=Center(Box(null,"@onRecord",Theme.Crisp?4:6));stop.Width=stop.Height=25;
            var play=Center(new Glyph("play",35,OnFill,2));
            var skip=Center(new Glyph("x",32,OnFill,2));
            var spinner=Center(new Glyph("audio-lines",33,OnFill,2));
            var get=Center(new Glyph("arrow-down-to-line",31,"@micInk",2));
            var face=CanvasOf(mic,stop,play,skip,spinner,get);
            var record=Touch(face,Capture,"Start recording",Clear,"#1CFFFFFF",53);
            record.Width=record.Height=Theme.Crisp?92:Theme.Id>=Theme.Frost?86:84;
            var circle=Center(Box(record,"@mic",50));
            Brush resting=B("@mic");
            if(Theme.Id==Theme.Frost)resting=Paint.RawFade("#06529B","#05245C",80);
            if(Theme.Id==Theme.Graphite)resting=Paint.RawFade("#FFFFFF","#D7DADB",84);
            var dial=Center(new RecorderFace());
            var press=new ScaleTransform();
            circle.RenderTransformOrigin=new Point(.5,.5);
            circle.RenderTransform=press;
            void Scale(double size)
            {
                if(!motion)return;
                var ease=new DoubleAnimation(size,TimeSpan.FromMilliseconds(135)){
                    EasingFunction=new CubicEase{
                        EasingMode=EasingMode.EaseOut}};
                press.BeginAnimation(ScaleTransform.ScaleXProperty,ease);
                press.BeginAnimation(ScaleTransform.ScaleYProperty,ease);
            }
            var wave=new AudioRibbon{Height=compact?132:149,MaxWidth=900};
            record.MouseEnter+=(s,e)=>{Scale(1.035);wave.Touch();};
            record.MouseLeave+=(s,e)=>Scale(1);
            record.PreviewMouseLeftButtonDown+=(s,e)=>Scale(.965);
            record.LostMouseCapture+=(s,e)=>Scale(record.IsMouseOver?1.035:1);
            var call=Label("",16,Ink,620);
            call.HorizontalAlignment=HorizontalAlignment.Right;
            var selectedVoice=data.Find(data.speech.selected);
            var voiceShortcut=Touch(Inline(Label(selectedVoice==null?"Choose speech model":ModelName(selectedVoice),12.5,Ink,530),
                MarginOf(new Glyph("chevron-down",13,Muted),6)),()=>{if(first)OpenGuide();else OpenSwitcher(false,pref.continuous!=0);},
                "Speech model",Subtle,Soft,8,Pad(10,6));
            Help(voiceShortcut,selectedVoice==null?"Choose a speech model":
                (pref.continuous!=0?"Switch streaming models":"Switch models or choose a pair")+"   ·   Ctrl+M");
            voiceShortcut.HorizontalAlignment=HorizontalAlignment.Right;
            var topLine=Pair(indicator,CanvasOf(call,voiceShortcut));
            topLine.Height=30;
            var cancel=Link(pref.continuous!=0?"Cancel":"Discard",()=>Send("cancel"),"x");
            if(pref.continuous!=0)Help(cancel,"Discard unsent text. Words already typed stay in the original app and History.");
            var sub=Center(Label(selectedVoice==null?"":ModelName(selectedVoice),13,Muted));
            var skipDraft=Center(Link("Keep original",Capture,"x"));
            var stopTest=Center(Link("Stop",Capture,"x"));
            var keys=Shortcuts();
            var note=Center(CanvasOf(keys,Center(cancel),sub,skipDraft,stopTest));note.MinHeight=38;
            var snippet=Label("",15,Ink,450,true);
            var confirmed=new Run();
            var draftWords=new Run{Foreground=B(Muted)};
            snippet.Inlines.Add(confirmed);
            snippet.Inlines.Add(draftWords);
            AutomationProperties.SetName(snippet,"Live transcript");
            string shown="",draftShown="";
            var liveText=Scroll(snippet);
            liveText.MaxHeight=94;
            var partialBox=Box(liveText,Tint,13,Pad(18,14));
            var chooseMic=Dropdown(pref.mic==""?"Auto microphone":pref.micName,"mic","Choose microphone",()=>Go("mic"));
            chooseMic.MaxWidth=237;
            chooseMic.HorizontalAlignment=HorizontalAlignment.Left;
            var output=Tool("settings","Text delivery",()=>{tab="Text";Go("settings");});
            var opts=pref.continuous==0?Inline(OutputChoice(),MarginOf(output,7)):(FrameworkElement)output;
            FrameworkElement tools=Pair(MarginOf(chooseMic,0,0,10),opts);
            var writer=pref.continuous!=0||!WriterReady(pref.writing)||pref.writing==0?null:data.Find(data.lab.saved[pref.writing].model);
            if(writer!=null&&machine==null)CheckHardware();
            if(writer!=null&&PlanFor(data.speech.selected)?.Clash(writer,ActiveVoice)==true)
                tools=Stack(tools,MarginOf(Pair(Label(ModeName(pref.writing)+" won't run. "+ModelName(writer)+" doesn't fit in memory with speech.",
                    13,Warn,520,true),Link("Change",()=>Go("models"),"arrow-right")),2,10,0,0));
            var setup=Center(Link("Choose a speech model",Capture,"arrow-down-to-line"));
            var resume=Center(Link("Resume dictation",Capture,"play"));
            note.Children.Add(setup);
            note.Children.Add(resume);
            var controls=Stack(MarginOf(topLine,22,12,17),MarginOf(CanvasOf(wave,dial,circle),5,0,5),
                MarginOf(note,0,3,0,13),Rule(),Box(tools,Clear,15,Pad(17,12)));
            var hero=Box(controls,Theme.Crisp?"#F7F6F3":Paper,19,null,Edge);
            if(Theme.Crisp)hero.BorderBrush=B("#F7F6F3");
            if(Theme.Id==Theme.Frost)hero.Background=Paint.RawFade("#FFFFFF","#F3F7FE",65);
            string previous="";
            meters.Add(()=>{
                bool writing=live.live=="writing", processing=live.live=="processing";
                bool paused=pref.paused!=0 && !busy;
                bool rec=recording;
                string view=live.live+(paused?"-paused":"")+(writing?live.labTest+"-"+live.writing:"");
                wave.Feed(live.live=="waiting"?0:live.level,rec,processing||writing,live.envelope);
                if(view!=previous)
                {
                    bool entered=previous!="";
                    previous=view;
                    mode.IsEnabled=chooseMic.IsEnabled=!busy;
                    circle.Background=rec?B("@record"):processing||writing||paused?B("#55534F"):resting;
                    dial.SetState(rec,processing||writing||paused);
                    if(entered)ShowIn(face,3);
                    call.Foreground=B(rec?Main:Ink);
                    call.Visibility=busy?Visibility.Visible:Visibility.Collapsed;
                    voiceShortcut.Visibility=busy||first?Visibility.Collapsed:Visibility.Visible;
                    dot.Fill=B(rec?"@record":processing||writing||paused||first?Muted:"#249362");
                    status.Foreground=B(rec?Main:Muted);
                    status.Text=live.live=="waiting"?"Waiting for microphone":rec?"Recording":
                        writing?(live.writing==4?"Editing selected text…":live.writing==5?"Thinking…":live.writing==3?"Cleaning up…":live.writing==2?"Summarizing…":"Polishing…"):
                        processing?"Transcribing…":paused?"Paused":first?"Setup":"Ready";
                    record.IsEnabled=!processing;
                    var mainIcon=rec?(FrameworkElement)stop:writing?skip:processing?spinner:paused?play:first?get:mic;
                    foreach(FrameworkElement icon in face.Children)icon.Visibility=icon==mainIcon?Visibility.Visible:Visibility.Collapsed;
                    string action=paused?"Resume dictation":rec?"Stop recording":processing?"Transcribing…":writing?
                        live.labTest!=0?"Stop test":live.writing>3?"Stop":"Keep original":first?"Choose a speech model":"Start dictation";
                    AutomationProperties.SetName(record,action);
                    Help(record,action);
                    sub.Visibility=processing?Visibility.Visible:Visibility.Collapsed;
                    skipDraft.Visibility=writing&&live.labTest==0&&live.writing<4?Visibility.Visible:Visibility.Collapsed;
                    stopTest.Visibility=writing&&(live.labTest!=0||live.writing>3)?Visibility.Visible:Visibility.Collapsed;
                    cancel.Visibility=rec?Visibility.Visible:Visibility.Collapsed;
                    keys.Visibility=!paused&&!busy&&!first?Visibility.Visible:Visibility.Collapsed;
                    setup.Visibility=first&&!paused&&!busy?Visibility.Visible:Visibility.Collapsed;
                    resume.Visibility=paused?Visibility.Visible:Visibility.Collapsed;
                }
                if(live.live=="recording" && pref.continuous!=0 && live.labRecording==0)
                {
                    var streaming=live.streamLag<0?"Loading model…":live.streamLag>=2?
                        "Streaming · "+live.streamLag+" s behind":"Streaming";
                    if(status.Text!=streaming)status.Text=streaming;
                }
                // Keep the duration in place until delivery. Tests and edits of
                // older entries must never show the last dictation's duration.
                bool current=processing || (writing&&live.labTest==0&&live.writingId==0);
                string caption=rec || (current&&live.ms>0)?Clock(live.ms):"";
                if(caption!=call.Text)call.Text=caption;
                if(shown!=part || draftShown!=tentative)
                {
                    partialBox.Visibility=part==""&&tentative==""?Visibility.Collapsed:Visibility.Visible;
                    if(shown!=part)confirmed.Text=shown=part;
                    if(draftShown!=tentative)draftWords.Text=draftShown=tentative;
                    liveText.ScrollToEnd();
                }
            });
            partialBox.Visibility=Visibility.Collapsed;
            var page=Stack(Header("Dictate",mode),hero,MarginOf(partialBox,0,11));
            if(!first)
            {
                var options=SessionActive?
                    Pair(Label(SessionName+" in progress",13,Muted,500),Link("Open recording",()=>Go("recordings"),"arrow-right")):HasUnsavedRecordings?
                    Pair(Label(SessionName+" draft",13,Muted,500),Link("Review draft",()=>Go("recordings"),"arrow-right")):
                    Pair(Label("Recordings up to 2 hours",13,Muted,500),Inline(
                        Link("Meeting",()=>SelectRecording(true),"headphones"),
                        Link("Long dictation",()=>SelectRecording(false),"file-text")));
                page.Children.Add(MarginOf(options,2,6));
            }
            if(data.stats.Length>0)page.Children.Add(MarginOf(Highlights(),0,14));
            if(data.recent.Length>0)
                page.Children.Add(Stack(Space(15),Pair(Label("Recent",17,Ink,620),
                    Link("View all",()=>Go("history"),"arrow-right")),Space(6),Recent(true)));
            else if(!first)
                page.Children.Add(Stack(Space(17),Pair(Label("Text delivery",17,Ink,620),
                    Link("Text settings",()=>SettingsTab("Text"),"arrow-right")),Space(7),
                    Group(LanguageChoice(),TextStyle(),ClipboardOnly())));
            return page;
        }
    }
}
