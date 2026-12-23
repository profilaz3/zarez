using System;
using System.IO;
using System.Linq;

namespace VoiceDesktop
{
    internal static class RetainedFiles
    {
        private static readonly string[] personal={"CohereDictation.ini","WritingPrompts.tsv",
            "PersonalDictionary.tsv","DictationStats.csv","DictationHistory.tsv"};

        // The uninstaller deliberately keeps user data. Recognize only the
        // files this app leaves behind, including an empty Writing directory.
        internal static bool OnlyData(string folder,bool writing=false)
        {
            if(!Directory.Exists(folder))return true;
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)return false;
            foreach(string entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var attributes=File.GetAttributes(entry);
                if((attributes&FileAttributes.ReparsePoint)!=0)return false;
                string name=Path.GetFileName(entry);
                if((attributes&FileAttributes.Directory)!=0)
                {
                    if(!writing&&name.Equals("Recordings",StringComparison.OrdinalIgnoreCase)&&OnlyRecordings(entry))continue;
                    if(writing||!name.Equals("Writing",StringComparison.OrdinalIgnoreCase)||!OnlyData(entry,true))return false;
                }
                else if(!writing&&personal.Contains(name,StringComparer.OrdinalIgnoreCase))continue;
                else if(!Catalog.All.Any(m=>m.IsSpeech!=writing&&name.Equals(m.file,StringComparison.OrdinalIgnoreCase)))return false;
            }
            return true;
        }
        private static readonly string[] recording={"meeting.json","meeting.json.tmp","audio.wav","audio.wav.tmp","output.pcm","mic.pcm"};
        private static bool OnlyRecordings(string folder)=>
            Directory.EnumerateFiles(folder).All(f=>Path.GetFileName(f).StartsWith("options.json",StringComparison.OrdinalIgnoreCase)) &&
            Directory.EnumerateDirectories(folder).All(d=>(File.GetAttributes(d)&FileAttributes.ReparsePoint)==0 &&
                !Directory.EnumerateDirectories(d).Any() &&
                Directory.EnumerateFiles(d).All(f=>recording.Contains(Path.GetFileName(f),StringComparer.OrdinalIgnoreCase)));
    }
}
