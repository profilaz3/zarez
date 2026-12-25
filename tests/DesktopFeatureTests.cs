using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Automation;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static void Require(bool test,string reason)
        {
            if(!test)throw new Exception(reason);
        }
        private static byte[] Bytes(string value)=>Encoding.UTF8.GetBytes(value);
        private static string Digest(byte[] data)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(data)).Replace("-","").ToLowerInvariant();
        }
        private static void CheckUpdatesAndFolders()
        {
            var file=Bytes("verified app");
            var version=new Version("2026.12.23.23");
            long now=DateTime.UtcNow.Ticks;
            UserOptions.Set("LastUpdateCheck",now.ToString(Inv));
            Require(!AppUpdate.Due(version,true,now)&&AppUpdate.Due(version,true,now+TimeSpan.TicksPerDay),"Update cadence");
            UserOptions.Set("PendingUpdate","2026.12.25.25");
            Require(AppUpdate.Due(version,true,now)&&!AppUpdate.Due(version,false,now),"Pending update must be revalidated on reopen");
            UserOptions.Set("AutoUpdates","0");
            Require(!AppUpdate.Due(version,true,now+2*TimeSpan.TicksPerDay),"Update opt-out ignored");
            UserOptions.Set("AutoUpdates","1");UserOptions.Set("PendingUpdate","");
            string tag="v2026.12.25.25",path=AppUpdate.Release+tag+"/"+AppUpdate.Setup;
            var meta="{\"tag_name\":\""+tag+"\",\"draft\":false,\"prerelease\":false,\"assets\":[{\"name\":\""+
                AppUpdate.Setup+"\",\"browser_download_url\":\""+path+"\",\"size\":"+file.Length+",\"digest\":\"sha256:"+Digest(file)+"\"}]}";
            AppUpdate Read(string data)=>AppUpdate.Parse(new MemoryStream(Bytes(data)),version,true);
            var update=Read(meta);
            Require(update.IsSetup&&update.Verify(new MemoryStream(file)),"Good update rejected");
            Require(!update.Verify(new MemoryStream(Bytes("replaced app")))&&!update.Verify(new MemoryStream(Bytes("short"))),"Bad update accepted");
            Require(Read(meta.Replace("false","true"))==null,"Test release offered");
            Require(Read(meta.Replace(tag,"v2026.12.18.14"))==null,"Downgrade offered");
            Require(Read(meta.Replace(tag,"v2026.12.23.23"))==null,"Equal version offered");
            Require(!AppUpdate.Trusted(new Uri("http://github.com"))&&!AppUpdate.Trusted(new Uri("https://github.com.elsewhere.invalid"))&&
                !AppUpdate.Trusted(new Uri("https://other@github.com/"))&&AppUpdate.Trusted(new Uri("https://release-assets.githubusercontent.com/")),"Update host validation failed");
            foreach(string bad in new[]{meta.Replace(path,path+".old"),meta.Replace("profilaz3","other"),meta.Replace("sha256:","x:"),meta.Replace(Digest(file),""),
                meta.Replace(tag,"v2029.09.01.2"),meta.Replace("size\":"+file.Length,"size\":555555555")})
            {
                try{Read(bad);throw new Exception("Accepted an invalid update");}catch(InvalidDataException){}
            }
            string portable=meta.Replace(AppUpdate.Setup,AppUpdate.Portable);
            Require(!AppUpdate.Parse(new MemoryStream(Bytes(portable)),version,false).IsSetup,"Portable should use the ZIP");
            string root=Path.Combine(Path.GetTempPath(),"models-"+Guid.NewGuid().ToString("N"));
            try
            {
                var src=Path.Combine(root,"Settings");
                var dst=Path.Combine(root,"New location");
                Directory.CreateDirectory(Path.Combine(src,"Writing"));
                Directory.CreateDirectory(dst);
                var voice=new Model{key="speech-nano",file="nano.gguf",sha=Digest(file),bytes=file.Length,installed=1};
                var writer=new Model{key="bonsai4",file="writer.gguf",sha=Digest(file),bytes=file.Length,installed=1};
                var files=new[]{voice,writer};
                string original=Path.Combine(src,voice.file),target=Path.Combine(dst,voice.file);
                string writerPath=Path.Combine(src,"Writing",writer.file);
                string pointer=Path.Combine(src,"ModelFolder.txt");
                File.WriteAllBytes(original,file);File.WriteAllBytes(writerPath,file);
                File.WriteAllText(Path.Combine(src,"unrelated.gguf"),"other");
                File.WriteAllText(Path.Combine(src,"CohereDictation.ini"),"settings");
                int Move(CancellationToken token)=>ModelStorage.Move(src,src,dst,files,token,s=>{});
                File.WriteAllText(target,"conflict");
                try{Move(default);throw new Exception("Overwrote a different file");}catch(IOException){}
                Require(File.ReadAllText(target)=="conflict"&&!File.Exists(pointer)&&File.Exists(original),"Conflict affected originals");
                File.Delete(target);
                try{Move(new CancellationToken(true));throw new Exception("Move ignored cancellation");}catch(OperationCanceledException){}
                Require(!File.Exists(pointer)&&File.Exists(original),"Cancelled move changed settings");
                writer.sha=Digest(Bytes("corrupted"));
                try{Move(default);throw new Exception("Accepted bad model hash");}catch(IOException){}
                Require(!File.Exists(pointer)&&File.Exists(original)&&File.Exists(writerPath),"Move destroyed original on late failure");
                writer.sha=Digest(file);
                int kept=ModelStorage.Move(src,src,dst,files,default,step=>{
                    if(step.StartsWith("Finishing"))File.WriteAllBytes(target,new byte[file.Length]);
                });
                Require(kept==1&&File.Exists(original),"Changed destination caused loss of original");
                File.WriteAllBytes(target,file);File.WriteAllBytes(writerPath,file);
                Require(Move(default)==0,"Source removal failed");
                Require(File.ReadAllText(pointer)==dst&&File.ReadAllBytes(target).SequenceEqual(file)&&!File.Exists(original)&&!File.Exists(writerPath),"Relocation failed");
                Require(File.ReadAllText(Path.Combine(src,"CohereDictation.ini"))=="settings"&&File.Exists(Path.Combine(src,"unrelated.gguf")),"Personal file was moved");
                Require(ModelStorage.Move(src,dst,src,files,default,s=>{})==0&&File.ReadAllText(pointer)==src&&File.Exists(writerPath),"Return to default location failed");
            }
            finally{if(Directory.Exists(root))Directory.Delete(root,true);}
            Console.WriteLine("Release origin, version, digest, model moves, conflict, hash failure and cancellation passed.");
        }
        private async Task CheckDesktopFeatures()
        {
            CheckUpdatesAndFolders();
            machine=Example();started=true;
            var state=read("installed");
            state.speech.folder=@"D:\Models\Zarez\";
            state.settings.theme=Theme.Graphite;
            Receive(new Message{state=state});
            SettingsTab("Advanced");
            await shot("v25-advanced",night:true);
            Go("models");ViewHardware();
            await shot("v25-model-memory",night:true);
            Dismiss();
            Require(Difference("Can’t go, yet!","can't go yet")=="Words match"&&
                Difference("One two three.","two three four")=="2 word edits"&&
                Difference("","no score")=="","Voice reference comparison");
            state.settings.language="en";
            Receive(new Message{state=state});
            click("Test with your voice");
            await shot("v25-sample",night:true);
            ToolForTest=(request,progress)=>{
                Require(request.StartsWith("Compare\ten\t"),"Wrong sample request");
                foreach(var m in state.speech.models.Where(m=>m.Local&&SpeechModels.Matches(m,"en")))
                    progress("Voice\tResult\t"+m.key+"\tCPU\t372\t1260\nPlease send the revised notes to Alex by Friday afternoon.");
                return Task.FromResult("Complete\n");
            };
            click("Record sample");
            await shot("v25-sample-results",night:true);
            Require(Walk(shade).OfType<TextBlock>().Any(t=>t.Text.Contains("Words match")),"Missing sample results");
            Dismiss();ToolForTest=null;
            Go("home");
            await shot("v25-dictate",night:true);
            UserOptions.Set("TranslateTo","es");UserOptions.Set("TranslateFrom","en");
            click("Live translation");
            Require(sheet=="translate"&&TranslationWriter()!=null,"Translation requires a local writer");
            await shot("v25-translate",night:true);
            ToolForTest=(request,progress)=>{
                Require(request.StartsWith("Translate\ten\t")&&request.Contains("\tes\t"),"Wrong translation request");
                progress("Live\t1200\t0\t22\tR");
                progress("Voice\tTranslation\nWe need three red chairs.\nNecesitamos tres sillas rojas.");
                return Task.FromResult("Complete\n");
            };
            click("Start translation");UpdateLayout();
            Require(Walk(shade).OfType<TextBox>().Any(t=>t.Text.Contains("tres sillas")),"Lost translated output");
            await shot("v25-translated",night:true);
            Dismiss();ToolForTest=null;
            state.settings.suggest=1;
            state.suggestions=new[]{new object[]{"Sarez","Zarez",2}};
            Receive(new Message{state=state});
            Go("book");
            await shot("v25-dictionary",night:true);
            click("Review");UpdateLayout();
            Require(sheet=="rule"&&heard.Text=="Sarez"&&Walk(shade).OfType<TextBox>().Any(t=>t.Text=="Zarez"),"Missing suggested spelling");
            Dismiss();
            state.settings.keepHistory=state.settings.previews=1;
            state.recent=new[]{new object[]{"09:26:10","Send the proposal on Friday.","Send the revised proposal on Friday.",
                "Send the proposal on Friday.","",1,521,0,9182,"",0,20261224}};
            var saved=new SavedRecording{id="20261223-141500-ab12ff",meeting=true,title="Design review",duration=380000,
                state="done",started="2026-12-23T14:15:00",notes="Ask Lee to check the proposal before lunch.",
                marks=new[]{new SavedMark{at=13000,text="Proposal budget confirmed."}},
                parts=new[]{new SavedPart{from=0,to=380000,names=new[]{"Mira","Lee"},times=new[]{2000,13000},
                    text="Mira: When is the proposal due?\n\nLee: The proposal is due on Friday at noon.",notes="Send proposal to Jordan."}}};
            library=new Library(Path.Combine(Path.GetTempPath(),"zarez-empty-"+Guid.NewGuid().ToString("N")));
            library.Items.Add(saved);
            var sources=Sources(state.recent,new[]{saved},default).ToArray();
            var matches=Matches(sources,"proposal",0,default);
            Require(matches.Count==6&&matches.Count(p=>p.Category==1)==1&&matches.Count(p=>p.Category==3)==3,"Wrong unified search sources");
            Require(Matches(sources,"revised",1,default).Single().Version==0&&
                Matches(sources,"Mira",2,default).Single().Hit.Turn.At==2000,"Lost a source link");
            var bySpeaker=Matches(sources,"Mira",2,default);
            var conversation=Candidates(bySpeaker);
            Require(bySpeaker.Count==1&&conversation.Count==2&&conversation[1].Hit.Turn.At==13000&&
                conversation[1].Hit.Turn.Who=="Lee"&&Candidates(Matches(sources,"Lee",2,default)).Count==1,
                "A reply should be independently cited and stay within its transcript");
            Require(AnswerSources("Answer\n-1\n7\n2\n2\nbad",matches).SequenceEqual(new[]{matches[1]}),"Untrusted source reference");
            state.Find("bonsai4").installed=1;
            Receive(new Message{state=state});
            Go("home");click("Search");
            UpdateLayout();
            var question=Walk(shade).OfType<TextBox>().Single();
            question.Text="proposal";
            async Task WaitFor(string name)
            {
                for(int i=0;i<64;i++){
                    await Task.Delay(40);UpdateLayout();
                    if(Walk(shade).OfType<Button>().Any(b=>AutomationProperties.GetName(b)==name))return;
                }
                throw new Exception("Missing "+name);
            }
            await WaitFor("Open source 6");
            await shot("v25-search",night:true);
            ToolForTest=(request,progress)=>{
                var entries=request.Split('\n').Skip(2).ToList();
                int id=entries.FindIndex(s=>s.Contains("Friday at noon."))+1;
                Require(request.StartsWith("Ask\t")&&id>0,"Missing passage in local question");
                return Task.FromResult("Answer\n"+id+"\n");
            };
            question.Text="When is the proposal due?";
            click("Ask");
            await WaitFor("Open source 1");
            await shot("v25-answer",night:true);
            click("Open source 1");
            Require(route=="recordings"&&currentRecord==saved&&recordTab==0,"Wrong answer link");
            ToolForTest=null;
            Go("home");KnowledgeSearch();UpdateLayout();
            Walk(shade).OfType<TextBox>().Single().Text="revised";
            await WaitFor("Open source 1");click("Open source 1");
            Require(sheet=="result"&&resultId==9182&&version==0,"Wrong version in search link");
            Dismiss();
            Console.WriteLine("Desktop features passed.");
        }
    }
}
