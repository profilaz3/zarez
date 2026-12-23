#if WINDOW_TESTS
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static byte[] Tone(int rate,int seconds)
        {
            int bytes=rate*seconds*2;
            using(var stream=new MemoryStream())
            using(var w=new BinaryWriter(stream))
            {
                w.Write(0x46464952);w.Write(36+bytes);w.Write(0x45564157);w.Write(0x20746d66);w.Write(16);
                w.Write((short)1);w.Write((short)1);w.Write(rate);w.Write(rate*2);w.Write((short)2);w.Write((short)16);
                w.Write(0x61746164);w.Write(bytes);
                for(int i=0;i<bytes/2;i++)w.Write((short)(3000*Math.Sin(i*440*2*Math.PI/rate)));
                return stream.ToArray();
            }
        }
        private async Task CheckLibrary()
        {
            void Expect(bool ok,string reason){if(!ok)throw new Exception(reason);}
            void Done(string answer){RecordingComplete(answer);recordingWorker?.Dispose();RecordingDone();}
            string folder=Path.Combine(Path.GetTempPath(),"zarez-library-"+Guid.NewGuid().ToString("N"));
            string FileOf(SavedRecording item,string name)=>Path.Combine(library.Folder(item),name);
            void Spool(SavedRecording item)=>File.WriteAllBytes(FileOf(item,"output.pcm"),new byte[64000]);
            Library Reload(){var copy=new Library(folder);copy.Load();return copy;}
            machine=Example();started=true;
            string request=null;
            TestCapture=value=>request=value;TestSignal=value=>{};
            var sent=new List<string>();
            TestSend=fields=>sent.Add(String.Join("/",fields));
            var state=read("installed");
            state.Find("speech-multi").installed=state.Find("bonsai4").installed=1;state.settings.writing=0;
            Receive(new Message{state=state});
            OpenLibrary(folder);
            LoadEndpoints("Output\tout\t1\tHeadphones\nMic\tin\t1\tUSB mic\n");
            Go("recordings",false);
            await shot("lib-empty");
            click("New recording");await shot("lib-setup");
            click("Start meeting");Receive(new Message{sessionPermit="ok"});
            var item=currentRecord;
            Expect(item!=null&&!item.Done&&request.EndsWith("\t"+library.Folder(item)+"\t0\t"),"No protected folder in "+request);
            Expect(Reload().Items.Single().state=="open","An interrupted start leaves no trace");
            RecordingProgress("Live\t61000\t6120\t0\tR");
            recordingEditor.Text="Check the budget";AddBookmark();
            await Task.Delay(1500);
            Expect(Reload().Items.Single().notes=="Check the budget"&&Reload().Items.Single().marks.Single().at==61000,"Live notes not on disk");
            Spool(item);
            RecordingProgress("Processing\n");RecordingProgress("Step\t0\t900000\t1200000");
            RecordingProgress("Part\t0\t900000\n1000\t1\tWe agreed on the new price for the launch.\n65000\t2\tI will email the client on Friday.\n");
            // A crash here must leave the first section and the audio.
            await Task.Delay(1500);
            var crashed=Reload();
            Expect(crashed.Items.Single().parts.Length==1&&crashed.Recoverable(crashed.Items.Single()),"A crash would lose finished sections");
            RecordingProgress("Part\t900000\t1200000\n2000\t1\tWhere do we meet?\n");
            File.Delete(FileOf(item,"output.pcm"));
            Done("Complete\n");
            Expect(item.Done&&!HasUnsavedRecordings&&Reload().Items.Single().parts.Length==2,"Finished transcript was not saved");
            Expect(MayCloseRecordings(),"A saved recording should not block closing");
            CurrentPart.Rename(new Dictionary<string,string>{{"Speaker 1","Robin"},{"Speaker 2","Lee"}});recordingDirty=true;
            await shot("lib-transcript");
            click("More");await shot("lib-menu");click("Rename");UpdateLayout();
            System.Linq.Enumerable.OfType<TextBox>(Walk(shade)).Single().Text="Price review";click("Save title");
            click("All recordings");
            Expect(Reload().Items.Single().Title=="Price review"&&Reload().Items.Single().People.Contains("Robin"),"Title or names lost on leaving");

            // A second, interrupted recording.
            click("New recording");click("Start meeting");Receive(new Message{sessionPermit="ok"});
            RecordingProgress("Live\t30000\t6120\t0\tR");
            var lost=currentRecord;Spool(lost);
            Done("Error\nThe speech model stopped.");
            Expect(recordStage==RecordStage.Setup&&!lost.Done&&library.Items.Count==2&&sessionNotice.Contains("audio is saved"),"Audio of a failed transcription was dropped");
            await shot("lib-list");
            click("Open recording 1");await shot("lib-unfinished");
            click("Finish transcription");Receive(new Message{sessionPermit="ok"});
            Expect(request.StartsWith("Restore\tmeeting\tspeech-multi\ten\t")&&currentRecord==lost,"Wrong restore request "+request);
            RecordingProgress("Processing\n");RecordingProgress("Part\t0\t30000\n500\t1\tThe launch moves to May.\n");
            Done("Error\nThe speech model stopped.");
            Expect(lost.parts.Length==0&&library.Recoverable(lost)&&library.Items.Contains(lost),"A failed retry changed the recording");
            click("Open recording 1");click("Finish transcription");Receive(new Message{sessionPermit="ok"});
            RecordingProgress("Processing\n");RecordingProgress("Part\t0\t30000\n500\t1\tThe launch moves to May.\n");
            File.Delete(FileOf(lost,"output.pcm"));Done("Complete\n");
            Expect(lost.Done&&lost.parts.Length==1,"Restored transcript not saved");
            click("All recordings");

            // An empty recording leaves nothing behind.
            click("New recording");click("Start meeting");Receive(new Message{sessionPermit="ok"});
            Done("Error\nNo speech detected.");
            Expect(library.Items.Count==2&&Directory.GetDirectories(folder).Length==2,"Empty recording kept");
            // Notes and audio outlive a recording without any recognized speech.
            recordSetup=false;Render();
            click("New recording");click("Start meeting");Receive(new Message{sessionPermit="ok"});
            RecordingProgress("Live\t61000\t6120\t0\tR");
            recordingEditor.Text="Ask about the budget";AddBookmark();
            Done("Error\nNo speech detected.");
            var noted=library.Items.Single(i=>i.HasNotes&&i.parts.Length==0);
            Expect(sheet=="recordUnfinished"&&noted.notes=="Ask about the budget"&&noted.marks.Length==1&&!noted.Done,"Notes were lost");
            await shot("lib-notes-only");Dismiss();
            Expect(Reload().Items.Any(i=>i.id==noted.id&&i.HasNotes),"Notes are not on disk");
            OpenRecord(noted);UpdateLayout();
            Expect(sheet=="recordUnfinished"&&Walk(shade).OfType<TextBlock>().Any(b=>b.Text.Contains("Ask about the budget")),"Notes cannot be opened");
            Dismiss();library.Delete(noted);
            click("New recording");click("Start meeting");Receive(new Message{sessionPermit="ok"});
            var silent=currentRecord;Spool(silent);
            Done("Error\nNo speech detected.");
            Expect(library.Recoverable(silent)&&Reload().Items.Any(i=>i.id==silent.id),"Audio without speech was deleted");
            library.Delete(silent);recordSetup=false;Render();

            // Import
            recordSetup=false;Render();
            ImportOptions(@"C:\Files\Interview 4.mp3");await shot("lib-import");click("Transcribe");
            Receive(new Message{sessionPermit="ok"});
            Expect(request.StartsWith("Import\tmeeting\tspeech-multi")&&request.EndsWith("\t0\tC:\\Files\\Interview 4.mp3")&&currentRecord.title=="Interview 4","Wrong import "+request);
            RecordingProgress("Processing\n");RecordingProgress("Load\t60000\t240000");await shot("lib-reading");
            click("Discard recording");click("Discard");
            Expect(library.Items.Count==2&&recordStage==RecordStage.Setup&&jobVerb=="Capture","Cancelled import left a recording");

            // Search and questions
            search.Text="friday";
            click("Open recording 1");
            Expect(currentRecord==item&&sectionIndex==0,"Search opened the wrong recording");
            await shot("lib-found");
            click("All recordings");
            search.Text="When did we say the launch is?";
            request=null;AskLibrary(search.Text);
            Expect(asking&&sent.Last()=="beginSession/notes","No local choice of passages");
            Receive(new Message{sessionPermit="ok"});
            Expect(request.StartsWith("Ask\t0\nWhen did we say the launch is?\n"),"Wrong question "+request);
            var rows=request.Split('\n').Skip(2).ToList();
            int row=rows.FindIndex(r=>r.Contains("moves to May"))+1;
            Expect(row>0,"The passage was not retrieved");
            Done("Answer\n"+row+"\n");
            Expect(!asking&&askResults.Single().Item==lost&&recordStage==RecordStage.Setup,"Wrong answer");
            await shot("lib-answer");
            click("Open passage 1");
            Expect(currentRecord==lost,"An answer did not open its recording");
            click("All recordings");click("Close");search.Text="";

            // Command menu
            CommandMenu();await shot("lib-commands");
            var menu=Enumerable.OfType<TextBox>(Walk(shade)).Single();
            menu.Text="price";UpdateLayout();click("Price review");
            Expect(currentRecord==item&&sheet==null,"The command menu did not open a recording");
            OpenPage("recordings");
            Expect(currentRecord==null&&recordStage==RecordStage.Setup&&library.Items.Contains(item),"The open section did not return to the list");
            CommandMenu();UpdateLayout();
            Enumerable.OfType<TextBox>(Walk(shade)).Single().Text="mic test";UpdateLayout();click("Microphone");
            Expect(route=="mic","The command menu did not open a page");
            click("Back to settings");
            Expect(route=="settings"&&tab=="Controls","No way back from the microphone page");
            Go("stats",false);await shot("lib-stats");
            Go("recordings",false);LeaveRecord();Render();

            // Kept audio and its deletion
            File.WriteAllBytes(FileOf(item,"audio.wav"),new byte[64044]);
            OpenRecord(item);
            Expect(player==null,"A damaged audio file was opened");
            LeaveRecord();
            File.WriteAllBytes(FileOf(item,"audio.wav"),Tone(16000,2));
            OpenRecord(item);
            Expect(player?.Length==2000,"No player for kept audio");
            PlayFrom(1500);
            await Task.Delay(200);
            Expect(playing&&player.Position>=1500&&player.Position<2000,"Playback did not start at the chosen line");
            await shot("lib-player");
            for(int wait=0;playing&&wait<30;wait++)await Task.Delay(100);
            Expect(!playing&&player.Position==2000,"Playback did not stop at the end");
            SetPlaying(true);await Task.Delay(300);SetPlaying(false);
            Expect(player.Position>0&&player.Position<1000,"Playback did not restart from the beginning");
            click("More");click("Delete audio only");click("Delete audio");
            Expect(player==null&&library.AudioFile(item)==null&&library.Items.Contains(item),"Audio was not removed on its own");
            click("More");click("Delete recording");click("Delete");
            Expect(library.Items.Count==1&&Directory.GetDirectories(folder).Length==1&&recordStage==RecordStage.Setup,"Recording not deleted");

            // A failed save keeps the text in the window.
            OpenRecord(lost);
            string blocked=library.Folder(lost)+"-moved";
            Directory.Move(library.Folder(lost),blocked);File.WriteAllText(library.Folder(lost),"");
            click("Edit");recordingEditor.Text+=" Correction.";
            Expect(!StoreRecording()&&HasUnsavedRecordings,"A failed save looks saved");
            click("All recordings");
            Expect(keptDrafts.Count==1&&!MayCloseRecordings(),"Unsaved text was dropped");
            Dismiss();
            File.Delete(library.Folder(lost));Directory.Move(blocked,library.Folder(lost));
            click("Drafts (1)");click("Recording 1");
            Expect(StoreRecording()&&Reload().Items.Single().parts[0].text.EndsWith("Correction."),"Draft could not be saved later");
            click("All recordings");
            SettingsTab("Meetings");await shot("lib-settings");
            Width=640;Height=555;await Task.Delay(200);Go("recordings",false);await shot("lib-compact");
            click("Open recording 1");await shot("lib-review-compact");
            await CheckAutoExport(folder,Done,Expect);
            Directory.Delete(folder,true);library=null;currentRecord=null;
            Console.WriteLine("Recording library, autosave, crash recovery, retry, import, search, questions, kept audio, deletion and failed saves passed.");
        }
        private async Task CheckAutoExport(string folder,Action<string> done,Action<bool,string> expect)
        {
            string vault=Path.Combine(folder,"Vault");
            Directory.CreateDirectory(vault);
            string[] Files()=>Directory.GetFiles(vault);
            async Task Settled(){await exportWork;await Task.Delay(60);}
            Width=1100;Height=780;
            SettingsTab("Meetings");
            TestFolder=()=>null;click("Export finished meetings");
            expect(!library.Options.exportMeetings,"Export on without a folder");
            TestFolder=()=>vault;click("Export finished meetings");await shot("lib-export");
            expect(library.Options.exportMeetings&&library.Options.exportFolder==vault,"Export folder not kept");
            await Settled();
            expect(Files().Length==0,"Old recordings were exported without a request");
            void Meeting(string text,bool meeting=true)
            {
                Go("recordings",false);
                if(recordStage==RecordStage.Review)click("All recordings");
                click("New recording");
                SelectRecording(meeting);
                click(meeting?"Start meeting":"Start dictation");Receive(new Message{sessionPermit="ok"});
                RecordingProgress("Live\t61000\t6120\t0\tR");
                RecordingProgress("Processing\n");RecordingProgress("Part\t0\t61000\n1000\t1\t"+text+"\n");
                done("Complete\n");
            }
            Meeting("We ship on Friday.");await Settled();
            var item=currentRecord;
            expect(Files().Length==1&&item.exported==Files()[0]&&File.ReadAllText(Files()[0]).Contains("We ship on Friday."),"Meeting not exported");
            var saved=new Library(folder);saved.Load();
            expect(saved.Items.Any(i=>i.exported==item.exported&&i.exportHash==item.exportHash),"Export not remembered");
            // The recap, names and notes that follow go into the same file.
            CurrentPart.Rename(new Dictionary<string,string>{{"Speaker 1","Robin"}});
            CurrentPart.Notes="Decisions\r\n- Ship on Friday.";recordingDirty=true;
            expect(StoreRecording(),"Save");await Settled();
            string note=File.ReadAllText(Files().Single());
            expect(note.Contains("Robin")&&note.Contains("### Decisions"),"Recap did not reach the export");
            Meeting("A private thought.",false);await Settled();
            expect(Files().Length==1,"A solo dictation was exported");
            // The folder is offline when a meeting ends.
            Directory.Move(vault,vault+"-off");
            Meeting("We hired Lee.");await Settled();
            item=currentRecord;
            expect(item.exportWaiting&&!Directory.Exists(vault),"Offline export lost");
            Directory.Move(vault+"-off",vault);
            ExportWaiting();await Settled();
            expect(!item.exportWaiting&&Files().Length==2,"Offline export not repeated");
            // Quitting right after a change still records the file.
            recordingNotes="Last words";recordingDirty=true;StoreRecording();FinishExports();
            saved=new Library(folder);saved.Load();
            expect(saved.Items.Any(i=>i.exportHash==AutoExport.Digest(File.ReadAllBytes(item.exported))),"Export lost on quitting");
            await Settled();
            TestFolder=null;Go("home",false);
            Console.WriteLine("Automatic export, updates, offline folder and quitting passed.");
        }
    }
}
#endif
