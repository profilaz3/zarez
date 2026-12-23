using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static readonly string[] cleanerLanguages={"All languages","English","German","Spanish","French","Chinese","Russian","Japanese"};
        private static readonly string[] cleanerOrders={"Recommended","First result","Warm speed","File size","Checks"};
        private int cleanupOrder,languageFilter;
        private const string CleanerReview="One targeted check per English example, such as keeping a date or correcting a false start. A fallback counts as a miss. Small sample, not an accuracy rating.";
        private const string ClockInfo="Load is the time until the worker is ready. First runs from launch to the first finished edit, including load. Warm measures later edits with the same model loaded. Speech recognition is excluded.";
        private static string Reference(bool cpu)=>cpu?"Ryzen 5 5600H":"RTX 3050 Laptop";
        private static string ClockSource(bool cpu)=>"Reference   ·   "+Reference(cpu)+"   ·   Windows under Wine   ·   25 English words";
        private static string CleanerTiming(string key,bool cpu)=>"Load "+T(Checks.Load(key,cpu))+"   ·   First "+
            T(Checks.First(key,cpu))+"   ·   Warm "+T(Checks.Warm(key,cpu));
        private FrameworkElement WriterTabs(bool editor)
        {
            if(editor)return null;
            var tabs=Segment(new[]{"Clean up","Polish & summarize"},cleanerList?0:1,i=>{
                if((i==0)==cleanerList)return;
                ChooseModel(false,false,i==0);
            });
            var compare=compact?Tool("chart-column","Compare writers",()=>CompareWriters(false)):
                Act("Compare writers",()=>CompareWriters(false),"chart-column");
            return MarginOf(Pair(tabs,MarginOf(compare,12)),0,0,0,11);
        }
        private void CleanerFilter(bool language,bool editor)
        {
            var list=Stack();
            var choices=language?cleanerLanguages:cleanerOrders;
            int current=language?languageFilter:cleanupOrder;
            for(int i=0;i<choices.Length;i++)
            {
                int n=i;
                bool active=n==current;
                var row=Pair(Label(choices[n],14,active?Main:Ink,active?610:500),active?new Glyph("check",17,Main):null);
                list.Children.Add(MarginOf(Touch(row,()=>{
                    if(language)languageFilter=n;else cleanupOrder=n;
                    SelectCleaner(editor,true);
                },choices[n],active?Tint:Clear,Soft,9,Pad(13,10)),0,1,0,1));
            }
            list.Children.Add(MarginOf(Link("Back",()=>SelectCleaner(editor,true),"arrow-left"),0,10));
            Dialog("filter",language?"Language":"Sort by",list,360);
        }
        private FrameworkElement CleanupFacts(Model m)
        {
            var key=m.key;
            var timings=Stack(
                Label("Reference timings   ·   25 English words",13.5,Ink,600),Space(7));
            foreach(bool cpu in new[]{false,true})
            {
                timings.Children.Add(Label(Reference(cpu),12.5,Ink,550));
                timings.Children.Add(MarginOf(Note(CleanerTiming(key,cpu)),0,3,0,7));
            }
            timings.Children.Add(Reading(ClockInfo,true));
            timings.Children.Add(Space(8));
            timings.Children.Add(Note("Windows worker under Wine. Medians from "+Checks.GpuLaunches+" GPU and "+Checks.CpuLaunches+" CPU launches, each with 3 warm edits."));
            timings.Children.Add(Space(9));
            timings.Children.Add(Label(Checks.CleanupKept(key)+" / "+Checks.CleanupCount+" English checks",13.5,Ink,600));
            timings.Children.Add(MarginOf(Note(CleanerReview),0,3));
            if(m.Local)timings.Children.Add(MarginOf(Link("Test speed on this PC",()=>TestOne(key),"play"),0,6));
            if(key=="fast")timings.Children.Add(MarginOf(Note("ScribeKey Fast by ScribeKey. See the source for additional terms."),0,8));
            return MarginOf(timings,0,15,0,7);
        }
        private void TryCleaner(Model m)
        {
            if(busy||LabBusy){Notify("Finish the current task first.");return;}
            if(!m.Local){Notify("Download the model before testing.");return;}
            // Preserve text and the other two drafts. Testing never changes the
            // active output mode or writes a model preference to disk.
            drafts[3]=data.lab.original[3].Clone();
            drafts[3].model=m.key;
            OpenLab(String.IsNullOrWhiteSpace(sample)?Checks.CleanupSample:sample,3);
            sourceText?.Focus();
        }
        private void SelectCleaner(bool editor,bool sorting)
        {
            var plan=Plan;
            var voice=data.Find(speechKey)??Suggested(true);
            var chosen=editor?drafts[3].model:writerKey;
            var cleaners=data.lab.models.Where(m=>m.IsCleanup).ToArray();
            bool UsesCpu(Model m)=>plan.Cpu||plan.SeparateCpu(m,voice);
            bool allCpu=cleaners.All(UsesCpu),mixed=!allCpu&&cleaners.Any(UsesCpu);
            var suggestion=plan.Writer(cleaners,voice,languageFilter>1 || languageFilter==0&&pref.automatic!=0);
            var list=Stack();
            Action refreshActions=null;
            var rows=new List<(Model model,FrameworkElement row)>();
            var empty=MarginOf(Center(Note("No cleanup models match. Try another language or search.")),0,24);
            var filter=Input(modelQuery,"Search cleanup models");
            filter.MaxLength=160;
            var field=Field(filter,compact?"Search models":"Search models or tasks");
            field.BorderThickness=All(0);
            var clear=Tool("x","Clear search",()=>{filter.Clear();filter.Focus();});
            var search=Box(Row((new Glyph("search",16,Muted),19),(field,-1),(clear,0)),Paper,10,M(12,0,4),Edge);
            filter.GotKeyboardFocus+=(s,e)=>search.BorderBrush=B(Main);
            filter.LostKeyboardFocus+=(s,e)=>search.BorderBrush=B(Edge);
            Help(filter,"Search by model, task, file or language.");
            var languages=Dropdown(cleanerLanguages[languageFilter],null,"Filter by language",()=>CleanerFilter(true,editor));
            var order=Dropdown(cleanerOrders[cleanupOrder],null,"Sort cleanup models",()=>CleanerFilter(false,editor));
            var controls=Row((search,-1),(MarginOf(languages,8),0),(MarginOf(order,8),0));
            string source=mixed?"Reference   ·   RTX 3050 Laptop / Ryzen 5 5600H   ·   Windows under Wine   ·   25 English words":ClockSource(allCpu);
            var caption=Describe(Label(source,12.5,Muted,500,true),
                "Reference device assumes speech is loaded. A standalone test may use another device.\n"+ClockInfo+"\n"+CleanerReview);
            var pinned=MarginOf(Stack(WriterTabs(editor),controls,MarginOf(caption,2,10)),0,0,0,8);
            bool fits=(plan.Fits(suggestion)||plan.SeparateCpu(suggestion,voice))&&plan.SpaceFor(suggestion,voice)&&!plan.Clash(suggestion,voice);
            IEnumerable<Model> ordered=cleaners.OrderBy(m=>m==suggestion&&fits?0:1).ThenByDescending(m=>Checks.CleanupKept(m.key))
                .ThenBy(m=>Checks.First(m.key,UsesCpu(m)));
            if(cleanupOrder==1)ordered=ordered.OrderBy(m=>Checks.First(m.key,UsesCpu(m)));
            if(cleanupOrder==2)ordered=ordered.OrderBy(m=>Checks.Warm(m.key,UsesCpu(m)));
            if(cleanupOrder==3)ordered=ordered.OrderBy(m=>m.bytes);
            if(cleanupOrder==4)ordered=ordered.OrderByDescending(m=>Checks.CleanupKept(m.key));
            foreach(var m in ordered)
            {
                var name=ModelName(m);
                bool saved=Selected(m);
                bool recommended=m==suggestion&&fits;
                bool chosenHere=chosen==m.key;
                string tag=recommended?"Recommended":ModelNotes.Tag(m);
                var badge=Help(Label(tag,11.5,recommended?Main:Muted,600),
                    recommended?"Suggested for the selected language and available hardware.":ModelNotes.Use(m));
                var title=Row(((editor?chosenHere:saved)?MarginOf(new Glyph("check",15,Main,2.3),0,0,5):null,0),
                    (Label(m.name,14.5,Ink,620,true),-1),(MarginOf(badge,9),0));
                title.HorizontalAlignment=HorizontalAlignment.Left;
                string copy=ModelNotes.For(m);
                var desc=Label(copy,13,Ink,400,true);
                bool cpu=UsesCpu(m);
                string metrics=(mixed?(cpu?"CPU   ·   ":"GPU   ·   "):"")+(compact?"":"Load "+T(Checks.Load(m.key,cpu))+"   ·   ")+
                    "First "+T(Checks.First(m.key,cpu))+"   ·   Warm "+T(Checks.Warm(m.key,cpu))+
                    "   ·   "+Checks.CleanupKept(m.key)+"/"+Checks.CleanupCount+" checks";
                var clock=Label(metrics,12,Muted,500,true);
                var pick=Touch(Stack(title,Space(4),desc,Space(4),clock,
                    plan.Clash(m,voice)?MarginOf(Label("Not recommended. Won't fit in memory with speech.",12.5,Warn,500,true),0,3):null),()=>{
                    if(editor)
                    {
                        if(!m.Local){OfferWriter(m);return;}
                        drafts[3].model=m.key;
                    }
                    else {animateEstimate=chosen!=m.key;Pick(m);}
                    Dismiss();Render();
                },name,chosenHere?Tint:Clear,Soft,10,Pad(10,9));
                Describe(pick,ModelNotes.Use(m)+". Press F1 for details.");
                pick.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.F1){e.Handled=true;Details(m);}};
                AutomationProperties.SetItemStatus(pick,saved?"Selected":m.Local?"Installed":chosenHere?"Chosen":tag);
                var amount=Label(FileSize(m.bytes),13,Ink,550);
                amount.HorizontalAlignment=HorizontalAlignment.Right;
                bool separate=plan.SeparateCpu(m,voice);
                string state=m.Local?(saved?"Selected":"Installed"):MemoryPlan.Approx(plan.Usage(m))+" "+plan.WriterUnit(m,voice);
                var sub=Label(state,12,m.Local?Good:plan.Fits(m)||separate?Muted:Warn,450);
                sub.HorizontalAlignment=HorizontalAlignment.Right;
                var sizes=Describe(Stack(amount,compact&&!m.Local?null:Space(5),compact&&!m.Local?null:sub),"File size and estimated working memory.\n"+
                    MemoryPlan.Approx(plan.Usage(m))+" "+plan.WriterUnit(m,voice)+" on its own.\n"+
                    (separate?"Cleanup uses the CPU to avoid reloading speech.\n":"")+m.license);
                sizes.MinWidth=compact?50:94;
                sizes.VerticalAlignment=VerticalAlignment.Center;
                bool queue=!editor&&transfer.Length!=0&&queued.Length==0&&data.Find(transfer)?.IsSpeech==true;
                bool canUse=m.Local&&!(editor?chosenHere:saved);
                var test=canUse?Tool("play","Test model · "+name,()=>TryCleaner(m)):null;
                var action=canUse?Act("Use",()=>{
                        if(editor){drafts[3].model=m.key;Dismiss();Render();return;}
                        Dismiss();Pick(m);Render();Install(m,"useModel");
                    }):m.Local?Act("Test model",()=>TryCleaner(m),compact?null:"play"):
                    Act(queue?"Queue":"Download",()=>{
                        if(editor){OfferWriter(m);return;}
                        Dismiss();Pick(m);Render();
                        Install(m,queue?"queueModel":"getAndUse");
                    },compact?null:queue?"plus":"arrow-down-to-line");
                action.MinWidth=canUse?(compact?66:94):(compact?100:128);
                NameOf(action,AutomationProperties.GetName(action)+" · "+name);
                Help(action,canUse?(editor?"Use in this draft":"Select for cleanup only"):m.Local?"Try a sample in Writing. Your saved choices stay unchanged.":
                    "Download from Hugging Face.");
                var info=Help(Tool("info","About "+m.name,()=>Details(m),Muted,32),"Details and comparison");
                var row=Stack(Rule(),MarginOf(Row((pick,-1),(MarginOf(sizes,7,0,compact?9:13),0),(test,0),(action,0),(MarginOf(info,4),0)),0,3,0,3));
                list.Children.Add(row);
                rows.Add((m,row));
                refreshActions+=()=>{
                    action.IsEnabled=!busy&&!LabBusy&&pending.Length==0&&(transfer.Length==0||queue&&!m.Local);
                    if(test!=null)test.IsEnabled=action.IsEnabled;
                };
            }
            void Filter()
            {
                clear.Visibility=filter.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
                int visible=0;
                foreach(var entry in rows)
                {
                    var m=entry.model;
                    string names=ModelNotes.Languages(m);
                    string words=m.name+" "+m.file+" "+ModelNotes.For(m)+" "+ModelNotes.Use(m)+" "+names+" "+ModelNotes.Tag(m);
                    bool match=(languageFilter==0||names.Split(',').Any(s=>s.Trim()==cleanerLanguages[languageFilter]))&&
                        words.IndexOf(modelQuery.Trim(),StringComparison.OrdinalIgnoreCase)>=0;
                    entry.row.Visibility=match?Visibility.Visible:Visibility.Collapsed;
                    if(match)visible++;
                }
                empty.Visibility=visible==0?Visibility.Visible:Visibility.Collapsed;
            }
            list.Children.Add(empty);
            list.Children.Add(Rule());
            list.Children.Add(MarginOf(Pair(Label("ScribeKey Fast by ScribeKey",11.5,Muted),
                Link("All test results",()=>Send("cleanupReport"),"external-link")),6,3));
            filter.TextChanged+=(s,e)=>{modelQuery=filter.Text;Filter();};
            Filter();
            Dialog("choose",editor?"Cleanup models":"Writing models",list,752,redraw:sheet=="choose",pinned:pinned);
            sheetMeter=refreshActions;
            sheetMeter?.Invoke();
            if(!sorting){filter.Focus();filter.CaretIndex=filter.Text.Length;}
        }
    }
}
