using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace VoiceDesktop
{
    // The host owns this folder and creates it before it opens the desktop.
    // places.hpp has the same path for the recorder and its workers.
    internal static class Places
    {
        internal static readonly string Data=Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Zarez");
    }
    internal sealed class MeetingSession : IDisposable
    {
        // The helper and its private speech/writing child belong to a single
        // job, so cancelling a long decode cannot interrupt ordinary Zarez.
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern SafeFileHandle CreateJobObject(IntPtr attr,string name);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(SafeFileHandle job,IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(SafeFileHandle job,uint exitCode);
        // JOBOBJECT_EXTENDED_LIMIT_INFORMATION for the x64 desktop.
        [StructLayout(LayoutKind.Explicit,Size=144)]
        struct Limits { [FieldOffset(16)] internal uint Flags; }
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(SafeFileHandle job,int kind,ref Limits info,int bytes);
        readonly SafeFileHandle group=CreateJobObject(IntPtr.Zero,null);
        Process child;
        bool grouped;
        static readonly Encoding utf8=new UTF8Encoding(false,true);
        internal Task<string> Start(string request,Action<string> progress)
        {
            child=Process.Start(new ProcessStartInfo{
                FileName=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Capture.exe"),WorkingDirectory=Places.Data,
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true
            });
            var limits=new Limits{Flags=0x2000}; // KILL_ON_JOB_CLOSE
            grouped=!group.IsInvalid && SetInformationJobObject(group,9,ref limits,Marshal.SizeOf(limits)) &&
                AssignProcessToJobObject(group,child.Handle);
            var bytes=utf8.GetBytes(request);
            using(var writer=new BinaryWriter(child.StandardInput.BaseStream,utf8,true))
            {
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }
            var stream=child.StandardOutput.BaseStream;
            return Task.Run(()=>{
                using(var reader=new BinaryReader(stream,utf8,true))
                {
                    for(;;)
                    {
                        int n=reader.ReadInt32();
                        if(n<1 || n>4*1024*1024)throw new InvalidDataException();
                        var packet=reader.ReadBytes(n);
                        if(packet.Length!=n)throw new EndOfStreamException();
                        var text=utf8.GetString(packet);
                        if(text.StartsWith("Voice\t") || text.StartsWith("Live\t") || text.StartsWith("Processing\n") || text.StartsWith("Step\t") || text.StartsWith("Draft\t") ||
                            text.StartsWith("Part\t") || text.StartsWith("Retry\n") || text.StartsWith("Load\t") || text.StartsWith("Notice\n"))progress(text);
                        else return text;
                    }
                }
            });
        }
        internal void Stop()=>Signal('S');
        internal void Pause()=>Signal('P');
        internal void Resume()=>Signal('R');
        private void Signal(char command)
        {
            var stream=child.StandardInput.BaseStream;
            stream.WriteByte((byte)command);
            stream.Flush();
        }
        internal void Abort()
        {
            if(child==null)return;
            try
            {
                if(!(grouped&&TerminateJobObject(group,1))&&!child.HasExited)child.Kill();
                // The caller may remove the recording folder next.
                child.WaitForExit(2000);
            }
            catch(Exception e) when(e is InvalidOperationException || e is System.ComponentModel.Win32Exception){}
        }
        public void Dispose()
        {
            if(child!=null)
            {
                // The helper may have closed its pipes first after a cancel.
                try { child.StandardInput.Dispose(); } catch(IOException){}
                try { child.StandardOutput.Dispose(); } catch(IOException){}
            }
            group.Dispose();
            child?.Dispose();
        }
    }
    internal sealed class Endpoint
    {
        internal string Id,Name;
        internal bool Default;
        internal static Endpoint[] Read(string rows,string kind)
        {
            var result=new List<Endpoint>();
            foreach(string row in rows.Split('\n'))
            {
                var f=row.Split('\t');
                if(f.Length==4 && f[0]==kind && f[1].Length!=0)
                    result.Add(new Endpoint{Id=f[1],Name=f[3],Default=f[2]=="1"});
            }
            return result.OrderByDescending(d=>d.Default).ThenBy(d=>d.Name).ToArray();
        }
    }
    internal static class MeetingText
    {
        internal static string Rename(string transcript,Dictionary<string,string> labels)
        {
            var lines=transcript.Split('\n');
            for(int i=0;i<lines.Length;i++)
            {
                int end=lines[i].IndexOf(':');
                if(end>0 && labels.TryGetValue(lines[i].Substring(0,end),out var name))
                    lines[i]=name+lines[i].Substring(end);
            }
            return String.Join("\n",lines);
        }
        internal static string Format(string text,out string[] labels,Func<int,int,string> match=null,
            Action<int,int> count=null,Action<int[]> starts=null)
        {
            var turns=new List<(int at,int id,string text)>();
            foreach(var row in text.Split('\n'))
            {
                if(row.Length==0)continue;
                var f=row.Split('\t');
                if(f.Length!=3 || !Int32.TryParse(f[0],out int at) || !Int32.TryParse(f[1],out int id) ||
                    at<0 || at>7200000 || id< -2)
                    throw new InvalidDataException();
                turns.Add((at,id,f[2]));
            }
            // -2 is call audio from a model that does not separate voices. It
            // stays unnamed unless the call itself showed who was speaking. Next
            // to a microphone it needs a label, or it reads as the same person.
            var names=new Dictionary<int,string>{{-2,turns.Any(t=>t.id==-1)?"Call":""},{-1,"Microphone"},{0,"Unclear"}};
            bool phrases=turns.Any(t=>t.id==-2);
            var times=new List<int>();
            string last=null;
            var used=new List<string>();
            int speakers=0,matched=0,remote=0;
            var lines=new List<string>();
            var ordered=turns.OrderBy(t=>t.at).ToArray();
            var suggestions=new string[ordered.Length];
            var owners=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            if(match!=null)
            {
                int next=Int32.MaxValue;
                for(int i=ordered.Length-1;i>=0;i--)
                {
                    var turn=ordered[i];
                    if(turn.id==-1)continue;
                    string possible=turn.id>0||turn.id==-2?match(turn.at,next):null;
                    next=turn.at;
                    if(String.IsNullOrEmpty(possible))continue;
                    // Two different local voices with the same display name
                    // cannot safely share an editable name in this section.
                    owners[possible]=owners.TryGetValue(possible,out var owner)&&owner!=turn.id?0:turn.id;
                    suggestions[i]=possible;
                }
            }
            for(int i=0;i<ordered.Length;i++)
            {
                var t=ordered[i];
                if(!names.ContainsKey(t.id))names.Add(t.id,"Speaker "+(++speakers));
                if(t.id!=-1)remote++;
                string display=names[t.id],suggestion=suggestions[i];
                if(suggestion!=null && owners[suggestion]==t.id){display=suggestion;matched++;}
                if(t.id!=0&&display.Length>0&&!used.Contains(display))used.Add(display);
                if(phrases&&last==display&&t.at-times[times.Count-1]<30000&&lines[lines.Count-1].Length<500)
                {lines[lines.Count-1]+=" "+t.text;continue;}
                last=display;times.Add(t.at);
                lines.Add(display.Length>0?display+": "+t.text:t.text);
            }
            starts?.Invoke(times.ToArray());
            count?.Invoke(matched,remote);
            labels=used.ToArray();
            return String.Join("\r\n\r\n",lines);
        }
    }
}
