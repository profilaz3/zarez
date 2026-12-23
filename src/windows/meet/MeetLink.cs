using System;
using System.Collections.Concurrent;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal interface IMeetLink
    {
        void Send(string status);
        void End(string status);
    }
    internal sealed class MeetLink : IMeetLink
    {
        private readonly NamedPipeClientStream pipe;
        private readonly BlockingCollection<string> outgoing=new BlockingCollection<string>(12);
        private int finished;
        private MeetLink(int pid)
        {
            pipe=new NamedPipeClientStream(".",MeetWire.Pipe(pid),PipeDirection.InOut,
                PipeOptions.Asynchronous,TokenImpersonationLevel.Identification);
        }
        internal static void Connect(int pid,Dispatcher ui,Action<IMeetLink,bool> ready,
            Action<IMeetLink,string,string> receive,Action<IMeetLink> lost)
        {
            // Only accept a local host from the same installation. Recheck the
            // process identity on the connected handle before trusting any cues.
            Task.Run(()=>
            {
                MeetLink link=null;
                bool verified=false;
                try
                {
                    if(pid<=0 || !MeetWire.Matches((uint)pid,"MeetBridge.exe"))return;
                    link=new MeetLink(pid);
                    link.pipe.Connect(4500);
                    if(!MeetWire.BrowserPeer(link.pipe,pid))return;
                    string request=MeetWire.Read(link.pipe);
                    if(request!="open"&&request!="joined")return;
                    verified=true;
                    Task.Run(link.Write);
                    if(ui.HasShutdownStarted)return;
                    ui.Invoke(()=>ready(link,request=="joined"));
                    while(Volatile.Read(ref link.finished)==0 && !ui.HasShutdownStarted)
                    {
                        string packet=MeetWire.Read(link.pipe);
                        int split=packet.IndexOf('\t');
                        if(split<1)throw new InvalidDataException();
                        string kind=packet.Substring(0,split),name=packet.Substring(split+1);
                        if(!MeetWire.Cue(kind,name))throw new InvalidDataException();
                        ui.Invoke(()=>receive(link,kind,name));
                        if(kind=="end")break;
                    }
                }
                catch(Exception e) when(MeetWire.ConnectionError(e) || e is OperationCanceledException) {}
                finally
                {
                    if(link!=null)
                    {
                        if(!verified)link.pipe.Dispose();
                        else
                        {
                            if(!ui.HasShutdownStarted)ui.BeginInvoke(new Action(()=>lost(link)));
                            link.End("closed");
                        }
                    }
                }
            });
        }
        public void Send(string state)
        {
            if(!MeetWire.Status(state) || Volatile.Read(ref finished)!=0)return;
            try { if(!outgoing.TryAdd(state))End("error"); }
            catch(InvalidOperationException) {}
        }
        public void End(string state)
        {
            if(Interlocked.Exchange(ref finished,1)!=0)return;
            outgoing.TryAdd(state);
            outgoing.CompleteAdding();
        }
        private void Write()
        {
            try
            {
                foreach(string state in outgoing.GetConsumingEnumerable())MeetWire.Write(pipe,state);
                // A refusal can be the first and only response. Let the host
                // verify the client PID and read that frame before closing.
                pipe.WaitForPipeDrain();
            }
            catch(Exception e) when(MeetWire.ConnectionError(e)) {}
            finally {pipe.Dispose();}
        }
    }
}
