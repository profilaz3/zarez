using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static readonly string[] tabs={"General","Controls","Text","Meetings","Advanced"};
        private static readonly string[] gestures={"Tap or hold","Tap to toggle","Hold to talk"};
        private void Options(string label,string key,int selected,params (int id,string title)[] choices)
        {
            var list=Stack();
            foreach(var choice in choices)
            {
                bool active=choice.id==selected;
                var row=Pair(Label(choice.title,14,active?Main:Ink,active?600:500),
                    active?new Glyph("check",17,Main):null);
                list.Children.Add(MarginOf(Touch(row,()=>{
                    Dismiss();
                    if(key=="limit" && choice.id<data.recent.Length)
                        Confirm("Keep the last "+choice.id+"?","Older dictations will be removed.","Keep "+choice.id,()=>Set(key,choice.id));
                    else if(!active)Set(key,choice.id);
                },choice.title,active?Tint:Clear,Soft,9,Pad(14,12)),0,1,0,1));
            }
            Dialog("options",label,list,385);
        }
        private Button Option(string label,string key,int current,params (int id,string title)[] choices)
        {
            var button=Dropdown(choices.FirstOrDefault(c=>c.id==current).title??"Choose",null,label,
                ()=>Options(label,key,current,choices));
            meters.Add(()=>button.IsEnabled=!busy);
            return button;
        }
        private Button Switch(string name,string key,int current)
        {
            var control=Toggle(current!=0,name,b=>Set(key,b));
            meters.Add(()=>control.IsEnabled=!busy);
            return control;
        }
        private FrameworkElement Check(string name,string key,int value,string hint=null,string detail=null)
            =>Item(name,Switch(name,key,value),detail,hint);
        private void SettingsTab(string name){tab=name;Go("settings");}
        private FrameworkElement SettingsPage()
        {
            FrameworkElement controls;
            switch(tab)
            {
                case "Controls":controls=ButtonsPage();break;
                case "Meetings":controls=MeetingPreferences();break;
                case "Text":controls=OutputPreferences();break;
                case "Advanced":controls=Advanced();break;
                default:controls=General();break;
            }
            var picker=compact?(FrameworkElement)Dropdown(tab,null,"Settings section",()=>{
                var list=Stack();
                foreach(var t in tabs)list.Children.Add(Touch(Label(t,14,t==tab?Main:Ink,550),
                    ()=>SettingsTab(t),t,t==tab?Tint:Clear,Soft,10,Pad(12,11)));
                Dialog("tabs","Settings",list,378);
            }):Segment(tabs,Array.IndexOf(tabs,tab),i=>{tab=tabs[i];Render(true);});
            return Stack(Header("Settings"),picker,controls);
        }
        private FrameworkElement SettingsBack(string name)
        {
            var back=Link("Back to settings",()=>SettingsTab(name),"arrow-left");
            return MarginOf(back,-9,-9,0,3);
        }
        private FrameworkElement General()
        {
            var exit=Act("Quit "+Pack.Name,()=>Send("quit"),"power",false,true);
            exit.HorizontalAlignment=HorizontalAlignment.Right;
            return Stack(Appearance(),Section("Windows"),
                Group(Check("Start with Windows","startup",pref.startup,detail:"Waits in the tray until you dictate"),
                    Check("Pause dictation","paused",pref.paused,detail:"Ignores the dictation buttons until you turn this off")),
                Section("History"),Group(
                    Item("Recent dictations",HistorySize(),hint:pref.keepHistory!=0?"Kept on this PC.":"Kept in memory until you quit Zarez."),
                    Check("Save after quitting","keepHistory",pref.keepHistory,"Stores recent dictations as plain text in the Zarez folder. Turning this off deletes the file.",
                        "Turning this off deletes the saved text"),
                    Check("Show text previews","previews",pref.previews,detail:"Hides the words in lists when off")),
                Section("More"),Group(Item("Statistics",Act("Open",()=>Go("stats")),"Words, speed and time saved",null,"chart-column"),
                    Item("Command menu",Act("Ctrl+K",CommandMenu),"Search pages, actions and recordings",null,"search")),
                Space(18),exit);
        }
        private FrameworkElement IndicatorPreferences()
        {
            var preview=Act("Preview",()=>Send("preview"),"play");
            meters.Add(()=>preview.IsEnabled=!busy);
            Help(preview,"Show the indicator without recording.");
            return Stack(Section("Floating indicator"),Group(
                Item("Size",Inline(preview,MarginOf(Option("Indicator size","size",pref.size,(0,"Small"),(1,"Medium"),(2,"Large")),8))),
                Item("Position",Option("Indicator position","top",pref.top,(0,"Bottom"),(1,"Top")))));
        }
        private FrameworkElement MeetingPreferences()
        {
            var meetMode=MeetRegistration.ReadMode();
            return Stack(Section("Calls"),Group(Item("Google Meet",Act("Manage",()=>GoogleMeetSetup()),
                    meetMode==MeetWire.Mode.Ask?"Ask before recording":meetMode==MeetWire.Mode.Output?
                    "Record every call · Computer audio":"Record every call · Computer audio and microphone",null,"video")),
                library==null?null:RecordingStorage());
        }
        private Model ActiveVoice=>data.Find(data.speech.selected);
        private FrameworkElement TextStyle()=>!SpeechModels.HasStyle(ActiveVoice)?null:Item("Text style",Option("Text style","clean",pref.clean,(1,"Clean"),(0,"Verbatim")),
            pref.clean!=0?"Leaves out ums and other fillers":"Keeps every word you say","Clean removes common fillers during transcription. No writing model required.");
        private FrameworkElement LanguageChoice()
        {
            if(ActiveVoice==null)return null;
            if(SpeechModels.ImplicitLanguage(ActiveVoice))
                return Item("Language",Label(SpeechModels.Codes(ActiveVoice).Length==1?"English":"Auto-detect",13.5,Muted),
                    hint:"The speech model sets the language.");
            var option=Dropdown(CurrentLanguage=="auto"?"Auto-detect":SpeechModels.Language(CurrentLanguage),null,"Language",
                ()=>VoiceOptions(true,output:true));
            meters.Add(()=>option.IsEnabled=!busy);
            return Item("Language",option);
        }
        private FrameworkElement ClipboardOnly()=>Check("Clipboard only","clipboard",pref.clipboard,detail:"Copies the text instead of typing it into the app");
        private FrameworkElement OutputPreferences()
        {
            return Stack(Section("Text"),Group(
                pref.continuous==0?Item("After recording",OutputChoice(),"Clean up, polish or summarize before the text is typed","Choose Original to leave automatic writing off."):null,
                TextStyle(),LanguageChoice(),ClipboardOnly(),
                Check("Smart spacing","spacing",pref.spacing,detail:"Adds a space between one dictation and the next")),
                Section("Editing"),Group(Check("Voice commands","commands",pref.commands,"See the commands in Dictionary.","Say “new line” or “scratch that” as you dictate"),
                    Check("Personal dictionary","dictionary",pref.dictionary,detail:"Applies your corrections and shortcuts"),
                    Check("Learn from corrections","suggest",pref.suggest,detail:"Suggest repeated voice replacements and edits copied from History. You approve each spelling in Dictionary."),
                    pref.suggest==0?null:Check("Include edits in other apps","editors",pref.editors,
                        "Only in supported text fields within two minutes. No keystroke logging. Suggestions clear when you quit.",
                        "When you dictate again in the same field, compare the text just before the cursor with your last dictation.")));
        }
        private FrameworkElement Advanced()
        {
            var release=Act("Unload models",()=>Send("sleep"));
            meters.Add(()=>release.IsEnabled=!busy&&!preparing&&WeightsInMemory&&live.sleep==0);
            string device=data.ready!=0?data.device:data.cpu!=0?"CPU":"";
            var writers=Enumerable.Range(1,3).Select(i=>data.Find(data.lab.saved[i].model)).Where(m=>m?.Local==true)
                .Select(ModelName).Distinct().ToArray();
            var voice=data.Find(data.speech.selected);
            return Stack(Section("On this PC"),
                Group(Item("Speech",Act("Models",()=>Go("models")),
                        voice==null?"No model":ModelName(voice)+(String.IsNullOrEmpty(device)?"":"  ·  "+device)),
                    pref.continuous!=0?null:Item("Writing",Act("Manage",()=>Go("writing")),
                        writers.Length==0?"No model":String.Join("   ·   ",writers)),
                    Item("Release after inactivity",Option("Release models after","idle",pref.idle,
                        (5,"5 minutes"),(10,"10 minutes"),(30,"30 minutes"),(60,"1 hour"),(120,"2 hours"),(0,"Never")),
                        "With Never, idle models still unload if GPU memory gets low."),
                    StorageSetting(),
                    Item("Model memory",release,MemoryStatus,"Speech and writing reload on demand.")),
                Section("Updates"),UpdateSettings(),
                Section("About"),Group(
                    Item(Pack.Name,Link("Licenses",()=>Send("notices"),"external-link"),"Windows x64"),
                    Item("Data folder",Link("Open folder",()=>Send("modelsFolder"),"hard-drive"),
                        "Settings, history, dictionary and recordings",
                        "Updates and uninstalling leave this folder alone."),
                    Item("Earlier copy",Link("Bring in data",BringData,"arrow-down-to-line"),"Use settings and data from another "+Pack.Name+" folder")));
        }
        private FrameworkElement Microphones()
        {
            var refresh=Act("Refresh",()=>Send("refresh"),"refresh-cw");
            var label=Label("Test microphone",13.5,"@onAction",600);
            var test=Touch(Center(Inline(MarginOf(new Glyph("mic",16,"@onAction"),0,0,7),label)),()=>Send("test"),
                "Test microphone",ActionFill,"#393834",10,Pad(15,10));
            var status=Label("Microphone off",13,Muted,500);
            Help(test,"Up to 10 seconds. Test audio is discarded.");
            var meter=new InputMeter();
            var numeric=Label("",14,Ink,620);
            var scale=new Grid{Height=18};
            for(int i=0;i<=5;i++)
            {
                int value=i*12-60;
                var tick=Label(value==0?"0":value.ToString(Inv),11.5,Muted);
                tick.HorizontalAlignment=i==0?HorizontalAlignment.Left:i==5?HorizontalAlignment.Right:HorizontalAlignment.Center;
                scale.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(i==0||i==5?.5:1,GridUnitType.Star)});
                Grid.SetColumn(tick,i);scale.Children.Add(tick);
            }
            var levels=Help(Stack(meter,Space(6),scale),"Peak input in dBFS. Red is close to clipping. The highest segment holds briefly.");
            var title=Pair(Inline(Label("Input level",17,Ink,600),MarginOf(numeric,13)),test);
            var group=Stack();
            void Device(string id,string name,string detail,bool missing=false)
            {
                bool selected=pref.mic==id;
                var state=missing||detail=="Windows default"?MarginOf(Label(detail,12.5,Muted),10,0,14):null;
                var face=Row((Label(name,14,Ink,selected?600:500,true),-1),(state,0),
                    (selected?new Glyph("check",18,Main):null,24));
                var cell=Help(Touch(face,()=>Set("mic",id),name,selected?Soft:Clear,Soft,9,All(14)),detail);
                AutomationProperties.SetItemStatus(cell,selected?"Selected":"");
                group.Children.Add(MarginOf(cell,0,2,0,2));
                meters.Add(()=>cell.IsEnabled=!busy&&!missing);
            }
            Device("","Auto microphone","Follow Windows and switch to another available input if needed.");
            foreach(var row in data.inputs)
                Device(S(row[0]),S(row[1]),N(row[2])!=0?"Windows default":"Use only this microphone");
            if(pref.mic!=""&&!data.inputs.Any(r=>S(r[0])==pref.mic))
                Device(pref.mic,pref.micName,"Disconnected",true);
            meters.Add(()=>{
                bool active=live.live=="testing";
                test.IsEnabled=refresh.IsEnabled=!busy;
                string action=active?"Stop test":"Test microphone";
                if(label.Text!=action)
                {
                    label.Text=action;
                    AutomationProperties.SetName(test,action);
                }
                string device=active?live.input+"   ·   "+live.remaining+" s":live.live=="waiting"?"Waiting for microphone":
                    recording?live.input:"Microphone off";
                if(status.Text!=device)status.Text=device;
                bool listening=active||recording&&live.live!="waiting";
                meter.Feed(live.level,listening,Environment.TickCount);
                string value=!listening?"":meter.Reading==Int32.MinValue?"−∞ dBFS":meter.Reading.ToString(Inv)+" dBFS";
                if(value!=numeric.Text)
                {
                    numeric.Text=value;
                    numeric.Foreground=B(meter.Reading>=-3?Warn:Ink);
                }
            });
            return Stack(SettingsBack("Controls"),Header("Microphone",refresh),Box(Stack(title,Space(20),levels,Space(13),status),Paper,16,All(18),Edge),
                Section("Audio input"),Box(group,Paper,16,Pad(9,7),Edge));
        }
    }
}
