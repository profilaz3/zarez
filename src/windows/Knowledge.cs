using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        // Only in memory, for the lifetime of one search. Never make another
        // copy on disk of a history entry a user might later delete.
        private sealed class Passage
        {
            internal int Category,Version,Section,Tab;
            internal string Title,When,Text,Group;
            internal long Dictation;
            internal SavedRecording Item;
            internal Library.Hit Hit;
            internal Passage NextTurn;
            private HashSet<string> words;
            internal HashSet<string> Words()
            {
                var cached=Volatile.Read(ref words);
                if(cached!=null)return cached;
                var terms=Library.Terms((Item!=null?Title+" ":"")+Text);
                var value=new HashSet<string>(terms.Select(Library.Stem));
                return Interlocked.CompareExchange(ref words,value,null)??value;
            }
        }
        private static IEnumerable<Passage> Sources(object[][] recent,SavedRecording[] recordings,CancellationToken stop)
        {
            foreach(var row in recent)
            {
                stop.ThrowIfCancellationRequested();
                long id=N(row[8]);
                var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                int chosen=(int)N(row[5]);
                foreach(int variant in new[]{chosen,0,1,2,3}.Distinct())
                {
                    if(variant<0||variant>3)continue;
                    string text=OneLine(VersionText(row,variant));
                    if(text.Length==0||!seen.Add(text))continue;
                    yield return new Passage{Category=1,Dictation=id,Group="d"+id,Version=variant,
                        When=HistoryTime(row,false),Title="Dictation   ·   "+ModeName(variant),Text=text};
                }
            }
            foreach(var item in recordings)
            {
                stop.ThrowIfCancellationRequested();
                string date=item.Started==DateTime.MinValue?"":item.Started.ToString("d MMM yyyy",Inv);
                int n=0;
                Passage Row(int tab,string kind,string text,int at=-1)=>new Passage{
                    Category=tab==0?2:3,Item=item,Group=item.id+"/"+(++n),Tab=tab,
                    Title=item.Title+"   ·   "+kind,Text=OneLine(text),When=date+(at<0?"":"   ·   "+Clock(at))};
                Passage prior=null;
                foreach(var hit in Library.Turns(item))
                {
                    stop.ThrowIfCancellationRequested();
                    string who=hit.Turn.Who;
                    var p=Row(0,who.Length==0?"Transcript":who,hit.Turn.Text,hit.Turn.At);
                    p.Hit=hit;p.Section=hit.Index;
                    if(prior!=null)prior.NextTurn=p;
                    prior=p;
                    yield return p;
                }
                foreach(string text in Turn.Paragraphs(item.notes))yield return Row(2,"My notes",text);
                foreach(var mark in item.marks)
                    if(!String.IsNullOrWhiteSpace(mark.text))yield return Row(2,"Bookmark",mark.text,mark.at);
                for(int i=0;i<item.parts.Length;i++)
                    foreach(string text in Turn.Paragraphs(item.parts[i].notes))
                    {
                        var p=Row(1,"Recap",text,item.parts[i].from);
                        p.Section=i;
                        yield return p;
                    }
            }
        }
        private static List<Passage> Matches(Passage[] sources,string query,int filter,CancellationToken stop)
        {
            var terms=Library.Terms(query).Select(Library.Stem).Distinct().Take(20).ToArray();
            var found=new List<(Passage source,int[] hits,double bonus)>();
            var counts=new int[terms.Length];
            foreach(var s in sources)
            {
                stop.ThrowIfCancellationRequested();
                if(filter!=0&&s.Category!=filter)continue;
                bool exact=s.Text.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                bool named=s.Item!=null&&s.Title.IndexOf(query,StringComparison.OrdinalIgnoreCase)>=0;
                var words=s.Words();
                var matches=Enumerable.Range(0,terms.Length).Where(i=>words.Contains(terms[i])).ToArray();
                if(matches.Length==0&&!exact&&!named)continue;
                foreach(int i in matches)counts[i]++;
                found.Add((s,matches,exact?6:named?2:0));
            }
            double Score((Passage source,int[] hits,double bonus) hit)=>
                hit.bonus+hit.hits.Sum(i=>Math.Log(1+sources.Length/(1.0+counts[i])));
            // Preserve the most relevant variant, even when the original
            // dictation was later polished or summarized.
            return found.OrderByDescending(Score).GroupBy(h=>h.source.Group).Select(g=>g.First().source)
                .Take(60).ToList();
        }
        // A reply such as “Friday at noon” can have no words in common
        // with the question. Keep its own timestamp and speaker as a source.
        private static List<Passage> Candidates(List<Passage> hits)
        {
            var result=new List<Passage>();
            foreach(var hit in hits)
            {
                if(!result.Contains(hit))result.Add(hit);
                if(result.Count==18)break;
                if(hit.NextTurn!=null&&!result.Contains(hit.NextTurn))result.Add(hit.NextTurn);
                if(result.Count==18)break;
            }
            return result;
        }
        private static string Excerpt(string text,string query,int max)
        {
            if(text.Length<=max)return text;
            int index=text.IndexOf(query,StringComparison.OrdinalIgnoreCase);
            if(index<0)
                index=Library.Terms(query).Select(t=>text.IndexOf(t,StringComparison.OrdinalIgnoreCase))
                    .Where(i=>i>=0).DefaultIfEmpty(0).Min();
            int start=Math.Max(0,Math.Min(index-max/4,text.Length-max));
            if(start>0&&Char.IsLowSurrogate(text[start]))start--;
            int end=Math.Min(text.Length,start+max);
            if(end<text.Length&&Char.IsLowSurrogate(text[end]))end--;
            return (start>0?"… ":"")+text.Substring(start,end-start)+(end<text.Length?" …":"");
        }
        private void OpenPassage(Passage p)
        {
            if(p.Item==null)
            {
                if(!data.recent.Any(r=>N(r[8])==p.Dictation)){Notify("This dictation is no longer in History.");return;}
                Dismiss();Result(p.Dictation,p.Version);
                return;
            }
            if(library==null||!library.Items.Contains(p.Item)){Notify("This recording is no longer available.");return;}
            if(SessionActive){Notify("Finish the current recording to open this source.");return;}
            Dismiss();OpenRecord(p.Item,p.Hit,p.Tab,p.Section);
        }
        // An optional local writer can choose source numbers. Never display
        // generated claims or follow model-provided links.
        private static List<Passage> AnswerSources(string response,List<Passage> candidates)
        {
            if(!response.StartsWith("Answer\n",StringComparison.Ordinal))return new List<Passage>();
            return response.Substring(7).Split('\n').Select(n=>Int32.TryParse(n,out int i)?i:0)
                .Where(i=>i>0&&i<=candidates.Count).Distinct().Take(5).Select(i=>candidates[i-1]).ToList();
        }
        private void KnowledgeSearch()
        {
            var field=Input("","Search saved text");field.MaxLength=300;
            var intro="Search dictations, recordings, notes and bookmarks on this PC.";
            var status=Note(intro);
            var rows=Stack();
            var tabs=new Border();
            Button ask=null;
            var buttons=new List<Button>();
            int category=0;
            bool closed=false,answering=false;
            var lifetime=new CancellationTokenSource();
            CancellationTokenSource pendingQuery=null;
            Task<Passage[]> index=null;
            void Tabs()
            {
                tabs.Child=Segment(new[]{"All","Dictations","Recordings","Notes"},category,n=>{
                    category=n;Tabs();Search(false);
                },"search-kind");
            }
            void List(List<Passage> hits,string query)
            {
                rows.Children.Clear();buttons.Clear();
                int i=0;
                foreach(var item in hits)
                {
                    bool hide=pref.previews==0&&item.Item==null;
                    string excerpt=hide?"Open to read this dictation":Excerpt(item.Text,query,260);
                    var caption=Pair(Label(item.Title,13,Main,600),MarginOf(Label(item.When,12.5,Muted),10));
                    var body=Stack(caption,Space(6),Label(excerpt,14,Ink,450,true));
                    var open=Touch(body,()=>OpenPassage(item),"Open source "+(++i),Paper,Soft,11,Pad(12,12));
                    if(i>1)rows.Children.Add(Rule());
                    rows.Children.Add(open);buttons.Add(open);
                }
            }
            async void Search(bool question)
            {
                if(answering||closed)return;
                pendingQuery?.Cancel();pendingQuery?.Dispose();
                pendingQuery=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
                var stop=pendingQuery.Token;
                string query=field.Text.Trim();
                ask.IsEnabled=query.Length>0;
                rows.Children.Clear();buttons.Clear();
                if(query.Length==0){status.Text=intro;return;}
                status.Text="Searching…";
                try
                {
                    if(!question)await Task.Delay(180,stop);
                    if(index==null)
                    {
                        var history=pref.keepHistory!=0?data.recent:Array.Empty<object[]>();
                        var records=library?.Items.ToArray()??Array.Empty<SavedRecording>();
                        var token=lifetime.Token;
                        index=Task.Run(()=>Sources(history,records,token).ToArray(),token);
                    }
                    var all=await index;
                    stop.ThrowIfCancellationRequested();
                    int kind=category;
                    var hits=await Task.Run(()=>Matches(all,query,kind,stop),stop);
                    stop.ThrowIfCancellationRequested();
                    if(hits.Count==0){status.Text="No matching passages. Try a name or a phrase you remember.";return;}
                    status.Text=hits.Count==60?"Showing the 60 best matches.":hits.Count==1?"1 source":hits.Count+" sources";
                    var candidates=question?Candidates(hits):null;
                    if(question&&candidates.Count>1&&NotesWriter?.Local==true&&data.lab.runtime!=0&&!busy&&!SessionActive&&!AnyDownload)
                    {
                        answering=true;field.IsReadOnly=true;tabs.IsEnabled=ask.IsEnabled=false;
                        status.Text="Checking the closest passages with "+ModelName(NotesWriter)+"…";
                        var request="Ask\t"+(data.cpu!=0?"1":"0")+"\n"+OneLine(query)+"\n"+
                            String.Join("\n",candidates.Select(p=>OneLine(p.Title)+" · "+Excerpt(p.Text,query,480)));
                        var response=await RunTool(request,s=>{});
                        stop.ThrowIfCancellationRequested();
                        var chosen=AnswerSources(response,candidates);
                        if(chosen.Count>0){hits=chosen;status.Text="From your saved text. Open a passage to see the original.";}
                        else status.Text="No clear answer. These are the closest passages.";
                    }
                    else if(question)status.Text="Closest passages from your saved text.";
                    List(hits,query);
                }
                catch(OperationCanceledException){}
                finally
                {
                    if(!stop.IsCancellationRequested&&answering)
                    {answering=false;field.IsReadOnly=false;ask.IsEnabled=tabs.IsEnabled=true;}
                }
            }
            ask=Act("Ask",()=>Search(true),"text-check");
            field.TextChanged+=(s,e)=>Search(false);
            field.KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Search(true);}};
            ListKeys(field,field,()=>buttons.ToArray());ListKeys(rows,field,()=>buttons.ToArray());
            Tabs();ask.IsEnabled=false;
            Dialog("knowledge","Search",rows,700,()=>{
                closed=true;lifetime.Cancel();pendingQuery?.Dispose();lifetime.Dispose();
                if(answering)CancelTool();
            },pinned:Stack(Pair(Field(field,"Search or ask a question"),MarginOf(ask,10)),Space(10),tabs,MarginOf(status,2,12,2,8)));
            field.Focus();
        }
    }
}
