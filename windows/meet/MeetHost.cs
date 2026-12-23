using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Xml;

namespace VoiceDesktop
{
    // A join can launch the registered copy only after local opt-in. The
    // browser can neither set this preference nor choose an executable.
    internal static class MeetHost
    {
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
        [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(uint pid);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern bool PostMessage(IntPtr window,uint msg,IntPtr wp,IntPtr lp);

        [DataContract]
        internal sealed class Input
        {
            [DataMember(IsRequired=true)] public string kind { get; set; }
            [DataMember] public string name { get; set; }
        }

        private static readonly DataContractJsonSerializer parser = new DataContractJsonSerializer(typeof(Input),
            new DataContractJsonSerializerSettings { MaxItemsInObjectGraph=8 });
        internal static Input Decode(string json)
        {
            using(var stream=new MemoryStream(MeetWire.Utf8.GetBytes(json)))
            {
                var input=(Input)parser.ReadObject(stream);
                // A display name the desktop cannot use must not interrupt capture.
                if(input!=null && (input.kind=="tile" || input.kind=="caption") && !MeetWire.ValidName(input.name))
                    return new Input {kind="overlap"};
                if(input==null || (input.kind=="open" || input.kind=="joined" ? !String.IsNullOrEmpty(input.name) :
                    !MeetWire.Cue(input.kind,input.name)))throw new InvalidDataException();
                return input;
            }
        }
        private static void Status(Stream output,string kind)
        {
            if(!MeetWire.Status(kind))throw new InvalidDataException();
            MeetWire.Write(output,kind=="recordingMic" ? "{\"kind\":\"recording\",\"microphone\":true}" :
                "{\"kind\":\""+kind+"\"}");
        }
        private static bool Expected(Exception e) => MeetWire.ConnectionError(e) ||
            e is SerializationException || e is XmlException || e is FormatException;

        private static void Forward(Stream input, NamedPipeServerStream pipe)
        {
            try
            {
                var window=Stopwatch.StartNew();int count=0;
                while(true)
                {
                    var msg=Decode(MeetWire.Read(input));
                    if(window.ElapsedMilliseconds>=1000){window.Restart();count=0;}
                    if(++count>40 || msg.kind=="open" || msg.kind=="joined")break;
                    MeetWire.Write(pipe,msg.kind+"\t"+(msg.name??""));
                    if(msg.kind=="end")return;
                }
            }
            catch(Exception e) when(Expected(e)) {}
            // EOF also covers tab navigation, browser exit and extension reload.
            pipe.Dispose();
        }

        private static void Connect(Stream input,Stream output)
        {
            string requestKind=Decode(MeetWire.Read(input)).kind;
            bool automatic=requestKind=="joined";
            if(!automatic && requestKind!="open")throw new InvalidDataException();
            if(automatic && MeetWire.Automatic==MeetWire.Mode.Ask){Status(output,"offer");return;}
            var panel=FindWindow("CohereDictationStatus",null);
            if(automatic)
            {
                Status(output,"starting");
                if(panel==IntPtr.Zero)
                {
                    string app=MeetWire.FileAt(@"..\Zarez.exe");
                    if(!File.Exists(app)){Status(output,"offline");return;}
                    using(var tray=Process.Start(new ProcessStartInfo(app,"--startup")
                        {WorkingDirectory=Path.GetDirectoryName(app),UseShellExecute=true}))
                    {
                        var timer=Stopwatch.StartNew();
                        while(panel==IntPtr.Zero && timer.ElapsedMilliseconds<6000)
                        {
                            Thread.Sleep(80);
                            panel=FindWindow("CohereDictationStatus",null);
                        }
                    }
                }
            }
            if(panel==IntPtr.Zero || GetWindowThreadProcessId(panel,out var pid)==0)
            {Status(output,"offline");return;}
            if(!MeetWire.Matches(pid,@"..\Zarez.exe")){Status(output,"wrongCopy");return;}

            var security=new PipeSecurity();
            security.SetAccessRuleProtection(true,false);
            security.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid,null),
                PipeAccessRights.FullControl,AccessControlType.Deny));
            using(var identity=WindowsIdentity.GetCurrent())
                security.AddAccessRule(new PipeAccessRule(identity.User,PipeAccessRights.FullControl,AccessControlType.Allow));
            int id=Process.GetCurrentProcess().Id;
            using(var pipe=new NamedPipeServerStream(MeetWire.Pipe(id),PipeDirection.InOut,1,
                PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security))
            {
                var message=RegisterWindowMessage("Zarez.GoogleMeet.Open.v1");
                if(!automatic)AllowSetForegroundWindow(pid);
                if(message==0 || !PostMessage(panel,message,new IntPtr(id),new IntPtr(automatic?1:0)))throw new IOException();
                var request=pipe.BeginWaitForConnection(null,null);
                using(var wait=request.AsyncWaitHandle)
                {
                    if(!wait.WaitOne(13000))throw new TimeoutException();
                    pipe.EndWaitForConnection(request);
                }
                if(!MeetWire.DesktopPeer(pipe))throw new InvalidDataException();
                MeetWire.Write(pipe,requestKind);
                new Thread(()=>Forward(input,pipe)){IsBackground=true}.Start();
                while(true)
                {
                    string state=MeetWire.Read(pipe);
                    Status(output,state);
                    if(!MeetWire.Connected(state))return;
                }
            }
        }
        public static int Main(string[] args)
        {
            if(args.Length<1 || args[0]!=MeetWire.Origin)return 2;
            using(var input=Console.OpenStandardInput())
            using(var output=Console.OpenStandardOutput())
            {
                try {Connect(input,output);return 0;}
                catch(Exception e) when(Expected(e))
                {
                    try {Status(output,"error");}catch(Exception write) when(Expected(write)) {}
                    return 1;
                }
            }
        }
    }
}
