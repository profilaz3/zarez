using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        // Reuse the writing worker. The sample and prompt are fixed and don't
        // read from, or save to, the user's writing drafts or dictation history.
        private sealed class Benchmark
        {
            public Queue<string> keys;
            public bool stop;
            public string device,current;
            public long load,first;
            public List<(long ms,int words)> warm=new List<(long,int)>();
        }
        private Benchmark bench;
        private bool Timing=>bench!=null;
        private readonly List<(string key,string device,long load,long first,long warm,int words)> scores=
            new List<(string,string,long,long,long,int)>();
        private string testStatus="";
        private bool? referenceCpu;
        private string singleModel;
        private bool includePolish;
        private bool InstalledCleaner=>data.lab.models.Any(m=>m.Local&&m.IsCleanup);
        private bool GeneralCandidate(Model m)=>m.Local&&!m.IsCleanup&&
            (m.key==Catalog.DefaultWriter||m.key==writerKey||m.key==data.lab.saved[1].model);
        private IEnumerable<string> TestKeys()
        {
            if(data.lab.runtime==0)yield break;
            if(singleModel!=null)
            {
                if(data.Find(singleModel)?.Local==true)yield return singleModel;
                yield break;
            }
            bool general=includePolish||!InstalledCleaner;
            foreach(var m in data.lab.models.Where(m=>(m.Local&&m.IsCleanup)||(general&&GeneralCandidate(m)))
                    .OrderByDescending(m=>m.IsCleanup))
                yield return m.key;
        }
        private void TestOne(string key)
        {
            if(Timing||busy||LabBusy||transfer.Length!=0){Notify("Finish the current task first.");return;}
            Dismiss();
            singleModel=key;
            StartBenchmark();
        }
        private void StartBenchmark()
        {
            if(busy||LabBusy){Notify("Finish the current task first.");return;}
            if(data.speech.vc==0){RuntimeHelp();return;}
            var keys=TestKeys().ToArray();
            if(keys.Length==0){Notify("Choose an installed model first.");return;}
            scores.RemoveAll(score=>keys.Contains(score.key));
            testStatus="";
            bench=new Benchmark{keys=new Queue<string>(keys)};
            TimeNext();
        }
        private void TimeNext()
        {
            CompareWriters(true);
            var key=bench.current=bench.keys.Peek();
            int task=Catalog.IsCleanup(key)?3:1;
            RequestTest(task,key,data.lab.original[task],Checks.CleanupSample,bench.device==null);
        }
        private void StopBenchmark()
        {
            if(!Timing || bench.stop)return;
            bench.stop=true;
            Send("cancelTest");
            if(sheet=="benchmark")CompareWriters(true);
        }
        private void FinishBenchmark(string message)
        {
            var key=bench.current;
            bench=null;testStatus=message;
            if(key!=null)Send("endBench",key);
            if(sheet=="benchmark")CompareWriters(true);
        }
        private void TimedReply(Message m)
        {
            if(bench.stop||sheet!="benchmark"){FinishBenchmark("Test stopped.");return;}
            if(m.labError!=null||String.IsNullOrWhiteSpace(m.labResult)||String.IsNullOrEmpty(m.device)||m.rewriteMs<=0)
            {FinishBenchmark(m.labError??"No timing received. Try again.");return;}
            if(bench.device==null)
            {
                bench.load=m.loadMs;
                bench.first=m.ms;
                bench.device=m.device;
            }
            else
            {
                if(m.loadMs!=0||m.device!=bench.device)
                {FinishBenchmark("The model reloaded or switched devices. Try again.");return;}
                bench.warm.Add((m.rewriteMs,CountWords(m.labResult)));
                if(bench.warm.Count==3)
                {
                    var middle=bench.warm.OrderBy(run=>run.ms).ElementAt(1);
                    scores.Add((bench.keys.Dequeue(),m.device,bench.load,bench.first,middle.ms,middle.words));
                    if(bench.keys.Count==0){FinishBenchmark("Complete. Settings unchanged.");return;}
                    bench.device=null;
                    bench.warm.Clear();
                }
            }
            TimeNext();
        }
        private void CompareBolts()
        {
            string[] names={"Polish · 49 words","Polish · 105 words","Summary · 25 words","Summary · 125 words"};
            FrameworkElement Bar(long ms,string ink)
            {
                var g=Row((Box(null,ink,4),-ms),(Space(1),-(1900-ms)));
                g.Height=7;g.VerticalAlignment=VerticalAlignment.Center;
                return Row((g,-1),(MarginOf(Label(T(ms),12,Muted,550),7),70));
            }
            FrameworkElement Line(int index)
            {
                bool head=index<0;
                return MarginOf(Row((head?Label("Sample",12,Muted):Label(names[index],13,Ink,500),-1.1),
                    (head?Label("Bolt E2B",13,Main,650):Bar(Checks.E2B[index],Main),-1),
                    (head?Label("Bolt E4B",13,Purple,650):Bar(Checks.E4B[index],Purple),-1)),0,8,0,8);
            }
            var list=Stack(Pair(Label("Reference timings",16,Ink,600),Link("Sample drafts",BoltSample,"file-text")),
                Note("RTX 3050 Laptop  ·  Windows app under Wine  ·  5 warm runs"),
                Space(10),Line(-1),Rule(),Line(0),Line(1),Line(2),Line(3),Space(13));
            list.Children.Add(Pair(Link("Back",()=>CompareWriters(false),"arrow-left"),
                Link("Full comparison",()=>Send("writingReport"),"external-link")));
            Dialog("boltCompare","Bolt writers",list,688);
        }
        private void CompareWriters(bool redraw)
        {
            if(!redraw)
            {
                if(Timing){Notify("A test is still stopping.");return;}
                singleModel=null;
                includePolish=false;
                testStatus="";
                referenceCpu=null;
            }
            bool cpu=referenceCpu??Plan?.Cpu??false;
            int launches=cpu?Checks.CpuLaunches:Checks.GpuLaunches;
            var reference=Segment(new[]{"GPU","CPU"},cpu?1:0,i=>{referenceCpu=i==1;CompareWriters(true);});
            var head=Pair(Label("Reference timings",16,Ink,610),reference);
            var rows=Stack(head,Space(5),Label(ClockSource(cpu),12.5,Muted,500,true),Space(12));
            FrameworkElement RowOf(string name,string load,string first,string warm,string color,bool header=false)
            {
                TextBlock Time(string text)
                {
                    var t=Label(text,header?12:13,header?Muted:color,header?500:550);
                    t.HorizontalAlignment=HorizontalAlignment.Right;
                    return t;
                }
                return MarginOf(Row((Label(name,header?12:13.5,header?Muted:Ink,header?500:560,true),-1),
                    (Time(load),compact?74:100),(Time(first),compact?74:100),(Time(warm),compact?74:100)),0,7,0,7);
            }
            var tableHead=RowOf("Model","Load","First","Warm",Ink,true);
            rows.Children.Add(Describe(tableHead,ClockInfo));
            rows.Children.Add(Rule());
            foreach(var m in data.lab.models.Where(m=>Checks.First(m.key)>0).OrderBy(m=>Checks.First(m.key,cpu)))
            {
                var line=RowOf(ModelName(m)+(m.IsCleanup?"":"  ·  Polish"),T(Checks.Load(m.key,cpu)),
                    T(Checks.First(m.key,cpu)),T(Checks.Warm(m.key,cpu)),Ink);
                rows.Children.Add(Describe(line,ModelNotes.Use(m)+"\n"+ClockInfo));
            }
            rows.Children.Add(MarginOf(Note("First includes load. Warm is the median of later edits. "+
                launches+" launches, "+launches*3+" warm edits."),0,7,0,14));
            var local=Stack();
            var keys=TestKeys().ToArray();
            var visible=scores.Where(s=>keys.Contains(s.key)).OrderBy(s=>s.first).ToArray();
            string label=Timing?bench.stop?"Stopping…":"Stop test":visible.Length>0?"Test again":"Test this PC";
            var run=Act(label,()=>{if(Timing)StopBenchmark();else StartBenchmark();},Timing?"square":"play",true);
            Button include=null;
            FrameworkElement actions=run;
            if(singleModel==null&&keys.Length>0&&InstalledCleaner&&data.lab.models.Any(GeneralCandidate))
            {
                include=Toggle(includePolish,"Include Polish",value=>{
                    includePolish=value;
                    testStatus="";
                    CompareWriters(true);
                });
                var optional=Inline(Label("Include Polish",12.5,Muted,550),MarginOf(include,6));
                Help(optional,"Also test installed general writers.");
                actions=Inline(MarginOf(optional,0,0,10),run);
            }
            var status=Timing?ModelName(data.Find(bench.keys.Peek()))+"   ·   "+(bench.device==null?"Loading…":"Warm edit "+(bench.warm.Count+1)+" of 3"):
                testStatus.Length!=0?testStatus:keys.Length==0?"Download a model to measure it here.":
                keys.Length==1?ModelName(data.Find(keys[0]))+"   ·   25 words":keys.Length+" models   ·   25 words each";
            local.Children.Add(Pair(Stack(Label("This PC",16,Ink,610),Space(4),Note(status)),keys.Length==0&&!Timing?
                Link("Choose model",()=>ChooseModel(false,false),"arrow-right"):actions));
            if(visible.Length!=0)
            {
                local.Children.Add(Space(6));
                local.Children.Add(RowOf("Model","Load","First","Warm",Ink,true));
                foreach(var s in visible)
                    local.Children.Add(Describe(RowOf(ModelName(data.Find(s.key))+"  ·  "+s.device,T(s.load),T(s.first),T(s.warm),Main),
                        s.words+" words returned. "+(Catalog.IsCleanup(s.key)?"Clean up. ":"Polish. ")+ClockInfo));
            }
            if(keys.Length>0)
            {
                local.Children.Add(Space(8));
                var note=Note("One fresh load and three warm edits per model. The first run can take longer.");
                Describe(note,String.Join("\n",keys.Select(k=>ModelName(data.Find(k)))));
                local.Children.Add(note);
            }
            rows.Children.Add(Box(local,"#F9F7F3",13,All(15)));
            var preview=Link("View sample",()=>{
                Dialog("benchSample","Test sample",Stack(Label(Checks.CleanupSample,15,Ink,400,true),Space(13),
                    keys.Length==0?null:MarginOf(Reading(String.Join("   ·   ",keys.Select(k=>ModelName(data.Find(k))))),0,0,0,12),
                    Note("Cleaners use their built-in formats. Other writers use the default Polish prompt. Output length can vary."),
                    Space(14),Link("Back",()=>CompareWriters(false),"arrow-left")),502);
            },"file-text");
            var writers=Link("Bolt comparison",CompareBolts,"chart-column");
            var all=Link("Cleanup report",()=>Send("cleanupReport"),"external-link");
            preview.IsEnabled=writers.IsEnabled=all.IsEnabled=!Timing;
            bool legacy=data.lab.models.Any(m=>m.Local&&m.key.StartsWith("bolt",StringComparison.Ordinal));
            rows.Children.Add(MarginOf(Pair(Inline(preview,all),legacy?writers:null),0,8));
            Dialog("benchmark","Compare writers",rows,688,StopBenchmark,redraw);
            // Results precede the live idle notification. Re-evaluate without
            // closing the panel or rebuilding it on every stream update.
            sheetMeter=()=>{
                bool idle=!busy&&!LabBusy&&transfer.Length==0;
                run.IsEnabled=Timing?!bench.stop:idle;
                if(include!=null)include.IsEnabled=idle;
            };
            sheetMeter();
        }
        private void BoltSample()
        {
            if(Timing){Notify("Finish or stop the test first.");return;}
            FrameworkElement Draft(string name,string value,string color)
                =>Box(Stack(Label(name+"   ·   "+Words(value),13,color,600),
                    Space(8),Label(value,14,Ink,400,true)),Back,12,All(14));
            var a=Draft("E2B",Checks.E2BDraft,Main);
            var b=Draft("E4B",Checks.E4BDraft,Purple);
            var compare=compact?(FrameworkElement)Stack(a,Space(9),b):Row((a,-1),(Space(1),12),(b,-1));
            Dialog("boltDrafts","Polish  ·  105 words",Stack(Note(Checks.Sample),Space(16),compare,
                Space(17),Pair(Link("Back",CompareBolts,"arrow-left"),Act("Try in Writing",()=>OpenLab(Checks.Sample,1),"pen-line"))),816);
        }
    }
}
