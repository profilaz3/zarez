using System;
using System.Collections.Generic;

namespace VoiceDesktop
{
    // Keep these short enough for the compact picker. The task descriptions
    // use separate cleanup and general writing examples. The samples do not
    // establish universal rankings or a speed guarantee on another machine.
    internal static class ModelNotes
    {
        private static readonly Dictionary<string,string> notes = new Dictionary<string,string> {
            {"speech8","Clean or verbatim at full Q8 precision"},
            {"speech6","Balanced size for clean or verbatim text"},
            {"speech4","Clean or verbatim on smaller GPUs"},
            {"speech-en","Everyday English dictation"},
            {"speech-110","Short English notes on slower CPUs"},
            {"speech-nano","Clean or verbatim in a small file"},
            {"speech-ultra","Dictation in 25 European languages"},
            {"speech-v3","European speech with auto-detection"},
            {"speech-multi","Speaker labels in Standard mode"},
            {"speech-sense","Chinese, Japanese, Korean and English"},
            {"speech-qwen06","Multilingual notes on modest hardware"},
            {"speech-qwen17","Detailed multilingual dictation"},
            {"speech-tiny","Smallest download for quick drafts"},
            {"speech-base","Short messages on a laptop"},
            {"speech-small","Everyday notes across languages"},
            {"speech-medium","Longer notes across 99 languages"},
            {"speech-turbo","Fast decoding across 100 languages"},
            {"speech-large","Full Whisper model for a GPU"},
            {"speech-realtime","Live multilingual dictation on fast GPUs"},
            {"speech-vox","Long-form speech on larger GPUs"},
            {"fast","Fixes restarts and makes numbered lists"},
            {"sotto","Trims fillers and repeats in short notes"},
            {"spokenly","For questions and conversational replies"},
            {"whispy","Formats spoken punctuation and times"},
            {"bolt","Detailed rewrites and meeting summaries"},
            {"boltq3","Turns rough notes into messages"},
            {"boltq2","Short emails with less memory"},
            {"boltq40","4-bit edits for simple requests"},
            {"bolt2","Polishes longer requests in 4-bit"},
            {"bonsai4","Rewrite drafts and summarize notes"},
            {"bonsai2","Small file, check corrections"},
            {"qwen4","Email drafts and action lists"},
            {"qwen9","Rewrites with precise instructions"},
            {"qwen2","Simple edits to a short draft"},
            {"qwen08","Small general writer, needs review"},
            {"gemma2","Polishes conversational drafts"},
            {"gemma4","Edits with custom formatting"},
            {"gemma12","Summaries with custom formatting"},
            {"granite3","Punctuation in short paragraphs"},
            {"liquid","Small model for brief edits"},
            {"ministral3","Simple rewrites and short prompts"},
            {"pocket","Quick edits to short messages"},
            {"aion","Basic drafts that need review"},
            {"nanbeige","Summaries of spoken notes"},
            {"mini2","Short edits with custom prompts"}
        };
        internal static string For(Model m)=>notes.TryGetValue(m.key,out var value)?value:
            m.IsSpeech?"Speech transcription":"Editing and summaries";
        internal static string Languages(Model m)=>m.key=="spokenly"?
            "English, German, Spanish, French, Chinese, Russian, Japanese":"English";
        internal static string Tag(Model m)
        {
            switch(m.key)
            {
                case "fast":return "Everyday";
                case "sotto":return "Smallest";
                case "spokenly":return "7 languages";
                case "whispy":return "Numbers";
                default:return "";
            }
        }
        internal static string Use(Model m)
        {
            switch(m.key)
            {
                case "fast":return "Try this for everyday English dictation, self-corrections and spoken lists.";
                case "sotto":return "For quick notes on a tight memory budget. Best with short sentences.";
                case "spokenly":return "For multilingual dictation. Kept questions and repeated emphasis in our samples.";
                case "whispy":return "For messages with dictated commas, periods, times or numbers.";
                default:return For(m);
            }
        }
        internal static string Caution(Model m)
        {
            switch(m.key)
            {
                case "fast":return "May change the formatting of issue IDs or leave names lowercase.";
                case "sotto":return "Kept a canceled time and dropped a word from a question in testing.";
                case "spokenly":return "Can leave spoken punctuation as words. Use only the listed languages.";
                case "whispy":return "Can remove deliberate repetition or turn words into digits.";
                default:return "";
            }
        }
        internal static bool HasEntry(Model m)=>notes.ContainsKey(m.key);
        internal static int Count=>notes.Count;
    }
}
