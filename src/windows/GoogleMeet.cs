using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VoiceDesktop
{
    internal static class MeetRegistration
    {
        internal static string FileName=>MeetWire.FileAt(MeetWire.Manifest);
        internal static string Folder=>MeetWire.FileAt(@"..\Google Meet");
        internal static string Current
        {
            get
            {
#if WINDOW_TESTS
                if(TestConnection.HasValue)return TestConnection.Value?FileName:"";
#endif
                using(var key=Registry.CurrentUser.OpenSubKey(MeetWire.Registration))
                    return key?.GetValue(null) as string ?? "";
            }
        }
#if WINDOW_TESTS
        internal static bool? TestConnection;
        internal static MeetWire.Mode TestMode;
#endif
        internal static MeetWire.Mode ReadMode()
        {
#if WINDOW_TESTS
            if(TestConnection.HasValue)return TestConnection.Value?TestMode:MeetWire.Mode.Ask;
#endif
            try {return MeetWire.Automatic;}
            catch(Exception e) when(MeetWire.ConnectionError(e)){return MeetWire.Mode.Ask;}
        }
        internal static void WriteMode(MeetWire.Mode mode)
        {
#if WINDOW_TESTS
            if(TestConnection==true){TestMode=mode;return;}
#endif
            using(var key=Registry.CurrentUser.OpenSubKey(MeetWire.Registration,true))
            {
                if(!String.Equals(key?.GetValue(null) as string,FileName,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException();
                if(mode==MeetWire.Mode.Ask)key.DeleteValue(MeetWire.ModeValue,false);
                else key.SetValue(MeetWire.ModeValue,(int)mode,RegistryValueKind.DWord);
            }
        }
        internal static bool IsCurrent=>String.Equals(Current,FileName,StringComparison.OrdinalIgnoreCase);
        internal static bool Present=>File.Exists(FileName) && File.Exists(MeetWire.FileAt("MeetBridge.exe")) &&
            File.Exists(Path.Combine(Folder,"manifest.json"));
        internal static void Set(bool connect)
        {
#if WINDOW_TESTS
            if(TestConnection.HasValue){TestConnection=connect;TestMode=MeetWire.Mode.Ask;return;}
#endif
            if(connect)
            {
                if(!Present)throw new FileNotFoundException();
                using(var key=Registry.CurrentUser.CreateSubKey(MeetWire.Registration))
                {
                    key.DeleteValue(MeetWire.ModeValue,false);
                    key.SetValue("",FileName,RegistryValueKind.String);
                }
            }
            else
            {
                // Do not disconnect a different install.
                using(var key=Registry.CurrentUser.OpenSubKey(MeetWire.Registration,true))
                    if(String.Equals(key?.GetValue(null) as string,FileName,StringComparison.OrdinalIgnoreCase))
                    {
                        key.DeleteValue(MeetWire.ModeValue,false);
                        key.DeleteValue("",false);
                    }
            }
        }
    }

    internal sealed partial class Desk
    {
        private IMeetLink meetLink;
        private MeetWire.Mode meetMode;
        private bool openMeetSetup,awaitingPresence,meetWaiting,meetAlerted;
        private bool LinkedNow=>meetLink!=null && !meetWaiting;
        private bool AutomaticMeet=>LinkedNow && meetMode!=MeetWire.Mode.Ask;
        private int pendingMeet;
        private MeetTimeline meetEvidence;
        private bool meetRecording;
        private TextBlock meetDisplay;
        private string meetTalker="";
        private readonly Stopwatch meetHeartbeat=new Stopwatch(),meetVoice=new Stopwatch();
        private readonly DispatcherTimer meetWatch=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        private void OpenMeetPage(string page)
        {
            if(!Int32.TryParse(page.Substring(5),out var pid) || pid<=0)return;
            if(data==null){pendingMeet=pid;return;}
            MeetLink.Connect(pid,Dispatcher,AcceptMeet,MeetReceived,MeetLost);
        }
        private void AcceptMeet(IMeetLink link,bool automatic=false)
        {
            var mode=automatic?MeetRegistration.ReadMode():MeetWire.Mode.Ask;
            if(automatic && mode==MeetWire.Mode.Ask){link.End("offer");return;}
            // Only a second call or a review that needs an answer is refused.
            // An automatic call waits for anything else to finish.
            if(closing || data==null || meetLink!=null || !automatic && (SessionActive || HasRecordingDraft && currentRecord==null ||
                preparing || AnyDownload || busy || sheet!=null || editorFocused() || !IsEnabled))
            {link.End("busy");return;}
            if(automatic && (MeetingModel?.Local!=true || data.speech.runtime==0 || data.speech.vc==0))
            {
                link.End("needsSetup");
                Send("sessionAlert","Google Meet is not being recorded","Download a meeting speech model in Recordings first.");
                return;
            }
            meetLink=link;
            meetMode=mode;awaitingPresence=false;
            meetHeartbeat.Restart();
            meetWatch.Tick-=WatchMeeting;meetWatch.Tick+=WatchMeeting;meetWatch.Start();
            if(automatic && !RecorderFree)WaitForRecorder();
            else SetupLinkedMeet();
        }
        private bool RecorderFree=>!closing && !SessionActive && !busy && !preparing && recordingWorker==null;
        private void WaitForRecorder()
        {
            // Keep the new tab connected without changing the current task's
            // sources, attribution or text until it releases the recorder.
            bool first=!meetWaiting && !meetAlerted;
            meetWaiting=meetAlerted=true;awaitingPresence=false;
            meetLink.Send("waiting");
            if(first)Send("sessionAlert","Google Meet is waiting","Recording starts when Zarez finishes the current task.");
            UpdateRecording();
        }
        private void SetupLinkedMeet()
        {
            if(meetWaiting)
            {
                if(MeetRegistration.ReadMode()!=meetMode){DetachMeet("offer");return;}
                if(!RecorderFree)return;
                meetWaiting=false;
            }
            bool automatic=meetMode!=MeetWire.Mode.Ask;
            // A dialog about the open transcript cannot outlive it.
            if(route=="recordings" && sheet!=null || sheet=="googleMeet")Dismiss();
            if(HasRecordingDraft)LeaveRecord();
            meetingMic=meetMode==MeetWire.Mode.WithMic;
            meetingMode=true;
            sessionWarning=sessionNotice="";
            if(!automatic){Go("recordings");meetLink.Send("setup");return;}
            // Start in the background. The page and any open dialog stay.
#if !WINDOW_TESTS
            RefreshEndpoints();
#endif
            UpdateRecording(true);
            if(!readingDevices)PrepareAutomaticMeet();
        }
        private bool MeetCanStart()=>AutomaticMeet && recordStage==RecordStage.Setup &&
            meetingMode && RecorderFree && !readingDevices && ReadyToRecord &&
            MeetRegistration.ReadMode()==meetMode && meetingMic==(meetMode==MeetWire.Mode.WithMic);
        private void PrepareAutomaticMeet()
        {
            if(!AutomaticMeet || recordStage!=RecordStage.Setup || awaitingPresence)return;
            sessionOutput=sessionOutputs.FirstOrDefault(d=>d.Default);
            meetingMic=meetMode==MeetWire.Mode.WithMic;
            if(meetingMic)sessionInput=String.IsNullOrEmpty(pref.mic)?
                sessionInputs.FirstOrDefault(d=>d.Default):sessionInputs.FirstOrDefault(d=>d.Id==pref.mic);
            if(!RecorderFree){WaitForRecorder();return;}
            if(!MeetCanStart()){AutomaticUnavailable();return;}
            // The tab must still be in the call after launching the app and
            // enumerating devices. A disconnected tab cannot complete this step.
            awaitingPresence=true;
            meetLink.Send("ready");
        }
        private void AutomaticUnavailable()
        {
            bool changed=MeetRegistration.ReadMode()!=meetMode;
            DetachMeet(changed?"offer":"needsSetup");
            meetingMic=false;
            sessionNotice=changed?"Google Meet preferences changed. No recording started.":
                "Automatic recording couldn’t start. Check your devices and meeting model.";
            if(!changed)Send("sessionAlert","Google Meet is not being recorded","Check the audio devices and meeting model in Zarez.");
            UpdateRecording();
        }
        private void WatchMeeting(object sender,EventArgs args)
        {
            if(meetLink==null){meetWatch.Stop();return;}
            if(meetHeartbeat.ElapsedMilliseconds>30000){MeetLost(meetLink);return;}
            if(meetWaiting){SetupLinkedMeet();return;}
            if(meetVoice.IsRunning && meetVoice.ElapsedMilliseconds>2600)ShowMeetSpeaker("");
        }
        private void ShowMeetSpeaker(string name)
        {
            if(name.Length==0)meetVoice.Reset();else meetVoice.Restart();
            meetTalker=name;
            if(meetDisplay!=null)
                meetDisplay.Text=name.Length>0?name:recordStage==RecordStage.Paused?"Speaker matching paused":"Waiting for a speaker";
        }
        private void MeetReceived(IMeetLink link,string kind,string name)
        {
            if(closing || link!=meetLink)return;
            meetHeartbeat.Restart();
            if(kind=="end"){StopLinkedCall(false);return;}
            if(meetWaiting)return;
            if(kind=="present")
            {
                if(!awaitingPresence)return;
                awaitingPresence=false;
                if(MeetCanStart())BeginRecording();
                else if(!RecorderFree)WaitForRecorder();
                else AutomaticUnavailable();
                return;
            }
            if(kind=="pulse" || recordStage!=RecordStage.Listening || sessionPausing || meetEvidence==null)return;
            // Capture.exe supplies an active audio clock every 100 ms. Browser
            // wall time and hidden-tab timer throttling never drive that clock.
            meetEvidence.Add(elapsedSession,kind,name);
            ShowMeetSpeaker(kind=="overlap"?"Multiple speakers":kind=="self"?"You":name);
        }
        private void MeetLost(IMeetLink link)
        {
            if(!closing && link==meetLink)StopLinkedCall(true);
        }
        private void DetachMeet(string state="closed")
        {
            var link=meetLink;
            meetMode=MeetWire.Mode.Ask;awaitingPresence=meetWaiting=meetAlerted=false;
            meetLink=null;meetWatch.Stop();meetHeartbeat.Reset();meetVoice.Reset();
            meetDisplay=null;meetTalker="";
            link?.End(state);
        }
        private void StopLinkedCall(bool disconnected)
        {
            if(meetLink==null)return;
            if(meetWaiting){DetachMeet();return;}
            bool linked=meetRecording && SessionActive;
            bool starting=recordStage==RecordStage.Starting || recordStage==RecordStage.Reserving;
            DetachMeet(linked && !starting?"finishing":"closed");
            if(!linked)
            {
                sessionNotice=disconnected?"Google Meet disconnected. No recording started.":"Google Meet setup closed.";
                UpdateRecording();return;
            }
            if(starting)
            {
                AbortRecording("Google Meet closed before recording began.",false);
                return;
            }
            if(recordStage==RecordStage.Listening || recordStage==RecordStage.Paused)
            {
                if(disconnected)sessionWarning="Google Meet disconnected. Recording stopped.";
                RecordingControl("finish");
            }
        }
        private void MeetLive(bool paused)
        {
            if(meetLink==null)return;
            if(paused)meetEvidence?.Pause(elapsedSession);
            ShowMeetSpeaker("");
            meetLink.Send(paused?"paused":meetingMic?"recordingMic":"recording");
        }
        private void MatchMeet(RecordingPart part,string body)
        {
            var source=meetEvidence;
            string Match(int at,int until)
            {
                int end=Math.Min(until,part.To-part.From);
                return source.Match(part.From+at,part.From+end);
            }
            part.Text=MeetingText.Format(body,out part.Names,Match,(matched,remote)=>{
                part.Matched=matched;part.Remote=remote;
            },starts=>part.Times=starts.Select(n=>n+part.From).ToArray());
        }

        private FrameworkElement MeetOption()
        {
            if(LinkedNow)
                return Inline(Label("Google Meet linked",13,Ink,560),
                    MarginOf(Link("Disconnect",()=>{DetachMeet();Render();}),5));
            return Link("Google Meet",()=>GoogleMeetSetup(),"video");
        }
        private void GoogleMeetSetup(string error="",bool redraw=false)
        {
            bool enabled=false,other=false;
            try
            {
                enabled=MeetRegistration.IsCurrent;
                other=!enabled && MeetRegistration.Current.Length!=0;
            }
            catch(Exception e) when(MeetWire.ConnectionError(e))
            {error="Windows could not read the Chrome connection.";}
            var mode=enabled?MeetRegistration.ReadMode():MeetWire.Mode.Ask;
            bool automatic=mode!=MeetWire.Mode.Ask;
            void Change(bool connect)
            {
                Dismiss();
                try { MeetRegistration.Set(connect);Render();GoogleMeetSetup(); }
                catch(Exception e) when(MeetWire.ConnectionError(e))
                {GoogleMeetSetup(MeetRegistration.Present?"Windows could not update the connection.":"Run Setup to restore the Google Meet files.");}
            }
            void ChooseMode(MeetWire.Mode next)
            {
                try
                {
                    MeetRegistration.WriteMode(next);
                    GoogleMeetSetup(redraw:true);
                }
                catch(Exception e) when(MeetWire.ConnectionError(e))
                {GoogleMeetSetup("The preference could not be saved. Check your Chrome connection.",true);}
            }
            void CopyFolder()
            {
                try {Clipboard.SetText(MeetRegistration.Folder);Notify("Extension folder copied.");}
                catch(ExternalException){Notify("Clipboard unavailable. Try again.");}
            }
            void OpenFolder()
            {
                try {Process.Start(new ProcessStartInfo(MeetRegistration.Folder){UseShellExecute=true});}
                catch(Exception e) when(MeetWire.ConnectionError(e)){Notify("Could not open the extension folder.");}
            }
            var controls=enabled
                ? Pair(Link("Disconnect",()=>Change(false)),Inline(Link("Open folder",OpenFolder,"external-link"),
                    MarginOf(Act("Copy folder",CopyFolder,"copy",true),8)))
                : Pair(Link("Cancel",Dismiss),Act(other?"Use this copy":"Connect Chrome",()=>Change(true),null,true));
            var behavior=enabled?Stack(
                Item("Record every call",Toggle(automatic,"Record every call",
                    on=>ChooseMode(on?MeetWire.Mode.Output:MeetWire.Mode.Ask)),
                    "Records in the background when you join Google Meet in Chrome. If Zarez is busy, recording starts when it is free."),
                automatic?Rule():null,
                automatic?Item("Include my microphone",Toggle(mode==MeetWire.Mode.WithMic,"Include my microphone",
                    on=>ChooseMode(on?MeetWire.Mode.WithMic:MeetWire.Mode.Output)),
                    "Zarez can hear you even when you’re muted in Meet."):null,
                Space(9),
                Note(automatic?library?.Options.browserOnly==true?"Get everyone’s permission. Only sound from Chrome is recorded.":
                    "Get everyone’s permission. All sound on the default Windows output is recorded, including other apps.":
                    "Zarez asks before each recording. Get everyone’s permission first."),
                automatic && MeetingModel?.Local!=true?
                    MarginOf(Label("Download "+ModelName(MeetingModel)+" in Recordings before your first call.",13,Warn,510,true),0,9):null,
                Space(18),Rule(),Space(17),
                Label("Chrome extension",15,Ink,600),Space(6),
                Reading("Open chrome://extensions, enable Developer mode and choose Load unpacked. Select this folder, then reload your Meet tabs."),
                Space(10),Box(Label(MeetRegistration.Folder,13,Ink,480,true),Paper,10,Pad(12,10))):
                Stack(Label("Connect Chrome on this PC",16,Ink,610),Space(6),
                    Reading("Choose whether to record every Google Meet call or ask each time."),
                    Space(15),Note("Zarez uses speaker names and activity cues during recording. Caption text stays in the tab. The selected audio output includes sound from other apps."));
            var panel=Stack(behavior,
                other?MarginOf(Label("Chrome is connected to a different Zarez installation. Switching will replace that connection.",13,Warn,500,true),0,10):null,
                error!=""?MarginOf(Label(error,13,Warn,500,true),0,10):null,Space(18),controls);
            Dialog("googleMeet","Google Meet",panel,555,()=>{if(route=="settings")Render();},redraw);
        }
    }
}
