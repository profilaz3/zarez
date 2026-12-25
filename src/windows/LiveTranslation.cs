using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private static readonly string[] translationLanguages=
            "en hr es fr it pt de nl pl sl sr cs tr uk ru zh ja ko ar hi".Split(' ');
        private Action<string> typingNotice;
        private Model TranslationWriter()
        {
            bool Ready(Model m)=>m!=null&&m.Local&&!m.IsSpeech&&!m.IsCleanup;
            return new[]{ActiveWriter,data.Find(data.lab.saved[1].model),data.Find(data.lab.saved[2].model),
                data.Find(Catalog.DefaultWriter)}.Concat(data.lab.models).FirstOrDefault(Ready);
        }
        private void LiveTranslation()
        {
            var speech=ActiveVoice;
            var writer=TranslationWriter();
            if(speech?.Local!=true||writer==null||data.lab.runtime==0)
            {
                Dialog("translate","Live translation",Stack(
                    Note("Select an installed speech model and install a writing model for Polish or Summarize. Both run on this PC."),
                    Space(16),Pair(null,Act("Open Models",()=>{Dismiss();Go("models");},"models",true))),470);
                return;
            }
            string[] from=SpeechModels.Codes(speech);
            if(from.Length>1)from=SpeechModels.ImplicitLanguage(speech)?new[]{"auto"}:new[]{"auto"}.Concat(from).ToArray();
            string source=UserOptions.Read("TranslateFrom",CurrentLanguage);
            if(!from.Contains(source))source=from.Contains(CurrentLanguage)?CurrentLanguage:from[0];
            string target=UserOptions.Read("TranslateTo");
            if(!translationLanguages.Contains(target)||target==source)target="";
            var left=new Border();var right=new Border();
            var choices=new Border();
            var input=Input("","Original speech",true,66,true);input.Height=80;
            var output=Input("","Translation",true,80,true);output.Height=103;
            var action=new Border();var status=Note("Pause briefly between sentences.");
            var typing=Note("Captions only. Nothing is saved to History.");
            var sourceNote=Note(ModelName(speech)+"   ·   "+ModelName(writer));
            string Name(string code)=>code=="auto"?"Auto-detect":code==""?"Choose language":SpeechModels.Language(code);
            bool closed=false,running=false,type=false,stopping=false,startedListening=false,missed=false;
            var automatic=Toggle(false,"Type in another app",b=>{
                type=b;
                typing.Text=b?"After Start, click an empty text field within 10 seconds. Changing fields stops typing.":
                    "Captions only. Nothing is saved to History.";
            });
            var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(180)};
            TranslationField destination=null;
            bool arming=false,checking=false;
            DateTime until=DateTime.MinValue;
            void Disarm(string notice)
            {
                timer.Stop();destination=null;arming=false;
                if(!closed)typing.Text=notice;
            }
            typingNotice=Disarm;
            timer.Tick+=async(s,e)=>{
                if(destination!=null)
                {
                    if(!destination.Focused())Disarm("Focus changed. Captions only.");
                    return;
                }
                if(!arming||checking)return;
                if(DateTime.UtcNow>=until){Disarm("No supported text field found. Captions only.");return;}
                if(IsActive)return;
                checking=true;
                var found=await TranslationField.Capture();
                checking=false;
                if(!arming||closed||found==null)return;
                destination=found;arming=false;
                typing.Text="Typing into the selected field. Change focus to stop typing.";
            };
            Task delivery=Task.CompletedTask;
            async Task TypeResult(Task previous,string text)
            {
                var field=destination;
                if(field==null)return;
                await previous;
                if(closed||field!=destination)return;
                var safe=await field.Verify();
                if(closed||field!=destination)return;
                if(!safe||!field.Focused()){Disarm("The text field changed. Captions only.");return;}
                Send("typeTranslation",field.Window.ToInt64(),field.Field.ToInt64(),field.ProcessId,text.Trim()+" ");
            }

            var copy=Link("Copy translation",()=>Send("copy",output.Text),"copy");copy.IsEnabled=false;
            var clear=Link("Clear",()=>{input.Clear();output.Clear();copy.IsEnabled=false;missed=false;});
            void Ready()
            {
                running=stopping=startedListening=false;
                left.IsEnabled=right.IsEnabled=automatic.IsEnabled=clear.IsEnabled=true;
                var start=Act("Start translation",Start,"mic",true);
                start.IsEnabled=target!=""&&target!=source;
                action.Child=start;
            }
            void Options(bool spoken)
            {
                if(choices.Child!=null){choices.Child=null;return;}
                var list=Stack();
                foreach(var code in (spoken?from:translationLanguages).Where(c=>spoken||c!=source).OrderBy(c=>c=="auto"?"":Name(c)))
                {
                    bool selected=(spoken?source:target)==code;
                    var item=Pair(Label(Name(code),14,selected?Main:Ink,selected?600:450),selected?new Glyph("check",15,Main):null);
                    list.Children.Add(Touch(item,()=>{
                        if(spoken){source=code;if(target==source)target="";}else target=code;
                        choices.Child=null;
                        Languages();Ready();
                    },Name(code),selected?Tint:Clear,Soft,8,Pad(11,8)));
                }
                var scroll=Scroll(list);scroll.MaxHeight=174;
                choices.Child=MarginOf(Box(scroll,Paper,10,All(5),Edge),0,6);
            }
            void Languages()
            {
                left.Child=from.Length==1?(FrameworkElement)Label(Name(source),14,Ink,600):
                    Dropdown(Name(source),null,"Spoken language",()=>Options(true));
                right.Child=Dropdown(Name(target),null,"Translate into",()=>Options(false));
            }
            void Stop()
            {
                if(stopping||!running)return;
                stopping=true;FinishTool();action.Child=Link("Cancel",CancelTool);
                status.Text="Finishing the last sentence…";
            }
            void Progress(string text)
            {
                if(closed)return;
                var lines=text.Split(new[]{'\n'},3);
                var f=lines[0].Split('\t');
                if(f[0]=="Live"&&!stopping)
                {
                    if(!startedListening)
                    {
                        startedListening=true;
                        action.Child=Act("Stop",Stop,"square",true);
                        if(type)
                        {
                            arming=true;until=DateTime.UtcNow.AddSeconds(10);
                            typing.Text="Click a text field in another app now.";timer.Start();
                        }
                    }
                    status.Text="Listening   "+Clock(N(f[1]))+(N(f[2])>0?"   ·   Translating…":"");
                }
                if(f[0]=="Processing")
                {
                    stopping=true;status.Text="Finishing the last sentence…";action.Child=Link("Cancel",CancelTool);
                }
                if(f[0]!="Voice"||lines.Length<2)return;
                input.AppendText((input.Text.Length==0?"":" ")+lines[1]);input.ScrollToEnd();
                if(f[1]=="Translation"&&lines.Length==3)
                {
                    output.AppendText((output.Text.Length==0?"":" ")+lines[2]);output.ScrollToEnd();
                    copy.IsEnabled=true;
                    if(destination!=null)delivery=TypeResult(delivery,lines[2]);
                }
                else {missed=true;Disarm("A phrase could not be translated. Check the original. Typing paused.");}
            }
            async void Start()
            {
                if(running||target==""||source==target)return;
                choices.Child=null;running=true;
                if(input.Text.Length>0){input.Clear();output.Clear();copy.IsEnabled=false;}
                left.IsEnabled=right.IsEnabled=automatic.IsEnabled=clear.IsEnabled=false;
                missed=false;
                UserOptions.Set("TranslateFrom",source);UserOptions.Set("TranslateTo",target);
                status.Text="Opening microphone…";action.Child=Link("Cancel",CancelTool);
                typing.Text=type?"Wait for the microphone, then click a field in another app.":"Captions only. Nothing is saved to History.";
                var done=await RunTool(VoiceRequest("Translate",source,speech.key)+"\t"+target+"\t"+writer.key,Progress,()=>delivery);
                if(closed)return;
                Disarm(type?"Typing has stopped. Choose the destination again next time.":"Captions only. Nothing is saved to History.");
                status.Text=done=="Complete\n"?(missed?"Some phrases could not be translated. Review the original.":"Translation finished."):
                    done.Substring(done.IndexOf('\n')+1);
                Ready();
            }
            Languages();Ready();
            var languages=Row((left,-1),(Center(new Glyph("arrow-right",17,Muted)),42),(right,-1));
            Dialog("translate","Live translation",Stack(languages,choices,Space(9),sourceNote,Space(15),
                Pair(Label("Original",14,Ink,600),clear),Field(input,"Speech will appear here"),
                Space(8),Pair(Label("Translation",14,Ink,600),copy),Field(output,"Check the wording before sharing"),
                Space(13),Pair(Label("Type in another app",14,Ink,600),automatic),Space(4),typing,
                Space(15),Rule(),Space(13),Pair(status,MarginOf(action,10))),610,()=>{
                    closed=true;typingNotice=null;Disarm("");CancelTool();
                });
        }
    }
}
