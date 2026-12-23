using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private enum RecordStage { Setup, Reserving, Starting, Listening, Paused, Stopping, Decoding, Retry, Review, Drafting }
        private sealed class RecordingPart
        {
            internal int From,To;
            internal int Matched,Remote;
            internal string Text="",Notes="",Source="";
            internal string[] Names=Array.Empty<string>();
            internal int[] Times;
            internal void Edit(string text)
            {
                Times=Turn.Realign(Text,Times,text);
                Text=text;
            }
            internal string Range=>SessionTime(From)+" – "+SessionTime(To);
            internal bool Outdated=>Notes.Length>0&&Source!=Text;
            internal void Rename(Dictionary<string,string> names)
            {
                Text=MeetingText.Rename(Text,names);
                Source=MeetingText.Rename(Source,names);
                // Update attributed quotes in notes while preserving edits.
                var lines=Notes.Split('\n');
                for(int i=0;i<lines.Length;i++)
                    if(lines[i].StartsWith("- "))lines[i]="- "+MeetingText.Rename(lines[i].Substring(2),names);
                Notes=String.Join("\n",lines);
                Names=Names.Select(n=>names.TryGetValue(n,out var name)?name:n).ToArray();
            }
        }
        private readonly List<RecordingPart> recordingParts=new List<RecordingPart>();
        private readonly DispatcherTimer recordingTimeout=new DispatcherTimer();
        private RecordStage recordStage;
        private bool meetingMode=true,meetingMic,editRecording,lockPaused,unsavedRecording,reservingNotes,recordingPermit;
        private bool recordingDirty
        {
            get=>unsavedRecording;
            set
            {
                if(value&&currentRecord!=null)saveTimer.Start();
                if(unsavedRecording==value)return;
                unsavedRecording=value;
                Send("sessionDraft",HasUnsavedRecordings?1:0);
            }
        }
        private bool sessionPausing,sessionResuming,pauseOnStart,resumeWhenPaused,discardOnClose,readingDevices;
        // Capture records devices, Restore reads audio left on disk and Import
        // reads a media file. All three produce the same sections.
        private string jobVerb="Capture",jobLanguage;
        private Model jobModel;
        private int loadedAudio,totalAudio,recordTab;
        private RecordingPart[] draftSections=Array.Empty<RecordingPart>();
        private int draftingNumber;
        private string sessionKey,sessionLanguage,sessionNotice="",sessionWarning="",sessionDownload="";
        private Endpoint[] sessionOutputs=Array.Empty<Endpoint>(),sessionInputs=Array.Empty<Endpoint>();
        private Endpoint sessionOutput,sessionInput;
        private MeetingSession recordingWorker;
        private int elapsedSession,sectionStart,sectionEnd,sectionIndex,jobId,outputPeak,micPeak;
        private bool SessionActive=>recordStage!=RecordStage.Setup && recordStage!=RecordStage.Review;
        private bool HasRecordingDraft=>recordStage==RecordStage.Review&&recordingParts.Count!=0;
        private RecordingPart CurrentPart=>recordingParts[sectionIndex];
        private bool SessionMic=>!meetingMode||meetingMic;
        private bool AnyDownload=>pending.Length>0||transfer.Length>0;
        private Model NotesWriter=>data.Find(Catalog.DefaultWriter);
        private Model MeetingModel=>data.Find(library?.Options.model??"")??data.Find("speech-multi");
        private Model RecordingModel=>jobModel??(meetingMode?MeetingModel:DictationModel);
        private Model DictationModel=>data.Find(sessionKey)??ActiveVoice??data.speech.models.FirstOrDefault(x=>x.Local)??
            Plan?.Speech(data.speech.models,null,CurrentLanguage)??data.Find(Catalog.DefaultSpeech);
        private static string SessionTime(int ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(@"h\:mm\:ss");
        private string CaptureLanguage(Model model)
        {
            if(SpeechModels.Codes(model).Length==1)return "en";
            if(SpeechModels.ImplicitLanguage(model))return "auto";
            var chosen=jobLanguage??(meetingMode?library?.Options.language:null);
            if(chosen!=null && SpeechModels.Matches(model,chosen))return chosen;
            if(sessionLanguage!=null && SpeechModels.Matches(model,sessionLanguage))return sessionLanguage;
            return SpeechModels.Matches(model,CurrentLanguage)?CurrentLanguage:"auto";
        }
        private string CaptureRequest()
        {
            var m=RecordingModel;
            bool devices=jobVerb=="Capture",keep=library?.Options.keepAudio==true;
            string folder=currentRecord!=null&&(!devices||keep||library.Options.protect)?library.Folder(currentRecord):"";
            return String.Join("\t",jobVerb,meetingMode?"meeting":"dictation",m.key,CaptureLanguage(m),
                (jobVerb=="Restore"?currentRecord.clean:SpeechModels.HasStyle(m)&&pref.clean!=0)?"1":"0",data.cpu!=0?"1":"0",
                devices&&meetingMode?sessionOutput.Id:"",devices&&SessionMic?sessionInput.Id:"",folder,keep?"1":"0",
                devices?BrowserProgram():jobVerb=="Import"?importFile:"");
        }
        private void EndJob()
        {
            jobVerb="Capture";jobModel=null;jobLanguage=null;asking=false;
            loadedAudio=totalAudio=0;
        }
        private void EnterRecordings()
        {
            if(HasRecordingDraft||SessionActive||!ShowsSetup)return;
#if !WINDOW_TESTS
            CheckHardware();
            RefreshEndpoints();
#endif
        }
        private void SelectRecording(bool meeting)
        {
            if(SessionActive||HasRecordingDraft)return;
            if(!meeting && LinkedNow)DetachMeet();
            recordSetup=true;
            meetingMode=meeting;sessionNotice=sessionWarning="";
            if(route!="recordings")Go("recordings");
            else Render();
        }
        private void RefreshEndpoints()
        {
            if(recordingWorker!=null||SessionActive||HasRecordingDraft)return;
            sessionNotice="";
            // A failed refresh must not reuse an earlier call's default devices.
            sessionOutputs=sessionInputs=Array.Empty<Endpoint>();
            readingDevices=true;
            RunCapture("Devices");
        }
        private void LoadEndpoints(string content)
        {
            sessionOutputs=Endpoint.Read(content,"Output");
            sessionInputs=Endpoint.Read(content,"Mic");
            Endpoint Pick(Endpoint[] devices,Endpoint prior,string preferred=null)
            {
                if(prior!=null)return devices.FirstOrDefault(d=>d.Id==prior.Id);
                return devices.FirstOrDefault(d=>d.Id==preferred)??devices.FirstOrDefault();
            }
            bool hadOutput=sessionOutput!=null,hadInput=sessionInput!=null;
            sessionOutput=Pick(sessionOutputs,sessionOutput);
            sessionInput=Pick(sessionInputs,sessionInput,pref.mic);
            if((meetingMode&&hadOutput&&sessionOutput==null)||(SessionMic&&hadInput&&sessionInput==null))
                sessionNotice="A selected device disconnected. Choose a device before recording.";
            if(sessionInput==null)meetingMic=false;
        }

        private void DownloadRecordingModel(Model m)
        {
            if(AnyDownload||SessionActive||m==null||m.Local)return;
            sessionNotice="";
            sessionDownload=m.key;
            Install(m,"installModel");
            if(pending!=m.key)sessionDownload="";
            Render();
        }
        private void RecordingDownload(Message message)
        {
            if(message.labInstalled==null&&message.labInstallError==null&&message.labDownload==null)return;
            if(sessionDownload.Length>0 && (message.labInstalled==sessionDownload||message.modelKey==sessionDownload||
                (message.labDownload==""&&pending.Length==0)))
            {
                if(message.labInstallError!=null)sessionNotice=installError;
                sessionDownload="";
            }
            if(route=="recordings"&&!SessionActive&&
                (message.labDownload==null||message.labDownload==""||!sessionTransferShown))
                Render();
        }
        private bool ReadyToRecord=>!busy&&(!AnyDownload||AutomaticMeet)&&!readingDevices&&RecordingModel?.Local==true&&
            (!meetingMode||sessionOutput!=null)&&(!SessionMic||sessionInput!=null)&&data.speech.vc!=0&&data.speech.runtime!=0;
        private void BeginRecording()
        {
            if(SessionActive||busy||AnyDownload&&!AutomaticMeet||readingDevices||recordingWorker!=null)return;
            if(!ReadyToRecord||recordStage!=RecordStage.Setup)return;
            meetRecording=meetingMode && LinkedNow;
            recordingStarted=DateTime.Now;
            recordingNotes="";recordingMarks.Clear();
            elapsedSession=0;
            StartJob("Capture");
        }
        private void StartJob(string verb)
        {
            jobVerb=verb;
            if(verb!="Capture")meetRecording=verb=="Restore"&&meetRecording;
            if(verb=="Import"){recordingStarted=DateTime.Now;recordingNotes="";recordingMarks.Clear();elapsedSession=0;}
            meetEvidence=verb=="Capture"&&meetRecording?new MeetTimeline():null;
            recordingParts.Clear();sectionIndex=recordTab=0;
            sectionStart=sectionEnd=outputPeak=micPeak=sessionOutputHeard=sessionMicHeard=0;
            sessionPausing=sessionResuming=pauseOnStart=lockPaused=editRecording=false;
            sessionWarning="";recordingDirty=false;
            Reserve(false);
        }
        private void DraftNotes()
        {
            if(SessionActive||busy||AnyDownload||readingDevices||recordingWorker!=null||!HasRecordingDraft||!meetingMode)return;
            draftSections=recordingParts.Where(p=>!String.IsNullOrWhiteSpace(p.Text)).Take(16).ToArray();
            if(draftSections.Length==0){Notify("Enter a transcript before drafting a recap.");return;}
            if(draftSections.Any(p=>Encoding.UTF8.GetByteCount(p.Text)>128*1024||p.Text.Contains('\0')))
            {Notify("Check the length and contents of the selected transcript.");return;}
            draftingNumber=1;
            Reserve(true);
        }
        private void Reserve(bool notes)
        {
            sessionNotice="";
            reservingNotes=notes;
            recordStage=RecordStage.Reserving;
            ArmRecordingTimeout(12);
            UpdateRecording(true);
            Send("beginSession",notes?"notes":AutomaticMeet?"meet":"record");
        }
        private void RecordingPermit(string result)
        {
            if(recordStage!=RecordStage.Reserving)
            {
                if(result=="ok"&&!recordingPermit)Send("endSession");
                return;
            }
            recordingTimeout.Stop();
            if(AutomaticMeet && (result!="ok" || MeetRegistration.ReadMode()!=meetMode))
            {
                if(result=="ok")Send("endSession");
                meetRecording=false;meetEvidence=null;recordStage=RecordStage.Setup;
                if(result=="ok")AutomaticUnavailable();
                else WaitForRecorder();
                return;
            }
            if(result!="ok")
            {
                draftSections=Array.Empty<RecordingPart>();
                if(asking)recordStage=RecordStage.Setup;
                else if(jobVerb=="Restore"&&!reservingNotes)ReopenRecord(result);
                else
                {
                    if(!reservingNotes){meetEvidence=null;meetRecording=false;}
                    sessionNotice=result;
                    recordStage=reservingNotes?RecordStage.Review:RecordStage.Setup;
                }
                EndJob();
                UpdateRecording();return;
            }
            recordingPermit=true;
            recordStage=reservingNotes?RecordStage.Drafting:RecordStage.Starting;
            if(!reservingNotes&&jobVerb!="Restore")CreateRecord();
            if(jobVerb=="Import"&&currentRecord==null)
            {
                recordStage=RecordStage.Setup;
                sessionNotice=library.Options.autosave?sessionWarning:"Turn on “Save recordings automatically” in Settings to import files.";
                sessionWarning="";EndJob();EndRecordingPermit();UpdateRecording();return;
            }
            var request=asking?AskRequest():reservingNotes?"Draft\t"+(data.cpu!=0?"1":"0")+"\n"+
                String.Join("\0",draftSections.Select(p=>p.Text)):CaptureRequest();
            RunCapture(request);
        }
        private void EndRecordingPermit()
        {
            if(!recordingPermit)return;
            recordingPermit=false;
            Send("endSession");
        }
        private void ArmRecordingTimeout(int seconds)
        {
            recordingTimeout.Stop();
            recordingTimeout.Tick-=RecordingTimedOut;
            recordingTimeout.Tick+=RecordingTimedOut;
            recordingTimeout.Interval=TimeSpan.FromSeconds(seconds);
            recordingTimeout.Start();
        }
        private void RecordingTimedOut(object sender,EventArgs e)
        {
            recordingTimeout.Stop();
            AbortRecording("Zarez could not complete this step. Please try again.",true);
        }
        private void UpdateRecording(bool change=false)
        {
            if(!closing&&route=="recordings")Render(change);
        }

#if WINDOW_TESTS
        private Action<string> TestCapture;
        private Action<string> TestSignal;
#endif
        private async void RunCapture(string request)
        {
            int id=++jobId;
            var work=new MeetingSession();
            recordingWorker=work;
            ArmRecordingTimeout(recordStage==RecordStage.Drafting?360:30);
            UpdateRecording();
#if WINDOW_TESTS
            if(TestCapture!=null){TestCapture(request);return;}
#endif
            try
            {
                string result=await work.Start(request,packet=>{
                    if(!Dispatcher.HasShutdownStarted)Dispatcher.Invoke(()=>{
                        if(id==jobId&&!closing)RecordingProgress(packet);
                    });
                });
                if(id==jobId&&!closing)RecordingComplete(result);
            }
            catch(Exception e) when(e is IOException || e is InvalidOperationException || e is InvalidDataException ||
                e is Win32Exception || e is UnauthorizedAccessException || e is ArgumentException || e is TaskCanceledException)
            {
                if(id==jobId&&!closing)
                {
                    work.Abort();
                    RecordingFailure("The recording helper stopped. Check your Zarez installation and audio devices.");
                }
            }
            finally
            {
                work.Dispose();
                if(id==jobId&&!closing)RecordingDone();
            }
        }
        private void RecordingDone()
        {
            bool automaticDevices=readingDevices && AutomaticMeet;
            if(!readingDevices && meetRecording && recordStage!=RecordStage.Drafting)
            {
                if(!meetWaiting)DetachMeet(recordStage==RecordStage.Setup?"error":"finishing");
                meetEvidence=null;
                if(recordStage==RecordStage.Setup)meetRecording=false;
            }
            recordingTimeout.Stop();recordingWorker=null;readingDevices=false;
            draftSections=Array.Empty<RecordingPart>();
            EndRecordingPermit();
            Title=Pack.Name;
            if(sheet=="recordDiscard"||sheet=="recordClose")Dismiss();
            EndJob();
            if(meetWaiting)SetupLinkedMeet();
            if(automaticDevices)PrepareAutomaticMeet();
            UpdateRecording();
        }
        private void RecordingFailure(string error)
        {
            if(asking){recordStage=RecordStage.Setup;return;}
            if(recordStage==RecordStage.Drafting){sessionNotice=error;recordStage=RecordStage.Review;return;}
            if(jobVerb=="Restore"&&currentRecord!=null){ReopenRecord(error);return;}
            CaptureEnded(error);
        }
        // Keep whatever a stopped recording left behind: finished sections,
        // audio on disk, or both.
        private void CaptureEnded(string reason)
        {
            JoinDictation();
            sessionNotice=reason;
            bool audio=currentRecord!=null&&library.Recoverable(currentRecord);
            if(recordingParts.Count>0)
            {
                sessionWarning=audio?"Incomplete transcript. The audio is still on this PC.":"Incomplete recording. Only finished sections are available.";
                recordStage=RecordStage.Review;
                SettleRecord();
                return;
            }
            recordStage=RecordStage.Setup;
            if(audio)
            {
                SettleRecord();
                sessionNotice=(reason+" The audio is saved. Open the recording to finish it.").Trim();
                recordSetup=false;currentRecord=null;
            }
            else if(recordingNotes.Trim().Length>0||recordingMarks.Count>0)
            {
                // Notes typed during the recording outlive it.
                if(currentRecord!=null)SettleRecord();
                var item=currentRecord??ComposeRecord();
                recordSetup=false;currentRecord=null;
                UnfinishedRecord(item);
            }
            else DeleteRecord();
            sessionWarning="";recordingDirty=false;
        }
        private void ReopenRecord(string reason)
        {
            var item=currentRecord;
            LoadRecord(item);
            sessionNotice=reason;recordingDirty=false;
            recordStage=item.parts.Length>0?RecordStage.Review:RecordStage.Setup;
            if(recordStage==RecordStage.Setup){currentRecord=null;recordSetup=false;}
        }
        // Sections are an implementation detail for a solo dictation. One
        // document supports selecting and editing across any boundary.
        private void JoinDictation()
        {
            if(meetingMode||recordingParts.Count==0)return;
            // Only the start of each decoded section has a known time.
            foreach(var part in recordingParts.Where(p=>p.Times==null))
                part.Times=Turn.Paragraphs(part.Text).Select((p,i)=>i==0?part.From:-1).ToArray();
            if(recordingParts.Count<2)return;
            var result=new RecordingPart{From=recordingParts[0].From,To=recordingParts.Last().To,
                Text=String.Join("\r\n\r\n",recordingParts.Select(p=>p.Text)),Times=recordingParts.SelectMany(p=>p.Times).ToArray()};
            recordingParts.Clear();
            recordingParts.Add(result);sectionIndex=0;
        }
        private void RecordingComplete(string result)
        {
            int split=result.IndexOf('\n');
            if(split<0)throw new InvalidDataException();
            var body=result.Substring(split+1);
            switch(result.Substring(0,split))
            {
                case "Devices" when readingDevices:LoadEndpoints(body);break;
                case "Notes" when recordStage==RecordStage.Drafting:
                    var pieces=body.Split('\0');
                    if(pieces.Length!=draftSections.Length||pieces.Any(String.IsNullOrWhiteSpace))throw new InvalidDataException();
                    for(int i=0;i<draftSections.Length;i++)
                    {
                        draftSections[i].Source=draftSections[i].Text;
                        draftSections[i].Notes=pieces[i].Replace("\r\n","\n").Replace("\n","\r\n");
                    }
                    recordTab=1;editRecording=false;recordStage=RecordStage.Review;recordingDirty=true;break;
                case "Answer" when asking:
                    AskAnswered(body);recordStage=RecordStage.Setup;break;
                case "Complete":
                    if(body.Length>0)sessionWarning=body;
                    if(recordingParts.Count==0){RecordingFailure("No speech was detected.");break;}
                    JoinDictation();
                    sectionIndex=recordTab=0;editRecording=false;recordStage=RecordStage.Review;
                    SettleRecord();
                    if(route!="recordings"||!IsActive)
                    {
                        Notify("Transcript ready in Recordings.");
                        Send("sessionAlert","Transcript ready",SessionName+" · "+LengthOf(elapsedSession));
                    }
                    break;
                case "Error":RecordingFailure(body);break;
                default:throw new InvalidDataException();
            }
        }
        private static int RecordingNumber(string field)
        {
            if(!Int32.TryParse(field,out int number)||number<0||number>7200000)throw new InvalidDataException();
            return number;
        }
        private void RecordingProgress(string packet)
        {
            int line=packet.IndexOf('\n');
            var fields=(line==-1?packet:packet.Substring(0,line)).Split('\t');
            var body=line==-1?"":packet.Substring(line+1);
            switch(fields[0])
            {
                case "Live" when fields.Length==5:
                    if(recordStage==RecordStage.Stopping)return;
                    recordingTimeout.Stop();
                    elapsedSession=RecordingNumber(fields[1]);
                    outputPeak=Math.Min(32768,RecordingNumber(fields[2]));
                    micPeak=Math.Min(32768,RecordingNumber(fields[3]));
                    var next=fields[4]=="P"?RecordStage.Paused:RecordStage.Listening;
                    if(next!=recordStage)
                    {
                        recordStage=next;sessionPausing=sessionResuming=false;
                        MeetLive(next==RecordStage.Paused);
                        Send("sessionState",next==RecordStage.Paused?"paused":"recording");
                        UpdateRecording();
                        UpdateSidebar();
                    }
                    if(pauseOnStart&&next==RecordStage.Listening&&!sessionPausing)
                    {pauseOnStart=false;bool locked=lockPaused;RecordingControl("pause");lockPaused=locked;}
                    if(resumeWhenPaused&&next==RecordStage.Paused&&!sessionResuming)
                    {resumeWhenPaused=false;RecordingControl("resume");}
                    UpdateRecordingLevels();
                    return;
                case "Processing":
                    recordingTimeout.Stop();
                    if(LinkedNow && jobVerb=="Capture")DetachMeet("finishing");
                    if(body.Length>0)sessionWarning=body;
                    if(recordingDirty)StoreRecording();
                    recordStage=RecordStage.Decoding;
                    Title="Transcribing · "+Pack.Name;
                    Send("sessionState","processing");
                    break;
                case "Notice":
                    // For example, browser-only audio fell back to all sound.
                    sessionWarning=body;Notify(body);
                    Send("sessionAlert","Zarez recording",body);
                    break;
                case "Load" when fields.Length==3:
                    loadedAudio=RecordingNumber(fields[1]);
                    totalAudio=Int64.TryParse(fields[2],out var total)?(int)Math.Min(7200000,Math.Max(0,total)):0;
                    break;
                case "Draft" when fields.Length==3&&recordStage==RecordStage.Drafting:
                    draftingNumber=RecordingNumber(fields[1]);
                    ArmRecordingTimeout(360);
                    break;
                case "Step" when fields.Length==4:
                    recordStage=RecordStage.Decoding;sessionNotice="";
                    sectionStart=RecordingNumber(fields[1]);sectionEnd=RecordingNumber(fields[2]);
                    elapsedSession=Math.Max(elapsedSession,RecordingNumber(fields[3]));
                    break;
                case "Part" when fields.Length==3:
                    // Skip empty sections but retain the actual time range on
                    // each scored section. Do not shift later timestamps.
                    if(String.IsNullOrWhiteSpace(body))return;
                    var item=new RecordingPart{From=RecordingNumber(fields[1]),To=RecordingNumber(fields[2])};
                    if(meetingMode&&meetEvidence!=null)MatchMeet(item,body);
                    else item.Text=meetingMode?MeetingText.Format(body,out item.Names,starts:t=>item.Times=t.Select(n=>n+item.From).ToArray()):body.Trim();
                    recordingParts.Add(item);
                    if(jobVerb!="Restore")recordingDirty=true;
                    return;
                case "Retry":
                    recordStage=RecordStage.Retry;sessionNotice=body;
                    Send("sessionAlert","Transcription paused","Open Zarez to retry this section.");break;
                default:throw new InvalidDataException();
            }
            UpdateRecording();
        }
        private void RecordingControl(string action)
        {
            if(action=="quit")
            {
                if(!SessionActive&&MayCloseRecordings(true))
                {
                    // A Save can finish while the tray request is in flight.
                    Send("sessionDraft",0);
                    Send("quit");
                }
                return;
            }
            if(action=="lock")
            {
                if(recordStage==RecordStage.Starting||sessionResuming){pauseOnStart=lockPaused=true;return;}
                if(recordStage!=RecordStage.Listening||sessionPausing)return;
                action="pause";lockPaused=true;
            }
            else if(action=="unlock")
            {
                // Resume only what the lock paused, never a deliberate pause.
                if(!lockPaused)return;
                lockPaused=false;
                if(pauseOnStart){pauseOnStart=false;return;}
                if(sessionPausing){resumeWhenPaused=true;return;}
                action="resume";
            }
            else lockPaused=resumeWhenPaused=false;
            if(recordingWorker==null)return;
            switch(action)
            {
                case "finish" when recordStage==RecordStage.Listening||recordStage==RecordStage.Paused:
                    recordStage=RecordStage.Stopping;
                    ArmRecordingTimeout(25);
                    break;
                case "pause" when recordStage==RecordStage.Listening&&!sessionPausing:
                    sessionPausing=true;break;
                case "resume" when recordStage==RecordStage.Paused&&!sessionResuming:
                    sessionResuming=true;break;
                case "retry" when recordStage==RecordStage.Retry:
                    recordStage=RecordStage.Decoding;sessionNotice="";break;
                default:return;
            }
            try
            {
#if WINDOW_TESTS
                if(TestSignal!=null)TestSignal(action);
                else
#endif
                if(action=="finish")recordingWorker.Stop();
                else if(action=="pause")recordingWorker.Pause();
                else recordingWorker.Resume();
            }
            catch(Exception e) when(e is IOException||e is InvalidOperationException)
            {
                // There can be a final device-loss or limit response already
                // in the output pipe. Leave the reader alive for it.
                ArmRecordingTimeout(20);
            }
            UpdateRecording();
        }

        private void StopWorker()
        {
            recordingTimeout.Stop();++jobId;
            draftSections=Array.Empty<RecordingPart>();
            var work=recordingWorker;recordingWorker=null;
            work?.Abort();
#if WINDOW_TESTS
            if(TestCapture!=null)work?.Dispose();
#endif
            readingDevices=false;
            if(recordStage==RecordStage.Reserving)Send("endSession");
            EndRecordingPermit();
        }
        private void AbortRecording(string reason,bool keepCompleted)
        {
            var old=recordStage;
            bool capturing=SessionActive&&old!=RecordStage.Drafting&&!reservingNotes;
            if(!meetWaiting)DetachMeet();
            meetEvidence=null;
            StopWorker();
            Title=Pack.Name;
            if(asking)recordStage=RecordStage.Setup;
            else if(capturing&&jobVerb=="Restore"&&currentRecord!=null)ReopenRecord(reason);
            else if(!keepCompleted)
            {
                if(capturing)DeleteRecord();
                ClearRecording();
                sessionNotice=reason;
            }
            else if(capturing)CaptureEnded(reason);
            else
            {
                recordStage=recordingParts.Count>0?RecordStage.Review:RecordStage.Setup;
                sessionNotice=reason;
            }
            if(recordStage==RecordStage.Setup)meetRecording=false;
            EndJob();
            UpdateRecording(true);
        }
        private void ConfirmRecording(string key,string title,string note,string label,Action proceed)
        {
            Dialog(key,title,Stack(Reading(note),Space(22),Pair(Link("Cancel",Dismiss),
                Act(label,()=>{Dismiss();proceed();},null,true,true))),455);
        }
        private void DiscardRecording()
        {
            if(recordStage==RecordStage.Drafting){AbortRecording("",true);return;}
            if(recordStage==RecordStage.Review&&!recordingDirty){AbortRecording("",false);return;}
            ConfirmRecording("recordDiscard",HasRecordingDraft?"Clear this draft?":"Discard recording?",
                HasRecordingDraft?"Unsaved text and notes will be removed.":jobVerb=="Restore"?"Zarez stops transcribing. The recording and its audio stay as they were.":
                "All audio and text from this recording will be removed.",
                "Discard",()=>AbortRecording("",false));
        }
        private bool MayCloseRecordings(bool quit=false)
        {
            if(!SessionActive&&recordingDirty)StoreRecording();
            if(discardOnClose||(!SessionActive&&!HasUnsavedRecordings))return true;
            if(sheet=="recordClose")return false;
            if(sheet=="details")Dismiss();
            if(sheet!=null)Dismiss();
            if(SessionActive)
            {
                bool kept=currentRecord!=null&&(library.Options.protect||library.Options.keepAudio);
                if(kept)ConfirmRecording("recordClose","Close this window?",
                    "The current session stops. Audio recorded so far stays on this PC, and you can finish the transcript later. Minimize Zarez to keep recording.",
                    "Stop and close",()=>{discardOnClose=true;Close();});
                else ConfirmRecording("recordClose","Close this window?",
                    "Closing stops the current session and discards all unsaved recordings and drafts. You can minimize Zarez to keep working.",
                    "Discard and close",()=>{discardOnClose=true;Close();});
                return false;
            }
            if(keptDrafts.Any(d=>d.Unsaved))
            {
                void DiscardAll()
                {
                    discardOnClose=true;
                    Dismiss();
                    if(quit){Send("sessionDraft",0);Send("quit");}
                    else Close();
                }
                void Review()
                {
                    Dismiss();
                    if(route!="recordings")Go("recordings");
                    ShowDrafts();
                }
                Dialog("recordClose","Unsaved recordings",Stack(
                    Reading("Review your drafts and save the ones you want to keep. Closing Zarez discards all unsaved transcripts and notes."),
                    Space(20),Pair(Link("Cancel",Dismiss),Inline(Act("Discard all",DiscardAll,null,false,true),
                        MarginOf(Act("Review drafts",Review,null,true),8)))),520);
                return false;
            }
            void Complete(bool save)
            {
                if(save&&!SaveRecording())return;
                Dismiss();
                if(quit)
                {
                    AbortRecording("",false);
                    Send("quit");
                }
                else {discardOnClose=true;Close();}
            }
            var discard=Act("Discard",()=>Complete(false),null,false,true);
            var saveDraft=Act(quit?"Save and quit":"Save and close",()=>Complete(true),"arrow-down-to-line",true);
            Dialog("recordClose","Save your "+(meetingMode?"meeting":"dictation")+"?",
                Stack(Reading("This draft is only in memory. Save a text file to keep the transcript"+
                    (meetingMode?" and notes.":".")),Space(22),
                    Pair(Link("Cancel",Dismiss),Inline(discard,MarginOf(saveDraft,10)))),478);
            return false;
        }
        private void CloseRecordings()
        {
            DetachMeet();meetEvidence=null;StopPlayback();
            bool open=SessionActive&&!reservingNotes&&jobVerb!="Restore";
            StopWorker();
            if(currentRecord!=null&&open)SettleRecord();
            FinishExports();
            recordingParts.Clear();
            keptDrafts.Clear();
        }
        private bool RecordingKeys(KeyEventArgs e)
        {
            if(!HasRecordingDraft||Keyboard.Modifiers!=ModifierKeys.Control||(e.Key!=Key.S&&e.Key!=Key.E))return false;
            e.Handled=true;
            if(e.Key==Key.S)SaveRecording();
            else {editRecording=!editRecording;Render();}
            return true;
        }
    }
}
