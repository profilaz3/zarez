using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Text.RegularExpressions;

namespace VoiceDesktop
{
    // Plain data for meeting.json. Names are part of the file format.
    public sealed class SavedPart
    {
        public int from,to,matched,remote;
        public string text="",notes="",source="";
        // Start of each paragraph in text, in milliseconds. -1 when unknown.
        public int[] times;
        public string[] names;
    }
    public sealed class SavedMark
    {
        public int at;
        public string text="";
    }
    public sealed class SavedRecording
    {
        public int version=1;
        public string id,title="",warning="",model="",language="",notes="";
        // "open" until every section is transcribed. An open recording with
        // audio on disk can be transcribed again after a crash.
        public string state="open";
        public bool meeting,linked,imported,clean;
        public string started;
        public int duration;
        // The file kept up to date in the export folder. An empty hash with a
        // path means the user took it over.
        public string exported="",exportHash="";
        public bool exportWaiting;
        public SavedPart[] parts=new SavedPart[0];
        public SavedMark[] marks=new SavedMark[0];
        internal bool HasNotes=>notes.Trim().Length>0||marks.Length>0;

        internal bool Done=>state=="done";
        internal DateTime Started=>DateTime.TryParse(started,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out var t)?t:DateTime.MinValue;
        internal string Kind=>imported?"Imported file":meeting?(linked?"Google Meet":"Meeting"):"Long dictation";
        internal string Title=>String.IsNullOrWhiteSpace(title)?Kind:title;
        internal IEnumerable<string> People=>parts.SelectMany(p=>p.names??new string[0])
            .Where(n=>n!="Unclear"&&n!="Microphone"&&!Regex.IsMatch(n,@"^Speaker \d+$")).Distinct(StringComparer.CurrentCultureIgnoreCase);
        internal void Repair()
        {
            title=title??"";warning=warning??"";model=model??"";language=language??"";notes=notes??"";exported=exported??"";exportHash=exportHash??"";
            marks=(marks??new SavedMark[0]).Where(m=>m!=null).ToArray();
            parts=(parts??new SavedPart[0]).Where(p=>p!=null).ToArray();
            foreach(var p in parts)
            {
                p.text=p.text??"";p.notes=p.notes??"";p.source=p.source??"";
                p.names=(p.names??new string[0]).Where(n=>n!=null).ToArray();
            }
            foreach(var m in marks)m.text=m.text??"";
        }
    }

    // One paragraph of a transcript: "Name: what they said".
    internal sealed class Turn
    {
        internal int At=-1;
        internal string Who="",Text="";
        internal static readonly Regex Break=new Regex(@"(?:\r?\n){2,}");
        internal static string[] Paragraphs(string text)=>Break.Split(text??"").Where(p=>p.Trim().Length>0).ToArray();
        internal static List<Turn> Read(string text,int[] times,string[] names)
        {
            var rows=Paragraphs(text);
            var turns=new List<Turn>();
            for(int i=0;i<rows.Length;i++)
            {
                var turn=new Turn{At=times!=null&&i<times.Length?times[i]:-1,Text=rows[i].Trim()};
                int colon=turn.Text.IndexOf(": ",StringComparison.Ordinal);
                if(colon>0&&names!=null&&names.Concat(new[]{"Unclear"}).Contains(turn.Text.Substring(0,colon)))
                {
                    turn.Who=turn.Text.Substring(0,colon);
                    turn.Text=turn.Text.Substring(colon+2);
                }
                turns.Add(turn);
            }
            return turns;
        }
        // Keep each paragraph's time through manual edits. Unchanged paragraphs
        // at both ends anchor the match. Edits inside keep the times of the
        // rows they replace, and added rows have no time.
        internal static int[] Realign(string before,int[] times,string after)
        {
            var a=Paragraphs(before);var b=Paragraphs(after);
            var result=Enumerable.Repeat(-1,b.Length).ToArray();
            if(times==null||times.Length!=a.Length)return result;
            int head=0,tail=0;
            while(head<a.Length&&head<b.Length&&a[head]==b[head]){result[head]=times[head];head++;}
            while(tail<a.Length-head&&tail<b.Length-head&&a[a.Length-1-tail]==b[b.Length-1-tail])
            {result[b.Length-1-tail]=times[a.Length-1-tail];tail++;}
            int left=a.Length-head-tail,right=b.Length-head-tail;
            if(left==right)
                for(int i=0;i<left;i++)result[head+i]=times[head+i];
            else if(left>0&&right>0)
            {
                result[head]=times[head];
                int from=head+1;
                for(int i=head+1;i<head+right;i++)
                {
                    int found=Array.IndexOf(a,b[i],from);
                    if(found<0||found>=head+left)continue;
                    result[i]=times[found];from=found+1;
                }
            }
            return result;
        }
    }

    // User choices for recordings, kept beside the library.
    public sealed class RecordingOptions
    {
        public int version=1;
        public bool autosave=true,protect=true,keepAudio,browserOnly,exportMeetings;
        public string model="speech-multi",language="en",exportFolder="",exportKind=".md";
    }

    internal sealed class Library
    {
        internal const string FileName="meeting.json",Audio="audio.wav";
        private static readonly Regex valid=new Regex(@"^\d{8}-\d{6}-[0-9a-f]{6}$");
        private readonly string root;
        internal readonly List<SavedRecording> Items=new List<SavedRecording>();
        internal RecordingOptions Options=new RecordingOptions();
        internal int Damaged {get;private set;}
        internal Library(string directory){root=directory;}
        internal string Root=>root;
        internal static bool FileError(Exception e)=>e is IOException||e is UnauthorizedAccessException||
            e is System.Security.SecurityException||e is NotSupportedException||e is ArgumentException;

        internal static string Encode<T>(T value)
        {
            using(var stream=new MemoryStream())
            {
                new DataContractJsonSerializer(typeof(T)).WriteObject(stream,value);
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
        private static T Read<T>(string path)
        {
            using(var stream=File.OpenRead(path))
                return (T)new DataContractJsonSerializer(typeof(T)).ReadObject(stream);
        }
        // Replace the file in one step. An interrupted save keeps the last one.
        private static void Write<T>(string path,T value)
        {
            string draft=path+".tmp";
            using(var stream=new FileStream(draft,FileMode.Create,FileAccess.Write,FileShare.None))
            {
                var bytes=Encoding.UTF8.GetBytes(Encode(value));
                stream.Write(bytes,0,bytes.Length);
                stream.Flush(true);
            }
            if(File.Exists(path))File.Replace(draft,path,null,true);
            else File.Move(draft,path);
        }
        internal void Load()
        {
            Items.Clear();Damaged=0;
            try
            {
                var options=Path.Combine(root,"options.json");
                if(File.Exists(options))Options=Read<RecordingOptions>(options)??new RecordingOptions();
            }
            catch(Exception e) when(FileError(e)||e is System.Runtime.Serialization.SerializationException){Options=new RecordingOptions();}
            if(!Directory.Exists(root))return;
            foreach(var folder in Directory.GetDirectories(root).Where(d=>valid.IsMatch(Path.GetFileName(d))))
            {
                try
                {
                    var item=Read<SavedRecording>(Path.Combine(folder,FileName));
                    if(item==null){Damaged++;continue;}
                    item.id=Path.GetFileName(folder);
                    item.Repair();
                    Items.Add(item);
                }
                catch(Exception e) when(FileError(e)||e is System.Runtime.Serialization.SerializationException){Damaged++;}
            }
            Items.Sort((a,b)=>String.CompareOrdinal(b.id,a.id));
        }
        internal bool SaveOptions()
        {
            try {Directory.CreateDirectory(root);Write(Path.Combine(root,"options.json"),Options);return true;}
            catch(Exception e) when(FileError(e)){return false;}
        }
        internal SavedRecording Create(DateTime started)
        {
            return new SavedRecording{started=started.ToString("o",CultureInfo.InvariantCulture),
                id=started.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N").Substring(0,6)};
        }
        internal string Folder(SavedRecording item)
        {
            if(!valid.IsMatch(item.id??""))throw new InvalidDataException("Invalid recording id.");
            return Path.Combine(root,item.id);
        }
        internal bool Save(SavedRecording item)
        {
            try
            {
                var folder=Folder(item);
                Directory.CreateDirectory(folder);
                Write(Path.Combine(folder,FileName),item);
            }
            catch(Exception e) when(FileError(e)){return false;}
            if(!Items.Contains(item)){Items.Insert(0,item);Items.Sort((a,b)=>String.CompareOrdinal(b.id,a.id));}
            return true;
        }
        internal bool Delete(SavedRecording item)
        {
            try
            {
                var folder=Folder(item);
                if(Directory.Exists(folder))
                {
                    // Remove only files this app writes. Anything the user put
                    // in the folder stays, and the folder with it.
                    // The details go last, so a file in use keeps the recording listed.
                    foreach(var name in new[]{Audio,"output.pcm","mic.pcm",FileName+".tmp",FileName})
                        File.Delete(Path.Combine(folder,name));
                    if(!Directory.EnumerateFileSystemEntries(folder).Any())Directory.Delete(folder);
                }
            }
            catch(Exception e) when(FileError(e)){return false;}
            Items.Remove(item);
            return true;
        }
        internal bool DeleteAudio(SavedRecording item)
        {
            try
            {
                foreach(var name in new[]{Audio,"output.pcm","mic.pcm"})File.Delete(Path.Combine(Folder(item),name));
                return true;
            }
            catch(Exception e) when(FileError(e)){return false;}
        }
        internal string AudioFile(SavedRecording item)
        {
            var path=Path.Combine(Folder(item),Audio);
            return File.Exists(path)?path:null;
        }
        private bool Has(SavedRecording item,string name)
        {
            var file=new FileInfo(Path.Combine(Folder(item),name));
            return file.Exists&&file.Length>32000;
        }
        // Audio of a recording whose transcript is not finished.
        internal bool Spooled(SavedRecording item)=>Has(item,"output.pcm")||Has(item,"mic.pcm");
        internal bool Recoverable(SavedRecording item)=>!item.Done&&(Spooled(item)||Has(item,Audio));

        internal sealed class Hit
        {
            internal SavedRecording Item;
            internal SavedPart Part;
            internal int Index;
            internal Turn Turn;
            internal double Score;
        }
        internal static IEnumerable<Hit> Turns(SavedRecording item)
        {
            for(int i=0;i<item.parts.Length;i++)
                foreach(var turn in Turn.Read(item.parts[i].text,item.parts[i].times,item.parts[i].names))
                    yield return new Hit{Item=item,Part=item.parts[i],Index=i,Turn=turn};
        }
        internal static string Snippet(SavedRecording item,string query,out Hit hit)
        {
            hit=null;
            if(query.Length==0)return item.parts.Length==0?"":Shorten(String.Join(" ",Turns(item).Take(3).Select(h=>h.Turn.Text)),0);
            foreach(var row in Turns(item))
            {
                int at=row.Turn.Text.IndexOf(query,StringComparison.CurrentCultureIgnoreCase);
                if(at<0)continue;
                hit=row;
                return (row.Turn.Who.Length>0?row.Turn.Who+": ":"")+Shorten(row.Turn.Text,at);
            }
            var note=item.parts.Select(p=>p.notes).Concat(new[]{item.notes}).Concat(item.marks.Select(m=>m.text))
                .FirstOrDefault(n=>n.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0);
            if(note!=null)return Shorten(note,note.IndexOf(query,StringComparison.CurrentCultureIgnoreCase));
            return item.Title.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0||
                item.People.Any(n=>n.IndexOf(query,StringComparison.CurrentCultureIgnoreCase)>=0)?Snippet(item,"",out hit):null;
        }
        private static string Shorten(string text,int at)
        {
            text=Regex.Replace(text,@"\s+"," ").Trim();
            int start=Math.Max(0,Math.Min(at,text.Length)-60);
            if(start>0){int space=text.IndexOf(' ',start);if(space>0&&space<at)start=space+1;}
            return (start>0?"… ":"")+text.Substring(start,Math.Min(220,text.Length-start));
        }

        private static readonly HashSet<string> common=new HashSet<string>(("a an and are as at be been but by can could did do does for from "+
            "had has have he her him his how i if in is it its me my of on or our she so that the their them then there they this to us was we were "+
            "what when where which who whom why will with would you your about any all say said tell know").Split(' '));
        internal static string[] Terms(string text)=>Regex.Matches((text??"").ToLowerInvariant(),@"[\p{L}\p{N}]+").Cast<Match>()
            .Select(m=>m.Value).Where(w=>w.Length>1&&!common.Contains(w)).Distinct().ToArray();
        // Rank passages for a question. Rare words count more, a name in the
        // question matches the speaker, and simple endings are ignored.
        internal static List<Hit> Find(IEnumerable<SavedRecording> items,string question,int limit)
        {
            var rows=items.SelectMany(Turns).ToList();
            var terms=Terms(question).Select(Stem).Distinct().ToArray();
            if(terms.Length==0)return new List<Hit>();
            var words=rows.Select(r=>new HashSet<string>(Regex.Matches((r.Turn.Who+" "+r.Turn.Text).ToLowerInvariant(),@"[\p{L}\p{N}]+")
                .Cast<Match>().Select(m=>Stem(m.Value)))).ToList();
            var weight=terms.ToDictionary(t=>t,t=>Math.Log(1+rows.Count/(1.0+words.Count(w=>w.Contains(t)))));
            for(int i=0;i<rows.Count;i++)
            {
                rows[i].Score=terms.Where(words[i].Contains).Sum(t=>weight[t]);
                if(rows[i].Score>0)rows[i].Score*=1+Math.Min(1,words[i].Count/12.0)*.35;
            }
            // An answer often follows the question that names the topic.
            var scores=rows.Select(r=>r.Score).ToArray();
            for(int i=0;i<rows.Count;i++)
                for(int back=1;back<=2&&i-back>=0&&rows[i-back].Item==rows[i].Item;back++)
                    rows[i].Score=Math.Max(rows[i].Score,rows[i].Score*.7+scores[i-back]*(back==1?.6:.35));
            return rows.Where(r=>r.Score>0).OrderByDescending(r=>r.Score).ThenByDescending(r=>r.Item.id).Take(limit).ToList();
        }
        internal static string Stem(string word)
        {
            foreach(var end in new[]{"ing","ed","es","s"})
                if(word.Length>end.Length+3&&word.EndsWith(end,StringComparison.Ordinal))return word.Substring(0,word.Length-end.Length);
            return word.Length>4&&word.EndsWith("e",StringComparison.Ordinal)?word.Substring(0,word.Length-1):word;
        }
    }
}
