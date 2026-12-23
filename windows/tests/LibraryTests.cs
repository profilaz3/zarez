// Storage, search and export checks. Uses a temporary folder and no devices.
using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace VoiceDesktop
{
    internal static class LibraryTests
    {
        private static void Expect(bool ok,string reason){if(!ok)throw new Exception(reason);}
        public static int Main()
        {
            string root=Path.Combine(Path.GetTempPath(),"ZarezLibrary-"+Guid.NewGuid().ToString("N"));
            try
            {
                Storage(root);Times();Search();Exports(root);AutoExports(root);
                Console.WriteLine("Recording storage, recovery, timestamps, search, exports and automatic export passed.");
                return 0;
            }
            catch(Exception e){Console.WriteLine("FAIL "+e);return 2;}
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        }
        private static SavedRecording Sample(Library library)
        {
            var item=library.Create(new DateTime(2026,12,21,14,5,0));
            item.title="Launch <check-in>";item.meeting=item.linked=true;item.duration=95000;item.state="done";
            item.parts=new[]{new SavedPart{from=0,to=95000,names=new[]{"Ana Čović","Speaker 1"},
                text="Ana Čović: Can we ship the design on Friday?\r\n\r\nSpeaker 1: Yes. I'll send the final version tomorrow.\r\n\r\nUnclear: Good & done.",
                times=new[]{1000,6200,70000},notes="Decisions\r\n- Ana Čović: Ship on Friday."}};
            item.notes="Ask about *budget*";item.marks=new[]{new SavedMark{at=6200,text="Deadline"}};
            return item;
        }
        private static void Storage(string root)
        {
            var library=new Library(root);
            library.Load();
            Expect(library.Items.Count==0&&!Directory.Exists(root),"Reading an empty library created files");
            var item=Sample(library);
            Expect(library.Save(item)&&library.Save(item)&&library.Items.Count==1,"Save failed");
            var older=library.Create(new DateTime(2026,12,20,9,0,0));
            Expect(library.Save(older)&&library.Items[0]==item,"Wrong order");
            File.WriteAllBytes(Path.Combine(library.Folder(older),"output.pcm"),new byte[64000]);
            var damaged=Path.Combine(root,"20261219-090000-abcdef");
            Directory.CreateDirectory(damaged);File.WriteAllText(Path.Combine(damaged,Library.FileName),"{\"title\":");
            Directory.CreateDirectory(Path.Combine(root,"Personal folder"));
            library.Options.keepAudio=true;Expect(library.SaveOptions(),"Options not saved");
            var again=new Library(root);again.Load();
            Expect(again.Items.Count==2&&again.Damaged==1&&again.Options.keepAudio&&again.Options.autosave,"Library did not reload");
            var read=again.Items[0];
            Expect(read.Title==item.title&&read.parts[0].text==item.parts[0].text&&read.parts[0].times.SequenceEqual(item.parts[0].times)&&
                read.Started==item.Started&&read.People.Single()=="Ana Čović","Recording changed on disk");
            Expect(!again.Recoverable(read)&&again.Recoverable(again.Items[1]),"Unfinished audio not found");
            File.WriteAllText(Path.Combine(again.Folder(again.Items[1]),"my file.txt"),"keep");
            var folder=again.Folder(again.Items[1]);
            Expect(again.Delete(again.Items[1])&&File.Exists(Path.Combine(folder,"my file.txt"))&&!File.Exists(Path.Combine(folder,"output.pcm")),
                "Delete removed a personal file or kept audio");
            Expect(again.Delete(read)&&!Directory.Exists(again.Folder(read)),"Delete left an empty folder");
            read.id="..\\outside";
            bool refused=false;
            try{again.Folder(read);}catch(InvalidDataException){refused=true;}
            Expect(refused,"Unsafe folder accepted");
            File.WriteAllText(Path.Combine(damaged,Library.FileName),"{}");
            again.Load();
            Expect(again.Items.Count==1&&again.Items[0].Title=="Long dictation"&&again.Items[0].parts.Length==0,"Missing fields were not repaired");
        }
        private static void Times()
        {
            string text="A: one\r\n\r\nB: two\r\n\r\nC: three\r\n\r\nD: four";
            var at=new[]{10,20,30,40};
            int[] Edit(string next)=>Turn.Realign(text,at,next);
            Expect(Edit(text).SequenceEqual(at),"Unchanged text lost its times");
            Expect(Edit("A: one\n\nB: too\n\nC: three\n\nD: four").SequenceEqual(at),"Edited row lost its time");
            Expect(Edit("A: one\n\nC: three\n\nD: four").SequenceEqual(new[]{10,30,40}),"Removed row shifted times");
            Expect(Edit("A: one\n\nB: two\n\nNew\n\nC: three\n\nD: four").SequenceEqual(new[]{10,20,-1,30,40}),"Added row shifted times");
            Expect(Edit("").Length==0&&Turn.Realign("",null,"x").Single()==-1,"Empty text failed");
            var turns=Turn.Read("Lee: Note: call\r\n\r\nReminder: no name",new[]{5,6},new[]{"Lee"});
            Expect(turns[0].Who=="Lee"&&turns[0].Text=="Note: call"&&turns[1].Who==""&&turns[1].Text=="Reminder: no name","Speaker names misread");
        }
        private static void Search()
        {
            var library=new Library("unused");var item=Sample(library);
            Expect(Library.Snippet(item,"FINAL",out var hit).StartsWith("Speaker 1: ")&&hit.Turn.At==6200,"Text search failed");
            Expect(Library.Snippet(item,"budget",out hit)!=null&&hit==null&&Library.Snippet(item,"čović",out hit)!=null&&
                Library.Snippet(item,"missing",out hit)==null,"Note or name search failed");
            var best=Library.Find(new[]{item},"When will we ship the design?",3);
            Expect(best.Count>0&&best[0].Turn.At==1000&&best.Any(b=>b.Turn.At==6200),"Question search missed the reply");
            Expect(Library.Find(new[]{item},"what is the",5).Count==0,"Common words matched");
        }
        private static void Exports(string root)
        {
            var item=Sample(new Library(root));
            string text=RecordingFile.Text(item);
            Expect(text.Contains("[0:00:06] Speaker 1: Yes.")&&text.Contains("[0:00:06] - Deadline"),"Text export");
            string markdown=RecordingFile.Markdown(item);
            Expect(markdown.StartsWith("# Launch \\<check-in\\>")&&markdown.Contains("`0:00:01` **Ana Čović** Can we")&&markdown.Contains("Ask about \\*budget\\*"),"Markdown export");
            string subtitles=RecordingFile.Subtitles(item,false),web=RecordingFile.Subtitles(item,true);
            Expect(subtitles.StartsWith("1\n00:00:01,000 --> ")&&subtitles.Contains("\nSpeaker 1: Yes.")&&web.StartsWith("WEBVTT\n\n00:00:01.000")&&
                web.Contains("Good &amp; done."),"Subtitle export");
            var plain=Sample(new Library(root));plain.parts[0].times=null;
            bool refused=false;
            try{RecordingFile.Subtitles(plain,false);}catch(InvalidDataException){refused=true;}
            Expect(refused,"Subtitles without times");
            Directory.CreateDirectory(root);
            string word=Path.Combine(root,"export.docx");
            RecordingFile.Write(word,item);
            using(var zip=ZipFile_Open(word))
            using(var reader=new StreamReader(zip.GetEntry("word/document.xml").Open()))
            {
                var xml=new System.Xml.XmlDocument();xml.LoadXml(reader.ReadToEnd());
                Expect(xml.InnerText.Contains("Launch <check-in>")&&xml.InnerText.Contains("Good & done."),"Word export");
            }
            var copy=Environment.GetEnvironmentVariable("ZAREZ_EXPORT");
            if(!String.IsNullOrEmpty(copy))foreach(var kind in RecordingFile.Extensions)RecordingFile.Write(Path.Combine(copy,"sample"+kind),item);
        }
        private static void AutoExports(string root)
        {
            var item=Sample(new Library(root));
            item.title="Launch: <check-in> #1 [draft]?";
            item.parts[0].notes="Summary\r\n- Friday it is.\r\n\r\nTasks\r\n- Ana: Send the file.";
            string vault=Path.Combine(root,"Vault");
            Directory.CreateDirectory(vault);
            var options=new RecordingOptions{exportMeetings=true,exportFolder=vault,exportKind=".md"};
            AutoExport.Job Run(SavedRecording recording)
            {
                var job=AutoExport.Prepare(recording,options);AutoExport.Run(job);
                if(job.Result==AutoExport.Result.Written){recording.exported=job.Path;recording.exportHash=job.Hash;}
                return job;
            }
            string[] Files()=>Directory.GetFiles(vault).Select(Path.GetFileName).OrderBy(n=>n,StringComparer.Ordinal).ToArray();
            string expected="2026-12-21 14.05 Launch check-in 1 draft.md";
            Expect(AutoExport.FileName(item)+".md"==expected,"Export name "+AutoExport.FileName(item));
            Expect(Run(item).Result==AutoExport.Result.Written&&Files().SequenceEqual(new[]{expected}),"Export not created");
            string note=File.ReadAllText(item.exported);
            Expect(note.StartsWith("---\ntitle: \"Launch: <check-in> #1 [draft]?\"\ndate: 2026-12-21T14:05:00\nminutes: 2\npeople:\n  - \"Ana Čović\"\n")&&
                note.Contains("tags:\n  - meeting\n---\n\n# Launch"),"Vault properties\n"+note);
            Expect(note.Contains("\n### Tasks\n\n- [ ] ")&&note.Contains("Send the file.")&&note.Contains("\n### Summary\n\n- Friday"),"Vault tasks\n"+note);
            Expect(RecordingFile.Markdown(item).StartsWith("# Launch")&&!RecordingFile.Markdown(item).Contains("- [ ]"),"Manual export changed");
            Expect(Run(item).Result==AutoExport.Result.Unchanged,"Unchanged file written again");
            // A new title or note goes into the same file, even after the format setting changes.
            item.title="Price review";item.notes="Follow up";options.exportKind=".docx";
            Expect(Run(item).Result==AutoExport.Result.Written&&Files().SequenceEqual(new[]{expected})&&
                File.ReadAllText(item.exported).Contains("Follow up"),"Export not updated");
            // An offline folder is not a deleted file.
            Directory.Move(vault,vault+"-off");
            item.notes="While offline";
            Expect(Run(item).Result==AutoExport.Result.Failed&&!Directory.Exists(vault),"Offline folder");
            Directory.Move(vault+"-off",vault);
            Expect(Run(item).Result==AutoExport.Result.Written&&File.ReadAllText(item.exported).Contains("While offline"),"Export did not recover");
            // Two meetings in one minute, and a file somebody else put there.
            options.exportKind=".md";
            var twin=Sample(new Library(root));twin.title="Price review";
            File.WriteAllText(Path.Combine(vault,"2026-12-21 14.05 Price review.md"),"Mine");
            Expect(Run(twin).Result==AutoExport.Result.Written&&twin.exported.EndsWith("Price review (2).md")&&
                File.ReadAllText(Path.Combine(vault,"2026-12-21 14.05 Price review.md"))=="Mine","Existing file replaced");
            // The user's own changes always win.
            File.AppendAllText(twin.exported,"\nMy line");twin.notes="Later";
            Expect(Run(twin).Result==AutoExport.Result.Yours&&File.ReadAllText(twin.exported).EndsWith("My line"),"User edit lost");
            File.Delete(item.exported);item.notes="After deletion";
            Expect(Run(item).Result==AutoExport.Result.Yours&&!File.Exists(item.exported),"Deleted file came back");
            foreach(var kind in new[]{".docx",".txt"})
            {
                options.exportKind=kind;
                var other=Sample(new Library(root));
                Expect(Run(other).Result==AutoExport.Result.Written&&Path.GetExtension(other.exported)==kind,"Export as "+kind);
            }
            var library=new Library(root);library.Load();
            var kept=library.Create(new DateTime(2026,12,21,15,0,0));kept.exported=item.exported;kept.exportHash="ab";kept.exportWaiting=true;
            library.Options.exportFolder=vault;library.Options.exportMeetings=true;
            Expect(library.Save(kept)&&library.SaveOptions(),"Export state not saved");
            library=new Library(root);library.Load();
            var back=library.Items.Single(i=>i.Started==kept.Started);
            Expect(back.exported==item.exported&&back.exportHash=="ab"&&back.exportWaiting&&library.Options.exportFolder==vault&&
                library.Options.exportKind==".md","Export state lost");
        }
        private static ZipArchive ZipFile_Open(string path)=>new ZipArchive(File.OpenRead(path),ZipArchiveMode.Read);
    }
}
