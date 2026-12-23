using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private string speechLanguage,shownLanguage,speechSearch="";
        private int speechOrder;
        private static readonly string[] speechOrders={"Recommended","Smallest first","Largest first","Installed first","Least memory","Most memory"};
        private string CurrentLanguage=>pref.language??(pref.automatic!=0?"auto":"en");
        private string SpeechLanguage=>speechLanguage??CurrentLanguage;
        // The list can show another language. Only choosing a model applies it.
        private string ShownLanguage=>shownLanguage??SpeechLanguage;
        private string LanguageFor(Model voice)=>SpeechModels.Matches(voice,SpeechLanguage)?SpeechLanguage:
            SpeechModels.Matches(voice,CurrentLanguage)?CurrentLanguage:SpeechModels.Codes(voice).Length==1?"en":"auto";
        private Model VoiceSuggestion()=>Plan.Speech(data.speech.models,null,SpeechLanguage);

        // A group of file precisions occupies just one row in the catalog.
        private IEnumerable<Model> VoiceList(Model suggested)
        {
            var voices=data.speech.models.Where(m=>SpeechModels.Matches(m,ShownLanguage)).ToArray();
            var variants=voices.Where(SpeechModels.CohereFull).ToArray();
            var full=variants.FirstOrDefault(m=>speechKey==m.key)??variants.FirstOrDefault(m=>m.Local)??
                variants.FirstOrDefault(m=>Plan.Fits(m)&&Plan.SpaceFor(m))??variants.LastOrDefault();
            IEnumerable<Model> rows=voices.Where(m=>!SpeechModels.CohereFull(m)||m==full);
            switch(speechOrder)
            {
                case 1:return rows.OrderBy(m=>m.bytes);
                case 2:return rows.OrderByDescending(m=>m.bytes);
                case 3:return rows.OrderByDescending(m=>m.Local).ThenBy(m=>ModelName(m));
                case 4:return rows.OrderBy(m=>Plan.Usage(m));
                case 5:return rows.OrderByDescending(m=>Plan.Usage(m));
                default:return rows.OrderByDescending(m=>m==suggested).ThenByDescending(m=>m.Local)
                    .ThenByDescending(m=>Plan.SpaceFor(m)&&Plan.Fits(m))
                    .ThenBy(m=>VoiceRank(m));
            }
        }

        private static int VoiceRank(Model m)
        {
            switch(m.key)
            {
                case "speech-nano":return 0;
                case "speech-en":return 1;
                case "speech-qwen17":return 2;
                case "speech8":case "speech6":case "speech4":return 3;
                case "speech-110":return 4;
                case "speech-ultra":return 5;
                case "speech-turbo":return 6;
                case "speech-sense":return 7;
                case "speech-multi":return 8;
                case "speech-realtime":return 9;
                case "speech-vox":return 10;
                default:return 10;
            }
        }
        private static FrameworkElement ChoiceMark(bool active)
        {
            var mark=Box(active?Center(new Glyph("check",13,OnFill,2.5)):null,active?Main:Clear,12,
                All(0),active?Main:Muted);
            mark.Width=mark.Height=19;
            return Center(mark);
        }
        private string VoiceHint(Model m)
        {
            var plan=Plan;
            string note=SpeechModels.Detail(m);
            string languages=SpeechModels.Codes(m).Length<=30?SpeechModels.LanguageList(m):SpeechModels.Coverage(m);
            return m.name+"\n"+note+"\n"+languages+"\n"+FileSize(m.bytes)+(m.Local?" installed":" download")+
                "   ·   "+MemoryPlan.Approx(plan.Usage(m))+" "+plan.Unit+"\n"+m.repo+"   ·   "+m.license;
        }
        private static void ListKeys(FrameworkElement owner,TextBox field,Func<Button[]> items)
        {
            owner.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.Up&&e.Key!=Key.Down&&e.Key!=Key.Home&&e.Key!=Key.End)return;
                if(field.IsKeyboardFocused&&e.Key!=Key.Down)return;
                var buttons=items().Where(b=>b.IsVisible&&b.IsEnabled).ToArray();
                if(buttons.Length==0)return;
                int index=Array.FindIndex(buttons,b=>b.IsKeyboardFocused);
                if(index<0&&!field.IsKeyboardFocused)return;
                index=e.Key==Key.Home?0:e.Key==Key.End?buttons.Length-1:
                    Math.Max(0,Math.Min(buttons.Length-1,index+(e.Key==Key.Up?-1:1)));
                e.Handled=true;
                buttons[index].Focus();
                buttons[index].BringIntoView();
            };
        }
        private void VoiceOptions(bool language,bool output=false,bool switcher=false,bool setup=false)
        {
            var rows=Stack();
            var field=Input("","Find a language");
            var buttons=new List<Button>();
            var source=output?new[]{ActiveVoice}:data.speech.models;
            string[] values=language?new[]{"en","auto"}.Concat(source.SelectMany(SpeechModels.Codes)
                .Except(new[]{"en"}).OrderBy(SpeechModels.Language)).ToArray():speechOrders;
            string current=switcher?switchLanguage:output?CurrentLanguage:setup?SpeechLanguage:language?ShownLanguage:speechOrders[speechOrder];
            string Title(string key)=>output&&key=="auto"?"Auto-detect":language?SpeechModels.Language(key):key;
            foreach(string key in values)
            {
                var title=Title(key);
                var selected=key==current;
                var row=Pair(Label(title,14,selected?Main:Ink,selected?610:500),
                    selected?new Glyph("check",16,Main,2.2):null);
                var pick=Touch(row,()=>{
                    if(switcher)
                    {
                        switchLanguage=key;keepSpeech=false;
                        ShowSwitcher();return;
                    }
                    if(output)
                    {
                        Dismiss();
                        speechLanguage=null;
                        if(key!=CurrentLanguage)Set("language",key);
                        return;
                    }
                    if(language)
                    {
                        speechSearch="";
                        if(!setup)shownLanguage=key;
                        else
                        {
                            speechLanguage=key;
                            // Keep the chosen models if they know this language.
                            if(speechPicked&&!SpeechModels.Matches(data.Find(speechKey),key))speechPicked=false;
                            if(writerPicked&&!CanGuideWriter(data.Find(writerKey)))writerPicked=false;
                            Dismiss();Render();
                            return;
                        }
                    }
                    else {speechOrder=Array.IndexOf(speechOrders,key);}
                    Dismiss();
                    SpeechDialog();
                },title,selected?Tint:Clear,Soft,8,Pad(13,10));
                if(language&&!output)Help(pick,key=="auto"?"Show multilingual models and detect the language while dictating.":
                    "Show compatible models. Use "+title+" where the model accepts a language hint.");
                buttons.Add(pick);
                rows.Children.Add(MarginOf(pick,0,1,0,1));
            }
            var empty=MarginOf(Note("No matching languages"),10,14,0,12);
            empty.Visibility=Visibility.Collapsed;
            rows.Children.Add(empty);
            field.TextChanged+=(s,e)=>{
                string query=field.Text.Trim();
                for(int i=0;i<values.Length;i++)
                {
                    bool matches=Title(values[i]).IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||
                        values[i]=="auto"&&"auto-detect multilingual".IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||
                        values[i]=="zh"&&"Mandarin".IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0||
                        String.Equals(values[i],query,StringComparison.OrdinalIgnoreCase);
                    buttons[i].Visibility=matches?Visibility.Visible:Visibility.Collapsed;
                }
                empty.Visibility=buttons.Any(b=>b.Visibility==Visibility.Visible)?Visibility.Collapsed:Visibility.Visible;
                var firstRow=buttons.FirstOrDefault(b=>b.Visibility==Visibility.Visible);
                if(firstRow!=null)firstRow.BringIntoView();
            };
            if(switcher)rows.Children.Add(MarginOf(Link("Back to models",ShowSwitcher,"arrow-left"),0,8));
            else if(!setup&&!output)rows.Children.Add(MarginOf(Link("Back to speech models",SpeechDialog,"arrow-left"),0,8));
            Dialog("speechFilter",language?"Speech language":"Sort by",rows,language?435:352,
                pinned:language?MarginOf(Field(field,"Find a language"),0,0,0,10):null);
            if(language)
            {
                ListKeys(shade.Child as FrameworkElement,field,()=>buttons.ToArray());
                field.Focus();
            }
        }

        private void PrecisionChoices(Action<Model> choose)
        {
            var rows=Stack();
            foreach(var model in data.speech.models.Where(SpeechModels.CohereFull))
            {
                bool selected=speechKey==model.key;
                var title=ModelName(model);
                var info=Stack(Label(title,14.5,Ink,610),Space(4),Note(ModelNotes.For(model)));
                var size=Stack(Label(model.Local?"Installed":FileSize(model.bytes),13,Ink,570),Space(4),
                    Label(MemoryPlan.Approx(Plan.Usage(model))+" "+Plan.Unit,12.5,Plan.Fits(model)?Muted:Warn,470));
                var row=Row((ChoiceMark(selected),28),(MarginOf(info,10,0,7),-1),(size,0));
                var button=Touch(row,()=>{Dismiss();choose(model);},title,selected?Tint:Clear,Soft,10,Pad(12,13));
                rows.Children.Add(InfoRow(button,model));
            }
            rows.Children.Add(MarginOf(Link("Back to speech models",SpeechDialog,"arrow-left"),0,12));
            Dialog("speechSize","Cohere Transcribe 2",rows,620);
        }

        private (FrameworkElement bar,StackPanel list,TextBox text) VoiceControls(Action<Model> choose)
        {
            var plan=Plan;
            var suggested=VoiceSuggestion();
            var models=VoiceList(suggested).ToArray();
            var field=Input(speechSearch,"Search speech models");
            field.MaxLength=128;
            var clear=Tool("x","Clear model search",()=>{field.Clear();field.Focus();});
            var searchField=Field(field,"Search "+models.Length+" "+(models.Length==1?"model":"models")+" by name or task");
            searchField.BorderThickness=All(0);
            var searchBox=Box(Row((new Glyph("search",16,Muted),19),(searchField,-1),(clear,0)),Paper,10,M(12,0,3),Edge);
            field.GotKeyboardFocus+=(s,e)=>searchBox.BorderBrush=B(Main);
            field.LostKeyboardFocus+=(s,e)=>searchBox.BorderBrush=B(Edge);
            var language=Act(SpeechModels.Language(ShownLanguage),()=>VoiceOptions(true),"chevron-down");
            var order=Act(speechOrders[speechOrder],()=>VoiceOptions(false),"chevron-down");
            NameOf(language,"Filter speech languages");
            NameOf(order,"Sort speech models");
            var toolbar=Row((searchBox,-1),(MarginOf(language,8),0),(MarginOf(order,8),0));
            var rows=Stack();
            var buttons=new List<(Button button,Grid line,string words)>();
            var empty=MarginOf(Center(Note("No matching models")),0,24,0,24);
            foreach(var m in models)
            {
                bool group=SpeechModels.CohereFull(m),selected=speechKey==m.key;
                var name=group?"Cohere Transcribe 2":ModelName(m);
                var desc=group?"Choose clean or verbatim text":ModelNotes.For(m);
                bool clash=(pref.writing!=0||!started)&&plan.Clash(data.Find(writerKey),m);
                var hint=!plan.SpaceFor(m)?"Low disk space":!plan.Fits(m)?"Low memory":clash?"No room for writer":
                    m.Local?"Installed":m==suggested?"Recommended":"";
                string detail=group?(selected?m.key=="speech8"?"Q8":m.key=="speech6"?"Q6":"Q4":"3 sizes"):
                    SpeechModels.Coverage(m);
                var title=Label(name,14.5,Ink,615,true);
                var cap=Label(detail,12.5,Muted,500);
                if(group)cap.Text=selected?detail+"  ·  14 languages":"14 languages";
                bool streaming=Catalog.Streams(m.key);
                FrameworkElement coverage=streaming?Stack(cap,Space(3),Label("Streaming",12,Main,570)):(FrameworkElement)cap;
                var text=Stack(title,Space(4),Label(desc,13,Muted,460,true));
                var memory=Label(group&&!selected?"Compare sizes":MemoryPlan.Approx(plan.Usage(m))+" "+plan.Unit,
                    12.5,plan.Fits(m)||group&&!selected?Muted:Warn,520,true);
                var summary=compact?Stack(Label(cap.Text,12.5,Muted,500),Space(3),memory):coverage;
                if(compact&&streaming)text.Children.Add(MarginOf(Label("Streaming",12,Main,570),0,3));
                var amount=Label(group&&!selected?"3 sizes":FileSize(m.bytes),13.5,Ink,560);
                amount.HorizontalAlignment=HorizontalAlignment.Right;
                var status=Label(hint,12,(clash||!plan.SpaceFor(m)||!plan.Fits(m))?Warn:hint=="Installed"?Good:Main,570);
                status.HorizontalAlignment=HorizontalAlignment.Right;
                var end=Stack(amount,hint.Length==0?null:MarginOf(status,0,3));
                end.VerticalAlignment=VerticalAlignment.Center;
                var row=Row((ChoiceMark(selected),24),(MarginOf(text,12,0,6),-1),
                    (summary,compact?119:110),(compact?null:memory,120),(end,104),(group?MarginOf(new Glyph("chevron-right",15,Muted),6):Space(1),20));
                var btn=Touch(row,()=>{
                    if(group)PrecisionChoices(choose);
                    else choose(m);
                },name,selected?Tint:Clear,selected?Tint:Subtle,10,Pad(compact?8:13,10));
                AutomationProperties.SetItemStatus(btn,selected?"Selected":hint);
                var line=InfoRow(btn,m);
                rows.Children.Add(MarginOf(line,0,1,0,1));
                buttons.Add((btn,line,name+" "+desc+" "+m.file+" "+(group?"q8 q6 q4 ":"")+
                    (streaming?"streaming continuous ":"")+SpeechModels.LanguageList(m)));
            }
            rows.Children.Add(empty);
            void Filter()
            {
                speechSearch=field.Text;
                string query=speechSearch.Trim();
                bool any=false;
                foreach(var item in buttons)
                {
                    bool match=item.words.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                    item.line.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                    any|=match;
                }
                empty.Visibility=any?Visibility.Collapsed:Visibility.Visible;
                clear.Visibility=query.Length==0?Visibility.Collapsed:Visibility.Visible;
            }
            Filter();
            field.TextChanged+=(s,e)=>{Filter();rows.BringIntoView(new Rect(0,0,1,1));};
            Button[] Items()=>buttons.Select(i=>i.button).ToArray();
            ListKeys(rows,field,Items);
            ListKeys(field,field,Items);
            return (toolbar,rows,field);
        }
        private void SpeechDialog()
        {
            var controls=VoiceControls(m=>{
                animateEstimate=speechKey!=m.key;
                Pick(m);
                if(shownLanguage!=null&&SpeechModels.Matches(m,shownLanguage))speechLanguage=shownLanguage;
                Dismiss();
                if(Selected(m)&&LanguageFor(m)!=CurrentLanguage)Set("language",LanguageFor(m));
                Render();
            });
            Dialog("voices","Speech model",controls.list,770,pinned:MarginOf(controls.bar,0,0,0,11));
            controls.text.Focus();
            controls.text.CaretIndex=controls.text.Text.Length;
        }
    }
}
