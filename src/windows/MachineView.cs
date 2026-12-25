using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace VoiceDesktop
{
    internal abstract partial class Surface
    {
        protected static string FileSize(long bytes)=>bytes>=1000000000?
            (bytes/1e9).ToString("0.00",Inv)+" GB":Math.Round(bytes/1e6)+" MB";
        protected static string ModelName(Model m)
        {
            switch(m.key)
            {
                case "speech8":return "Cohere Transcribe 2 · Q8";
                case "speech6":return "Cohere Transcribe 2 · Q6";
                case "speech4":return "Cohere Transcribe 2 · Q4";
                case "fast":return "ScribeKey Fast";
                case "boltq3":return "Bolt E2B · Q3";
                case "boltq2":return "Bolt E2B · Q2";
                case "boltq40":return "Bolt E2B · Q4_0";
                case "bolt2":return "Bolt E2B · Q4_K_M";
                case "bolt":return "Bolt E4B · Q4";
                case "bonsai4":return "Bonsai 2 · 4B";
                case "bonsai2":return "Bonsai 2 · 2B";
                default:return m.name;
            }
        }
        protected static FrameworkElement HardwareLines(MemoryPlan plan,string installed=null,string free=null,string storageHint=null)
        {
            var pc=plan.Pc;
            FrameworkElement Part(string tag,string name,string capacity,string hint)
            {
                var glyph=new Glyph(tag=="GPU"?"gpu":tag=="CPU"?"cpu":"hard-drive",17,Muted,1.75);
                glyph.HorizontalAlignment=HorizontalAlignment.Left;
                var chevron=new Glyph("chevron-down",14,Muted);
                var line=Row((glyph,24),(Label(tag,11.5,Muted,600),40),(Label(name,13.5,Ink,550,true),-1),
                    (MarginOf(Label(capacity,12.5,Muted,500),9),0),(MarginOf(chevron,9),0));
                line.MinHeight=31;
                var detail=Label(hint,13.5,Ink,450,true);
                detail.LineHeight=21;
                var panel=MarginOf(Box(detail,Subtle,9,Pad(14,10)),0,3,0,9);
                panel.Visibility=Visibility.Collapsed;
                Button row=null;
                row=Touch(line,()=>{
                    bool show=panel.Visibility==Visibility.Collapsed;
                    panel.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                    chevron.RenderTransformOrigin=new Point(.5,.5);
                    chevron.RenderTransform=new RotateTransform(show?180:0);
                    AutomationProperties.SetItemStatus(row,show?"Expanded":"Collapsed");
                    if(show)ShowIn(panel,3);
                },tag+" details",Clear,Soft,8,Pad(5,1));
                return Stack(Describe(row,hint),panel);
            }
            string gpu=pc.Gpu.Length>0?pc.Gpu:pc.Probed?"No compatible GPU":"GPU detection unavailable";
            string gpuSize=!pc.Vulkan&&pc.Gpu.Length>0?"No Vulkan":pc.Vulkan&&!pc.Dedicated?"Shared":
                pc.Vram>0?MemoryPlan.Size(pc.Vram)+" VRAM":"";
            string reason=!pc.Vulkan?"No compatible Vulkan device was confirmed. Estimates use the CPU.":
                plan.Cpu?"CPU mode is active.":plan.Shared?"The GPU shares system memory.":
                "Speech uses dedicated GPU memory.";
            string budget=pc.Budget.HasValue?"\nAvailable at last check   "+MemoryPlan.Size(pc.Budget.Value):"";
            return Stack(Part("GPU",gpu,gpuSize,reason+budget),
                Part("CPU",pc.Cpu,pc.Ram>0?MemoryPlan.Size(pc.Ram)+" RAM":"",
                    pc.Threads+" logical processors"+
                    (pc.FreeRam>0?"\nAvailable RAM at last check   "+MemoryPlan.Size(pc.FreeRam):"")),
                installed==null?null:Part("Disk",installed,free,storageHint));
        }

        protected static string Crowded(MemoryPlan plan,Model writer,Model voice)=>plan.Possible(writer,voice)?
            "Low free memory for "+ModelName(writer)+" right now. Zarez will check again automatically.":
            ModelName(writer)+" needs more memory alongside "+ModelName(voice)+". Choose a smaller model.";
        // The two bars share one physical scale. Both models stay loaded.
        protected static FrameworkElement Estimates(MemoryPlan plan,Model voice,Model writer,bool animate=false)
        {
            long speech=plan.Usage(voice),writing=writer==null?0:plan.Usage(writer),both=plan.WithWriter(voice,writer);
            bool separate=writer!=null&&plan.SeparateCpu(writer,voice);
            bool together=writer!=null&&!separate,clash=plan.Clash(writer,voice);
            bool limited=plan.Limited(voice,writer);
            bool uncertain=plan.Pool<=0 || !plan.Cpu && !plan.Budget.HasValue && !plan.WorkerLimit.HasValue && !plan.Pc.ModelsPresent;
            string state=limited?MemoryPlan.Size(plan.Available)+(plan.Budget.HasValue?" available":" total"):uncertain?"Budget unknown":"";
            string policy=separate?"Cleanup uses the CPU so the speech model can stay on the GPU.":
                "";
            if(plan.Shared)policy+=" The GPU shares system RAM.";
            if(uncertain)policy+=" Free memory is unknown. Zarez checks again when loading.";
            else if(plan.Pc.ModelsPresent)policy+=" The scale uses total capacity while a model is loaded.";
            if(limited)policy=(clash?Crowded(plan,writer,voice):"Close other apps or choose a smaller model.")+"\n"+policy;
            policy=policy.Trim();
            string figures=writer==null?"Speech   "+MemoryPlan.Approx(speech):
                separate?"Speech on GPU   "+MemoryPlan.Approx(speech)+"\nCleanup on CPU   "+MemoryPlan.Approx(writing):
                "Speech   "+MemoryPlan.Approx(speech)+"\nWriting   "+MemoryPlan.Approx(writing)+
                "\nTogether   "+MemoryPlan.Approx(speech+writing);
            string note="Includes working space for a short recording. Longer inputs may use more.";
            string detail=(policy==""?"":policy+"\n\n")+figures+"\n\n"+note;
            FrameworkElement Amount(string title,long bytes)
                =>Stack(Label(title,12,Muted,500),Space(3),Label(MemoryPlan.Approx(bytes),15,Ink,620));
            FrameworkElement amounts=writer==null?Amount("Speech",speech):
                separate?Row((Amount("Speech · GPU",speech),-1),(Amount("Cleanup · RAM",writing),-1)):
                Row((Amount("Speech",speech),-1),(Amount("Writing",writing),-1),
                (Amount("Together",speech+writing),-1));
            var panel=Box(Stack(amounts,Space(10),policy==""?null:MarginOf(Note(policy),0,0,0,3),Note(note)),Soft,10,Pad(15,13));
            panel.Visibility=Visibility.Collapsed;
            var label=separate?"Estimated peak memory":"Estimated peak "+(plan.Shared?"shared memory":plan.Unit);
            Button header=null;
            header=Touch(Inline(Label(label,13.5,Ink,610),MarginOf(new Glyph("info",15,Muted),7)),
                ()=>{
                    bool opening=panel.Visibility!=Visibility.Visible;
                    panel.Visibility=opening?Visibility.Visible:Visibility.Collapsed;
                    AutomationProperties.SetItemStatus(header,opening?"Expanded":"Collapsed");
                    ToolTipService.SetIsEnabled(header,!opening);
                    if(opening)
                    {
                        ShowIn(panel,3);
                        panel.Dispatcher.BeginInvoke(new Action(()=>panel.BringIntoView()));
                    }
                },"Memory estimate details",Clear,Soft,6,Pad(5,4));
            AutomationProperties.SetItemStatus(header,"Collapsed");
            header.HorizontalAlignment=HorizontalAlignment.Left;
            Help(header,"Show the memory calculation");
            AutomationProperties.SetHelpText(header,detail);
            var headline=Pair(MarginOf(header,-5),
                state==""?null:Describe(Inline(limited?MarginOf(new Glyph("alert",15,Warn),0,0,6):null,
                    Label(state,12.5,limited?Warn:Muted,550)),detail));
            var scale=plan.Pool<=0?Math.Max(both,speech):plan.Pool;
            FrameworkElement Line(string title,long bytes,bool combined)
            {
                var capacity=combined&&separate?plan.Pc.Ram:scale;
                double fraction=Math.Max(0,Math.Min(1,bytes/(double)Math.Max(capacity,1)));
                bool over=!(combined&&separate)&&plan.Pool>0&&bytes>plan.Available;
                bool split=combined&&together&&!over;
                string tone=over?Warn:combined&&(separate||together||writing>speech)?Graphite:Pack.Signal;
                var fill=Box(null,tone,4);
                var lead=split?MarginOf(Box(null,Pack.Signal,4),0,0,2):null;
                var train=Row((lead,-speech/(double)Math.Max(1,bytes)),(fill,-Math.Max(.001,(bytes-(split?speech:0))/(double)Math.Max(1,bytes))));
                var track=Box(Row((train,-Math.Max(.0001,fraction)),(Space(1),-Math.Max(.0001,1-fraction))),Track,4);
                track.Height=7;
                track.VerticalAlignment=VerticalAlignment.Center;
                if(animate && SystemParameters.ClientAreaAnimation)
                {
                    // Transform the fill only. No layout passes or ongoing timer.
                    var grow=new ScaleTransform();
                    train.RenderTransform=grow;
                    train.Loaded+=(sender,args)=>grow.BeginAnimation(ScaleTransform.ScaleXProperty,
                        new DoubleAnimation(0,1,TimeSpan.FromMilliseconds(combined?245:190)){
                            EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
                }
                var amount=Label((bytes/(double)MemoryPlan.GiB).ToString("0.0",System.Globalization.CultureInfo.CurrentCulture)+" GiB",13,over?Warn:Ink,600);
                amount.HorizontalAlignment=HorizontalAlignment.Right;
                var row=Row((Label(title,12.5,Muted,500),117),(track,-1),(amount,76));
                row.Height=28;
                row.Background=B(Clear);
                return Describe(row,detail);
            }
            var warning=clash?Row((MarginOf(new Glyph("alert",16,Warn),0,1,8),0),
                (Label(Crowded(plan,writer,voice),13,Warn,540,true),-1)):null;
            return Stack(headline,warning==null?null:MarginOf(warning,0,3,0,5),Space(4),Line(separate?"Speech · GPU":"Speech",speech,false),
                writer==null?null:separate?Line("Cleanup · RAM",writing,true):Line(writer.IsCleanup?"Speech + cleanup":"Speech + writing",both,true),
                MarginOf(panel,0,10));
        }
        protected static FrameworkElement Scanning()
        {
            var progress=new ProgressBar{IsIndeterminate=SystemParameters.ClientAreaAnimation,
                Height=3,Width=110,Foreground=B(Main),Background=B(Soft),BorderThickness=All(0)};
            return Center(Stack(Center(Label("Checking this PC…",13.5,Muted,500)),Space(12),progress));
        }
    }
}
