using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace VoiceDesktop
{
    // The picker can name a file before it exists. These are just catalog keys.
    // Only a successful install or an explicit Use changes the active model.
    internal sealed class ModelChoices
    {
        internal const string None="none";
        private const string Section="ModelPicker";
        private readonly string path;
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern uint GetPrivateProfileString(string section,string name,string fallback,
            StringBuilder buffer,uint size,string path);
        [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
        private static extern bool WritePrivateProfileString(string section,string name,string value,string path);

        internal ModelChoices(string directory) { path=Path.Combine(directory,"CohereDictation.ini"); }
        internal string Language(Model voice)
        {
            var value=new StringBuilder(12);
            GetPrivateProfileString(Section,"Language","",value,(uint)value.Capacity,path);
            string code=value.ToString();
            return code!="all"&&SpeechModels.Matches(voice,code)?code:null;
        }
        internal bool SaveLanguage(Model voice,string code)=>code!="all"&&SpeechModels.Matches(voice,code)&&
            WritePrivateProfileString(Section,"Language",code,path);
        internal string Read(bool speech,bool active=false)
        {
            var value=new StringBuilder(64);
            var field=active?(speech?"SpeechModel":"CleanupModel"):(speech?"Speech":"Writer");
            GetPrivateProfileString(active?"Dictation":Section,field,"",value,(uint)value.Capacity,path);
            string key=value.ToString();
            if(!active&&!speech&&key==None)return None;
            return Catalog.All.Any(m=>m.key==key&&m.IsSpeech==speech&&(!active||speech||m.IsCleanup))?key:null;
        }
        internal bool Save(bool speech,string key)
        {
            if(key!=null&&!(key==None&&!speech)&&!Catalog.All.Any(m=>m.key==key&&m.IsSpeech==speech))
                throw new ArgumentException("Unknown model choice.");
            if(speech&&key==null&&System.IO.File.Exists(path))
                WritePrivateProfileString(Section,"Language",null,path);
            if(Read(speech)==key)return true;
            return WritePrivateProfileString(Section,speech?"Speech":"Writer",key,path);
        }
    }
}
