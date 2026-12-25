using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace VoiceDesktop
{
    // UI-only preferences share the existing per-user settings file.
    internal static class UserOptions
    {
#if WINDOW_TESTS
        private static readonly System.Collections.Generic.Dictionary<string,string> settings=
            new System.Collections.Generic.Dictionary<string,string>();
        internal static string Read(string key,string fallback="")=>settings.TryGetValue(key,out var value)?value:fallback;
        internal static bool Set(string key,string value){settings[key]=value;return true;}
#else
        private static readonly string file=Path.Combine(Places.Data,"CohereDictation.ini");
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern uint GetPrivateProfileString(string section,string key,string fallback,StringBuilder text,uint max,string path);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern bool WritePrivateProfileString(string section,string key,string text,string path);
        internal static string Read(string key,string fallback="")
        {
            var text=new StringBuilder(128);
            GetPrivateProfileString("Desktop",key,fallback,text,128,file);
            return text.ToString();
        }
        internal static bool Set(string key,string value)=>WritePrivateProfileString("Desktop",key,value,file);
#endif
    }
}
