using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace VoiceDesktop
{
    public sealed class Model
    {
        public string key, name, repo, file, license, sha;
        public long bytes;
        public int installed;
        public bool IsCleanup => Catalog.IsCleanup(key);
        public bool IsSpeech => key.StartsWith("speech", StringComparison.Ordinal);
        public bool Offered => IsSpeech || Local || bytes<=Catalog.MaxWriterDownload;
        public bool Local => installed != 0;
    }

    // Hardware is queried locally when Setup or Models is open. Keep it out of
    // preferences and never initialize the inference libraries to populate a UI.
    internal sealed class Machine
    {
        public string Cpu="CPU",Gpu="";
        public int Threads=Environment.ProcessorCount;
        public long Ram,FreeRam,Vram;
        public long? Budget;
        public bool Vulkan,Dedicated,Probed;
        public bool ModelsPresent {get;set;}

        [StructLayout(LayoutKind.Sequential)]
        private struct Memory
        {
            public uint Length,Load;
            public long Total,Available,TotalPage,FreePage,Virtual,FreeVirtual,Extended;
        }
        [DllImport("kernel32.dll")] private static extern bool GlobalMemoryStatusEx(ref Memory status);

        internal static Machine SystemInfo()
        {
            var info=new Machine();
            try
            {
                var name=Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0",
                    "ProcessorNameString",null) as string;
                if(!String.IsNullOrWhiteSpace(name))
                    info.Cpu=String.Join(" ",name.Replace("(R)","").Replace("(TM)","").Replace("(tm)","")
                        .Replace(" CPU @ "," @ ").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException||e is System.Security.SecurityException){}
            var memory=new Memory{Length=(uint)Marshal.SizeOf(typeof(Memory))};
            if(GlobalMemoryStatusEx(ref memory)){info.Ram=memory.Total;info.FreeRam=memory.Available;}
            return info;
        }
        internal void ReadAdapter(string line)
        {
            var fields=line.TrimEnd('\r','\n').Split('\t');
            if(fields.Length!=7 || fields[0]!="Z1" ||
                !Int64.TryParse(fields[3],NumberStyles.None,CultureInfo.InvariantCulture,out long total) ||
                !Int64.TryParse(fields[4],NumberStyles.None,CultureInfo.InvariantCulture,out long available) ||
                total>1024L*1024*1024*1024 || available>total ||
                !new[]{fields[1],fields[2],fields[5]}.All(s=>s=="0"||s=="1"))return;
            Probed=true;
            Gpu=fields[6].Trim();
            Vulkan=fields[1]=="1"&&Gpu.Length>0;
            Dedicated=fields[2]=="1";
            Vram=total;
            Budget=fields[5]=="1"?(long?)available:null;
        }
        internal static Task<Machine> Detect()
        {
            return Task.Run(()=>{
                var result=SystemInfo();
                try
                {
                    string folder=AppDomain.CurrentDomain.BaseDirectory;
                    var start=new ProcessStartInfo(Path.Combine(folder,"Hardware.exe")){
                        UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=folder,
                        RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8};
                    using(var child=Process.Start(start))
                    {
                        // A driver that hangs or crashes cannot block Setup or the recorder.
                        var reply=child.StandardOutput.ReadToEndAsync();
                        if(!child.WaitForExit(5500)){child.Kill();return result;}
                        if(child.ExitCode==0 && reply.Wait(350))
                            foreach(string line in reply.Result.Split('\n'))
                                if(line.StartsWith("Z1\t",StringComparison.Ordinal))result.ReadAdapter(line);
                    }
                }
                catch(Exception e) when(e is IOException||e is Win32Exception||e is InvalidOperationException||
                    e is UnauthorizedAccessException||e is AggregateException||e is System.Security.SecurityException){}
                return result;
            });
        }
    }

    // Sizes are byte counts throughout. Disk uses decimal GB, memory uses GiB.
    // These are planning allowances for typical short dictations, not a cap.
    // On the 4 GiB test GPU, Q8 speech peaked at 2,335–2,550 MiB.
    // Writers can split layers across system and graphics memory. Plan for
    // all weights on the target device plus a short context and scratch space.
    internal sealed class MemoryPlan
    {
        internal const long MiB=1L<<20,GiB=1L<<30;
        internal readonly Machine Pc;
        internal readonly bool Cpu;
        internal readonly long Pool;
        internal readonly long? Budget;
        internal readonly long? WorkerLimit,CleanupRamLimit;
        private readonly long? freeDisk;
        private readonly long reserve;
        internal bool Shared=>!Cpu&&!Pc.Dedicated;
        internal string Unit=>Cpu?"RAM":Shared?"Shared memory":"VRAM";
        internal MemoryPlan(Machine pc,bool cpu,long? disk,long margin,long? workerLimit=null,long? cleanupRamLimit=null,bool loaded=false)
        {
            Pc=pc;
            Cpu=cpu||!pc.Vulkan||pc.Vram<=0;
            Pool=Cpu?pc.Ram:pc.Vram;
            WorkerLimit=workerLimit;CleanupRamLimit=cleanupRamLimit;
            // The driver's free budget already excludes loaded weights. Do
            // not deduct them a second time when estimating a full launch.
            if(!pc.ModelsPresent && !loaded && !workerLimit.HasValue)
            {
                Budget=Cpu?(pc.Ram>0?(long?)pc.FreeRam:null):pc.Budget;
                if(Shared && pc.Ram>0)Budget=Math.Min(Budget??Pool,pc.FreeRam);
            }
            freeDisk=disk;reserve=margin;
        }
        internal static string Size(long n)=>(n/(double)GiB).ToString("0.#",CultureInfo.CurrentCulture)+" GiB";
        internal static string Approx(long n)=>"≈ "+(n/(double)GiB).ToString("0.0",CultureInfo.CurrentCulture)+" GiB";
        internal long Usage(Model m)
        {
            long extra=m.IsSpeech?Catalog.ScratchMiB(m.key,Cpu):m.bytes>4*GiB?896:m.bytes>GiB?544:352;
            return m.bytes+extra*MiB;
        }
        internal long Available=>Math.Min(Pool,Budget??Pool);
        internal bool Fits(Model m)=>Pool==0 || Usage(m)<=Available;
        internal bool CanStayLoaded(Model writer,Model speech=null)=>Room(writer,speech,Budget);
        // Dictation keeps the speech model resident. If availability is
        // unknown, only warn about models that exceed the whole device.
        internal bool Clash(Model writer,Model speech)=>writer!=null&&speech!=null&&Pool>0&&
            !SeparateCpu(writer,speech)&&!Room(writer,speech,Budget??Pool);
        // A limit measured during a game is not a permanent property of the
        // computer. Use capacity only to explain the warning, never to grant a load.
        internal bool Possible(Model writer,Model speech)=>Pool<=0 || Room(writer,speech,Pool,false) ||
            (!Cpu && writer.IsCleanup && Pc.Ram>=Catalog.CompactRamFloor &&
            writer.bytes<=Catalog.CompactLimit && writer.bytes+Catalog.SeparateRamExtra<=Pc.Ram);
        private bool Room(Model writer,Model speech,long? free,bool live=true)
        {
            long available=Math.Min(Pool,free??Pool);
            if(live && WorkerLimit.HasValue)return writer.bytes<=WorkerLimit.Value &&
                (writer.IsCleanup||WorkerLimit.Value>Catalog.CompactLimit);
            // Mirror the worker's pre-load budget. Unknown availability never
            // qualifies a small PC to keep both models.
            if(!Cpu&&Pool>=Catalog.MinimumTotal&&available>=Catalog.MinimumBudget)
                return writer.bytes+SpeechSurcharge(speech)<=Catalog.ReferenceWriter+
                    Math.Min(Pool-Catalog.MinimumTotal,available-Catalog.MinimumBudget);
            if(!free.HasValue||Pool<(Cpu?Catalog.CompactRamFloor:Catalog.CompactGpuFloor))return false;
            var extra=speech==null?0:Math.Max(0,Catalog.ScratchMiB(speech.key,Cpu)-Catalog.ScratchMiB("speech8",Cpu))*MiB;
            var fixedBytes=(speech?.bytes??Catalog.All.First(m=>m.key=="speech8").bytes)+extra+(Cpu?Catalog.CompactRamExtra:Catalog.CompactGpuExtra);
            long left=available-fixedBytes,more=Cpu?Catalog.GeneralRamExtra:Catalog.GeneralGpuExtra;
            if(left>Catalog.CompactLimit+more)return writer.bytes<=left-more;
            return writer.IsCleanup && writer.bytes<=Math.Min(Catalog.CompactLimit,left);
        }
        // Only dedicated cleanup may use the CPU while speech stays on
        // the GPU. The live limit is sampled after speech weights load.
        internal bool SeparateCpu(Model writer,Model speech)
        {
            if(Cpu||!writer.IsCleanup||CanStayLoaded(writer,speech))return false;
            if(CleanupRamLimit.HasValue)return writer.bytes<=CleanupRamLimit.Value;
            var available=Pc.FreeRam-(Shared&&speech!=null?Usage(speech):0);
            return Pc.Ram>=Catalog.CompactRamFloor && available<=Pc.Ram &&
                writer.bytes<=Catalog.CompactLimit && writer.bytes+Catalog.SeparateRamExtra<=available;
        }
        internal string WriterUnit(Model writer,Model speech)=>SeparateCpu(writer,speech)?"RAM":Shared?"shared":Unit;
        internal long WithWriter(Model speech,Model writer)=>writer==null||SeparateCpu(writer,speech)?Usage(speech):
            Usage(speech)+Usage(writer);
        internal bool Limited(Model speech,Model writer)=>Pool>0 && (WithWriter(speech,writer)>Available||Clash(writer,speech));
        internal static long Download(Model m)=>m==null||m.Local?0:m.bytes;
        internal bool SpaceFor(Model main,Model extra=null)=>!freeDisk.HasValue||
            (Download(main)==0 && (extra==null||Download(extra)==0))||
            Download(main)+(extra==null?0:Download(extra))+reserve<=freeDisk.Value;
        internal bool DiskConstrained(IEnumerable<Model> speech,IEnumerable<Model> writers)
        {
            if(!freeDisk.HasValue)return false;
            var full=new MemoryPlan(Pc,Cpu,null,reserve,WorkerLimit,CleanupRamLimit);
            var voice=full.Speech(speech,writers);
            return !SpaceFor(voice,full.Writer(writers,voice));
        }

        private Model Select(IEnumerable<Model> all,IEnumerable<string> preferred,Model other=null)
        {
            var choices=all.ToArray();
            var ordered=preferred.Select(k=>choices.FirstOrDefault(m=>m.key==k)).Where(m=>m!=null).ToArray();
            var safe=ordered.Where(m=>SpaceFor(m,other)).ToArray();
            return safe.FirstOrDefault(m=>Fits(m)&&!Clash(m,other))??safe.FirstOrDefault(m=>Fits(m))??safe.LastOrDefault()??ordered.LastOrDefault()??
                choices.OrderBy(m=>m.bytes).First();
        }
        private long SpeechSurcharge(Model m)=>m==null?0:Math.Max(0,Usage(m)-Usage(Catalog.All.First(x=>x.key=="speech8")));
        internal Model Speech(IEnumerable<Model> models,IEnumerable<Model> writers=null,string language="en")
        {
            var all=models.ToArray();
            var eligible=all.Where(m=>SpeechModels.Matches(m,language)).ToArray();
            if(eligible.Length==0)eligible=all;
            var order=new List<string>();
            bool english=language=="en"||language=="all";
            bool modest=(Cpu||Shared)&&(Pc.Threads<6||Available<4*GiB)||Available<1400*MiB;
            bool roomy=!Cpu&&!Shared&&Available>=6*GiB;
            if(language!="auto")order.Add(Catalog.DefaultSpeech);
            if(english)order.Add(modest?"speech-110":"speech-en");
            if(language=="zh"||language=="ja"||language=="yue"||language=="ko")order.Add("speech-sense");
            // Prefer an explicit Croatian hint on GPUs with sufficient space.
            if(language=="hr"&&!Cpu&&!Shared&&Available>=3*GiB)order.Add("speech-large");
            if(language=="hr"&&!modest)order.Add("speech-turbo");
            if(!english&&!modest&&language!="auto")order.Add("speech-ultra");
            if(!english&&roomy)order.Add("speech-qwen17");
            if(!english&&!modest)order.Add("speech-turbo");
            order.AddRange(new[]{"speech-nano","speech-ultra","speech-small","speech-110","speech-base","speech-tiny"});
            var ranked=order.Distinct().Select(k=>eligible.FirstOrDefault(m=>m.key==k)).Where(m=>m!=null)
                .Concat(eligible.OrderBy(m=>m.bytes)).Distinct().ToArray();
            // Only reserve room for an explicitly requested second file.
            var extra=writers?.Where(m=>!m.IsSpeech&&m.Offered).OrderBy(m=>MemoryPlan.Download(m)).FirstOrDefault();
            var safe=ranked.Where(m=>SpaceFor(m,extra)).ToArray();
            if(safe.Length==0)safe=ranked.Where(m=>SpaceFor(m)).ToArray();
            long headroom=(Cpu||Shared?384:96)*MiB;
            return safe.FirstOrDefault(m=>Pool==0||Usage(m)+headroom<=Available) ??
                safe.OrderBy(m=>m.bytes).FirstOrDefault() ?? eligible.OrderBy(m=>m.bytes).First();
        }
        internal Model Writer(IEnumerable<Model> models,Model speech,bool multilingual=false)
        {
            var order=new List<string>();
            // Cleanup is a separate task. Keep the two general writing modes
            // available to people who want a custom rewrite or a summary.
            if(models.Any(m=>m.IsCleanup))
            {
                var cleaners=models.Where(m=>m.IsCleanup).ToArray();
                // Prefer the small English model unless the user needs other
                // languages, the CPU is constrained, or only Sotto can stay loaded.
                if(multilingual)order.Add("spokenly");
                if((Cpu||Shared)&&(Pc.Threads<6||Available<4*GiB) || !Cpu&&Available<2*GiB)order.Add("sotto");
                order.AddRange(new[]{Catalog.DefaultCleanup,"sotto","spokenly","whispy"});
                var ranked=order.Distinct().Select(k=>cleaners.FirstOrDefault(m=>m.key==k)).Where(m=>m!=null).ToArray();
                var fitting=ranked.Where(m=>SpaceFor(m,speech)&&(Fits(m)||SeparateCpu(m,speech))).ToArray();
                if(multilingual&&fitting.Any(m=>m.key=="spokenly"))return fitting.First(m=>m.key=="spokenly");
                return fitting.FirstOrDefault(m=>CanStayLoaded(m,speech))??fitting.FirstOrDefault()??
                    cleaners.OrderBy(m=>m.bytes).First();
            }
            var choices=models.Where(m=>m.bytes<=Catalog.MaxWriterDownload).ToArray();
            if(choices.Length==0)return models.FirstOrDefault(m=>m.Local);
            order.AddRange(new[]{Catalog.DefaultWriter,"bonsai2","mini2","qwen2","qwen08"});
            return Select(choices,order,speech);
        }
    }
}
