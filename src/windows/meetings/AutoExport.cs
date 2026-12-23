using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace VoiceDesktop
{
    // Keeps one file per meeting in a folder the user chose, for example an
    // Obsidian vault. The file follows the recording until somebody edits,
    // moves or deletes it. From then on it belongs to them.
    internal static class AutoExport
    {
        internal static readonly string[] Kinds={".md",".docx",".txt"};
        internal enum Result { Written, Unchanged, Yours, Failed }
        internal sealed class Job
        {
            internal string Folder,Name,Kind,Path="",Hash="";
            internal byte[] Bytes;
            internal Result Result;
        }
        internal static Job Prepare(SavedRecording item,RecordingOptions options)
        {
            string kind=Kinds.Contains(options.exportKind)?options.exportKind:Kinds[0];
            string path=item.exported??"";
            // A later change of format applies to new meetings.
            if(path.Length>0&&Kinds.Contains(Path.GetExtension(path).ToLowerInvariant()))kind=Path.GetExtension(path).ToLowerInvariant();
            return new Job{Folder=options.exportFolder,Name=FileName(item),Kind=kind,Path=path,Hash=item.exportHash??"",
                Bytes=RecordingFile.Encode(kind,item,true)};
        }
        // These characters break links in Obsidian or names in Windows.
        internal static string FileName(SavedRecording item)
        {
            var title=new StringBuilder();
            foreach(char c in item.Title)title.Append(c<32||"\\/:*?\"<>|#^[]".IndexOf(c)>=0?' ':c);
            string name=String.Join(" ",title.ToString().Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries));
            if(name.Length>90)name=name.Substring(0,Char.IsHighSurrogate(name[89])?89:90);
            return (item.Started.ToString("yyyy-MM-dd HH.mm",System.Globalization.CultureInfo.InvariantCulture)+" "+name).TrimEnd(' ','.');
        }
        internal static string Digest(byte[] bytes)
        {
            using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
        }
        // Runs away from the window thread. A network folder can be slow.
        internal static void Run(Job job)
        {
            try
            {
                string next=Digest(job.Bytes);
                if(job.Path.Length>0)
                {
                    if(job.Hash==next){job.Result=Result.Unchanged;return;}
                    // A folder that is offline is a failure, not a deleted file.
                    if(!Directory.Exists(System.IO.Path.GetDirectoryName(job.Path)))throw new DirectoryNotFoundException();
                    if(!File.Exists(job.Path)||Digest(File.ReadAllBytes(job.Path))!=job.Hash){job.Result=Result.Yours;return;}
                    File.WriteAllBytes(job.Path,job.Bytes);
                }
                else
                {
                    if(!Directory.Exists(job.Folder))throw new DirectoryNotFoundException();
                    string path=null;
                    for(int n=1;path==null;n++)
                    {
                        string name=System.IO.Path.Combine(job.Folder,job.Name+(n==1?"":" ("+n+")")+job.Kind);
                        try
                        {
                            // Never replace a file that was here before.
                            using(var file=new FileStream(name,FileMode.CreateNew,FileAccess.Write,FileShare.None))file.Write(job.Bytes,0,job.Bytes.Length);
                            path=name;
                        }
                        catch(IOException) when(n<100&&File.Exists(name)){}
                    }
                    job.Path=path;
                }
                job.Hash=next;job.Result=Result.Written;
            }
            catch(Exception e) when(Library.FileError(e)){job.Result=Result.Failed;}
        }
    }
}
