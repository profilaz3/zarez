using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Media;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private sealed class TestRun
        {
            internal Prompt prompt;
            internal int mode,id;
            internal string sample,result,engine;
            internal long ms,load,rewrite;
        }
        private readonly Prompt[] drafts=new Prompt[4];
        private readonly List<TestRun> runs=new List<TestRun>();
        private int writeMode=3,pendingMode,runId;
        private TestRun testing,saving;
        private string sample="",pendingDraft;
        private bool capturing;
        private TextBox sourceText;
        private bool editorFocused()=>sourceText!=null && sourceText.IsKeyboardFocusWithin;
        private bool LabBusy=>Timing||testing!=null||capturing||saving!=null;
        private void SyncDrafts(State old)
        {
            if(old==null)writeMode=pref.writing>0?pref.writing:3;
            for(int n=1;n<=3;n++)
            {
                var current=data.lab.saved[n];
                if(old==null || drafts[n].Same(old.lab.saved[n]))drafts[n]=current.Clone();
                else if(old.lab.saved[n].model!=current.model && drafts[n].model==old.lab.saved[n].model)
                    drafts[n].model=current.model;
            }
        }
        private void OpenLab(string text,int mode)
        {
            if(LabBusy){Notify("Finish the current test first.");return;}
            if(mode>=1&&mode<=3)writeMode=mode;
            if(text!=null)sample=Plain(text);
            Go("writing");
        }
        private void RecordTest()
        {
            if(capturing){Send("stop");return;}
            if(busy||LabBusy)return;
            if(first){Go("models");return;}
            capturing=true;
            Send("labRecord");
            Render();
        }
        private void PromptError(string text)
        {
            Notify(text);
            if(route=="writing" && sheet==null)EditPrompt();
        }
        private void TryPrompt()=>Submit(true);
        private void SavePrompt()=>Submit(false);
        private void Submit(bool test)
        {
            if(LabBusy||busy||sheet!=null||test&&transfer.Length!=0)return;
            var d=drafts[writeMode].Clone();
            if(String.IsNullOrWhiteSpace(d.instruction)){PromptError("Add instructions first.");return;}
            if(d.guidance && String.IsNullOrWhiteSpace(d.example)!=String.IsNullOrWhiteSpace(d.answer))
            {PromptError("Complete both example fields or turn examples off.");return;}
            if(!test && (writeMode!=3&&data.lab.readable==0 || d.Same(data.lab.saved[writeMode])))return;
            var model=data.Find(d.model);
            if(model==null){BrowseWriters();return;}
            if(!model.Local && (test||data.lab.saved[writeMode].model!=d.model)){BrowseWriters();return;}
            if(test && String.IsNullOrWhiteSpace(sample)){sourceText?.Focus();Notify("Type or record a sample first.");return;}
            if(test&&data.speech.vc==0){RuntimeHelp();return;}
            var run=new TestRun{mode=writeMode,prompt=d,sample=sample};
            if(test)
            {
                testing=run;
                RequestTest(writeMode,d.model,d,sample);
            }
            else
            {
                saving=run;
                Send("labSave",writeMode,d.model,d.guidance?1:0,d.instruction,d.example,d.answer,d.reminder);
            }
            Render();
        }
        private void RequestTest(int n,string key,Prompt d,string text,bool fresh=false)
            =>Send(fresh?"labBench":"labTest",n,key,d.guidance?1:0,d.instruction,d.example,d.answer,d.reminder,text);
        private void ReceiveWriter(Message m)
        {
            if(m.labSaved!=null||m.labSaveError!=null)
            {
                if(saving!=null&&m.labSaved!=null)
                {
                    data.lab.saved[saving.mode]=saving.prompt;
                    if(pref.writing==saving.mode || pref.writing==0 && saving.mode==3)writerKey=saving.prompt.model;
                    Notify("Saved for "+ModeName(saving.mode)+".");
                }
                if(m.labSaveError!=null)Notify(m.labSaveError);
                saving=null;
            }
            else if(m.labHeard!=null||m.labCaptureError!=null)
            {
                capturing=false;
                if(!String.IsNullOrWhiteSpace(m.labHeard))sample=Plain(m.labHeard);
                if(m.labCaptureError!=null||route!="writing")Notify(m.labCaptureError??"Sample ready in Writing.");
            }
            else if(m.labResult!=null||m.labError!=null)
            {
                if(Timing){TimedReply(m);return;}
                if(testing!=null && !String.IsNullOrWhiteSpace(m.labResult))
                {
                    testing.id=++runId;
                    testing.result=m.labResult;testing.ms=m.ms;testing.load=m.loadMs;
                    testing.rewrite=m.rewriteMs;testing.engine=m.device;
                    runs.Insert(0,testing);
                    if(runs.Count>5)runs.RemoveAt(5);
                }
                testing=null;
                if(m.labError!=null||route!="writing")Notify(m.labError??"Test ready in Writing.");
            }
            else return;
            if(route=="writing")Render();
        }
        private FrameworkElement Writing()
        {
            int n=writeMode;
            Prompt d=drafts[n];
            bool dirty=!data.lab.saved[n].Same(d);
            var model=data.Find(d.model);
            int[] modes={3,1,2};
            var mode=Segment(new[]{"Clean up","Polish","Summarize"},Array.IndexOf(modes,n),i=>{writeMode=modes[i];Render();});
            var edit=n==3?Tool("info","About this cleanup model",EditPrompt):
                compact?Tool("pen-line","Edit prompt",EditPrompt):Act("Edit prompt",EditPrompt,"pen-line");
            var select=Link(model==null?"Try a writer":ModelName(model),BrowseWriters,"arrow-right");
            NameOf(select,"Try another writing model");
            Help(select,"Choose a model in Models. Only Save changes the default for this task.");
            var save=Act("Save",SavePrompt,"check",dirty);
            save.ToolTip=(n==3?"Save cleanup model":"Save prompt and model for "+ModeName(n))+"  ·  Ctrl+S";
            var revert=Tool("rotate-ccw","Revert to saved settings",()=>{drafts[n]=data.lab.saved[n].Clone();Render();});
            var bar=compact?(FrameworkElement)Stack(mode,Space(8),Pair(select,MarginOf(edit,7))):
                Row((mode,0),(MarginOf(select,11,0,11),-1),(edit,0));
            var prompt=dirty?Pair(Label("Unsaved changes",13,Gold,550),Inline(revert,MarginOf(save,7))):null;
            var record=Tool("mic","Record a sample",RecordTest,Main);
            var example=Link("Example",()=>{sample=n==3?Checks.CleanupSample:Checks.Short;Render();});
            var source=sourceText=DraftText(sample,"Sample dictation");
            source.MaxLength=131072;
            var count=Label(Words(sample),12,Muted);
            var run=Act(testing!=null?"Stop test":model?.Local==true?"Test":"Find a writer",
                ()=>{if(testing!=null)Send("cancelTest");else TryPrompt();},
                testing!=null?"square":model?.Local==true?"play":"arrow-down-to-line",true);
            Help(run,testing!=null?"Stop this test":model?.Local==true?"Test  ·  Ctrl+Enter":"Choose a writing model to test");
            var sampleTitle=Pair(Label("Original",16,Ink,600),Inline(example,record));
            var editor=Field(source,"Type, paste or record…");
            editor.BorderThickness=All(0);editor.Padding=All(0);
            var sampleBox=DraftPane(sampleTitle,editor,Pair(count,run));
            source.GotKeyboardFocus+=(s,e)=>sampleBox.BorderBrush=B(Main);
            source.LostKeyboardFocus+=(s,e)=>sampleBox.BorderBrush=B(Edge);
            var listening=Label("",14,Main,600);
            if(capturing)
            {
                var ribbon=new AudioRibbon(true){Height=100};
                var stop=Act("Stop",RecordTest,"square",true);
                var mic=Center(Inline(Link("Discard",()=>Send("cancel")),MarginOf(stop,9)));
                var preview=CanvasOf(Center(Stack(ribbon,Space(13),Center(listening))));
                preview.Height=EditorHeight;
                sampleBox=DraftPane(Label("Original",16,Ink,600),preview,mic);
                meters.Add(()=>{
                    listening.Text=recording?"Recording  ·  "+Clock(live.ms):live.live=="processing"?"Transcribing…":"Starting…";
                    stop.IsEnabled=recording;
                    ribbon.Feed(live.level,recording,live.live=="processing",live.envelope);
                });
            }
            var result=new Border();
            TestRun shown=null;
            void Preview(bool force=false)
            {
                var next=runs.FirstOrDefault(item=>item.mode==n && item.sample==sample && item.prompt.Same(d));
                if(force||shown!=next)
                {
                    shown=next;
                    result.Child=DraftPreview(next);
                    if(next!=null)ShowIn(result,4);
                }
                count.Text=Words(sample);
            }
            source.TextChanged+=(s,e)=>{sample=Plain(source.Text);Preview();};
            Preview(true);
            FrameworkElement panels=compact?(FrameworkElement)Stack(sampleBox,Space(10),result):
                Row((sampleBox,-1),(Space(1),13),(result,-1));
            var foot=Pair(Label(runs.Count==0?"":runs.Count==1?"1 test":runs.Count+" recent tests",13,Muted),
                runs.Count==0?null:Inline(Link(runs.Count>1?"Compare tests":"View test",()=>CompareRuns(0,1),"chart-column"),
                    Tool("trash-2","Clear tests",()=>{runs.Clear();Render();})));
            meters.Add(()=>{
                record.IsEnabled=mode.IsEnabled=edit.IsEnabled=select.IsEnabled=example.IsEnabled=!busy&&!LabBusy;
                source.IsReadOnly=testing!=null || capturing;
                save.IsEnabled=dirty&&!LabBusy&&!busy&&(n==3||data.lab.readable!=0);
                revert.IsEnabled=dirty&&!LabBusy;
                run.IsEnabled=testing!=null||(!LabBusy&&!busy&&transfer.Length==0);
                foot.IsEnabled=!LabBusy;
            });
            var active=data.Find(transfer);
            FrameworkElement transferUI=active==null?null:Box(Stack(Pair(Label(active.name,14,Ink,550),
                Link("Cancel",()=>Send("cancelModel"))),Progress(active)),Paper,14,All(15),Edge);
            var compare=compact?Tool("chart-column","Compare writers",()=>CompareWriters(false)):
                Act("Compare writers",()=>CompareWriters(false),"chart-column");
            meters.Add(()=>compare.IsEnabled=!busy&&!LabBusy);
            return Stack(Header("Writing",compare),
                bar,prompt==null?null:MarginOf(prompt,2,10,0),Space(16),
                d.model=="aion"?MarginOf(Note("Aion adds its name, knowledge cutoff and today’s date to the prompt."),0,0,0,12):null,
                n!=3&&data.lab.readable==0?MarginOf(Note("Check WritingPrompts.tsv and restart to save changes."),0,0,0,12):null,
                transferUI==null?null:MarginOf(transferUI,0,0,0,10),panels,Space(9),foot);
        }
        private double EditorHeight=>compact?206:331;
        private TextBox DraftText(string value,string name,bool readOnly=false)
        {
            var text=Input(value,name,true,EditorHeight,readOnly);
            text.Height=EditorHeight;
            text.FontSize=14.5;
            text.Padding=Pad(10,11);
            text.Background=Brushes.Transparent;
            TextBlock.SetLineHeight(text,22);
            return text;
        }
        private static Border DraftPane(FrameworkElement header,FrameworkElement text,FrameworkElement footer,bool output=false)
        {
            var top=CanvasOf(header);top.Height=36;
            var bottom=CanvasOf(footer);bottom.Height=38;
            return Box(Stack(MarginOf(top,17,10,11,9),Rule(),MarginOf(text,6,5,6,5),footer==null?null:Rule(),
                MarginOf(bottom,17,10,11,10)),output?Subtle:Paper,16,null,Edge);
        }
        private FrameworkElement DraftPreview(TestRun run)
        {
            string caption=writeMode==3?"Cleaned text":writeMode==1?"Polished text":"Summary";
            var title=Label(caption,16,Ink,600);
            if(testing!=null)
            {
                var wave=new AudioRibbon(true){Height=72};
                wave.Loaded+=(s,e)=>wave.Feed(0,false,true);
                var state=Center(Stack(Center(Label(writeMode==3?"Cleaning up…":writeMode==1?"Polishing…":"Summarizing…",14,Ink,550)),wave));
                var pending=CanvasOf(state);pending.Height=EditorHeight;
                return DraftPane(title,pending,Label(ModelName(data.Find(testing.prompt.model)),12,Muted),true);
            }
            if(run==null)
            {
                string action=writeMode==3?"Test cleanup":"Test prompt";
                var key=Center(Inline(Keycap("Ctrl"),MarginOf(Label("+",13,Muted),6,0,6),Keycap("Enter")));
                var empty=CanvasOf(Center(Touch(Stack(key,Space(9),Center(Label(action,13,Muted,500))),
                    TryPrompt,action,Clear,Soft,10,Pad(15,12))));
                empty.Height=compact?115:EditorHeight;
                return Help(DraftPane(title,empty,null,true),"Test the current model on your sample.");
            }
            var text=DraftText(run.result,"Test result",true);
            var meta=Label(Words(run.result)+"   ·   "+T(run.ms),12,Muted);
            Help(meta,(run.engine??"")+"   ·   Load "+T(run.load)+"   ·   Rewrite "+T(run.rewrite));
            var header=Pair(title,Tool("copy","Copy result",()=>Send("copy",run.result)));
            var footer=Pair(meta,Label(run.engine??"",12,Muted,500));
            return DraftPane(header,text,footer,true);
        }

        private bool discardPrompts;
        private bool MayClosePrompts()
        {
            if(discardPrompts||pipe.Ended||data?.lab?.saved==null)return true;
            int unsaved=Enumerable.Range(0,Math.Min(drafts.Length,data.lab.saved.Length))
                .Where(n=>drafts[n]!=null&&!data.lab.saved[n].Same(drafts[n])).DefaultIfEmpty(-1).First();
            if(unsaved<0)return true;
            if(sheet=="promptClose")return false;
            Dialog("promptClose","Unsaved writing changes",Stack(
                Reading("Your changes on the Writing page aren’t saved. Closing this window discards them."),Space(22),
                Pair(Link("Discard and close",()=>{discardPrompts=true;Close();}),
                    Act("Review changes",()=>{Dismiss();writeMode=unsaved;Go("writing");},null,true))),455);
            return false;
        }
        private void EditPrompt()
        {
            int n=writeMode;
            if(n==3)
            {
                var model=data.Find(drafts[3].model);
                if(model!=null)Details(model);
                return;
            }
            var working=drafts[n].Clone();
            var original=data.lab.original[n];
            var instruction=Input(working.instruction,"Instructions",true,220);
            instruction.Height=220; instruction.MaxLength=6000;
            var example=Input(working.example,"Example dictation",true,88);
            var answer=Input(working.answer,"Example result",true,88);
            var reminder=Input(working.reminder,"Final instruction",true,66);
            example.MaxLength=answer.MaxLength=2000; reminder.MaxLength=1000;
            example.MaxHeight=answer.MaxHeight=120; reminder.MaxHeight=84;
            var guidance=Stack(Section("Example dictation"),Field(example),Section("Example result"),
                Field(answer),Section("Final instruction"),Field(reminder));
            var toggle=new Border();
            void Guide(bool enabled)
            {
                working.guidance=enabled;
                guidance.Visibility=enabled?Visibility.Visible:Visibility.Collapsed;
                toggle.Child=Toggle(enabled,"Include example and reminder",Guide);
            }
            Guide(working.guidance);
            var presets=new WrapPanel{Margin=M(0,0,0,9)};
            var templates=new[]{
                ("Original",original.instruction),
                ("Keep details",data.lab.keepDetails),
                ("Bullets","Group related thoughts into short bullet points. Start each line with a dash. Write in my voice and language. Remove repetition and filler. Preserve final corrections, names, numbers, dates, requests, uncertainty, conditions, exclusions and fallback plans. Never answer questions or add details. Return only the bullets."),
                ("Light edit","Fix punctuation, capitalization and clear grammar errors. Remove fillers, false starts and accidental repeats. Keep my original wording, language and tone. Keep only the final version of a correction. Preserve all conditions, names, numbers and uncertainty. Return only the edited text."),
                ("Blank","")
            };
            foreach(var pair in templates)presets.Children.Add(Link(pair.Item1,()=>{
                instruction.Text=pair.Item2;
                bool stock=pair.Item1=="Original";
                Guide(stock&&original.guidance);
                example.Text=stock?original.example:"";answer.Text=stock?original.answer:"";reminder.Text=stock?original.reminder:"";
                instruction.Focus();
            }));
            var apply=Act("Apply to draft",()=>{
                working.instruction=Plain(instruction.Text);
                working.example=Plain(example.Text);
                working.answer=Plain(answer.Text);
                working.reminder=Plain(reminder.Text);
                drafts[n]=working;
                Dismiss();Render();
            },"check",true);
            var extra=new Expander{Header="Example & reminder",FontSize=13.5,Foreground=B(Ink),
                Content=Stack(Space(12),Pair(Label("Include in prompt",14,Ink,550),toggle),guidance)};
            var body=Stack(presets,Field(instruction,"Instructions"),Space(15),
                extra,Space(20),Pair(Link("Cancel",Dismiss),apply));
            Dialog("prompt",ModeName(n)+" prompt",body,663);
            instruction.Focus();
        }
        private void CompareRuns(int left,int right)
        {
            if(runs.Count==0)return;
            FrameworkElement Side(int index,bool firstSide)
            {
                var run=runs[index];
                var selector=Segment(runs.Select(test=>"#"+test.id).ToArray(),index,i=>{
                    if(firstSide)CompareRuns(i,i==right?left:right);
                    else CompareRuns(i==left?right:left,i);
                },firstSide?"left":"right");
                var model=data.Find(run.prompt.model);
                var detail=Label(model==null?run.prompt.model:ModelName(model),13,Muted,550,true);
                if(model!=null)Describe(detail,ModelNotes.For(model));
                var text=Input(run.result,"Result "+run.id,true,137,true);
                text.MaxHeight=227;
                TextBlock.SetLineHeight(text,21);
                var source=Input(run.sample,"Source for test "+run.id,true,74,true);
                source.MaxHeight=108;
                var prompt=Input(run.prompt.instruction,"Instructions for test "+run.id,true,92,true);
                prompt.MaxHeight=144;
                var more=new Expander{Header=run.mode==3?"Input":"Input and prompt",FontSize=13,
                    Content=run.mode==3?(object)Field(source):Stack(Space(6),Field(source),Space(6),Field(prompt),Space(6),
                        Note(run.prompt.guidance?"Example and reminder enabled":"No example or reminder"))};
                var restore=Link("Use settings",()=>{
                    if(LabBusy)return;
                    writeMode=run.mode;
                    drafts[writeMode]=run.prompt.Clone();
                    sample=run.sample;
                    Dismiss();Render();
                },"rotate-ccw");
                return Stack(runs.Count==1?null:selector,Space(11),Label(ModeName(run.mode),16,Ink,600),Space(3),detail,Space(10),
                    Field(text),Space(8),Note(Words(run.result)+"   ·   "+T(run.ms)+"   ·   "+run.engine),
                    Space(4),Note("Load "+T(run.load)+"   ·   Rewrite "+T(run.rewrite)),
                    Space(13),more,Space(12),Pair(restore,Tool("copy","Copy test "+run.id,()=>Send("copy",run.result))));
            }
            var a=Side(left,true);
            FrameworkElement body=a;
            if(right>=0 && right<runs.Count && left!=right)
            {
                var b=Side(right,false);
                body=compact?(FrameworkElement)Stack(a,Space(14),Rule(),Space(14),b):Row((a,-1),(Space(1),23),(b,-1));
            }
            Dialog("runs",runs.Count>1?"Compare tests":"Test details",body,runs.Count>1?878:535,null,sheet=="runs");
        }
    }
}
