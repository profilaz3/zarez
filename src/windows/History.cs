using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace VoiceDesktop
{
    internal sealed partial class Desk
    {
        private int version;
        private long resultId;
        private string resultState;
        private static string Plain(string s)=>(s??"").Replace("\r\n","\n").Replace('\r','\n');
        private static string BreakName(string text)
        {
            if(String.IsNullOrEmpty(text)||text.Any(c=>c!='\n'&&c!='\r'))return null;
            return Plain(text).Count(c=>c=='\n')>1?"New paragraph":"New line";
        }
        private static int CountWords(string s)=>s.Split((char[])null,StringSplitOptions.RemoveEmptyEntries).Length;
        private static string Words(string text)
        {
            int n=CountWords(text);
            return Number(n)+(n==1?" word":" words");
        }
        private bool Match(params string[] parts)=>String.IsNullOrWhiteSpace(query)||
            parts.Any(s=>s.IndexOf(query.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0);
        private FrameworkElement Searchable(string name,Func<FrameworkElement> build,FrameworkElement side=null)
        {
            var body=new Border{Child=build()};
            search=Input(query,name);
            search.MaxLength=256;
            var box=search;
            var clear=Tool("x","Clear search",()=>{box.Clear();box.Focus();});
            clear.Visibility=query.Length==0?Visibility.Collapsed:Visibility.Visible;
            filter=s=>{
                query=s;
                clear.Visibility=query.Length==0?Visibility.Collapsed:Visibility.Visible;
                body.Child=build();
            };
            box.TextChanged+=(s,e)=>filter?.Invoke(box.Text);
            box.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Escape){box.Clear();e.Handled=true;}};
            var field=Field(box,name);
            var head=Box(Row((new Glyph("search",17,Muted),18),(field,-1),(clear,0)),Paper,12,M(12,0,4),Edge);
            field.BorderThickness=All(0);
            box.GotKeyboardFocus+=(s,e)=>head.BorderBrush=B(Main);
            box.LostKeyboardFocus+=(s,e)=>head.BorderBrush=B(Edge);
            return Stack(Pair(head,side==null?null:MarginOf(side,10)),Space(13),body);
        }
        private Button HistorySize()
            =>Dropdown("Last "+pref.limit,null,"History size",()=>Options("Recent dictations","limit",pref.limit,
                (1,"Last 1"),(5,"Last 5"),(10,"Last 10"),(20,"Last 20"),(50,"Last 50"),(200,"Last 200")));
        private FrameworkElement History()
        {
            var clear=Act("Clear",()=>Confirm("Clear history?",pref.keepHistory!=0?"Removes the text and drafts, including the saved file.":"Removes the text and drafts in this session.","Clear",()=>Send("clearHistory")),"trash-2");
            meters.Add(()=>clear.IsEnabled=!busy && data.recent.Length!=0);
            return Stack(Header("History",clear),Searchable("Search dictations",()=>Recent(false),
                Help(HistorySize(),pref.keepHistory!=0?"History is saved on this PC.":"History is kept in memory and cleared when you quit.")));
        }
        // Rows from an earlier day show the date. Its number is yyyymmdd.
        private static string HistoryTime(object[] row,bool home)
        {
            long day=row.Length>11?N(row[11]):0;
            if(day==0||day==Int64.Parse(DateTime.Today.ToString("yyyyMMdd",Inv),Inv)||
                !DateTime.TryParseExact(day.ToString(Inv),"yyyyMMdd",Inv,System.Globalization.DateTimeStyles.None,out var date))return ShortTime(row[0]);
            return date.ToString("d MMM",Inv)+(home?"":", "+ShortTime(row[0]));
        }
        private FrameworkElement Recent(bool home)
        {
            if(data.recent.Length==0)return Blank("No dictations yet",pref.keepHistory!=0?"Recent dictations appear here.":"Recent dictations appear here until you quit.");
            var list=Stack();
            int index=0;
            foreach(var row in data.recent.Take(home?3:data.recent.Length))
            {
                ++index;
                string body=S(row[1]);
                string format=BreakName(body);
                if(!home&&!Match(row.Skip(1).Take(4).Select(S).ToArray())&&!Match(format??""))continue;
                if(list.Children.Count!=0)list.Children.Add(Rule());
                bool visible=pref.previews!=0;
                var preview=Label(visible?format??Plain(body).Replace('\n',' ').Trim():"Dictation "+index+"   ·   "+body.Length+" characters",
                    home?14:14.5,Ink,400,!home);
                var time=Label(HistoryTime(row,home),12.5,Muted,500);
                int kind=(int)N(row[5]);
                var state=kind>0?Inline(new Glyph(ModeIcon(kind),13,Muted),
                    MarginOf(Label(kind==3?"Cleaned up":kind==1?"Polished":"Summary",12,Muted,500),5)):null;
                FrameworkElement line;
                if(home)line=Row((time,60),(preview,-1));
                else
                {
                    preview.LineHeight=21;
                    preview.MaxHeight=42;
                    preview.TextTrimming=TextTrimming.CharacterEllipsis;
                    var meta=Inline(time,!visible||format!=null?null:MarginOf(Label("·   "+Words(body),12,Muted),7));
                    line=Stack(Pair(meta,state),Space(6),preview);
                }
                var open=Touch(line,()=>Result(N(row[8]),kind),"Open dictation "+index,Clear,Soft,9,Pad(11,home?13:15));
                var actions=Inline(home&&state!=null&&!compact?MarginOf(state,0,0,8):null,
                    Tool("copy","Copy dictation",()=>Send("copy",body)));
                Help(open,format==null&&data.writingPack!=0?"Open dictation and writing options":"Open dictation");
                list.Children.Add(Pair(open,MarginOf(actions,6)));
            }
            if(list.Children.Count==0)return Blank("No matches","Try another word.");
            var panel=ListPanel(list,15,Pad(Theme.Crisp?0:8,5));
            if(home||pref.limit>=50||data.recent.Length<pref.limit)return panel;
            return Stack(panel,MarginOf(Pair(Label("Only the last "+pref.limit+(pref.limit==1?" dictation is":" dictations are")+" kept.",13,Muted),
                Link("Keep the last 50",()=>Set("limit",50),"history")),9,9,0,0));
        }
        private static string VersionText(object[] row,int n)
            =>n==3?(row.Length>9?S(row[9]):""):n>0?S(row[n+2]):S(row[2])==""?S(row[1]):S(row[2]);
        private void Result(long id,int current,bool redraw=false)
        {
            var row=data.recent.FirstOrDefault(item=>N(item[8])==id);
            if(row==null){Dismiss();return;}
            resultId=id;
            version=current;
            bool working=live.live=="writing" && live.writingId==id;
            resultState=working?"writing":"";
            string original=VersionText(row,0);
            string text=VersionText(row,current);
            if(text=="")text=original;
            string format=BreakName(text);
            if(format!=null)
            {
                Dialog("result",format,Pair(Note(ShortTime(row[0])),
                    Act("Copy",()=>Send("copy",text),"copy",true)),395,null,redraw);
                return;
            }
            void Choose(int n)
            {
                if(VersionText(row,n)!=""){Result(id,n,true);return;}
                if(!WriterReady(n)){OpenLab(original,n);return;}
                if(!busy)Send("write",id,n);
                else Notify("Finish the current task first.");
            }
            int[] order={0,3,1,2};
            var versions=Segment(new[]{"Original",working&&live.writing==3?"Cleaning…":VersionText(row,3)==""?"Clean up":"Cleaned up",
                working&&live.writing==1?"Polishing…":S(row[3])==""?"Polish":"Polished",
                working&&live.writing==2?"Summarizing…":S(row[4])==""?"Summarize":"Summary"},Array.IndexOf(order,current),i=>Choose(order[i]));
            var message=Input(text,"Dictation text",true,134,working);
            message.MaxHeight=292;
            message.FontSize=15;
            TextBlock.SetLineHeight(message,22);
            var length=Inline(current==0?null:Note(CountWords(original).ToString(Inv)),
                current==0?null:MarginOf(new Glyph("arrow-right",14,Muted),6,0,6),Note(Words(text)));
            var meta=Pair(length,
                working?(FrameworkElement)Link("Stop writing",()=>Send("skipWriting"),"x"):
                current==0?Note("Original"):Note(T(N(row[current==3?10:5+current]))));
            var teach=Link("Add correction",()=>{Dismiss();RuleEditor(null,false,original);},"book-open");
            var test=Act("Try in Writing",()=>OpenLab(original,current),"pen-line");
            var copy=Act("Copy",()=>{
                Send("copy",message.Text);
                if(pref.suggest!=0&&Plain(message.Text)!=Plain(text))Send("corrected",id,current,message.Text);
            },"copy",true);
            var hint=Note("Copy uses your edit. The saved dictation stays unchanged.");
            hint.Visibility=Visibility.Collapsed;
            message.TextChanged+=(s,e)=>{
                hint.Visibility=Plain(message.Text)==Plain(text)?Visibility.Collapsed:Visibility.Visible;
                copy.IsEnabled=!String.IsNullOrWhiteSpace(message.Text);
            };
            Dialog("result","Dictation  ·  "+ShortTime(row[0]),Stack(versions,Space(12),Field(message),Space(9),meta,hint,Space(21),
                Pair(teach,Inline(test,MarginOf(copy,8)))),622,null,redraw);
        }
        private void RefreshResult(Message m)
        {
            if(sheet!="result")return;
            if(m.draft!=null)
            {
                string[] parts=m.draft.Split('/');
                if(parts.Length==2 && parts[0]==resultId.ToString(Inv) && Int32.TryParse(parts[1],out var n) && n>=0 && n<=3)
                    version=n;
            }
            string state=live.live=="writing" && live.writingId==resultId?"writing":"";
            if(m.state!=null || m.draft!=null || resultState!=state)Result(resultId,version,true);
        }
    }
}
