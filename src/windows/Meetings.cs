using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

namespace VoiceDesktop
{
    // The recordings library: autosave, the list, search and questions.
    // Without a library folder, recordings stay in memory as before.
    internal sealed partial class Desk
    {
        private Library library;
        private SavedRecording currentRecord;
        private bool recordSetup,asking;
        private readonly DispatcherTimer saveTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1.2)};
        private string libraryQuery="",askedQuestion="";
        private int libraryShown=40;
        private List<Library.Hit> askHits,askResults;
        private string recordingNotes="";
        private readonly List<SavedMark> recordingMarks=new List<SavedMark>();
        private bool Autosave=>library!=null&&library.Options.autosave;
        private bool ShowsSetup=>library==null||recordSetup||meetLink!=null;

        private void OpenLibrary(string folder)
        {
            library=new Library(folder);
            library.Load();
            saveTimer.Tick+=(s,e)=>StoreRecording();
            foreach(var item in library.Items.Where(i=>!i.Done&&i.parts.Length==0&&!i.HasNotes&&!library.Recoverable(i)).ToArray())
                library.Delete(item); // Stopped before anything reached the disk.
            int open=library.Items.Count(library.Recoverable);
            if(open>0)Notify(open==1?"An interrupted recording can be finished in Recordings.":
                open+" interrupted recordings can be finished in Recordings.");
            ExportWaiting();
        }
        private void CreateRecord()
        {
            currentRecord=null;
            if(!Autosave)return;
            var model=RecordingModel;
            var item=library.Create(recordingStarted);
            item.meeting=meetingMode;item.linked=meetRecording;
            item.model=model.key;item.language=CaptureLanguage(model);
            item.clean=SpeechModels.HasStyle(model)&&pref.clean!=0;
            if(jobVerb=="Import"){item.imported=true;item.title=Path.GetFileNameWithoutExtension(importFile);}
            if(library.Save(item))currentRecord=item;
            else sessionWarning="Zarez could not create a folder for this recording. Export the text when it is done.";
        }
        // The current text as plain data, for saving and for export.
        private SavedRecording ComposeRecord()
        {
            var item=currentRecord??new SavedRecording{started=recordingStarted.ToString("o",Inv),meeting=meetingMode,linked=meetRecording};
            item.duration=elapsedSession;item.warning=sessionWarning;
            item.notes=recordingNotes;item.marks=recordingMarks.ToArray();
            item.parts=recordingParts.Select(p=>new SavedPart{from=p.From,to=p.To,matched=p.Matched,remote=p.Remote,
                text=p.Text,notes=p.Notes,source=p.Source,times=p.Times,names=p.Names}).ToArray();
            return item;
        }
        private bool StoreRecording()
        {
            saveTimer.Stop();
            // Transcribing again replaces the old text only once it is complete.
            if(currentRecord==null||SessionActive&&jobVerb=="Restore")return false;
            if(!library.Save(ComposeRecord()))
            {
                sessionNotice="Zarez could not save this recording. Check free disk space.";
                return false;
            }
            recordingDirty=false;
            if(currentRecord.Done)ExportMeeting(currentRecord,false);
            return true;
        }
        private void SettleRecord()
        {
            if(currentRecord==null){ExportMeeting(ComposeRecord(),true);return;}
            currentRecord.state=recordingParts.Count==0||library.Spooled(currentRecord)?"open":"done";
            StoreRecording();
            if(currentRecord.Done)ExportMeeting(currentRecord,true);
        }
        private void DeleteRecord()
        {
            var item=currentRecord;
            saveTimer.Stop();currentRecord=null;
            if(item!=null&&!library.Delete(item))Notify("Some recording files could not be removed. Try again in Recordings.");
        }
        private void LoadRecord(SavedRecording item)
        {
            recordingParts.Clear();recordingMarks.Clear();
            recordingParts.AddRange(item.parts.Select(p=>new RecordingPart{From=p.from,To=p.to,Matched=p.matched,Remote=p.remote,
                Text=p.text,Notes=p.notes,Source=p.source,Times=p.times,Names=p.names}));
            recordingMarks.AddRange(item.marks);
            recordingNotes=item.notes;sessionWarning=item.warning;sessionNotice="";
            meetingMode=item.meeting;meetRecording=item.linked;
            recordingStarted=item.Started;elapsedSession=item.duration;
            sectionIndex=0;recordTab=0;editRecording=false;
            currentRecord=item;
        }
        private void OpenRecord(SavedRecording item,Library.Hit hit=null,int tab=0,int section=0)
        {
            if(SessionActive||meetLink!=null){Notify("Finish the current recording first.");return;}
            if(readingDevices)StopWorker();
            LeaveRecord();
            if(HasRecordingDraft)return;
            if(item.parts.Length==0){UnfinishedRecord(item);return;}
            LoadRecord(item);
            recordStage=RecordStage.Review;recordingDirty=false;
            recordTab=tab;
            sectionIndex=Math.Min(section,recordingParts.Count-1);
            if(hit!=null){sectionIndex=Math.Min(hit.Index,recordingParts.Count-1);jumpTo=hit.Turn.Text;jumpTime=hit.Turn.At;}
            if(route!="recordings")Go("recordings");
            else Render(true);
        }
        // Back to the list. Text that cannot reach the disk stays in memory.
        private void LeaveRecord()
        {
            StopPlayback();
            KeepDraft();
            recordSetup=false;
        }
        private void UnfinishedRecord(SavedRecording item)
        {
            bool audio=library.Recoverable(item),saved=library.Items.Contains(item);
            string notes=NotesText(item.notes,item.marks);
            Dialog("recordUnfinished",item.Title,Stack(
                Reading(audio?"This recording has no finished transcript. Its audio is still on this PC, so Zarez can transcribe it.":
                    saved?"This recording ended before any text was saved.":
                    "This recording ended before any text was saved. Copy your notes to keep them."),
                notes.Length==0?null:MarginOf(Pair(Label("My notes",14,Ink,600),
                    Tool("copy","Copy notes",()=>Send("copy",notes))),0,14,0,6),
                notes.Length==0?null:Box(Reading(notes),Tint,10,All(12)),Space(20),
                Pair(saved?Act("Delete",()=>{Dismiss();RemoveRecord(item);},"trash-2",false,true):null,
                    audio?MarginOf(Act("Finish transcription",()=>{Dismiss();TranscribeAgain(item,item.model,item.language);},"rotate-ccw",true),9):null)),470);
        }
        private void RemoveRecord(SavedRecording item)=>
            ConfirmRecording("recordDelete","Delete this recording?","The transcript, notes and any audio of “"+item.Title+"” will be removed from this PC."+(item.exported.Length>0?" The exported file stays.":""),
                "Delete",()=>{
                    if(item==currentRecord){StopPlayback();ClearRecording();}
                    if(!library.Delete(item))Notify("The recording could not be removed. Try again.");
                    Render(true);
                });
        private void ClearRecording()
        {
            saveTimer.Stop();currentRecord=null;recordingEditor=null;
            recordingParts.Clear();recordingMarks.Clear();recordingNotes="";
            recordStage=RecordStage.Setup;recordingDirty=false;
            sectionIndex=elapsedSession=recordTab=0;sessionWarning=sessionNotice="";
            meetRecording=editRecording=recordSetup=false;
        }
        private void RenameRecord()
        {
            var item=currentRecord;
            if(item==null)return;
            var field=Input(item.title,"Recording title");
            field.MaxLength=120;
            void Save()
            {
                item.title=field.Text.Trim();
                Dismiss();recordingDirty=true;Render();
            }
            field.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Save();}};
            Dialog("recordRename","Recording title",Stack(Field(field,item.Kind),Space(18),
                Pair(Link("Cancel",Dismiss),Act("Save title",Save,null,true))),430);
            field.Focus();field.SelectAll();
        }

        // Finish an interrupted recording, or read kept audio again with
        // another model or language.
        private void TranscribeAgain(SavedRecording item,string model,string language)
        {
            var voice=data.Find(model)??MeetingModel;
            if(!CanStartJob())return;
            if(voice?.Local!=true){Notify("Download "+ModelName(voice)+" in Models, then try again.");return;}
            if(item!=currentRecord)LeaveRecord();
            else if(recordingDirty&&!StoreRecording()){Notify(sessionNotice);return;}
            LoadRecord(item);
            jobModel=voice;jobLanguage=SpeechModels.Matches(voice,language)?language:null;
            StartJob("Restore");
            if(route!="recordings")Go("recordings");
        }
        private bool CanStartJob()
        {
            if(!SessionActive&&!busy&&!AnyDownload&&!readingDevices&&recordingWorker==null&&!preparing)return true;
            Notify("Finish the current task first.");
            return false;
        }
        private string importFile="";
        private void ImportRecording()
        {
            if(!CanStartJob())return;
            var picker=new OpenFileDialog{Title="Import audio or video",CheckFileExists=true,
                Filter="Audio and video|*.mp3;*.m4a;*.wav;*.mp4;*.mkv;*.mov;*.wma;*.aac;*.flac;*.wmv;*.webm;*.ogg;*.avi|All files|*.*"};
            if(picker.ShowDialog(this)==true)ImportOptions(picker.FileName);
        }
        private void ImportOptions(string path,bool talk=true,bool redraw=false)
        {
            var model=talk?MeetingModel:DictationModel;
            var modes=Segment(new[]{"Conversation","One speaker"},talk?0:1,i=>ImportOptions(path,i==0,true),"import");
            modes.Width=280;modes.HorizontalAlignment=HorizontalAlignment.Left;
            var start=Act("Transcribe",()=>{
                Dismiss();
                if(!CanStartJob())return;
                LeaveRecord();
                if(HasRecordingDraft)return;
                importFile=path;meetingMode=talk;
                jobModel=model;
                StartJob("Import");
            },"text-check",true);
            start.IsEnabled=model?.Local==true;
            var voice=model==null?"No speech model":ModelName(model)+(model.Local?"":" · Not installed");
            Dialog("recordImport","Import recording",Stack(Label(Path.GetFileName(path),15,Ink,610,true),Space(14),modes,Space(12),
                Note(voice+". "+(talk?SpeechModels.HasSpeakers(model)?"Speakers are separated and timed.":"This model adds times but does not separate speakers.":
                    "The text becomes one document.")),Space(6),
                Note("Files can be up to two hours long. The original stays where it is."),Space(20),
                Pair(Link("Cancel",Dismiss),start)),480,redraw:redraw);
        }

        // Search and questions
        private void AskLibrary(string question)
        {
            question=question.Trim();
            if(question.Length==0||SessionActive)return;
            askedQuestion=question;
            askHits=Library.Find(library.Items,question,24);
            askResults=askHits.Take(5).ToList();
            if(askHits.Count>1&&NotesWriter?.Local==true&&data.lab.runtime!=0&&!busy&&!AnyDownload&&recordingWorker==null&&!preparing&&!HasRecordingDraft)
            {
                asking=reservingNotes=true;
                recordStage=RecordStage.Reserving;
                ArmRecordingTimeout(12);
                Send("beginSession","notes");
            }
            Render(true);
        }
        private string AskRequest()=>"Ask\t"+(data.cpu!=0?"1":"0")+"\n"+OneLine(askedQuestion)+"\n"+
            String.Join("\n",askHits.Select(h=>(h.Turn.Who.Length>0?h.Turn.Who+": ":"")+Cut(OneLine(h.Turn.Text),600)));
        private static string OneLine(string text)=>System.Text.RegularExpressions.Regex.Replace(text,@"\s+"," ").Trim();
        private static string Cut(string text,int length)=>text.Length<=length?text:text.Substring(0,length)+"…";
        private void AskAnswered(string rows)
        {
            var picked=rows.Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries).Select(r=>RecordingNumber(r)).ToArray();
            if(picked.Any(i=>i<1||i>askHits.Count))throw new InvalidDataException();
            if(picked.Length>0)askResults=picked.Select(i=>askHits[i-1]).ToList();
        }
        private void CloseAnswers()
        {
            if(asking)AbortRecording("",true);
            askResults=askHits=null;askedQuestion="";
            Render(true);
        }

        private static string DayName(DateTime day)=>day.Date==DateTime.Today?"Today":day.Date==DateTime.Today.AddDays(-1)?"Yesterday":
            day.ToString(day.Year==DateTime.Today.Year?"dddd, d MMMM":"d MMMM yyyy",Inv);
        private static string LengthOf(int ms)=>ms<60000?Math.Max(1,ms/1000)+" s":ms<3600000?ms/60000+" min":ms/3600000+" h "+ms/60000%60+" min";
        private FrameworkElement LibraryPage()
        {
            var fresh=Act("New recording",()=>{recordSetup=true;EnterRecordings();Render(true);},"plus",true);
            var import=Act("Import",ImportRecording,"file-text");
            Help(import,"Transcribe an audio or video file");
            var page=Stack(Header("Recordings",Inline(import,MarginOf(fresh,9))));
            if(sessionNotice.Length>0)page.Children.Add(MarginOf(Label(sessionNotice,13,Warn,510,true),0,0,0,12));
            if(keptDrafts.Count>0)page.Children.Add(MarginOf(DraftButton(),0,0,0,8));
            if(library.Items.Count==0)
            {
                page.Children.Add(ListPanel(Stack(Space(34),Center(new Glyph("headphones",30,Muted)),Space(14),
                    Center(Label("No recordings yet",18,Ink,620)),Space(7),
                    Center(Label("Record a meeting, dictate something long, or import a file.",13.5,Muted,450,true)),Space(36)),18,Pad(20,10)));
                if(library.Damaged>0)page.Children.Add(MarginOf(Note(DamagedText),2,12));
                return page;
            }
            var list=Stack();
            var field=Input(libraryQuery,"Search recordings");
            search=field;
            var ask=Act("Ask",()=>AskLibrary(field.Text),"text-check");
            Help(ask,"Find the passages that answer a question");
            void Fill()
            {
                list.Children.Clear();
                if(askResults!=null){list.Children.Add(Answers());return;}
                string query=libraryQuery.Trim(),day="";
                int shown=0,total=0;
                foreach(var item in library.Items)
                {
                    var snippet=Library.Snippet(item,query,out var hit);
                    if(snippet==null)continue;
                    if(++total>libraryShown)continue;
                    if(day!=DayName(item.Started)){day=DayName(item.Started);list.Children.Add(Section(day));}
                    list.Children.Add(MarginOf(LibraryRow(item,snippet,hit,++shown),0,0,0,8));
                }
                if(total==0)list.Children.Add(MarginOf(Note("No recording mentions “"+query+"”. Ask finds related passages instead."),2,18));
                if(total>shown)list.Children.Add(Link("Show more",()=>{libraryShown+=40;Render();},"chevron-down"));
            }
            field.TextChanged+=(s,e)=>{
                libraryQuery=field.Text;libraryShown=40;
                if(askResults!=null&&!asking){askResults=askHits=null;askedQuestion="";}
                Fill();
            };
            field.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;AskLibrary(field.Text);}};
            meters.Add(()=>ask.IsEnabled=!SessionActive);
            page.Children.Add(Row((Field(field,"Search, or ask what was agreed"),-1),(MarginOf(ask,9),0)));
            page.Children.Add(MarginOf(list,0,compact?4:8));
            if(library.Damaged>0)page.Children.Add(MarginOf(Note(DamagedText),2,12));
            Fill();
            return page;
        }
        private string DamagedText=>library.Damaged==1?"One recording could not be read. Its folder was left untouched.":
            library.Damaged+" recordings could not be read. Their folders were left untouched.";
        private Button LibraryRow(SavedRecording item,string snippet,Library.Hit hit,int number)
        {
            var facts=new List<string>{item.Started.ToString("HH:mm",Inv)};
            if(item.duration>0)facts.Add(LengthOf(item.duration));
            if(item.title.Length>0)facts.Add(item.Kind);
            var people=item.People.ToArray();
            if(people.Length>0)facts.Add(String.Join(", ",people.Take(4))+(people.Length>4?" +"+(people.Length-4):""));
            var title=Pair(Label(item.Title,15,Ink,620),!item.Done&&item!=currentRecord?MarginOf(Pill("Not finished",Tint,Main),10):null);
            var body=Label(snippet,13,Muted,430,true);
            body.MaxHeight=38;body.TextTrimming=TextTrimming.CharacterEllipsis;
            var content=Stack(title,Space(4),Label(String.Join("   ·   ",facts),12.5,Muted,500),snippet.Length==0?null:MarginOf(body,0,6));
            return Touch(content,()=>OpenRecord(item,hit),"Open recording "+number,Paper,Soft,13,Pad(16,13),Edge);
        }
        private FrameworkElement Answers()
        {
            var list=Stack(Space(8),Pair(Label("Passages for “"+askedQuestion+"”",15,Ink,620,true),
                Link("Close",CloseAnswers,"x")),Space(4));
            if(askResults.Count==0)list.Children.Add(Note("Nothing in your recordings matches these words."));
            else list.Children.Add(Note(asking?"Choosing the best passages…":"Original words from your transcripts. Open one to see what came before."));
            list.Children.Add(Space(10));
            int number=0;
            foreach(var hit in askResults)
            {
                var from=hit.Item.Title+"   ·   "+hit.Item.Started.ToString("d MMM yyyy",Inv)+(hit.Turn.At>=0?"   ·   "+SessionTime(hit.Turn.At):"");
                var content=Stack(hit.Turn.Who.Length>0?MarginOf(Label(hit.Turn.Who,13,Main,620),0,0,0,3):null,
                    Label(Cut(hit.Turn.Text,600),14,Ink,430,true),Space(6),Label(from,12.5,Muted,500));
                list.Children.Add(MarginOf(Touch(content,()=>{
                    if(asking)AbortRecording("",true);
                    OpenRecord(hit.Item,hit);
                },"Open passage "+(++number),Paper,Soft,13,Pad(16,13),Edge),0,0,0,8));
            }
            return list;
        }

        // Browser-only capture needs a program name. The Meet link always
        // comes from Chrome. Other calls use the first browser that is open.
        private static readonly string[] browsers={"chrome","msedge","brave","firefox","opera","vivaldi"};
        private string BrowserProgram()
        {
            if(library?.Options.browserOnly!=true||!meetingMode)return "";
            if(meetLink!=null)return "chrome.exe";
            foreach(var name in browsers)
            {
                var running=Process.GetProcessesByName(name);
                foreach(var p in running)p.Dispose();
                if(running.Length>0)return name+".exe";
            }
            return "";
        }
        private FrameworkElement RecordingStorage()
        {
            var options=library.Options;
            FrameworkElement Choice(string label,bool on,Action<bool> set,string detail)=>Item(label,Toggle(on,label,value=>{
                set(value);
                if(!library.SaveOptions())Notify("The setting could not be saved. Check the Zarez folder.");
                Render();
            }),detail);
            return Stack(Section("Recordings on this PC"),Group(
                Choice("Save recordings automatically",options.autosave,v=>options.autosave=v,"Keeps transcripts and notes in the Zarez folder."),
                options.autosave?Choice("Protect against crashes",options.protect,v=>options.protect=v,
                    "Writes audio to disk while recording and removes it after transcription."):null,
                options.autosave?Choice("Keep audio",options.keepAudio,v=>options.keepAudio=v,
                    "Play any line again later. About 115 MB per hour."):null,
                Choice("Record only the browser",options.browserOnly,v=>options.browserOnly=v,
                    "Leaves out music and other apps. Needs Windows 10 version 2004 or later."),
                Item("Recordings folder",Link("Open folder",OpenRecordingsFolder,"external-link"))),
                Section("Export"),Group(ExportChoices().ToArray()));
        }
        private void OpenRecordingsFolder()
        {
            try
            {
                Directory.CreateDirectory(library.Root);
                Process.Start(new ProcessStartInfo(library.Root){UseShellExecute=true});
            }
            catch(Exception e) when(Library.FileError(e)||e is System.ComponentModel.Win32Exception){Notify("Could not open the recordings folder.");}
        }
    }
}
