using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private TextBox recordingEditor;
        private double RecordingEditorHeight=>Math.Max(132,Math.Min(610,ActualHeight-(compact?382:400)));
        private bool EditingRecording=>route=="recordings"&&(HasRecordingDraft||recordStage==RecordStage.Listening||recordStage==RecordStage.Paused)&&recordingEditor?.IsKeyboardFocusWithin==true;

        // A new linked call can arrive while the last transcript is still
        // open. Preserve text and editing state in this window, never audio.
        private sealed class KeptDraft
        {
            internal RecordingPart[] Parts;
            internal bool Meeting,Linked,Unsaved;
            internal int Index,Duration,Tab;
            internal string OwnNotes;
            internal SavedMark[] Marks;
            internal SavedRecording Record;
            internal DateTime Started;
            internal string Warning;
            internal string Title=>Meeting?(Linked?"Google Meet":"Meeting"):"Long dictation";
        }
        private DateTime recordingStarted=DateTime.Now;
        private readonly List<KeptDraft> keptDrafts=new List<KeptDraft>();
        private bool HasUnsavedRecordings=>recordingDirty||keptDrafts.Any(d=>d.Unsaved);
        private KeptDraft Snapshot()=>new KeptDraft{
            Parts=recordingParts.ToArray(),Index=sectionIndex,Meeting=meetingMode,Linked=meetRecording,
            Started=recordingStarted,Duration=elapsedSession,Tab=recordTab,Unsaved=recordingDirty,Warning=sessionWarning,
            OwnNotes=recordingNotes,Marks=recordingMarks.ToArray(),Record=currentRecord
        };
        private void KeepDraft()
        {
            if(!HasRecordingDraft)return;
            // Saved text is in the library already. Anything else, including
            // a save that failed, stays in this window.
            if(currentRecord==null||recordingDirty&&!StoreRecording())keptDrafts.Add(Snapshot());
            meetingMic=false;
            ClearRecording();
        }
        private void OpenDraft(KeptDraft draft)
        {
            if(SessionActive||LinkedNow||!keptDrafts.Contains(draft))return;
            if(readingDevices)StopWorker();
            KeepDraft();
            keptDrafts.Remove(draft);
            recordingParts.AddRange(draft.Parts);
            recordStage=RecordStage.Review;meetingMode=draft.Meeting;meetRecording=draft.Linked;
            recordingStarted=draft.Started;elapsedSession=draft.Duration;sectionIndex=draft.Index;
            recordTab=draft.Tab;editRecording=false;sessionWarning=draft.Warning;sessionNotice="";
            recordingNotes=draft.OwnNotes;recordingMarks.AddRange(draft.Marks);currentRecord=draft.Record;
            recordingDirty=draft.Unsaved;
            UpdateRecording(true);
        }
        private Button DraftButton()=>Link("Drafts ("+(keptDrafts.Count+(HasRecordingDraft?1:0))+")",ShowDrafts,"history");
        private void ShowDrafts()
        {
            if(SessionActive||LinkedNow)return;
            var list=Stack(Note("Save each recording you want to keep before closing Zarez."),Space(12));
            var current=HasRecordingDraft?Snapshot():null;
            var choices=keptDrafts.ToList();
            if(current!=null)choices.Add(current);
            int index=0;
            foreach(var draft in choices.OrderByDescending(d=>d.Started))
            {
                bool selected=draft==current;
                string detail=draft.Started.ToString("MMM d, HH:mm:ss",Inv)+"   ·   "+SessionTime(draft.Duration)+
                    (draft.Unsaved?"   ·   Unsaved":"   ·   Saved");
                var info=Stack(Label(draft.Title,14,Ink,610),Space(4),Label(detail,13,Muted,450,true));
                var row=Pair(info,selected?new Glyph("check",17,Main):null);
                list.Children.Add(Touch(row,()=>{Dismiss();if(!selected)OpenDraft(draft);},
                    "Recording "+(++index),selected?Tint:Clear,Soft,10,Pad(12,11)));
            }
            Dialog("recordingDrafts","Recording drafts",list,485);
        }

        private void RecordingSections()
        {
            var list=Stack();
            for(int i=0;i<recordingParts.Count;++i)
            {
                int index=i;
                var part=recordingParts[index];
                bool selected=sectionIndex==i;
                var description=part.Text.Replace("\r","").Replace("\n"," ").Trim();
                var summary=Stack(Label(part.Range,14,Ink,600),Space(5),Label(description,13,Muted,420));
                var row=Pair(summary,selected?MarginOf(new Glyph("check",18,Main),12):null);
                list.Children.Add(Touch(row,()=>{sectionIndex=index;sessionNotice="";Dismiss();Render();},
                    "Section "+(i+1),selected?Tint:Clear,Soft,9,Pad(12,12)));
            }
            Dialog("recordSections","Sections",list,568);
        }
        private void RenameSpeakers()
        {
            if(!HasRecordingDraft||!meetingMode||CurrentPart.Names.Length==0)return;
            var part=CurrentPart;
            var names=new SpeakerNames(this,part.Names,recordingParts.Count>1);
            // An automatic call can close this transcript under the dialog.
            if(names.ShowDialog()!=true||!recordingParts.Contains(part))return;
            part.Rename(names.Names);
            recordingDirty=true;Render();
        }
        private void DraftRecordingNotes()
        {
            if(!HasRecordingDraft||!meetingMode||AnyDownload||busy)return;
            if(recordingParts.Any(p=>p.Notes.Length>0))
                ConfirmRecording("notesReplace","Replace this recap?","A new recap replaces the current one, including your edits.","Replace",DraftNotes);
            else DraftNotes();
        }
        private string RecordingExport(bool notesOnly=false)
        {
            var sections=new List<string>();
            foreach(var part in recordingParts)
            {
                if(notesOnly&&String.IsNullOrWhiteSpace(part.Notes))continue;
                var lines=new List<string>();
                if(meetingMode&&recordingParts.Count>1)lines.Add(part.Range);
                if(!notesOnly)lines.Add(part.Text);
                if(!String.IsNullOrWhiteSpace(part.Notes))
                    lines.Add((notesOnly?"":"Notes\r\n")+part.Notes);
                sections.Add(String.Join("\r\n\r\n",lines));
            }
            return String.Join("\r\n\r\n",sections);
        }
        private void CopyRecording()
        {
            string text=recordTab==1?RecapText():recordTab==2?MyNotesText():String.Join("\r\n\r\n",recordingParts.Select(
                p=>meetingMode&&recordingParts.Count>1?p.Range+"\r\n"+p.Text:p.Text));
            if(String.IsNullOrWhiteSpace(text)){Notify("Nothing to copy yet.");return;}
            try
            {
                Clipboard.SetText(text,TextDataFormat.UnicodeText);
                Notify(recordTab==1?"Recap copied.":recordTab==2?"Notes copied.":"Transcript copied.");
            }
            catch(ExternalException){Notify("Clipboard unavailable. Try again.");}
        }
        private bool SaveRecording()
        {
            if(!HasRecordingDraft)return false;
            var item=ComposeRecord();
            string name=item.title.Length>0?item.title:"Zarez "+SessionName;
            foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,' ');
            var dialog=new SaveFileDialog{
                Title="Export recording",DefaultExt=".txt",Filter=RecordingFile.Filter,
                FileName=name.Trim()+" "+recordingStarted.ToString("yyyy-MM-dd HH-mm",Inv),
                OverwritePrompt=true,AddExtension=true
            };
            if(dialog.ShowDialog(this)!=true)return false;
            string path=dialog.FileName;
            // The chosen type decides the format, even for a name with a dot.
            if(!RecordingFile.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
            {
                path+=RecordingFile.Extensions[Math.Max(0,Math.Min(RecordingFile.Extensions.Length,dialog.FilterIndex)-1)];
                // The save window only asked about the name without it.
                if(File.Exists(path)&&MessageBox.Show(this,Path.GetFileName(path)+" already exists.\nDo you want to replace it?","Export recording",
                    MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return false;
            }
            try
            {
                RecordingFile.Write(path,item);
                if(currentRecord==null)recordingDirty=false;
                sessionNotice="";
                Notify("Exported to "+Path.GetFileName(path)+".");
                return true;
            }
            catch(InvalidDataException){Notify("Subtitles need timestamps. Choose another format.");return false;}
            catch(Exception ex) when(ex is IOException||ex is UnauthorizedAccessException||
                ex is System.Security.SecurityException||ex is ArgumentException||ex is NotSupportedException)
            {Notify("Could not save this file. Choose another folder.");return false;}
        }

        // Recap: one list for the whole recording, grouped by kind.
        private static readonly string[] recapGroups={"Decisions","Tasks","Open questions","Key points"};
        private sealed class RecapRow
        {
            internal string Group,Text;
            internal int Part;
        }
        private List<RecapRow> RecapRows()
        {
            var rows=new List<RecapRow>();
            for(int i=0;i<recordingParts.Count;i++)
            {
                string group="Notes";
                foreach(var raw in recordingParts[i].Notes.Split('\n'))
                {
                    var line=raw.Trim();
                    if(line.Length==0)continue;
                    if(recapGroups.Contains(line)){group=line;continue;}
                    rows.Add(new RecapRow{Group=group,Text=line.StartsWith("- ")?line.Substring(2):line,Part=i});
                }
            }
            return rows;
        }
        private string RecapText()=>String.Join("\r\n\r\n",RecapRows().GroupBy(r=>r.Group)
            .OrderBy(g=>g.Key=="Notes"?-1:Array.IndexOf(recapGroups,g.Key))
            .Select(g=>g.Key+"\r\n"+String.Join("\r\n",g.Select(r=>"- "+r.Text))));
        private string MyNotesText()=>NotesText(recordingNotes,recordingMarks);
        private static string NotesText(string notes,IEnumerable<SavedMark> marks)=>String.Join("\r\n",new[]{notes.Trim()}.Where(n=>n.Length>0)
            .Concat(marks.Select(m=>"["+SessionTime(m.at)+"] "+(m.text.Length>0?m.text:"Bookmark"))));
        private FrameworkElement RecapView()
        {
            var list=Stack();
            foreach(var group in RecapRows().GroupBy(r=>r.Group).OrderBy(g=>g.Key=="Notes"?-1:Array.IndexOf(recapGroups,g.Key)))
            {
                list.Children.Add(MarginOf(Label(group.Key,14,Ink,640),0,list.Children.Count==0?0:16,0,5));
                foreach(var row in group)
                {
                    int colon=row.Text.IndexOf(": ",StringComparison.Ordinal);
                    var names=recordingParts[row.Part].Names;
                    string who=colon>0&&names.Contains(row.Text.Substring(0,colon))?row.Text.Substring(0,colon):"";
                    string quote=who.Length>0?row.Text.Substring(colon+2):row.Text;
                    var body=Stack(who.Length>0?MarginOf(Label(who,12.5,SpeakerColor(names,who),620),0,0,0,2):null,Label(quote,14.5,Ink,430,true));
                    list.Children.Add(Touch(body,()=>JumpToQuote(row.Part,quote),"Show in transcript: "+quote,Clear,Soft,9,Pad(11,7)));
                }
            }
            return ListPanel(list,14,Pad(15,15));
        }
        private string jumpTo="";
        private int jumpTime=-1;
        private void JumpToQuote(int part,string quote,int at=-1)
        {
            recordTab=0;editRecording=false;sectionIndex=part;jumpTo=quote;jumpTime=at;
            Render(true);
        }
        private void JumpToTime(int at)
        {
            int part=recordingParts.FindLastIndex(p=>p.From<=at);
            if(part<0)return;
            var turns=Turn.Read(recordingParts[part].Text,recordingParts[part].Times,recordingParts[part].Names);
            var turn=turns.LastOrDefault(t=>t.At>=0&&t.At<=at)??turns.FirstOrDefault();
            if(turn!=null)JumpToQuote(part,turn.Text,turn.At);
            if(player!=null)PlayFrom(at);
        }

        // Transcript for reading: time, speaker and words. Edit mode shows the
        // same section as plain text.
        private static readonly string[] voices={"#BD3814","#1F6B8F","#147452","#68559D","#8A5A00","#A33B6B"};
        private static readonly string[] voicesNight={"#F58A62","#7CC4E8","#6FD3A8","#B9A6F2","#E3B55C","#F096BF"};
        private static string SpeakerColor(string[] names,string who)
        {
            int index=Array.IndexOf(names,who);
            return who=="Microphone"||index<0?Muted:(Theme.Night?voicesNight:voices)[index%voices.Length];
        }
        private readonly List<(int at,Border row)> spokenRows=new List<(int,Border)>();
        private FrameworkElement TranscriptView(RecordingPart part)
        {
            var list=Stack();
            string last=null;
            bool heard=player!=null;
            Border target=null;
            foreach(var turn in Turn.Read(part.Text,part.Times,part.Names))
            {
                bool same=turn.Who==last;
                last=turn.Who;
                FrameworkElement time=Label(turn.At>=0?SessionTime(turn.At):"",12.5,Muted,500);
                if(heard&&turn.At>=0)
                {
                    int at=turn.At;
                    time=Touch(time,()=>PlayFrom(at),"Play from "+SessionTime(at),Clear,Tint,7,Pad(5,2));
                    time.HorizontalAlignment=HorizontalAlignment.Left;time.Margin=M(-5,-2);
                }
                time.VerticalAlignment=VerticalAlignment.Top;
                var words=Label(turn.Text,15,Ink,430,true);
                words.LineHeight=23;
                var body=Stack(turn.Who.Length>0&&!same?MarginOf(Label(turn.Who,13,SpeakerColor(part.Names,turn.Who),640),0,0,0,2):null,words);
                var row=Box(Row((MarginOf(time,0,turn.Who.Length>0&&!same?0:3),68),(body,-1)),Clear,8,Pad(9,same?3:7));
                if(jumpTo.Length>0&&(target==null||(jumpTime>=0&&turn.At==jumpTime))&&turn.Text.Contains(jumpTo))
                    target=row;
                if(turn.At>=0)spokenRows.Add((turn.At,row));
                list.Children.Add(row);
            }
            jumpTo="";jumpTime=-1;
            if(target!=null)
            {
                target.Background=B(Tint);
                target.Loaded+=(s,e)=>target.BringIntoView();
            }
            return ListPanel(list,14,Pad(compact?6:12,11));
        }

        // Playback of kept audio. Transcript times match the file.
        private AudioPlayer player;
        private bool playing;
        private readonly System.Windows.Threading.DispatcherTimer playClock=
            new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(200)};
        private Action playTick;
        private void PreparePlayback()
        {
            string file=currentRecord==null?null:library.AudioFile(currentRecord);
            if(file==null){StopPlayback();return;}
            if(player!=null)return;
            AudioPlayer opened;
            try{opened=new AudioPlayer(file);}
            catch(Exception e) when(e is IOException||e is InvalidDataException||e is UnauthorizedAccessException)
            {Notify("Zarez could not open the audio of this recording.");return;}
            player=opened;
            // The player reports from its own thread.
            void Done(Action then)=>Dispatcher.BeginInvoke(new Action(()=>{if(player==opened){SetPlaying(false);then?.Invoke();}}));
            opened.Ended+=()=>Done(null);
            opened.Failed+=()=>Done(()=>Notify("Windows could not play this audio. Check the output device."));
            playClock.Tick-=PlaybackMoved;playClock.Tick+=PlaybackMoved;
        }
        private void PlaybackMoved(object sender,EventArgs e)=>playTick?.Invoke();
        private void StopPlayback()
        {
            playClock.Stop();playTick=null;playing=false;
            player?.Dispose();player=null;
        }
        private void PlayFrom(int at)
        {
            if(player==null)return;
            player.Position=at;
            SetPlaying(true);
        }
        private void SetPlaying(bool on)
        {
            playing=on;
            if(on){player.Play();playClock.Start();}
            else {player.Pause();playClock.Stop();}
            playTick?.Invoke();
        }
        private FrameworkElement PlaybackBar()
        {
            int length=Math.Max(1,elapsedSession);
            var time=Label("",13,Muted,540);
            Typography.SetNumeralAlignment(time,FontNumeralAlignment.Tabular);
            var icon=new Border{Width=17,Height=17};
            var button=Touch(Center(icon),()=>SetPlaying(!playing),"Play or pause",Tint,Soft,18);
            button.Width=button.Height=36;
            var slider=new Slider{Minimum=0,Maximum=length,IsMoveToPointEnabled=true,VerticalAlignment=VerticalAlignment.Center,
                SmallChange=5000,LargeChange=15000,Focusable=true};
            AutomationProperties.SetName(slider,"Playback position");
            bool moving=false;
            slider.ValueChanged+=(s,e)=>{if(!moving&&player!=null){player.Position=(int)slider.Value;playTick?.Invoke();}};
            Border marked=null;bool shown=!playing;
            playTick=()=>{
                if(player==null)return;
                int at=player.Position;
                moving=true;slider.Value=Math.Min(length,at);moving=false;
                time.Text=SessionTime(at)+" / "+SessionTime(length);
                if(shown!=playing){shown=playing;icon.Child=new Glyph(playing?"pause":"play",17,Main);}
                var current=playing?spokenRows.LastOrDefault(r=>r.at<=at).row:null;
                if(current==marked)return;
                if(marked!=null)marked.Background=B(Clear);
                if(current!=null)current.Background=B(Tint);
                marked=current;
            };
            playTick();
            return ListPanel(Row((button,0),(MarginOf(slider,13,0,13),-1),(time,0)),14,Pad(13,8));
        }

        private FrameworkElement MyNotes()
        {
            var editor=Input(recordingNotes,"My notes",true,130);
            editor.MaxLength=0;editor.FontSize=15;
            recordingEditor=editor;
            editor.TextChanged+=(s,e)=>{recordingNotes=editor.Text;recordingDirty=true;};
            var page=Stack(Field(editor,"Your own notes for this recording."));
            if(recordingMarks.Count>0)
            {
                page.Children.Add(MarginOf(Label("Bookmarks",14,Ink,620),2,17,0,7));
                page.Children.Add(MarkList(true));
            }
            return page;
        }
        private FrameworkElement MarkList(bool jump)
        {
            var rows=new List<FrameworkElement>();
            foreach(var mark in recordingMarks.AsEnumerable().Reverse())
            {
                var item=mark;
                var words=Input(item.text,"Bookmark at "+SessionTime(item.at));
                words.MaxLength=300;
                words.TextChanged+=(s,e)=>{item.text=words.Text;recordingDirty=true;};
                FrameworkElement time=Label(SessionTime(item.at),13,Main,600);
                if(jump)time=Touch(time,()=>JumpToTime(item.at),"Go to "+SessionTime(item.at),Clear,Tint,8,Pad(8,6));
                rows.Add(MarginOf(Row((time,82),(Field(words,"Add a note"),-1),(MarginOf(Tool("trash-2","Remove bookmark",()=>{
                    recordingMarks.Remove(item);recordingDirty=true;Render();
                }),7),0)),0,5,0,5));
            }
            return Group(rows.ToArray());
        }

        private void RecordingMenu()
        {
            var item=currentRecord;
            var rows=Stack();
            void Add(string label,string icon,Action run,string detail=null)
            {
                var words=Stack(Label(label,14,Ink,560),detail==null?null:MarginOf(Label(detail,12.5,Muted,430,true),0,3));
                rows.Children.Add(Touch(Row((new Glyph(icon,17,Muted),31),(words,-1)),()=>{Dismiss();run();},label,Clear,Soft,10,Pad(12,11)));
            }
            Add("Rename","pen-line",RenameRecord);
            if(library.AudioFile(item)!=null||library.Spooled(item))
                Add("Transcribe again","rotate-ccw",()=>TranscribeOptions(item),"Use another model or language");
            if(library.AudioFile(item)!=null)Add("Delete audio only","headphones",()=>ConfirmRecording("audioDelete","Delete the audio?",
                "The transcript and notes stay. You can no longer play lines or transcribe again.","Delete audio",()=>{
                    StopPlayback();
                    if(!library.DeleteAudio(item))Notify("The audio could not be removed. Try again.");
                    Render();
                }));
            Add("Delete recording","trash-2",()=>RemoveRecord(item));
            Dialog("recordMenu",item.Title,rows,410);
        }
        private void TranscribeOptions(SavedRecording item)
        {
            var rows=Stack();
            foreach(var m in data.speech.models.Where(m=>m.Local))
            {
                var words=Stack(Label(ModelName(m),14,Ink,600,true),Space(3),Label(
                    (item.meeting?SpeechModels.HasSpeakers(m)?"Separates speakers · ":"No speaker separation · ":"")+SpeechModels.Coverage(m),13,Muted,430,true));
                rows.Children.Add(Touch(Pair(words,m.key==item.model?new Glyph("check",16,Main):null),()=>{
                    Dismiss();
                    if(SpeechModels.Codes(m).Length==1||SpeechModels.ImplicitLanguage(m))Again(m,"auto");
                    else LanguageDialog("againLanguage","Spoken language",m,item.language,code=>Again(m,code));
                },"Transcribe with "+ModelName(m),Clear,Soft,10,Pad(12,11)));
            }
            void Again(Model m,string code)=>ConfirmRecording("transcribeAgain","Replace this transcript?",
                "The new transcript and speaker names replace the current ones when it is complete. Your own notes stay.","Transcribe",
                ()=>TranscribeAgain(item,m.key,code));
            Dialog("transcribeOptions","Transcribe again",rows,500);
        }

        private FrameworkElement RecordingReview()
        {
            spokenRows.Clear();recordingEditor=null;
            if(sectionIndex>=recordingParts.Count)sectionIndex=0;
            var part=CurrentPart;
            bool several=recordingParts.Count>1,saved=currentRecord!=null,open=saved&&library.Recoverable(currentRecord);
            if(saved)PreparePlayback();
            FrameworkElement more;
            if(saved)more=Inline(keptDrafts.Count>0?MarginOf(DraftButton(),0,0,12):null,
                Link("All recordings",()=>{LeaveRecord();Render(true);},"arrow-left"),MarginOf(Link("More",RecordingMenu,"chevron-down"),5));
            else
            {
                var fresh=Link("New recording",DiscardRecording,"plus");
                more=keptDrafts.Count>0?Inline(DraftButton(),MarginOf(fresh,12)):fresh;
            }
            var heading=Header(saved?currentRecord.Title:SessionName,more);
            var labels=meetingMode?new[]{"Transcript","Recap","My notes"}:new[]{"Transcript","My notes"};
            int active=meetingMode?recordTab:recordTab==2?1:0;
            var tabs=Segment(labels,active,i=>{
                recordTab=meetingMode?i:i*2;editRecording=false;sessionNotice="";Render();
            },"sessionResult");
            tabs.Width=(compact?98:112)*labels.Length;
            tabs.HorizontalAlignment=HorizontalAlignment.Left;
            bool recap=meetingMode&&recordTab==1,mine=recordTab==2;
            var side=several&&!mine&&(!recap||editRecording)?Dropdown((sectionIndex+1)+" / "+recordingParts.Count+(compact?"":"    "+part.Range),null,
                "Choose section",RecordingSections):null;
            if(side!=null)side.MaxWidth=compact?110:320;
            var facts=saved?recordingStarted.ToString("d MMM yyyy, HH:mm",Inv)+"   ·   "+LengthOf(elapsedSession):SessionTime(elapsedSession)+" recorded";
            var meta=Label(facts,13.5,Muted,520);
            var bar=Pair(tabs,side??(FrameworkElement)meta);
            var caption=Label("",13,Muted,480,true);
            FrameworkElement action=null,body;
            bool noText=recordingParts.All(p=>String.IsNullOrWhiteSpace(p.Text));
            var edit=Link(editRecording?"Done":"Edit",()=>{editRecording=!editRecording;Render();},editRecording?"check":"pen-line");
            Help(edit,"Switch between reading and editing   ·   Ctrl+E");
            if(mine)body=MyNotes();
            else if(recap)
            {
                bool empty=RecapRows().Count==0;
                var draft=empty?Act("Draft recap",DraftRecordingNotes,"text-check",true):(Button)Link("Draft again",DraftRecordingNotes,"rotate-ccw");
                meters.Add(()=>draft.IsEnabled=!AnyDownload&&!busy&&!noText);
                bool writer=NotesWriter?.Local==true;
                var install=writer||NotesWriter==null?null:Link("Download "+ModelName(NotesWriter),()=>DownloadRecordingModel(NotesWriter),"arrow-down-to-line");
                if(install!=null)meters.Add(()=>install.IsEnabled=!AnyDownload&&!busy);
                action=Inline(install,!empty||editRecording?edit:null,MarginOf(draft,6));
                body=editRecording?SectionEditor(part,true,caption):empty?ListPanel(Stack(Space(18),
                    Center(Label("Decisions, tasks and open questions",16,Ink,620)),Space(6),
                    Center(Label(writer?"The local writer picks sentences. Zarez shows the original words and who said them.":
                        "Works in English without a writing model. Download the writer for better picks.",13.5,Muted,450,true)),Space(20)),14,Pad(20,8)):RecapView();
                if(!editRecording)caption.Text=recordingParts.Any(p=>p.Outdated)?"The transcript changed since this recap.":
                    empty?"":"Original quotes. Select one to see it in the transcript.";
                if(recordingParts.Any(p=>p.Outdated))caption.Foreground=B(Gold);
            }
            else
            {
                var names=meetingMode&&part.Names.Length>0?Link("Name speakers",RenameSpeakers,"pen-line"):null;
                action=Inline(names,MarginOf(edit,4));
                body=editRecording?SectionEditor(part,false,caption):TranscriptView(part);
                if(!editRecording)caption.Text=TranscriptNote(part,several);
            }
            var tools=mine?null:Pair(MarginOf(caption,0,0,8),action);
            string copyLabel=recap?"Copy recap":mine?"Copy notes":"Copy transcript";
            var copy=Act(copyLabel,CopyRecording,"copy");
            var save=Act("Export",()=>SaveRecording(),"arrow-down-to-line",true);
            Help(save,"Text, Markdown, Word or subtitles   ·   Ctrl+S");
            var footer=Pair(side==null?null:meta,Inline(copy,MarginOf(save,9)));
            string warning=String.Join(" ",new[]{sessionNotice,sessionWarning}.Where(s=>s.Length!=0));
            FrameworkElement finish=open?Act("Finish transcription",()=>TranscribeAgain(currentRecord,currentRecord.model,currentRecord.language),"rotate-ccw"):null;
            return Stack(heading,bar,Space(10),player!=null&&!editRecording&&!mine?MarginOf(PlaybackBar(),0,0,0,9):null,tools,SessionTransfer(),Space(8),
                warning.Length==0&&finish==null?null:MarginOf(Pair(Label(warning,13,Warn,510,true),finish),0,0,0,11),
                body,Space(15),footer);
        }
        private string TranscriptNote(RecordingPart part,bool several)
        {
            if(meetRecording&&part.Remote>0)return part.Matched==0?"No confident Meet matches. Check speaker labels and wording.":
                "Meet matched "+part.Matched+" of "+part.Remote+" turns. Check names and wording before sharing.";
            if(!meetingMode)return "Check the wording before sharing.";
            if(part.Names.All(n=>n=="Microphone"))return "This model does not separate speakers.";
            return several?"Speaker numbers restart in each section.":"Check the speaker labels before sharing.";
        }
        private FrameworkElement SectionEditor(RecordingPart part,bool notes,TextBlock caption)
        {
            var editor=Input(notes?part.Notes:part.Text,notes?"Meeting recap":"Recording transcript",true,110);
            recordingEditor=editor;
            editor.MaxLength=0;editor.UndoLimit=80;
            editor.FontSize=15;TextBlock.SetLineHeight(editor,23);
            editor.Height=RecordingEditorHeight;
            void UpdateCaption()
            {
                caption.Text=notes?part.Outdated?"The transcript changed since this recap.":"Start a line with “- ” to add a point.":
                    meetingMode?"Keep “Name: text” and a blank line between turns.":"Edit the transcript before copying or exporting.";
                caption.Foreground=B(notes&&part.Outdated?Gold:Muted);
            }
            editor.TextChanged+=(s,e)=>{
                if(notes)
                {
                    if(part.Notes.Length==0)part.Source=part.Text;
                    part.Notes=editor.Text;
                }
                else part.Edit(editor.Text);
                recordingDirty=true;
                UpdateCaption();
            };
            UpdateCaption();
            return Field(editor,notes?"Type notes here or draft them from the transcript.":"");
        }
    }
}
