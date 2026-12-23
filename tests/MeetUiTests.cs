#if WINDOW_TESTS
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private sealed class TestMeet : IMeetLink
        {
            internal readonly List<string> Sent=new List<string>();
            internal bool Closed;
            public void Send(string state)
            {
                if(Closed)throw new Exception("Message after disconnect");
                Sent.Add(state);
            }
            public void End(string state){Send(state);Closed=true;}
        }
        private async Task CheckGoogleMeet()
        {
            void Expect(bool ok,string reason){if(!ok)throw new Exception(reason);}
            void Done(string answer){RecordingComplete(answer);recordingWorker?.Dispose();RecordingDone();}
            void Live(int time,bool paused=false)=>RecordingProgress("Live\t"+time+"\t6120\t273\t"+(paused?"P":"R"));
            void Ready(){Receive(new Message{sessionPermit="ok"});}
            machine=Example();started=true;
            MeetRegistration.TestConnection=false;
            string request=null,command=null;
            TestCapture=value=>request=value;TestSignal=value=>command=value;
            var state=read("installed");state.Find("speech-multi").installed=1;state.settings.continuous=1;
            Receive(new Message{state=state});
            LoadEndpoints("Output\tout\t1\tHeadphones\nMic\tin\t1\tUSB mic\n");
            Go("recordings",false);
            await shot("meet-sources");click("Google Meet");
            Expect(sheet=="googleMeet","No setup dialog");
            await shot("meet-connect");Dismiss();

            var ignored=new TestMeet();
            GoogleMeetSetup();AcceptMeet(ignored);
            Expect(ignored.Closed && ignored.Sent.Single()=="busy","Modal interference");
            Dismiss();
            var initial=new TestMeet();
            meetingMic=true;AcceptMeet(initial);
            Expect(!meetingMic && initial.Sent.Single()=="setup" && request==null,"Connection captured audio or kept previous mic");
            MeetReceived(initial,"tile","Stale");
            Expect(meetEvidence==null && meetTalker=="","Collected a name at setup");
            click("Long dictation");
            Expect(initial.Closed&&initial.Sent.Last()=="closed"&&meetLink==null&&!meetingMode,"Mode switch leaked link");
            var link=new TestMeet();
            AcceptMeet(link);
            Expect(meetingMode && meetLink==link && request==null,"Review should only open setup");
            var second=new TestMeet();AcceptMeet(second);
            Expect(second.Sent.Single()=="busy"&&meetLink==link,"Another tab took over");
            click("Include microphone");
            Width=640;Height=555;await Task.Delay(180);await shot("meet-ready-compact");
            Expect(scroll.ScrollableHeight==0,"Linked setup does not fit");
            click("Start recording");Expect(request==null,"Bypassed existing audio reservation");
            Ready();
            Expect(request.StartsWith("Capture\tmeeting\tspeech-multi\ten")&&request.EndsWith("\tout\tin\t\t0\t"),"Wrong capture request");
            Live(1000);
            Expect(link.Sent.Last()=="recordingMic","No microphone indicator for manual recording");
            void Hint(int at,string kind,string name){Live(at);MeetReceived(link,kind,name);}
            Hint(1120,"tile","Josip");Hint(2160,"tile","Josip");
            Expect(meetDisplay.Text=="Josip","No live speaker");
            await shot("meet-live-compact");
            Width=1090;Height=782;await Task.Delay(180);await shot("meet-live");
            MeetReceived(initial,"tile","Wrong call");
            MeetLost(initial);
            Expect(meetTalker=="Josip"&&command==null,"Stale link changed the recording");
            Hint(4600,"caption","Ana Horvat");Hint(5620,"caption","Ana Horvat");
            Hint(7900,"tile","Ivan");Hint(8600,"overlap","");Hint(9100,"tile","Ivan");
            Live(11000);click("Pause");Live(11100,true);
            Expect(link.Sent.Last()=="paused"&&meetTalker=="","Pause retained speaker");
            int before=meetEvidence.Count;
            MeetReceived(link,"caption","Private");
            Expect(meetEvidence.Count==before,"Kept a cue while paused");
            click("Resume");Live(11100);
            Hint(14200,"tile","Lee");Hint(15240,"tile","Lee");
            Hint(901120,"tile","Robin");Hint(902000,"tile","Robin");
            MeetReceived(link,"end","");
            Expect(link.Closed&&link.Sent.Last()=="finishing"&&command=="finish"&&meetLink==null,"Leaving failed to stop");
            RecordingProgress("Processing\n");
            RecordingProgress("Step\t0\t900000\t905000");
            RecordingProgress("Part\t0\t900000\n1000\t1\tOne.\n1300\t-1\tMine.\n4200\t2\tTwo.\n7800\t3\tOverlap.\n11000\t4\tPaused.\n14000\t5\tThree.\n20000\t1\tNo indicator.\n");
            RecordingProgress("Step\t900000\t905000\t905000");
            RecordingProgress("Part\t900000\t905000\n1000\t1\tAnother section.\n");
            Done("Complete\n");
            Expect(HasRecordingDraft&&meetEvidence==null&&recordingParts.Count==2,"No linked draft");
            Expect(CurrentPart.Matched==3&&CurrentPart.Remote==6,"Incorrect attribution count");
            var text=RecordingExport();
            foreach(string row in new[]{"Josip: One.","Microphone: Mine.","Ana Horvat: Two.","Speaker 3: Overlap.",
                "Speaker 4: Paused.","Lee: Three.","Speaker 1: No indicator.","Robin: Another section."})
                Expect(text.Contains(row),"Missing "+row+" in "+text);
            Expect(!text.Contains("Private")&&!text.Contains("Stale")&&!text.Contains("Wrong call"),"Unrelated meeting name in draft");
            await shot("meet-draft");
            var blocked=new TestMeet();AcceptMeet(blocked);
            Expect(blocked.Sent.Single()=="busy"&&RecordingExport()==text,"Lost existing draft");
            CurrentPart.Rename(new Dictionary<string,string>{{"Josip","Joe"}});
            Expect(RecordingExport().Contains("Joe: One."),"Corrections to linked labels failed");
            AbortRecording("",false);
            var cancelled=new TestMeet();AcceptMeet(cancelled);click("Start recording");MeetLost(cancelled);
            Expect(!SessionActive&&meetLink==null&&meetEvidence==null,"Lost tab during reservation");
            Ready();
            Expect(recordingWorker==null,"Late permit opened a capture");
            var interrupted=new TestMeet();AcceptMeet(interrupted);click("Start recording");Ready();Live(1400);
            command=null;MeetLost(interrupted);Expect(command=="finish","Lost browser did not stop");
            RecordingProgress("Processing\n");RecordingProgress("Part\t0\t1400\n200\t1\tShort.\n");Done("Complete\n");
            Expect(sessionWarning.Contains("disconnected")&&RecordingExport().Contains("Speaker 1: Short."),"Lost partial call on disconnect");
            AbortRecording("",false);
            var manual=new TestMeet();AcceptMeet(manual);click("Disconnect");
            click("Start meeting");Ready();Live(1200);MeetLost(manual);
            Expect(recordStage==RecordStage.Listening && !meetRecording,"A stale tab stopped a manual recording");
            AbortRecording("",false);

            var cues=new MeetTimeline();
            cues.Add(1000,"tile","One");cues.Add(1090,"tile","One");
            Expect(cues.Match(1000,8000)==null,"Flickering indicator assigned a turn");
            cues.Add(1740,"tile","One");
            Expect(cues.Match(1000,8000)=="One"&&cues.Match(1000,1320)==null,"Bad time bounds");
            cues.Add(2020,"caption","Two");
            Expect(cues.Match(1000,8000)==null,"Conflicting observations selected a name");
            Expect(MeetingText.Format("0\t-2\tHi.\n9000\t-1\tHello.",out var sides)=="Call: Hi.\r\n\r\nMicrophone: Hello."&&sides.Length==2&&
                MeetingText.Format("0\t-2\tHi.",out var alone)=="Hi."&&alone.Length==0,"Call audio next to a microphone needs a label");
            var collision=MeetingText.Format("0\t1\tA\n5000\t2\tB",out var names,(a,b)=>"Sam");
            Expect(!collision.Contains("Sam")&&names.Length==2,"Merged distinct speakers with the same name");
            foreach(string input in new[]{"", " ","Joe\nSpeaker X","Name: label","\u202Etext","Speaker 5","Microphone","unclear",new string('x',49)})
                Expect(!MeetWire.ValidName(input),"Unsafe speaker name");
            Expect(MeetWire.ValidName("Mia Čović")&&MeetWire.ValidName("王妍"),"International names");
            Console.WriteLine("Google Meet consent, captions, duplicate tabs, compact layout, pause, loss, delayed permission, overlaps, names, sections, draft preservation and manual isolation passed.");

            // These controls use an in-memory preference in the test executable.
            var sent=new List<string>();
            TestSend=fields=>sent.Add(String.Join("/",fields));
            request=command=null;
            Go("googleMeet",false);
            Expect(sheet=="googleMeet" && tab=="Meetings","Tray shortcut did not open the Meet settings");
            click("Connect Chrome");
            Expect(MeetRegistration.ReadMode()==MeetWire.Mode.Ask,"Connected in automatic mode");
            await shot("meet-auto-off");
            var off=new TestMeet();AcceptMeet(off,true);
            Expect(off.Sent.Single()=="offer" && request==null,"Automatic startup without opt-in");
            click("Record every call");
            Expect(MeetRegistration.ReadMode()==MeetWire.Mode.Output,"Automatic output selection");
            await shot("meet-auto-on");
            click("Include my microphone");
            Expect(MeetRegistration.ReadMode()==MeetWire.Mode.WithMic,"Separate microphone opt-in");
            Width=640;Height=555;await Task.Delay(175);await shot("meet-auto-compact");
            click("Include my microphone");
            Dismiss();Width=1090;Height=782;await Task.Delay(175);await shot("meet-auto-settings");
            var inputs="Output\tother\t0\tSpeakers\nOutput\tout\t1\tHeadphones\nMic\tin\t1\tUSB mic\n";
            LoadEndpoints(inputs);
            sessionOutput=sessionOutputs.Last();
            GoogleMeetSetup();
            var unconfirmed=new TestMeet();AcceptMeet(unconfirmed,true);
            Expect(sheet==null,"Saved Meet settings blocked first call");
            Expect(unconfirmed.Sent.Single()=="ready" && request==null && sessionOutput.Id=="out","Started before final presence");
            MeetLost(unconfirmed);
            MeetReceived(unconfirmed,"present","");
            Expect(!SessionActive&&request==null,"Stale presence opened a recorder");
            var disabled=new TestMeet();AcceptMeet(disabled,true);
            MeetRegistration.TestMode=MeetWire.Mode.Ask;
            MeetReceived(disabled,"present","");
            Expect(!SessionActive && disabled.Closed && request==null,"Disabled preference did not cancel startup");
            MeetRegistration.TestMode=MeetWire.Mode.Output;
            var revoked=new TestMeet();AcceptMeet(revoked,true);MeetReceived(revoked,"present","");
            MeetRegistration.TestMode=MeetWire.Mode.Ask;Ready();
            Expect(request==null && !SessionActive && revoked.Closed && sent.Contains("endSession"),"Revoked reservation opened devices");
            MeetRegistration.TestMode=MeetWire.Mode.Output;
            var missing=new TestMeet();data.Find("speech-multi").installed=0;
            AcceptMeet(missing,true);
            Expect(missing.Sent.Single()=="needsSetup" && request==null,"Missing model");
            data.Find("speech-multi").installed=1;
            sessionOutputs=Array.Empty<Endpoint>();
            var noOutput=new TestMeet();AcceptMeet(noOutput,true);
            Expect(noOutput.Sent.Single()=="needsSetup"&&request==null,"Missing output");
            LoadEndpoints(inputs);
            MeetRegistration.TestMode=MeetWire.Mode.WithMic;
            pref.mic="disconnected";
            var noMic=new TestMeet();AcceptMeet(noMic,true);
            Expect(noMic.Sent.Single()=="needsSetup"&&request==null,"Fell back to a different microphone");
            pref.mic="in";MeetRegistration.TestMode=MeetWire.Mode.Output;
            var denied=new TestMeet();AcceptMeet(denied,true);MeetReceived(denied,"present","");
            RecordingPermit("Finish the current task first.");
            Expect(denied.Sent.Last()=="waiting"&&!denied.Closed&&!SessionActive&&request==null,"Busy recorder opened audio");
            Expect(sent.Any(c=>c.StartsWith("sessionAlert/Google Meet is waiting")),"No Windows notification while waiting");
            await Task.Delay(1300);
            Expect(denied.Sent.Last()=="ready","A denied call was not tried again");
            MeetLost(denied);
            // Dialogs and other tasks neither block nor end an automatic call.
            live=new Message{live="recording"};
            Go("settings",false);tab="General";Render();
            Dialog("confirm","Open dialog",Label("Text"));
            var dictating=new TestMeet();AcceptMeet(dictating,true);
            Expect(dictating.Sent.Single()=="waiting","No wait during a dictation");
            live=new Message{live="idle"};await Task.Delay(1300);
            Expect(dictating.Sent.Last()=="ready"&&route=="settings"&&sheet=="confirm","Automatic setup changed the page");
            MeetReceived(dictating,"present","");Ready();Live(900);
            Expect(dictating.Sent.Last()=="recording"&&route=="settings"&&sheet=="confirm","Automatic recording needs the Recordings page");
            Dismiss();MeetReceived(dictating,"end","");Done("Error\nNo speech detected.");
            Expect(!SessionActive&&meetLink==null,"Empty call left a session");request=null;Go("recordings",false);
            var automatic=new TestMeet();AcceptMeet(automatic,true);MeetReceived(automatic,"present","");
            Expect(recordStage==RecordStage.Reserving && sent.Last()=="beginSession/meet" && request==null,"No background reservation");
            Ready();Live(1000);MeetReceived(automatic,"present","");
            Expect(request.EndsWith("\tout\t\t\t0\t")&&!meetingMic && automatic.Sent.Last()=="recording","Unrequested microphone or missed auto-start");
            var overlap=new TestMeet();AcceptMeet(overlap,true);
            Expect(overlap.Sent.Single()=="busy" && meetLink==automatic,"A second auto join replaced the first");
            MeetReceived(automatic,"end","");
            RecordingProgress("Processing\n");RecordingProgress("Part\t0\t2000\n100\t1\tFirst call.\n");Done("Complete\n");
            CurrentPart.Notes="First note.";recordTab=1;
            var firstDraft=RecordingExport();
            request=null;
            MeetRegistration.TestMode=MeetWire.Mode.WithMic;
            pref.mic="in";
            var another=new TestMeet();AcceptMeet(another,true);
            Expect(keptDrafts.Count==1 && HasUnsavedRecordings,"First draft lost on rejoin");
            MeetReceived(another,"present","");Ready();Live(1000);
            Expect(request.EndsWith("\tout\tin\t\t0\t") && meetingMic && another.Sent.Last()=="recordingMic","Automatic microphone selection");
            MeetLost(another);
            RecordingProgress("Processing\n");RecordingProgress("Part\t0\t2500\n100\t1\tSecond call.\n");Done("Complete\n");
            Expect(RecordingExport().Contains("Second call.") && !RecordingExport().Contains("First note."),"Mixed meetings");
            click("Edit");
            var editor=recordingEditor;
            double originalHeight=editor.Height;
            Height-=130;await Task.Delay(140);
            Expect(editor==recordingEditor && editor.Height<originalHeight,"Transcript did not fit a shorter window");
            Height+=130;await Task.Delay(150);
            Expect(editor==recordingEditor && editor.Height==originalHeight,"Transcript did not expand on restore");
            await shot("meet-auto-next");
            click("Drafts (2)");await shot("meet-auto-drafts");
            click("Recording 2");
            Expect(RecordingExport()==firstDraft && recordTab==1,"Earlier notes were not restored");
            recordingDirty=false;
            Expect(HasUnsavedRecordings && !MayCloseRecordings(true) && sheet=="recordClose","Other unsaved draft unprotected");
            click("Review drafts");click("Recording 1");
            Expect(RecordingExport().Contains("Second call.") && recordingDirty,"Could not return to the later call");
            AbortRecording("",false);
            click("Drafts (1)");click("Recording 1");
            Expect(RecordingExport()==firstDraft && !recordingDirty && !HasUnsavedRecordings,"Wrong saved state");
            AbortRecording("",false);
            var prior=new TestMeet();AcceptMeet(prior,true);MeetReceived(prior,"present","");Ready();Live(1000);
            MeetReceived(prior,"end","");
            request=null;
            var canceled=new TestMeet();AcceptMeet(canceled,true);
            Expect(canceled.Sent.Single()=="waiting","No wait while stopping");
            RecordingProgress("Processing\n");MeetReceived(canceled,"present","");MeetLost(canceled);
            Expect(canceled.Closed && recordStage==RecordStage.Decoding && request==null,"Cancel interrupted previous transcript");
            var queued=new TestMeet();AcceptMeet(queued,true);
            Expect(queued.Sent.Single()=="waiting" && request==null,"No wait while decoding");
            RecordingProgress("Part\t0\t2200\n100\t1\tPrior call.\n");Done("Complete\n");
            Expect(queued.Sent.Last()=="ready" && request==null && keptDrafts.Count==1,"Did not recheck after decoding");
            MeetReceived(queued,"present","");Ready();Live(1000);
            Expect(queued.Sent.Last()=="recordingMic" && request!=null,"Queued recording failed");
            MeetLost(queued);AbortRecording("",false);
            click("Drafts (1)");click("Recording 1");
            Expect(RecordingExport().Contains("Prior call."),"Waiting replaced a prior transcript");
            AbortRecording("",false);
            click("Google Meet");click("Record every call");
            Expect(MeetRegistration.ReadMode()==MeetWire.Mode.Ask,"Turning off kept a microphone preference");
            click("Record every call");click("Disconnect");
            Expect(!MeetRegistration.IsCurrent && MeetRegistration.ReadMode()==MeetWire.Mode.Ask,"Disconnect kept auto recording");
            Dismiss();
            Console.WriteLine("Automatic Meet setup, registration ownership, disabled and revoked states, final presence, device defaults, microphone opt-in, multiple drafts, consecutive calls, waiting, cancellation and close protection passed.");
        }
    }
}
#endif
