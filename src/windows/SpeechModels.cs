using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VoiceDesktop
{
    // The native catalog supplies supported languages for both the model
    // filter and the language hint passed to the speech worker.
    internal static class SpeechModels
    {
        private static readonly Dictionary<string,string[]> codes=new Dictionary<string,string[]>();
        private static readonly Dictionary<string,string> names=new Dictionary<string,string>{
            {"auto","Multilingual"},{"all","All languages"},{"en","English"},{"zh","Chinese"},{"yue","Cantonese"},
            {"jw","Javanese"},{"haw","Hawaiian"},{"fil","Filipino"},{"tl","Tagalog"},{"no","Norwegian"},
            {"nn","Norwegian Nynorsk"},{"hr","Croatian"},{"sa","Sanskrit"},{"oc","Occitan"},{"br","Breton"},
            {"ln","Lingala"},{"bo","Tibetan"},{"ba","Bashkir"},{"fo","Faroese"},{"lo","Lao"},{"my","Burmese"},
            {"el","Greek"},{"pa","Punjabi"},{"fa","Persian"},{"ps","Pashto"},{"mi","Māori"},{"yi","Yiddish"}
        };
        internal static string[] Codes(Model m)
        {
            if(!codes.TryGetValue(m.key,out var value))codes[m.key]=value=Catalog.Languages(m.key).Split(' ');
            return value;
        }
        internal static bool CohereFull(Model m)=>m.key=="speech8"||m.key=="speech6"||m.key=="speech4";
        internal static bool HasStyle(Model m)=>m!=null&&(CohereFull(m)||m.key=="speech-nano");
        internal static bool HasSpeakers(Model m)=>m?.key=="speech-multi";
        internal static bool ImplicitLanguage(Model m)=>m!=null&&(Codes(m).Length==1||m.key=="speech-v3"||m.key=="speech-ultra"||m.key=="speech-realtime");
        internal static string Language(string code)
        {
            if(names.TryGetValue(code,out var name))return name;
            try{name=CultureInfo.GetCultureInfo(code).EnglishName;}
            catch(CultureNotFoundException){name=code.ToUpperInvariant();}
            return names[code]=name;
        }
        internal static string Coverage(Model m)=>Codes(m).Length==1?"English":Codes(m).Length+" languages";
        internal static string LanguageList(Model m)=>String.Join(", ",Codes(m).Select(Language).OrderBy(x=>x));
        internal static bool Matches(Model m,string code)=>code=="all"||(code=="auto"?Codes(m).Length>1:Codes(m).Contains(code));
        internal static string Detail(Model m)=>m.key=="speech-multi"?
            "Streams English as one transcript. Standard adds speaker labels after you stop. Labels can be inaccurate.":
            m.key=="speech-en"?"Live English dictation in Continuous. Standard transcribes after you stop.":
            m.key=="speech-realtime"?"Detects 13 spoken languages. A fast dedicated GPU is recommended. May fall behind on CPU or integrated graphics.":
            m.key=="speech-vox"?"Large multilingual model. A dedicated GPU with enough free memory is recommended.":
            HasStyle(m)?"Switch between clean and verbatim transcription in Text.":
            ImplicitLanguage(m)&&Codes(m).Length>1?"Detects the spoken language automatically.":ModelNotes.For(m);
    }
}
