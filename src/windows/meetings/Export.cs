using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace VoiceDesktop
{
    // Writes a finished recording in formats other programs open directly.
    internal static class RecordingFile
    {
        internal const string Filter="Text document (*.txt)|*.txt|Markdown (*.md)|*.md|Word document (*.docx)|*.docx|"+
            "SubRip subtitles (*.srt)|*.srt|WebVTT subtitles (*.vtt)|*.vtt";
        internal static readonly string[] Extensions={".txt",".md",".docx",".srt",".vtt"};
        private static string Stamp(int ms)=>TimeSpan.FromMilliseconds(Math.Max(0,ms)).ToString(@"h\:mm\:ss");

        internal static void Write(string path,SavedRecording item)
        {
            // Build the whole file first, so a failure never leaves half of one.
            var bytes=Encode(Path.GetExtension(path).ToLowerInvariant(),item);
            File.WriteAllBytes(path,bytes);
        }
        // A vault note adds properties and task boxes that Obsidian and similar
        // apps understand. Other formats are the same either way.
        internal static byte[] Encode(string kind,SavedRecording item,bool vault=false)
        {
            switch(kind)
            {
                case ".docx":return Word(item);
                case ".md":return Utf8(Markdown(item,vault));
                case ".srt":return Utf8(Subtitles(item,false));
                case ".vtt":return Utf8(Subtitles(item,true));
                default:return Utf8(Text(item));
            }
        }
        private static byte[] Utf8(string text)=>new UTF8Encoding(false).GetBytes(text);

        private enum Style { Title, Meta, Heading, Turn, Bullet, Body }
        private struct Line
        {
            internal Style Kind;
            internal string Time,Who,Text;
        }
        private static IEnumerable<Line> Lines(SavedRecording item)
        {
            Line Row(Style kind,string text,string who="",string time="")=>new Line{Kind=kind,Text=text,Who=who,Time=time};
            yield return Row(Style.Title,item.Title);
            var facts=new List<string>{item.Started.ToString("d MMMM yyyy, HH:mm"),Stamp(item.duration)};
            var people=item.People.ToArray();
            if(people.Length>0)facts.Add(String.Join(", ",people));
            yield return Row(Style.Meta,String.Join("  ·  ",facts));
            if(item.warning.Length>0)yield return Row(Style.Meta,item.warning);
            if(item.parts.Any(p=>p.notes.Trim().Length>0))
            {
                yield return Row(Style.Heading,"Recap");
                foreach(var part in item.parts)
                    foreach(var raw in part.notes.Split('\n'))
                    {
                        var line=raw.Trim();
                        if(line.Length==0)continue;
                        yield return line.StartsWith("- ")?Row(Style.Bullet,line.Substring(2)):Row(Style.Body,line);
                    }
            }
            if(item.notes.Trim().Length>0||item.marks.Length>0)
            {
                yield return Row(Style.Heading,"My notes");
                foreach(var line in item.notes.Split('\n').Select(l=>l.Trim()).Where(l=>l.Length>0))yield return Row(Style.Body,line);
                foreach(var mark in item.marks)yield return Row(Style.Bullet,mark.text.Length>0?mark.text:"Bookmark","",Stamp(mark.at));
            }
            yield return Row(Style.Heading,"Transcript");
            foreach(var hit in Library.Turns(item))
                yield return Row(Style.Turn,hit.Turn.Text,hit.Turn.Who,hit.Turn.At>=0?Stamp(hit.Turn.At):"");
        }
        internal static string Text(SavedRecording item)
        {
            var text=new StringBuilder();
            foreach(var line in Lines(item))
            {
                if(line.Kind==Style.Heading||line.Kind==Style.Turn)text.Append("\r\n");
                if(line.Time.Length>0)text.Append('[').Append(line.Time).Append("] ");
                if(line.Who.Length>0)text.Append(line.Who).Append(": ");
                if(line.Kind==Style.Bullet)text.Append("- ");
                text.Append(line.Text).Append("\r\n");
            }
            return text.ToString();
        }
        private static string Escape(string text)
        {
            var result=new StringBuilder();
            foreach(char c in text)
            {
                if("\\`*_[]<>#|".IndexOf(c)>=0)result.Append('\\');
                result.Append(c);
            }
            return result.ToString();
        }
        private static string Quoted(string text)=>"\""+text.Replace("\\","\\\\").Replace("\"","\\\"").Replace("\r"," ").Replace("\n"," ")+"\"";
        private static string Properties(SavedRecording item)
        {
            var text=new StringBuilder("---\n");
            text.Append("title: ").Append(Quoted(item.Title)).Append('\n');
            text.Append("date: ").Append(item.Started.ToString("yyyy-MM-dd'T'HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)).Append('\n');
            text.Append("minutes: ").Append(Math.Max(1,(item.duration+30000)/60000)).Append('\n');
            var people=item.People.ToArray();
            if(people.Length>0)
            {
                text.Append("people:\n");
                foreach(var name in people)text.Append("  - ").Append(Quoted(name)).Append('\n');
            }
            return text.Append("tags:\n  - meeting\n---\n\n").ToString();
        }
        internal static string Markdown(SavedRecording item,bool vault=false)
        {
            var text=new StringBuilder(vault?Properties(item):"");
            string section="",group="";
            foreach(var line in Lines(item))
            {
                if(line.Kind==Style.Heading){section=line.Text;group="";}
                if(vault&&section=="Recap"&&line.Kind==Style.Body)
                {
                    group=line.Text;
                    text.Append("\n### ").Append(Escape(group)).Append("\n\n");
                    continue;
                }
                string body=Escape(line.Text),time=line.Time.Length>0?"`"+line.Time+"` ":"";
                switch(line.Kind)
                {
                    case Style.Title:text.Append("# ").Append(body).Append("\n\n");break;
                    case Style.Heading:text.Append("\n## ").Append(body).Append("\n\n");break;
                    case Style.Bullet:text.Append(vault&&group=="Tasks"?"- [ ] ":"- ").Append(time).Append(body).Append('\n');break;
                    case Style.Turn:text.Append(time).Append(line.Who.Length>0?"**"+Escape(line.Who)+"** ":"").Append(body).Append("\n\n");break;
                    default:text.Append('\n').Append(body).Append("\n\n");break;
                }
            }
            return text.ToString();
        }

        // Subtitles need a time for every cue. Long turns are split at word
        // boundaries and share the time until the next turn by length.
        internal static string Subtitles(SavedRecording item,bool web)
        {
            var turns=Library.Turns(item).Where(h=>h.Turn.At>=0&&h.Turn.Text.Length>0).ToList();
            if(turns.Count==0)throw new InvalidDataException("This recording has no timestamps.");
            var text=new StringBuilder(web?"WEBVTT\n\n":"");
            string Clock(int ms)=>TimeSpan.FromMilliseconds(ms).ToString(web?@"hh\:mm\:ss\.fff":@"hh\:mm\:ss\,fff");
            int number=0;
            for(int i=0;i<turns.Count;i++)
            {
                int start=turns[i].Turn.At;
                int end=i+1<turns.Count?Math.Max(start+400,turns[i+1].Turn.At):Math.Max(start+1000,item.duration);
                var pieces=Split(turns[i].Turn.Text,84);
                int total=pieces.Sum(p=>p.Length);
                // Silence after a short remark must not keep it on screen.
                end=Math.Min(end,start+Math.Max(1500,total*95));
                int used=0;
                for(int n=0;n<pieces.Count;n++)
                {
                    int from=start+(int)((long)(end-start)*used/total);
                    used+=pieces[n].Length;
                    int until=start+(int)((long)(end-start)*used/total);
                    string who=n==0&&turns[i].Turn.Who.Length>0?turns[i].Turn.Who+": ":"";
                    string line=who+pieces[n];
                    if(web)line=line.Replace("&","&amp;").Replace("<","&lt;").Replace(">","&gt;");
                    if(!web)text.Append(++number).Append('\n');
                    text.Append(Clock(from)).Append(" --> ").Append(Clock(until)).Append('\n').Append(line).Append("\n\n");
                }
            }
            return text.ToString();
        }
        private static List<string> Split(string text,int width)
        {
            var result=new List<string>();
            var line=new StringBuilder();
            foreach(var word in text.Split((char[])null,StringSplitOptions.RemoveEmptyEntries))
            {
                if(line.Length>0&&line.Length+1+word.Length>width){result.Add(line.ToString());line.Clear();}
                if(line.Length>0)line.Append(' ');
                line.Append(word);
            }
            if(line.Length>0)result.Add(line.ToString());
            return result;
        }

        private static string Xml(string text)
        {
            var result=new StringBuilder();
            foreach(char c in text)
                if(c>=32||c=='\t')result.Append(c=='&'?"&amp;":c=='<'?"&lt;":c=='>'?"&gt;":c.ToString());
            return result.ToString();
        }
        private static byte[] Word(SavedRecording item)
        {
            var body=new StringBuilder();
            void Run(string text,string format="")=>body.Append("<w:r>").Append(format.Length>0?"<w:rPr>"+format+"</w:rPr>":"")
                .Append("<w:t xml:space=\"preserve\">").Append(Xml(text)).Append("</w:t></w:r>");
            const string grey="<w:color w:val=\"6B6B67\"/><w:sz w:val=\"18\"/>";
            foreach(var line in Lines(item))
            {
                string style=line.Kind==Style.Title?"Title":line.Kind==Style.Heading?"Heading1":line.Kind==Style.Bullet?"ListBullet":"";
                body.Append("<w:p>");
                if(style.Length>0)body.Append("<w:pPr><w:pStyle w:val=\"").Append(style).Append("\"/></w:pPr>");
                if(line.Kind==Style.Meta)Run(line.Text,grey);
                else
                {
                    if(line.Kind==Style.Bullet)Run("•  ");
                    if(line.Time.Length>0)Run(line.Time+"  ",grey);
                    if(line.Who.Length>0)Run(line.Who+"  ","<w:b/>");
                    Run(line.Text);
                }
                body.Append("</w:p>");
            }
            const string ns=" xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"";
            const string head="<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
            string Styled(string id,string name,string paragraph,string run)=>"<w:style w:type=\"paragraph\" w:styleId=\""+id+"\"><w:name w:val=\""+name+
                "\"/><w:basedOn w:val=\"Normal\"/><w:pPr>"+paragraph+"</w:pPr><w:rPr>"+run+"</w:rPr></w:style>";
            using(var stream=new MemoryStream())
            {
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Create,true))
                {
                    void Add(string name,string text)
                    {
                        using(var writer=new StreamWriter(zip.CreateEntry(name,CompressionLevel.Optimal).Open(),new UTF8Encoding(false)))writer.Write(text);
                    }
                    Add("[Content_Types].xml",head+"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"+
                        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>"+
                        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"+
                        "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>"+
                        "<Override PartName=\"/word/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.styles+xml\"/></Types>");
                    Add("_rels/.rels",head+"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"+
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/></Relationships>");
                    Add("word/_rels/document.xml.rels",head+"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"+
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
                    Add("word/styles.xml",head+"<w:styles"+ns+"><w:style w:type=\"paragraph\" w:default=\"1\" w:styleId=\"Normal\"><w:name w:val=\"Normal\"/>"+
                        "<w:pPr><w:spacing w:after=\"140\" w:line=\"276\" w:lineRule=\"auto\"/></w:pPr><w:rPr><w:rFonts w:ascii=\"Calibri\" w:hAnsi=\"Calibri\"/><w:sz w:val=\"22\"/></w:rPr></w:style>"+
                        Styled("Title","Title","<w:spacing w:after=\"60\"/>","<w:b/><w:sz w:val=\"40\"/>")+
                        Styled("Heading1","heading 1","<w:keepNext/><w:spacing w:before=\"320\" w:after=\"120\"/>","<w:b/><w:sz w:val=\"28\"/>")+
                        Styled("ListBullet","List Bullet","<w:ind w:left=\"360\" w:hanging=\"260\"/>","")+"</w:styles>");
                    Add("word/document.xml",head+"<w:document"+ns+"><w:body>"+body+"<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/>"+
                        "<w:pgMar w:top=\"1200\" w:right=\"1200\" w:bottom=\"1200\" w:left=\"1200\" w:header=\"600\" w:footer=\"600\" w:gutter=\"0\"/></w:sectPr></w:body></w:document>");
                }
                return stream.ToArray();
            }
        }
    }
}
