using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private bool openRule,commandList;
        private TextBox heard;
        private TextBlock ruleError,rulePreview;
        private FrameworkElement DictionaryPage()
        {
            var tabs=Segment(new[]{"Personal","Voice commands"},commandList?1:0,i=>{
                commandList=i==1;query="";Render(true);
            });
            var header=Header("Dictionary",tabs);
            if(commandList)
                return Stack(header,Searchable("Find a command",Commands,Switch("English commands","commands",pref.commands)));
            var add=Act("Add entry",()=>RuleEditor(null,false),"plus",true);
            meters.Add(()=>add.IsEnabled=!busy&&data.writable!=0);
            return Stack(header,
                data.writable==0?MarginOf(Note("This dictionary is read-only. Check folder permissions."),0,0,0,13):null,
                SpellingSuggestions(),Searchable("Search dictionary",Entries,add),Space(9),
                Inline(Switch("Apply dictionary","dictionary",pref.dictionary),MarginOf(Note("Apply dictionary"),6)));
        }
        private FrameworkElement SpellingSuggestions()
        {
            if(pref.suggest==0||data.suggestions==null||data.suggestions.Length==0)return null;
            var rows=Stack(Label("Suggested corrections",15,Ink,620),Space(4),
                Note("You made these edits more than once. Review a spelling to save it."),Space(6));
            foreach(var hint in data.suggestions.Take(5))
            {
                string from=S(hint[0]),to=S(hint[1]);
                var review=Act("Review",()=>RuleEditor(null,false,from,from,to));
                var ignore=Tool("x","Dismiss suggestion for "+from,()=>Send("ignoreSpelling",from));
                meters.Add(()=>{review.IsEnabled=!busy&&data.writable!=0;ignore.IsEnabled=!busy;});
                var change=Label(from+"  →  "+to,14,Ink,560,true);
                rows.Children.Add(MarginOf(Pair(change,Inline(review,MarginOf(ignore,5))),0,3,0,2));
            }
            return MarginOf(Box(rows,Tint,12,All(15)),0,0,0,15);
        }
        private FrameworkElement Entries()
        {
            if(data.book.Length==0)
                return Blank("No entries yet","Add a spelling or a spoken shortcut.");
            var list=Stack();
            for(int i=0;i<data.book.Length;i++)
            {
                int index=i;
                var row=data.book[i];
                if(!Match(S(row[0]),S(row[1])))continue;
                if(list.Children.Count!=0)list.Children.Add(Rule());
                var tag=Label(N(row[2])==0?"Correction":"Shortcut",12.5,Muted,500);
                var entry=Row((Label(S(row[0]),14,Muted),-1),(new Glyph("arrow-right",16,Muted),32),
                    (MarginOf(Label(Plain(S(row[1])).Replace('\n',' '),14,Ink,600),0,0,9),-1.5),
                    (tag,0),(MarginOf(new Glyph("pen-line",16,Muted),15),34));
                list.Children.Add(Touch(entry,()=>RuleEditor(index,false),"Edit "+S(row[0]),Clear,Soft,10,Pad(10,14)));
            }
            return list.Children.Count==0?Blank("No matches","Try another word."):Box(list,Paper,14,Pad(10,5),Edge);
        }
        private static readonly (string say,string does)[] voice={
            ("New paragraph","Leave a blank line"),("New line","Insert one line break"),
            ("Period","."),("Comma",","),("Question mark","?"),("Exclamation mark","!"),
            ("Scratch that","Delete the last sentence"),("Delete last word","Remove one word"),
            ("Replace Monday with Tuesday","Replace the last match"),
            ("Capitalize last word","Example"),("Uppercase last word","EXAMPLE"),("Lowercase last word","example"),
            ("Undo edit","Reverse the last voice edit"),("Undo dictation","Remove the whole dictation"),
            ("Paste last","Insert the latest dictation"),("Stop listening","Finish Continuous mode")
        };
        private FrameworkElement Commands()
        {
            var list=Stack();
            foreach(var item in voice)
            {
                if(!Match(item.say,item.does))continue;
                if(list.Children.Count!=0)list.Children.Add(Rule());
                list.Children.Add(MarginOf(Row((Label(item.say,14,Ink,600,true),-1.1),(new Glyph("arrow-right",15,Muted),33),
                    (Label(item.does,14,Muted,500,true),-1)),4,13,4,13));
            }
            if(list.Children.Count==0)return Blank("No commands found","Try “delete” or “line”.");
            return Stack(Box(Row((new Glyph("mic",18,Main),30),
                    (Note("Say each command separately in English. For edits, leave the cursor at the end of readable text."),-1)),Tint,13,All(15)),
                Space(12),Box(list,Paper,14,Pad(16,4),Edge));
        }
        private void RuleEditor(int? index,bool fromRecent,string text="",string from="",string to="")
        {
            if(fromRecent&&data.recent.Length>0)text=VersionText(data.recent[0],0);
            var existing=index.HasValue?data.book[index.Value]:null;
            int kind=existing==null?0:(int)N(existing[2]);
            string id=index?.ToString(Inv)??"";
            var input=Input(existing==null?from:S(existing[0]),"Spoken phrase");
            var written=Input(existing==null?to:S(existing[1]),"Write instead",true,67);
            var sampleBox=Input(text,"Test phrase",true,72);
            input.MaxLength=160;written.MaxLength=2048;written.MaxHeight=132;sampleBox.MaxLength=64000;sampleBox.Height=90;
            var preview=Label("",14,Dark,500,true);preview.MaxHeight=110;
            var error=Label("",13,Warn,500,true);
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
            string Fix()=>Plain(written.Text).Trim().Replace("\n","\r\n");
            timer.Tick+=(s,e)=>{
                timer.Stop();
                if(sheet=="rule")Send("try",id,input.Text.Trim(),Fix(),kind,sampleBox.Text);
            };
            bool warned=false;
            string typed=input.Text+"\n"+written.Text;
            void Test(){warned=false;error.Text=preview.Text="";timer.Stop();timer.Start();}
            input.TextChanged+=(s,e)=>Test();written.TextChanged+=(s,e)=>Test();sampleBox.TextChanged+=(s,e)=>Test();
            var modes=new Border();
            var hint=Note("");
            void Kind(int n)
            {
                kind=n;
                modes.Child=Segment(new[]{"Correction","Shortcut"},n,Kind);
                hint.Text=n==0?"Fix this phrase anywhere in a sentence.":"Say the phrase on its own to insert a longer message.";
                Test();
            }
            Kind(kind);
            var learnText=Label("Record phrase",13,Main,600);
            bool learningHere=false;
            var mic=Touch(Inline(MarginOf(new Glyph("mic",15,Main),0,0,7),learnText),()=>{
                if(learningHere&&recording&&live.learning!=0)Send("stop");
                else if(!busy)
                {
                    if(first){Go("models");return;}
                    learningHere=true;Send("learn");
                }
            },"Record phrase",Clear,Tint,9,Pad(9,7));
            var selection=Link("Use selection",()=>{
                string words=sampleBox.SelectedText.Trim();
                if(words.Length==0||words.Length>160){Notify("Select up to 160 characters.");return;}
                input.Text=words;written.Focus();written.SelectAll();
            });
            var more=new Expander{Header="Test and correct",FontSize=13.5,IsExpanded=text.Length>0,
                Content=Stack(Pair(Note("Test phrase"),selection),Field(sampleBox,"Try a sentence"),
                    Space(5),Pair(Note("Preview"),Tool("copy","Copy preview",()=>Send("copy",preview.Text))),
                    Box(preview,Tint,10,All(11)))};
            var save=Act("Save entry",()=>{
                if(busy)return;
                timer.Stop();
                if(String.IsNullOrWhiteSpace(input.Text)||String.IsNullOrWhiteSpace(written.Text))
                {error.Text="Fill in both fields.";return;}
                Send("saveRule",id,input.Text.Trim(),Fix(),kind);
            },"check",true);
            var delete=index.HasValue?Act("Delete",()=>{
                timer.Stop();Confirm("Delete entry?",S(existing[0]),"Delete",()=>Send("deleteRule",id));
            },"trash-2",false,true):null;
            var row=Pair(delete,Inline(Link("Cancel",Dismiss),MarginOf(save,7)));
            var body=Stack(modes,Space(7),hint,Space(14),Pair(Label("Spoken phrase",14,Ink,550),mic),
                Field(input,"get hub"),Section("Write instead"),Field(written,"GitHub"),Space(13),more,Space(9),error,Space(12),row);
            Dialog("rule",index.HasValue?"Edit entry":"New entry",body,558,()=>{
                timer.Stop();heard=null;rulePreview=ruleError=null;
                if(learningHere)Send("cancelLearn");
            });
            holdSheet=()=>{
                if(warned||input.Text+"\n"+written.Text==typed)return false;
                warned=true;error.Text="This entry isn’t saved. Save it, or close again to discard it.";
                error.BringIntoView();
                return true;
            };
            heard=input;rulePreview=preview;ruleError=error;
            sheetMeter=()=>{
                bool active=learningHere&&recording&&live.learning!=0;
                mic.IsEnabled=!busy||active;save.IsEnabled=!busy&&data.writable!=0;
                if(delete!=null)delete.IsEnabled=!busy;
                learnText.Text=active?"Stop  ·  "+Clock(live.ms):live.live=="processing"?"Transcribing…":"Record phrase";
            };
            sheetMeter();input.Focus();Test();
        }
        private void ReceiveLibrary(Message m)
        {
            if(m.savedRule!=null){if(sheet=="rule")Dismiss();Notify(m.savedRule);return;}
            if(sheet!="rule"){if(m.ruleError!=null)Notify(m.ruleError);return;}
            if(m.heard!=null)heard.Text=m.heard;
            if(m.sample!=null)rulePreview.Text=m.sample;
            if(m.ruleWarning!=null||m.ruleError!=null)ruleError.Text=m.ruleError??m.ruleWarning;
        }
    }
}
