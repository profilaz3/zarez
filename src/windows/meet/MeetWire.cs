using System;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;
using Microsoft.Win32;

namespace VoiceDesktop
{
    // A join carries no URL, account identifier, captions or audio. Only
    // the connected installation may opt in to recording a verified join.
    internal static class MeetWire
    {
        internal const string Origin = "chrome-extension://fhocmpelihomkmgaophedmpibfiidnnb/";
        internal const string Manifest = "com.zarez.meet.json";
        internal const string Registration = @"Software\Google\Chrome\NativeMessagingHosts\com.zarez.meet";
        internal const string ModeValue = "ZarezAutoRecord";
        internal enum Mode { Ask=0, Output=1, WithMic=2 }
        internal static Mode Automatic
        {
            get
            {
                using(var key=Registry.CurrentUser.OpenSubKey(Registration))
                {
                    if(!String.Equals(key?.GetValue(null) as string,FileAt(Manifest),StringComparison.OrdinalIgnoreCase))
                        return Mode.Ask;
                    if(key.GetValue(ModeValue) is int value && (value==1 || value==2))return (Mode)value;
                    return Mode.Ask;
                }
            }
        }
        internal const int MaxFrame = 1024;
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false,true);
        internal static string Pipe(int pid) => "Zarez.GoogleMeet.v1." + pid.ToString(System.Globalization.CultureInfo.InvariantCulture);
        internal static string FileAt(string leaf) => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, leaf));
        internal static bool Connected(string kind) => kind=="waiting" || kind=="ready" || kind=="setup" ||
            kind=="recording" || kind=="recordingMic" || kind=="paused";
        internal static bool Status(string kind) => Connected(kind) || kind=="offer" || kind=="starting" || kind=="needsSetup" ||
            kind=="finishing" || kind=="closed" || kind=="error" || kind=="busy" || kind=="offline" || kind=="wrongCopy";

        internal static bool ValidName(string name)
        {
            if (String.IsNullOrWhiteSpace(name) || name.Length>48 || name.Trim()!=name ||
                name.Equals("Microphone",StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Unclear",StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Speaker ",StringComparison.OrdinalIgnoreCase)) return false;
            bool letters=false;
            for (int i=0; i<name.Length; i++)
            {
                char ch=name[i];
                if (ch==':' || Char.IsControl(ch) || (ch>='\u2028' && ch<='\u202e') ||
                    (ch>='\u2066' && ch<='\u2069')) return false;
                if (Char.IsHighSurrogate(ch))
                {
                    if (++i>=name.Length || !Char.IsLowSurrogate(name[i])) return false;
                }
                else if(Char.IsLowSurrogate(ch)) return false;
                else if (Char.IsLetterOrDigit(ch)) letters=true;
            }
            return letters;
        }
        internal static bool Cue(string kind,string name)
        {
            if (kind=="tile" || kind=="caption") return ValidName(name);
            return (kind=="overlap" || kind=="self" || kind=="quiet" || kind=="end" || kind=="pulse" || kind=="present")
                && String.IsNullOrEmpty(name);
        }
        internal static string Read(Stream stream)
        {
            var header=new byte[4];
            ReadAll(stream,header);
            var length=BitConverter.ToInt32(header,0);
            if (length<1 || length>MaxFrame) throw new InvalidDataException();
            var body=new byte[length];
            ReadAll(stream,body);
            return Utf8.GetString(body);
        }
        private static void ReadAll(Stream stream,byte[] bytes)
        {
            int count=0;
            while(count<bytes.Length)
            {
                int n=stream.Read(bytes,count,bytes.Length-count);
                if(n<1)throw new EndOfStreamException();
                count+=n;
            }
        }
        internal static void Write(Stream stream,string content)
        {
            var bytes=Utf8.GetBytes(content);
            if(bytes.Length<1 || bytes.Length>MaxFrame)throw new InvalidDataException();
            var header=BitConverter.GetBytes(bytes.Length);
            stream.Write(header,0,4);
            stream.Write(bytes,0,bytes.Length);
            stream.Flush();
        }
        [DllImport("kernel32.dll")] private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe,out uint pid);
        [DllImport("kernel32.dll")] private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe,out uint pid);
        [DllImport("kernel32.dll")] private static extern IntPtr OpenProcess(uint access,bool inherit,uint pid);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr handle,int flags,StringBuilder path,ref int size);

        internal static bool Matches(uint pid,string leaf)
        {
            var process=OpenProcess(0x1000,false,pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if(process==IntPtr.Zero)return false;
            try
            {
                var size=32768;var path=new StringBuilder(size);
                return QueryFullProcessImageName(process,0,path,ref size)
                    && String.Equals(path.ToString(),FileAt(leaf),StringComparison.OrdinalIgnoreCase);
            }
            finally { CloseHandle(process); }
        }
        internal static bool DesktopPeer(NamedPipeServerStream pipe) =>
            GetNamedPipeClientProcessId(pipe.SafePipeHandle,out var pid) && Matches(pid,"Studio.exe");
        internal static bool BrowserPeer(NamedPipeClientStream pipe,int expected) =>
            GetNamedPipeServerProcessId(pipe.SafePipeHandle,out var pid) && pid==expected && Matches(pid,"MeetBridge.exe");
        internal static bool ConnectionError(Exception e) =>
            e is IOException || e is InvalidDataException || e is InvalidOperationException ||
            e is UnauthorizedAccessException || e is System.Security.SecurityException || e is TimeoutException ||
            e is ArgumentException || e is System.ComponentModel.Win32Exception || e is EntryPointNotFoundException;
    }
}
