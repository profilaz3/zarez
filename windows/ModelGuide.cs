using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        // This read-only view never sends a selection, starts a transfer or
        // edits a draft. Keep the original list alive underneath it so Back
        // restores its query, sort, scroll position and keyboard focus.
        private Grid InfoRow(Button action,Model m,bool streamsOnly=false,ModelPair pair=null,
            string language=null)
        {
            void Open()=>Details(m,streamsOnly,pair,language);
            string subject=pair==null?m.name:TaskTitle(pair.Writer);
            var info=Tool("info","About "+subject,Open,Muted,32);
            Help(info,pair!=null?"What this pair does":"Details and comparison");
            Describe(action,(pair==null?ModelNotes.For(m):pair.Detail)+". Press F1 for details.");
            action.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F1){e.Handled=true;Open();}};
            return Pair(action,MarginOf(info,5));
        }

        private static TextBlock Reading(string text,bool secondary=false)
        {
            var block=Label(text,14,secondary?Muted:Ink,430,true);
            block.LineHeight=21;
            return block;
        }

        private static string ModelAdvice(Model m,bool streaming)
        {
            switch(m.key)
            {
                case "speech-en":return "A good starting point for English. Live dictation waits briefly for the next words before committing text.";
                case "speech-110":return "Choose this for quick English notes on a laptop or a busy CPU. Use Unified if you want live text.";
                case "speech-multi":return streaming?"Streams English as one transcript. To separate speakers after recording, use Meeting mode.":
                    "Separates English speakers after you stop. For calls, Meeting mode also captures computer audio. Overlapping voices can share a label.";
                case "speech-nano":return "Choose this for quick messages in any of 14 languages. The larger versions offer the same clean and verbatim options.";
                case "speech8":return "Try Q8 for difficult words and names. Q6 and Q4 leave more memory for other apps.";
                case "speech6":return "Choose Q6 if Q8 leaves little space for other apps. You can still switch between clean and verbatim text.";
                case "speech4":return "Q4 uses the least memory of the three full versions. Try Q8 for higher precision if you have room.";
                case "speech-realtime":return "Detects the language as you speak. Live text can fall behind on a CPU or shared graphics, even if the model fits.";
                case "speech-vox":return "For multilingual speech on a dedicated GPU. Choose the Realtime variant if you want text while you speak.";
                case "speech-tiny":return "Useful when download size matters most. Compare a short sample with a larger Whisper model before relying on names or numbers.";
                case "speech-base":return "A small step up from Whisper Tiny for short messages. Choose Small if you have more memory to spare.";
                case "speech-small":return "A middle option for multilingual notes. For more room alongside other apps, try Base.";
                case "speech-medium":return "A larger multilingual option. Try Small if this leaves little free memory, or Turbo for a more compact download.";
                case "speech-turbo":return "A smaller, faster alternative to Whisper Large v3. Both accept an explicit language for dictation.";
                case "speech-large":return "The full Whisper Large v3 model. Try it when you have the memory and can wait for transcription after Stop.";
                case "speech-ultra":case "speech-v3":return "Automatically detects the spoken language. Choose a compatible Whisper model to set the language explicitly.";
                case "speech-sense":return "A compact choice for East Asian languages. Check the language list first, especially for Cantonese.";
                case "speech-qwen06":return "The smaller Qwen3 ASR model. Compare with the 1.7B version if you have room for a larger download.";
                case "speech-qwen17":return "The larger Qwen3 ASR model. Both sizes cover the same languages. The 0.6B file leaves more memory free.";
                case "bonsai4":return "Polish a draft or summarize notes. Choose a dedicated cleanup model for small corrections to everyday dictation.";
                default:return m.IsCleanup?ModelNotes.Use(m):ModelNotes.For(m)+". Check names, numbers and deadlines after editing.";
            }
        }

        private string ModelTask(Model m,bool streaming)
        {
            if(route=="recordings"&&m.key=="speech-multi")return meetingMode?"English meetings with speaker labels":"English microphone dictation";
            if(streaming&&m.key=="speech-multi")return "English conversations, one live transcript";
            return ModelNotes.For(m);
        }
        private string SpeechModes(Model m)=>Catalog.Streams(m.key)?"Standard and Continuous":"Standard";
        private string LanguageSummary(Model m)=>m.IsSpeech?SpeechModels.Coverage(m):
            m.IsCleanup?(m.key=="spokenly"?"7 languages":"English"):"English tested";

        private FrameworkElement Readout(string title,string value,string tone=Ink)
        {
            return Stack(Label(title,12.5,Muted,520,true),Space(5),Label(value,15,tone,620,true));
        }
        // A compact cleaner can share time with a resident speech model
        // by running on the CPU. Compare the actual memory pools and the
        // corresponding measured CPU/GPU timings in all three views.
        private readonly struct ModelFit
        {
            internal readonly bool Cpu,Separate,Known,Over,Clash,Disk;
            internal readonly long Need,Total,Available;
            internal readonly string Unit,Status;
            internal ModelFit(MemoryPlan plan,Model m,Model voice)
            {
                Separate=plan.SeparateCpu(m,voice);
                Cpu=plan.Cpu||Separate;
                Unit=Separate?"RAM":plan.Unit;
                Total=Separate?plan.Pc.Ram:plan.Pool;
                long? room=Separate?(plan.Pc.ModelsPresent?(long?)null:plan.Pc.FreeRam):plan.Budget;
                if(Separate&&plan.Shared&&voice!=null&&room.HasValue)
                    room=Math.Max(0,room.Value-plan.Usage(voice));
                Need=plan.Usage(m);
                Known=Total>0&&room.HasValue;
                Available=Math.Min(Total,room??Total);
                Over=Total>0&&Need>Available;
                Clash=!m.IsSpeech&&plan.Clash(m,voice);
                Disk=plan.SpaceFor(m);
                Status=!Disk?"Low disk space":Total<=0?"Memory unknown":Over?"Over budget":Clash?"Not recommended":
                    !Known?"Within capacity":Available-Need<384*MemoryPlan.MiB?"Tight fit":"Fits";
            }
            internal string Budget=>Total<=0?"Memory availability unknown":MemoryPlan.Size(Available)+" "+Unit+
                (Known?" available":" total");
            internal string Cost=>MemoryPlan.Approx(Need)+" "+Unit;
            internal bool Fits=>Disk&&!Over&&!Clash;
        }
        private ModelFit Cost(MemoryPlan plan,Model m)=>new ModelFit(plan,m,data.Find(speechKey));
        private FrameworkElement FitCard(Model m,MemoryPlan plan)
        {
            var fit=Cost(plan,m);
            long need=fit.Need,total=fit.Total,usable=fit.Available;
            string unit=fit.Unit;
            string device=fit.Cpu?machine.Cpu:machine.Gpu;
            bool over=fit.Over;
            bool known=fit.Known;
            string status=fit.Status;
            string caption=(known?"Available ":"Total ")+unit;
            string reason=over?MemoryPlan.Approx(need-usable)+" over the "+(known?"available memory.":"device capacity."):
                total<=0?"Zarez could not read the memory limit.":!known?
                "This is the device capacity. Available memory depends on what else is running.":
                MemoryPlan.Approx(usable-need)+" left for other apps at the last check.";
            if(fit.Separate&&fit.Fits)reason="Cleanup runs on the CPU while speech stays on the GPU.";
            if(fit.Clash)reason=Crowded(m,data.Find(speechKey));
            if(!fit.Disk)reason="Free "+SizeOf(Shortage(m))+" of disk space before downloading.";
            var usage=Row((Readout("Estimated "+unit,MemoryPlan.Approx(need)), -1),
                (Readout(caption,total>0?MemoryPlan.Size(usable):"Unknown"),-1),
                (Readout(m.Local?"Installed file":"Download",FileSize(m.bytes)),-1));
            var bar=Box(null,over?Warn:Pack.Signal,4);
            double used=Math.Min(1,need/(double)Math.Max(1,usable));
            var track=Box(Row((bar,-used),(Space(1),-Math.Max(.00001,1-used))),Track,4);
            track.Height=6;
            return Box(Stack(Pair(Label(device,14,Ink,610,true),MarginOf(Pill(status,Paper,!fit.Fits?Warn:status=="Tight fit"?Gold:known?Good:Muted),10)),
                Space(14),usage,total<=0?null:MarginOf(track,0,15),Space(10),Reading(reason,true)),Subtle,13,All(16),Edge);
        }

        private FrameworkElement ModelSummary(Model m,bool streamsOnly)
        {
            string task=ModelTask(m,streamsOnly);
            var plan=PlanFor(m.IsSpeech?m.key:speechKey);
            bool session=route=="recordings"&&m.IsSpeech;
            var note=!session?ModelAdvice(m,streamsOnly):meetingMode?
                "Multitalker separates English voices after you finish. The microphone has its own label. Check the names in each section, especially when people talk over each other.":
                m.key=="speech-multi"?"Long dictation produces a single transcript. Choose Meeting to separate speakers in computer audio.":
                m.key=="speech-en"?"English speech from your microphone becomes one editable document when you finish.":
                ModelAdvice(m,false);
            var intro=Stack(Label(task,17,Ink,620,true),Space(6),Reading(note));
            var compat=session?Row((Readout("Audio in RAM",meetingMode&&meetingMic?"Up to 440 MiB":"Up to 220 MiB"),-1),
                (Readout("Languages",LanguageSummary(m)),-1),
                (Readout("Speaker labels",meetingMode?"After recording":"No"),-1)):
                m.IsSpeech?Row((Readout("Dictation",SpeechModes(m)),-1),
                (Readout("Languages",LanguageSummary(m)),-1),
                (Readout("Speaker labels",m.key=="speech-multi"?"After recording":"No"),-1)):null;
            var body=Stack(intro,Space(16),plan==null?null:FitCard(m,plan),
                compat==null?null:MarginOf(compat,1,17));
            if(m.IsSpeech&&SpeechModels.Codes(m).Length>1)
            {
                var languages=Reading(SpeechModels.LanguageList(m));
                languages.Visibility=Visibility.Collapsed;
                Button button=null;
                button=Link("Supported languages",()=>{
                    bool show=languages.Visibility!=Visibility.Visible;
                    languages.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                    AutomationProperties.SetItemStatus(button,show?"Expanded":"Collapsed");
                    if(show)languages.BringIntoView();
                },"chevron-down");
                body.Children.Add(MarginOf(button,-7,9));
                body.Children.Add(languages);
            }
            if(m.IsCleanup)
            {
                body.Children.Add(MarginOf(Reading(ModelNotes.Languages(m),true),0,14));
                body.Children.Add(MarginOf(Box(Stack(Label("Dictated",12.5,Muted,560),Space(4),
                    Reading(Checks.CleanupBefore(m.key)),Space(10),Label("After cleanup",12.5,Muted,560),
                    Reading(Checks.CleanupAfter(m.key))),Subtle,12,All(15)),0,14));
                body.Children.Add(MarginOf(Reading(ModelNotes.Caution(m)),0,12));
            }
            return body;
        }

        private FrameworkElement ModelFile(Model m)
        {
            var hash=Input(m.sha,"SHA-256",true,55,true);
            hash.FontSize=13;hash.FontFamily=new FontFamily("Consolas, Noto Sans, Tahoma");
            var source=Stack(Label("Publisher",12.5,Muted,520),Space(4),Reading(m.repo),
                Section("File"),Reading(m.file),Space(15),Row((Readout("License",m.license),-1),
                (Readout("File size",FileSize(m.bytes)),120)),Section("SHA-256"),Field(hash),
                Space(14),Inline(Act("Copy download link",()=>Send("modelLink",m.key),"copy"),
                    MarginOf(Act("View source",()=>Send("modelSource",m.key),"external-link"),9)));
            if(m.IsCleanup)source.Children.Add(CleanupFacts(m));
            else if(!m.IsSpeech)
            {
                string checks=Checks.Summary(m.key);
                if(!String.IsNullOrEmpty(checks))source.Children.Add(MarginOf(Reading(checks),0,17));
                if(m.Local)source.Children.Add(MarginOf(Link("Test speed on this PC",()=>TestOne(m.key),"play"),0,8));
            }
            return source;
        }

        private FrameworkElement PairSummary(ModelPair pair)
        {
            var m=pair.Voice;var writer=pair.Writer;
            string usage=writer==null?"The original transcript is delivered after you stop.":pair.Separate?
                "Speech runs on the GPU and cleanup uses system memory.":pair.Concurrent?
                "Both models fit at the same time. The writer loads while you speak.":
                "Zarez checks free memory when it loads the models.";
            FrameworkElement Task(Model file)=>Stack(Pair(Label(ModelName(file),15,Ink,620,true),
                Label(file.Local?"Installed":FileSize(file.bytes),13,Muted,540)),Space(4),
                Reading(file.IsCleanup?ModelNotes.Use(file):ModelNotes.For(file)));
            return Stack(Task(m),writer==null?null:MarginOf(Rule(),0,14,0,14),writer==null?null:Task(writer),
                Space(17),Box(Stack(Estimates(pair.Memory,m,writer),Space(9),Reading(usage)),Subtle,12,All(14)),
                Space(13),Reading(pair.Download>0?FileSize(pair.Download)+" to download. Installed files are reused.":"All files are installed.",true));
        }

        private void Details(Model m,bool streamsOnly=false,ModelPair pair=null,string language=null)
        {
            if(sheet=="details")return;
            var old=shade.Child;var oldSheet=sheet;var oldClose=afterClose;var oldMeter=sheetMeter;
            var prior=Keyboard.FocusedElement;
            var oldFocus=beforeSheet;
            if(oldSheet!=null)shade.Child=null;
            void Restore()
            {
                if(oldSheet==null||closing)return;
                sheet=oldSheet;afterClose=oldClose;sheetMeter=oldMeter;
                layout.IsEnabled=false;shade.Visibility=Visibility.Visible;shade.Child=old;
                beforeSheet=oldFocus;
                if(prior is FrameworkElement previous&&previous.IsEnabled)previous.Focus();
                oldMeter?.Invoke();
            }
            bool stream=m.IsSpeech&&(streamsOnly||pref.continuous!=0&&route!="recordings");
            var catalog=m.IsSpeech?data.speech.models:data.lab.models;
            var options=catalog.Where(x=>x.key!=m.key&&x.Offered&&x.IsCleanup==m.IsCleanup&&
                (!stream||Catalog.Streams(x.key))&&(!x.IsSpeech||stream||SpeechModels.Matches(x,language??SpeechLanguage)))
                .OrderBy(x=>x.bytes).ToArray();
            var plan=PlanFor(m.IsSpeech?m.key:speechKey);
            bool compare=pair==null&&options.Length>0&&plan!=null&&!(route=="recordings"&&meetingMode);
            Model chosen=null;
            if(compare)
            {
                var active=m.IsSpeech?(route=="recordings"?RecordingModel.key:data.speech.selected):writerKey;
                var current=options.FirstOrDefault(x=>x.key==active);
                var fits=options.Where(x=>Cost(plan,x).Fits).OrderBy(x=>plan.Usage(x)).ToArray();
                var lighter=fits.LastOrDefault(x=>plan.Usage(x)<plan.Usage(m)&&Cost(plan,x).Status!="Tight fit")??
                    fits.LastOrDefault(x=>plan.Usage(x)<plan.Usage(m));
                var extra=fits.FirstOrDefault(x=>plan.Usage(x)>plan.Usage(m));
                string peer=m.key switch {
                    "speech4" or "speech6"=>"speech8","speech8"=>"speech4",
                    "speech-qwen06"=>"speech-qwen17","speech-qwen17"=>"speech-qwen06",
                    "speech-large"=>"speech-turbo","speech-turbo"=>"speech-large",
                    "speech-tiny"=>"speech-base","speech-base"=>"speech-small",
                    "speech-nano"=>"speech8","speech-110"=>"speech-en",
                    "speech-en"=>stream?"speech-multi":"speech-110",
                    "speech-multi"=>"speech-en","fast"=>"sotto","sotto"=>"fast",
                    _=>null
                };
                var partner=fits.FirstOrDefault(x=>x.key==peer&&(Cost(plan,x).Status!="Tight fit"||lighter==null));
                var family=fits.LastOrDefault(x=>SpeechModels.CohereFull(m)&&SpeechModels.CohereFull(x));
                chosen=partner??family??(current!=null&&Cost(plan,current).Fits?current:null)??extra??lighter??
                    fits.FirstOrDefault()??options.OrderBy(x=>plan.Usage(x)).First();
            }
            var tabs=pair!=null&&pair.Writer!=null?new[]{"Overview","Speech file","Writing file"}:
                compare?new[]{"Overview","Compare","Technical"}:new[]{"Overview","Technical"};
            void Display(int tab,bool pick=false,bool redraw=true)
            {
                var menu=Segment(tabs,tab,i=>Display(i),"model-facts");
                var top=Stack(Pair(menu,MarginOf(Link("Back",Dismiss,"arrow-left"),14)),Space(16));
                FrameworkElement contents;
                if(tab==0)
                {
                    var summary=pair==null?ModelSummary(m,stream):PairSummary(pair);
                    contents=compare?Stack(summary,Space(17),Rule(),Space(11),ComparisonLink(m,chosen,plan,stream,()=>Display(1))):summary;
                }
                else if(compare&&tab==1)
                {
                    if(pick)
                    {
                        var rows=Stack(Pair(Label("Compare with",15,Ink,620),Link("Cancel",()=>Display(1))),Space(8));
                        foreach(var alternative in options)
                        {
                            var cost=Cost(plan,alternative);
                            var line=Pair(Stack(Label(ModelName(alternative),14,Ink,590,true),Space(3),
                                Label(ModelTask(alternative,stream),13,Muted,450,true)),
                                MarginOf(Label(cost.Cost,13,cost.Fits?Muted:Warn,530),10));
                            rows.Children.Add(Touch(line,()=>{chosen=alternative;Display(1);},
                                "Compare with "+ModelName(alternative),alternative==chosen?Tint:Clear,Soft,9,Pad(12,10)));
                        }
                        contents=rows;
                    }
                    else contents=Comparison(m,chosen,plan,stream,()=>Display(1,true));
                }
                else contents=ModelFile(pair!=null&&tab==2?pair.Writer:m);
                Dialog("details",pair==null?ModelName(m):TaskTitle(pair.Writer),contents,696,
                    cleanup:Restore,redraw:redraw,pinned:top);
            }
            Display(0,false,oldSheet!=null);
        }

        private FrameworkElement ComparisonLink(Model model,Model other,MemoryPlan plan,bool stream,Action open)
        {
            var a=Cost(plan,model);var b=Cost(plan,other);
            long delta=b.Need-a.Need;
            string memory=b.Cost;
            if(a.Unit==b.Unit&&Math.Abs(delta)>=MemoryPlan.MiB)
            {
                var bytes=Math.Abs(delta);
                string amount=bytes<MemoryPlan.GiB/5?Math.Ceiling(bytes/(double)MemoryPlan.MiB)+" MiB":MemoryPlan.Approx(bytes);
                memory=amount+(delta>0?" more ":" less ")+a.Unit;
            }
            var choice=Stack(Label("Compare with "+ModelName(other),14,Main,610,true),Space(3),
                Label(ModelTask(other,stream)+"   ·   "+memory,13,Muted,470,true));
            return Touch(Pair(choice,MarginOf(new Glyph("chevron-right",17,Main),10)),open,
                "Compare "+ModelName(model)+" and "+ModelName(other),Clear,Soft,10,Pad(5,6));
        }

        private FrameworkElement Comparison(Model a,Model b,MemoryPlan plan,bool streaming,Action change)
        {
            var table=Stack();
            FrameworkElement Cell(string text,string color=Ink)=>Label(text,13.5,color,500,true);
            void Line(string name,FrameworkElement first,FrameworkElement other)
            {
                if(table.Children.Count>0)table.Children.Add(Rule());
                table.Children.Add(MarginOf(Row((Label(name,13,Muted,520,true),compact?94:116),
                    (MarginOf(first,0,0,12),-1),(other,-1)),3,11,3,11));
            }
            var alter=Touch(Pair(Label(ModelName(b),14.5,Main,620,true),new Glyph("chevron-down",15,Main)),
                change,"Change comparison model",Tint,Soft,8,Pad(10,8));
            Line("Model",Label(ModelName(a),14.5,Ink,620,true),alter);
            Line("Best for",Cell(ModelTask(a,streaming)),Cell(ModelTask(b,streaming)));
            string file(Model m)=>m.Local?"Installed":FileSize(m.bytes);
            Line("Download",Cell(file(a)),Cell(file(b)));
            var left=Cost(plan,a);var right=Cost(plan,b);
            Line("Memory",Cell(left.Cost),Cell(right.Cost));
            FrameworkElement Fit(ModelFit cost)=>Cell(cost.Status,!cost.Fits?Warn:cost.Status=="Tight fit"?Gold:Ink);
            Line("On this PC",Fit(left),Fit(right));
            Line("Languages",Cell(LanguageSummary(a)),Cell(LanguageSummary(b)));
            if(a.IsSpeech&&!streaming&&route!="recordings")Line("Live text",Cell(Catalog.Streams(a.key)?"Yes":"No"),Cell(Catalog.Streams(b.key)?"Yes":"No"));
            if(a.IsCleanup)
            {
                Line("Watch for",Cell(ModelNotes.Caution(a)),Cell(ModelNotes.Caution(b)));
                Line("First edit",Cell(T(Checks.First(a.key,left.Cpu))),Cell(T(Checks.First(b.key,right.Cpu))));
                Line("Warm edit",Cell(T(Checks.Warm(a.key,left.Cpu))),Cell(T(Checks.Warm(b.key,right.Cpu))));
                table.Children.Add(Reading(left.Cpu==right.Cpu?ClockSource(left.Cpu):
                    "Reference devices   ·   "+Reference(left.Cpu)+" / "+Reference(right.Cpu)+"   ·   25 English words under Wine",true));
            }
            string budget=left.Budget+(left.Unit==right.Unit?"":"   ·   "+right.Budget);
            return Stack(MarginOf(Label(budget,13,Muted,540,true),3,2,0,6),table,Space(12),
                Reading(route=="recordings"?"Long dictation also stores up to 220 MiB of microphone audio in RAM. Transcription starts after you finish.":
                    a.IsCleanup?"First edit includes model loading. Warm edit measures a later run with the model already loaded.":
                    "Memory estimates include working space for a short recording. Longer inputs can use more.",true));
        }
    }
}
