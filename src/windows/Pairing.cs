using System;
using System.Collections.Generic;
using System.Linq;

namespace VoiceDesktop
{
    // A recommendation describes one complete change. Neither selecting a
    // tab nor computing an estimate changes the saved model or output mode.
    internal sealed class ModelPair
    {
        internal readonly Model Voice,Writer;
        internal readonly MemoryPlan Memory;
        internal ModelPair(Model voice,Model writer,MemoryPlan memory)
        { Voice=voice;Writer=writer;Memory=memory; }
        internal long Download=>MemoryPlan.Download(Voice)+MemoryPlan.Download(Writer);
        internal bool Separate=>Writer!=null && Memory.SeparateCpu(Writer,Voice);
        internal bool Fits=>Memory.SpaceFor(Voice,Writer) && !Memory.Limited(Voice,Writer);
        internal bool Concurrent=>Writer==null||Separate||Memory.CanStayLoaded(Writer,Voice);
        internal long Peak=>Memory.WithWriter(Voice,Writer);
        internal string Estimate=>MemoryPlan.Approx(Peak)+" "+Memory.Unit+
            (Separate?" + "+MemoryPlan.Size(Memory.Usage(Writer))+" RAM":"");
        internal string Detail=>Separate?"Speech on GPU, cleanup on CPU":
            !Concurrent?"Memory is checked when loading":Writer==null?"Speech only":"Speech and writing can stay loaded";
    }

    internal static class Pairing
    {
        internal static bool Multilingual(string code)=>new[]{"auto","de","es","fr","zh","ru","ja"}.Contains(code);
        internal static bool Eligible(Model voice,string language)=>
            voice?.IsSpeech==true && SpeechModels.Matches(voice,language);

        // Keep the hardware planner as the single source of budget, headroom
        // and disk checks. The live worker limit applies only to that model.
        internal static IEnumerable<ModelPair> Suggest(State state,Func<string,MemoryPlan> memory,string language,
            Model fixedVoice=null)
        {
            if(state.settings.continuous!=0)yield break;
            var plan=memory(null);
            var pool=(fixedVoice==null?state.speech.models:new[]{fixedVoice})
                .Where(m=>Eligible(m,language)).ToArray();
            if(pool.Length==0)yield break;
            var active=state.Find(state.speech.selected);
            bool fastGpu=!plan.Cpu&&!plan.Shared&&plan.Available>=6*MemoryPlan.GiB;
            bool small=(plan.Cpu||plan.Shared)&&(plan.Pc.Threads<6||plan.Available<4*MemoryPlan.GiB)
                || plan.Available<1400*MemoryPlan.MiB;

            ModelPair Pick(Model writer)
            {
                var candidates=pool.Select(m=>new ModelPair(m,writer,memory(m.key)))
                    .Where(p=>p.Fits).ToList();
                if(fixedVoice==null)
                {
                    candidates.RemoveAll(p=>
                        (p.Voice.key=="speech-multi" && p.Voice!=active) ||
                        (p.Voice.key=="speech-realtime" && p.Voice!=active && !fastGpu));
                }
                if(candidates.Count==0)return null;
                if(fixedVoice!=null)return candidates[0];
                if(writer==null&&candidates.Any(p=>p.Voice==active))return candidates.First(p=>p.Voice==active);

                var preferred=plan.Speech(candidates.Select(p=>p.Voice),
                    writer==null?null:new[]{writer},language);
                var order=new List<string>();
                if(language=="en")
                {
                    order.Add(Catalog.DefaultSpeech);
                    order.AddRange(small?new[]{"speech-110","speech-en"}:new[]{"speech-en","speech-110"});
                }
                order.Add(preferred.key);
                int Rank(Model m){int i=order.IndexOf(m.key);return i<0?order.Count:i;}
                // Reuse a matching installation where possible. A smaller
                // download is useful only after the pair can actually run.
                return candidates.OrderByDescending(p=>p.Concurrent)
                    .ThenByDescending(p=>p.Voice.Local&&order.Contains(p.Voice.key))
                    .ThenBy(p=>Rank(p.Voice)).ThenBy(p=>p.Download).First();
            }
            var basic=Pick(null);
            if(basic!=null)yield return basic;
            string[] keys=language=="en"?new[]{Catalog.DefaultWriter,"fast","sotto"}:
                Multilingual(language)?new[]{"spokenly"}:Array.Empty<string>();
            foreach(string key in keys)
            {
                var writer=state.Find(key);
                if(writer==null || !writer.Offered || writer.bytes>Catalog.MaxWriterDownload)continue;
                var match=Pick(writer);
                if(match!=null)yield return match;
            }
        }
    }
}
