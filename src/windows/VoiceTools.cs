using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        // One cancellable local helper can own the microphone and models at
        // a time. A closed sheet must never resume when a late permit arrives.
        private MeetingSession currentTool;
#if WINDOW_TESTS
        internal Func<string,Action<string>,Task<string>> ToolForTest;
#endif
        private void CancelTool()
        {
            var job=currentTool;
            currentTool=null;
            job?.Abort();
        }
        private void FinishTool()
        {
            try{currentTool?.Stop();}
            catch(Exception e) when(e is IOException||e is InvalidOperationException){}
        }
        private async Task<string> RunTool(string request,Action<string> progress,Func<Task> drain=null)
        {
#if WINDOW_TESTS
            if(ToolForTest!=null)return await ToolForTest(request,progress);
#endif
            if(currentTool!=null||toolBusy)return "Error\nFinish the current task first.";
            using(var job=new MeetingSession())
            {
                currentTool=job;
                bool owned=false;
                try
                {
                    owned=await ReserveTool(request.Split('\t')[0]);
                    if(!owned||currentTool!=job||pipe.Ended)return "Error\nStopped.";
                    var result=await job.Start(request,s=>Dispatcher.Invoke(new Action(()=>{
                        if(currentTool==job)progress(s);
                    })));
                    if(drain!=null&&currentTool==job)await drain();
                    return currentTool==job?result:"Error\nStopped.";
                }
                catch(Exception e) when(e is IOException||e is Win32Exception||e is InvalidOperationException||
                    e is UnauthorizedAccessException||e is ArgumentException||e is InvalidDataException)
                {return currentTool==job?"Error\nThe local helper stopped. Check your devices and model files.":"Error\nStopped.";}
                finally
                {
                    if(currentTool==job)currentTool=null;
                    if(owned)ReleaseTool();
                }
            }
        }
        private string VoiceRequest(string task,string language,string keys)=>String.Join("\t",task,language,
            pref.clean!=0?"1":"0",data.cpu!=0?"1":"0",pref.mic??"",keys);
        private static string Seconds(long ms)=>(ms/1000.0).ToString("0.00",Inv)+" s";

        // Word-level Levenshtein distance, with independent punctuation and
        // capitalization excluded. Do not call this a general accuracy score.
        private static string Difference(string sample,string transcript)
        {
            string[] Words(string s)=>Regex.Matches(s.ToLowerInvariant().Replace("’","").Replace("'",""),@"[\p{L}\p{M}\p{Nd}]+")
                .Cast<Match>().Select(m=>m.Value).ToArray();
            var reference=Words(sample);var heard=Words(transcript);
            if(reference.Length==0||reference.Length>140||heard.Length>512)return "";
            var d=Enumerable.Range(0,heard.Length+1).ToArray();
            for(int i=1;i<=reference.Length;i++)
            {
                int prev=d[0];d[0]=i;
                for(int j=1;j<=heard.Length;j++)
                {
                    int left=d[j-1],above=d[j];
                    d[j]=Math.Min(Math.Min(left,above)+1,prev+(reference[i-1]==heard[j-1]?0:1));
                    prev=above;
                }
            }
            int edits=d[heard.Length];
            return edits==0?"Words match":edits==1?"1 word edit":edits+" word edits";
        }
        private FrameworkElement SampleResult(Model m,string transcript,string device,long load,long elapsed,string reference,Action choose)
        {
            bool ok=!String.IsNullOrWhiteSpace(transcript);
            var compare=Difference(reference,transcript);
            var detail=ok?device+"   ·   "+Seconds(load)+" load   ·   "+Seconds(elapsed)+" transcribe"+
                (compare==""?"":"   ·   "+compare):"No transcript. Check the model file or try a longer sample.";
            var right=!ok?null:ActiveVoice?.key==m.key?(FrameworkElement)Label("Selected",13,Main,600):
                Link("Use model",choose);
            return MarginOf(Box(Stack(Pair(Label(ModelName(m),15,Ink,600,true),right),
                ok?MarginOf(Label(transcript,14,Ink,400,true),0,7):null,Space(7),Note(detail)),Tint,12,All(14)),0,10);
        }
        private void VoiceTest()
        {
            // With automatic detection, use a fixed English prompt so that
            // English-only engines can participate in this comparison too.
            var language=CurrentLanguage=="auto"?"en":CurrentLanguage;
            var models=data.speech.models.Where(m=>m.Local&&SpeechModels.Matches(m,language)&&
                (!StreamSelection||Catalog.Streams(m.key))).OrderByDescending(m=>m.key==ActiveVoice?.key).ToArray();
            var status=Note(models.Length==0?"Install a compatible model first.":String.Join("   ·   ",models.Select(ModelName)));
            var sample=Input(language=="en"?"Please send the revised notes to Alex by Friday afternoon.":"","Words to compare",true,64);
            sample.MaxLength=340;sample.MaxHeight=90;
            var results=Stack();
            var buttons=new Border();
            var actions=new List<FrameworkElement>();
            var samples=new List<(Model model,string transcript,string device,long load,long elapsed)>();
            void ShowResults(bool finished)
            {
                results.Children.Clear();actions.Clear();
                foreach(var r in samples)
                {
                    var row=SampleResult(r.model,r.transcript,r.device,r.load,r.elapsed,sample.Text,()=>{
                        if(!CanChangeModels)return;
                        Dismiss();SelectFile(r.model);
                    });
                    row.IsEnabled=finished;
                    results.Children.Add(row);actions.Add(row);
                }
            }
            sample.TextChanged+=(s,e)=>ShowResults(true);
            bool closed=false;
            void Ready()
            {
                sample.IsReadOnly=false;
                var start=Act(results.Children.Count>0?"Record again":"Record sample",Record,"mic",true);
                start.IsEnabled=models.Length>0;
                buttons.Child=start;
                foreach(var b in actions)b.IsEnabled=true;
            }
            void OnProgress(string packet)
            {
                var lines=packet.Split(new[]{'\n'},2);
                var f=lines[0].Split('\t');
                if(f[0]=="Live"){status.Text="Listening   "+Clock(N(f[1]))+" / 0:20";return;}
                if(f[0]=="Processing"){buttons.Child=Link("Cancel",Dismiss);status.Text="Comparing…";return;}
                if(f[0]!="Voice"||f.Length<3)return;
                var m=models.FirstOrDefault(x=>x.key==f[2]);if(m==null)return;
                if(f[1]=="Testing"){status.Text="Testing "+ModelName(m)+"…";return;}
                if(f[1]!="Result"||f.Length!=6||lines.Length!=2)return;
                samples.Add((m,lines[1],f[3],N(f[4]),N(f[5])));
                ShowResults(false);
            }
            async void Record()
            {
                if(toolBusy)return;
                samples.Clear();ShowResults(false);sample.IsReadOnly=true;
                status.Text="Opening microphone…";
                var stop=Act("Stop and compare",()=>{FinishTool();buttons.Child=Link("Cancel",Dismiss);});
                // Do not signal a helper before its pipes are ready.
                stop.IsEnabled=false;buttons.Child=stop;
                var done=await RunTool(VoiceRequest("Compare",language,String.Join(",",models.Select(m=>m.key))),packet=>{
                    if(packet.StartsWith("Live\t"))stop.IsEnabled=true;
                    OnProgress(packet);
                });
                if(closed)return;
                status.Text=done.StartsWith("Error\n")?done.Substring(6):"Comparison complete. Your selection is unchanged.";
                Ready();
            }
            Ready();
            var heading=SpeechModels.Language(language)+"   ·   "+(String.IsNullOrEmpty(pref.mic)?"Auto microphone":pref.micName);
            Dialog("voiceTest","Test with your voice",Stack(Label(heading,14,Main,600,true),Space(10),
                Note("Read this sentence or enter your own. Clear the field to skip word comparison."),Space(9),
                Field(sample,"Optional reference sentence"),Space(13),Pair(status,MarginOf(buttons,12)),
                Space(8),Note("Up to 20 seconds. Audio stays in memory and is discarded after the test."),results),
                635,()=>{closed=true;CancelTool();});
        }
    }
}
