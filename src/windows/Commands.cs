using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static readonly string[] pages={"home","recordings","history","writing","book","models"};
        private sealed class Command
        {
            internal string Title,Icon,Words="",Keys="";
            internal Action Run;
        }
        private void ShowLibrary()
        {
            if(!SessionActive)
            {
                if(HasRecordingDraft&&currentRecord!=null)LeaveRecord();
                recordSetup=false;
            }
            if(route=="recordings")Render(true);else Go("recordings");
        }
        // Choosing the open section again returns to its first page.
        private void OpenPage(string page)
        {
            if(page=="knowledge"){KnowledgeSearch();return;}
            if(page=="recordings"&&route==page&&library!=null)ShowLibrary();else Go(page);
        }
        private IEnumerable<Command> MenuCommands()
        {
            Command Do(string title,string icon,Action run,string words="",string keys="")=>
                new Command{Title=title,Icon=icon,Run=run,Words=words,Keys=keys};
            yield return Do("Dictate","audio-lines",()=>Go("home"),"home","Ctrl+1");
            yield return Do("Recordings","headphones",ShowLibrary,"meetings library","Ctrl+2");
            yield return Do("History","history",()=>Go("history"),"past dictations","Ctrl+3");
            yield return Do("Writing","pen-line",()=>Go("writing"),"polish summarize prompts","Ctrl+4");
            yield return Do("Dictionary","book-open",()=>Go("book"),"corrections words shortcuts","Ctrl+5");
            yield return Do("Models","models",()=>Go("models"),"download switch speech writing","Ctrl+6");
            if(!SessionActive)
            {
                yield return Do("Record a meeting","headphones",()=>StartFresh(true),"new recording call");
                yield return Do("Start a long dictation","mic",()=>StartFresh(false),"new recording");
                if(library!=null)yield return Do("Import audio or video","file-text",ImportRecording,"transcribe file mp3 mp4");
            }
            else yield return Do("Open the current recording","headphones",()=>Go("recordings"),"meeting live");
            if(recordStage==RecordStage.Listening||recordStage==RecordStage.Paused)
                yield return Do("Add a bookmark","bookmark",AddBookmark,"mark moment","Ctrl+B");
            yield return Do("Google Meet","video",()=>Go("googleMeet"),"chrome extension automatic");
            yield return Do("Search","search",KnowledgeSearch,"knowledge ask find notes meetings transcript bookmarks dictations","Ctrl+Shift+F");
            yield return Do("Live translation","audio-lines",LiveTranslation,"translate languages captions microphone");
            yield return Do("Test with your voice","mic",()=>{Go("models");VoiceTest();},"compare speech models record sample accuracy");
            yield return Do("Microphone","mic",()=>Go("mic"),"input device test level");
            yield return Do("Statistics","chart-column",()=>Go("stats"),"words speed usage");
            yield return Do("Dictation buttons","keyboard",()=>Go("buttons"),"shortcut hotkey keys mouse");
            yield return Do("Voice commands","text-check",()=>Go("commands"),"new line paragraph");
            yield return Do("Check for updates","refresh-cw",()=>{SettingsTab("Advanced");CheckUpdates(true);},"update version setup download");
            yield return Do("Change model folder","hard-drive",PickModelFolder,"models location disk drive storage move");
            yield return Do("Open data folder","hard-drive",()=>Send("modelsFolder"),"settings models recordings storage backup");
            foreach(var t in tabs)
            {
                string name=t;
                yield return Do(name+" settings","settings",()=>SettingsTab(name),
                    name=="General"?"theme appearance startup history":name=="Controls"?"microphone sounds indicator size position left alt":
                    name=="Meetings"?"recording browser keep audio autosave crash export obsidian vault folder markdown":
                    name=="Text"?"output clipboard language spacing":"memory cpu release",name=="General"?"Ctrl+,":"");
            }
            if(library!=null)yield return Do("Open recordings folder","folder",OpenRecordingsFolder,"files transcripts");
        }
        private void StartFresh(bool meeting)
        {
            if(HasRecordingDraft)LeaveRecord();
            SelectRecording(meeting);
        }
        private void CommandMenu()
        {
            var all=MenuCommands().ToList();
            var field=Input("","Search commands and recordings");
            var list=Stack();
            var buttons=new List<Button>();
            void Fill()
            {
                var words=field.Text.Trim().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries);
                bool Has(string text)=>words.All(w=>text.IndexOf(w,StringComparison.CurrentCultureIgnoreCase)>=0);
                list.Children.Clear();buttons.Clear();
                void Add(string title,string icon,string side,Action run)
                {
                    var pick=Touch(Row((new Glyph(icon,17,Muted),31),(Label(title,14,Ink,550),-1),(MarginOf(Label(side,12.5,Muted,500),10),0)),
                        ()=>{Dismiss();run();},title,Clear,Soft,9,Pad(11,10));
                    buttons.Add(pick);list.Children.Add(pick);
                }
                // A title match ranks above a match in the hidden words.
                foreach(var c in all.Where(c=>Has(c.Title+" "+c.Words)).OrderByDescending(c=>words.Length>0&&Has(c.Title)))
                    Add(c.Title,c.Icon,c.Keys,c.Run);
                if(words.Length>0&&library!=null&&!SessionActive)
                    foreach(var item in library.Items.Where(i=>Has(i.Title+" "+String.Join(" ",i.People))).Take(6))
                    {
                        var target=item;
                        Add(item.Title,"file-text",item.Started.ToString("d MMM yyyy",Inv),()=>OpenRecord(target));
                    }
                if(buttons.Count==0)list.Children.Add(MarginOf(Note("No matching commands"),11,14));
            }
            field.TextChanged+=(s,e)=>Fill();
            field.KeyDown+=(s,e)=>{
                if(e.Key!=Key.Enter||buttons.Count==0)return;
                e.Handled=true;
                buttons[0].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            };
            ListKeys(field,field,()=>buttons.ToArray());ListKeys(list,field,()=>buttons.ToArray());
            Fill();
            Dialog("commandMenu","Go to",list,560,pinned:MarginOf(Field(field,"Search commands and recordings"),0,0,0,10));
            field.Focus();
        }
    }
}
