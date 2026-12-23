using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string quickRequest="",switchLanguage="en";
        private bool switchLive,switchPairs,keepSpeech,switchRequest;
        private void SelectDictationMode(int index)
        {
            if(index!=0 && !Catalog.Streams(data.speech.selected))
            {
                OpenSwitcher(false,true);
                return;
            }
            if(index!=pref.continuous)Set("continuous",index);
        }

        private void OpenSwitcher(bool pairs,bool continuous)
        {
            if(busy || preparing || SessionActive){Notify("Finish the current task first.");return;}
            if(transfer.Length!=0 || pending.Length!=0)
            {
                Go("models",false);
                Notify("Finish the current download first.");
                return;
            }
            continuous|=pref.continuous!=0;
            toastTimer.Stop();
            toast.Visibility=Visibility.Collapsed;
            switchLive=continuous;
            switchPairs=pairs&&!continuous;
            keepSpeech=false;
            switchLanguage=CurrentLanguage;
            if(switchLive)switchLanguage="all";
            if(machine==null)
            {
                Dialog("checkSwitcher","Switch models",Scanning(),476);
                CheckHardware();
                return;
            }
            ShowSwitcher();
        }
        private void ShowSwitcher()
        {
            bool changingTab=sheet=="switcher" || sheet=="streaming";
            bool redraw=changingTab || sheet=="checkSwitcher";
            if(switchLive)
            {
                var plan=PlanFor(null);
                var device=Label(plan.Cpu?machine.Cpu:machine.Gpu,13,Muted,500);
                var capacity=Label(plan.Pool>0?MemoryPlan.Size(plan.Pool)+" "+plan.Unit:"",13,Muted,540);
                var top=Stack(Pair(device,capacity),Space(13));
                var liveRows=Stack();
                SwitchVoices(top,liveRows,true);
                Dialog("streaming","Continuous dictation",Stack(top,liveRows),675,redraw:redraw);
                return;
            }
            var tabs=Segment(new[]{"Speech","Pairs"},switchPairs?1:0,i=>{
                if(switchPairs==(i==1))return;
                switchPairs=i==1;
                keepSpeech=false;
                ShowSwitcher();
            },"switcher");
            tabs.Width=220;tabs.HorizontalAlignment=HorizontalAlignment.Left;
            var language=Act(SpeechModels.Language(switchLanguage),()=>VoiceOptions(true,switcher:true),"chevron-down");
            NameOf(language,"Choose switcher language");
            var head=Stack(Pair(tabs,language),Space(13));
            var rows=Stack();
            TextBox find=null;
            if(switchPairs)PairRows(head,rows);
            else find=SwitchVoices(head,rows,false);
            Dialog("switcher","Switch models",rows,685,redraw:redraw,pinned:head);
            if(find!=null && !changingTab && InputManager.Current.MostRecentInputDevice is KeyboardDevice)find.Focus();
        }

        private TextBox SwitchVoices(StackPanel head,StackPanel rows,bool liveOnly,bool onPage=false)
        {
            var language=liveOnly?"all":switchLanguage;
            var voices=data.speech.models.Where(v=>(!liveOnly||Catalog.Streams(v.key)) &&
                SpeechModels.Matches(v,language)).ToArray();
            var plan=PlanFor(null);
            var best=voices.Length==0?null:plan.Speech(voices,null,language);
            string current=!liveOnly&&pref.writing!=0&&WriterReady(pref.writing)?
                ModeName(pref.writing)+" with "+ModelName(data.Find(data.lab.saved[pref.writing].model)):"";
            var results=new List<(Button button,Grid line,string words)>();
            foreach(var m in voices.OrderByDescending(v=>v.key==data.speech.selected)
                .ThenByDescending(v=>v.Local).ThenByDescending(v=>v==best).ThenBy(VoiceRank))
            {
                if(onPage&&transfer==m.key){rows.Children.Add(ModelCard(m));continue;}
                bool active=m.key==data.speech.selected&&liveOnly==(pref.continuous!=0)&&
                    (language=="all"||language==CurrentLanguage);
                bool delayed=m.key=="speech-realtime" && (plan.Cpu||plan.Shared||!plan.Fits(m));
                bool room=plan.SpaceFor(m);
                string desc=liveOnly?m.key=="speech-en"?"English · Everyday dictation":
                    m.key=="speech-multi"?"English · Speaker labels in Standard only":
                    delayed?"13 languages · May lag on this PC":"13 languages · Fast GPU recommended":
                    ModelNotes.For(m);
                string action=active?"In use":!room?"Low disk space":m.Local?"Use model":"Download";
                string size=m.Local?"Installed":FileSize(m.bytes);
                bool low=plan.Pool>0 && !plan.Fits(m);
                bool suggested=!active&&!delayed&&room&&!low&&best==m;
                string tag=suggested?"Suggested":!liveOnly&&Catalog.Streams(m.key)?"Streaming":"";
                if(suggested && !liveOnly && Catalog.Streams(m.key))desc+=" · Streaming";
                var title=Label(ModelName(m),14.5,Ink,610,true);
                var status=tag.Length==0?null:MarginOf(Label(tag,12,Main,550),9);
                var name=Row((title,-1),(status,0));
                name.HorizontalAlignment=HorizontalAlignment.Left;
                var details=Label(desc,12.5,Muted,420,true);
                var memory=Label(low?"Low memory":MemoryPlan.Approx(plan.Usage(m))+" "+plan.Unit,12,low?Warn:Muted,460);
                var text=Stack(name,Space(4),details);
                var row=Row((MarginOf(text,0,0,10),-1),(memory,108),(SwitcherAction(action,size,active,!room),0));
                var pick=Touch(row,()=>{
                    if(active){if(onPage)Go("home",false);else Dismiss();return;}
                    if(!room){Notify("Free "+SizeOf(Shortage(m))+" to download this model.");return;}
                    if(busy){Notify("Finish the current task first.");return;}
                    Dismiss();
                    speechLanguage=language=="all"?null:language;
                    Install(m,liveOnly?"streamModel":m.Local?"useModel":"getAndUse",true);
                },action+" "+ModelName(m),active?Tint:Subtle,Soft,11,Pad(14,12));
                AutomationProperties.SetItemStatus(pick,action+" · "+size);
                var line=InfoRow(pick,m,liveOnly,language:language);
                if(onPage)
                {
                    meters.Add(()=>pick.IsEnabled=!busy&&transfer.Length==0&&pending.Length==0);
                    rows.Children.Add(MarginOf(line,0,0,0,7));
                    if(installError.Length!=0&&failedKey==m.key)rows.Children.Add(Label(installError,13,Warn,500,true));
                }
                else rows.Children.Add(MarginOf(line,0,0,0,6));
                results.Add((pick,line,m.name+" "+desc+" "+m.file+" "+SpeechModels.LanguageList(m)+" "+tag+" "+
                    (m.Local?"installed ":"")+(Catalog.Streams(m.key)?"streaming continuous":"")));
            }
            TextBox field=null;
            if(!liveOnly)
            {
                field=Input("","Find a speech model");
                field.MaxLength=128;
                head.Children.Add(MarginOf(Field(field,"Search by name or task"),0,0,0,11));
                var empty=MarginOf(Center(Note("No matching speech models")),0,25);
                empty.Visibility=results.Count==0?Visibility.Visible:Visibility.Collapsed;
                rows.Children.Add(empty);
                field.TextChanged+=(s,e)=>{
                    foreach(var r in results)r.line.Visibility=r.words.IndexOf(field.Text.Trim(),StringComparison.OrdinalIgnoreCase)>=0?
                        Visibility.Visible:Visibility.Collapsed;
                    empty.Visibility=results.Any(r=>r.line.Visibility==Visibility.Visible)?Visibility.Collapsed:Visibility.Visible;
                    rows.BringIntoView(new Rect(0,0,1,1));
                };
                Button[] Items()=>results.Select(r=>r.button).ToArray();
                ListKeys(rows,field,Items);ListKeys(field,field,Items);
            }
            if(current!="")
            {
                bool cleaner=pref.writing==3;
                bool multi=cleaner&&data.lab.saved[3].model=="spokenly";
                bool mismatch=switchLanguage!="all"&&switchLanguage!="en"&&cleaner&&!(multi&&Pairing.Multilingual(switchLanguage));
                var hint=mismatch?"Check cleanup language in Pairs":"";
                head.Children.Add(MarginOf(Label(current+(hint==""?"":"  ·  "+hint),12.5,mismatch?Warn:Muted,490,true),2,0,0,10));
            }
            if(!liveOnly)rows.Children.Add(Link("Manage models",()=>Go("models"),"arrow-right"));
            return field;
        }

        private static FrameworkElement SwitcherAction(string action,string detail,bool active=false,bool warning=false)
        {
            var verb=Label(action,13,warning?Warn:active?Good:Main,600);
            var extra=Label(detail,12,Muted);
            extra.HorizontalAlignment=verb.HorizontalAlignment=HorizontalAlignment.Right;
            var end=Stack(verb,Space(4),extra);
            end.MinWidth=86;
            end.VerticalAlignment=VerticalAlignment.Center;
            return end;
        }

        private void PairRows(StackPanel head,StackPanel rows)
        {
            var current=ActiveVoice;
            bool canKeep=Pairing.Eligible(current,switchLanguage);
            if(!canKeep)keepSpeech=false;
            var models=Pairing.Suggest(data,PlanFor,switchLanguage,keepSpeech?current:null).ToArray();
            string hardware=(Plan.Cpu?machine.Cpu:machine.Gpu);
            if(Plan.Pool>0)hardware+="  ·  "+MemoryPlan.Size(Plan.Pool)+" "+Plan.Unit;
            var device=Label(hardware,12.5,Muted,460);
            var keep=canKeep?Inline(Label("Keep speech model",12.5,Ink,520),MarginOf(
                Toggle(keepSpeech,"Keep current speech model",on=>{keepSpeech=on;ShowSwitcher();}),9)):null;
            if(canKeep)Help(keep,"Pair every writer with "+ModelName(current)+".");
            head.Children.Add(MarginOf(Pair(Describe(device,hardware),keep),2,1,0,12));
            var currentWriter=pref.writing==0?null:data.Find(data.lab.saved[pref.writing].model);
            if(currentWriter!=null&&current!=null&&
                !models.Any(x=>x.Voice==current && x.Writer==currentWriter))
                head.Children.Add(MarginOf(Label("In use   ·   "+ModelName(current)+"  +  "+ModelName(currentWriter),
                    12.5,Muted,470,true),2,0,0,12));
            foreach(var suggestion in models)
            {
                var writer=suggestion.Writer;
                var voice=suggestion.Voice;
                bool active=voice==ActiveVoice&&CurrentLanguage==switchLanguage&&
                    pref.continuous==0&&writer==currentWriter&&
                    pref.writing==(writer==null?0:writer.IsCleanup?3:1);
                string task=TaskTitle(writer);
                string files=ModelName(voice)+(writer==null?"":"  +  "+(writer.key=="fast"?"ScribeKey Fast":ModelName(writer)));
                string delivery=writer==null?"Original":writer.IsCleanup?"Clean up":"Polish";
                string size=suggestion.Download==0?"Installed":FileSize(suggestion.Download);
                string action=active?"In use":suggestion.Download!=0?"Download":writer==null?"Use":"Use pair";
                var name=Label(files,15,Ink,620,true);
                var detail=Label(task,13,Muted,460,true);
                var memory=Label(suggestion.Estimate+"   ·   "+delivery,12.5,Muted,440,true);
                var info=Stack(name,Space(4),detail,Space(4),memory);
                var row=Row((MarginOf(info,0,0,12),-1),(SwitcherAction(action,size,active),0));
                var pick=Touch(row,()=>{
                    if(active)Dismiss();
                    else ApplyPair(suggestion);
                },action+" "+task,active?Tint:Subtle,Soft,11,Pad(15,12));
                AutomationProperties.SetItemStatus(pick,files+" · "+size+" · "+memory.Text);
                rows.Children.Add(MarginOf(InfoRow(pick,voice,pair:suggestion),0,0,0,7));
            }
            bool available=data.speech.models.Any(m=>Pairing.Eligible(m,switchLanguage));
            string explanation=!available?"No speech model for "+SpeechModels.Language(switchLanguage)+".":
                models.Length==0?
                "No suggested pair fits the current memory and storage limits.":
                models.Length==1?"No compatible writer fits this language and PC.":
                switchLanguage=="auto"?"Cleanup supports English, German, Spanish, French, Chinese, Russian and Japanese.":"";
            if(explanation.Length>0)rows.Children.Add(MarginOf(Note(explanation),3,5,0,5));
            rows.Children.Add(Link("Choose models individually",()=>{Dismiss();Go("models",false);},"arrow-right"));
        }

        private void ApplyPair(ModelPair choice)
        {
            if(busy||preparing||SessionActive||pending.Length!=0||transfer.Length!=0){Notify("Finish the current task first.");return;}
            if(data.speech.vc==0){RuntimeHelp();return;}
            if(pref.continuous!=0||switchLive||!choice.Fits||!Pairing.Eligible(choice.Voice,switchLanguage))return;
            Dismiss();
            speechKey=choice.Voice.key;writerKey=choice.Writer?.key??ModelChoices.None;
            speechPicked=writerPicked=true;
            speechLanguage=switchLanguage;
            switchRequest=true;
            started=false;route="models";
            BeginSetup(choice.Voice,choice.Writer);
        }
    }
}
