using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace VoiceDesktop
{
    // Typed inputs from the recorder. Only the selected keys go back to the host.
    public sealed class Prefs
    {
        public int continuous, gesture, clean, automatic, clipboard, limit, previews, sounds, theme;
        public int suggest, editors, spacing, commands, dictionary, startup, idle, paused, size, top, leftAlt, writing, keepHistory, selectionKey;
        public string mic, micName, language;
    }
    public sealed class Prompt
    {
        public string model, instruction, example, answer, reminder;
        public bool guidance;
        public Prompt Clone() => (Prompt)MemberwiseClone();
        public bool Same(Prompt p) => model == p.model && instruction == p.instruction &&
            guidance == p.guidance && example == p.example && answer == p.answer && reminder == p.reminder;
    }
    public sealed class Speech
    {
        public string selected,preparing,extra,language,folder;
        public Model[] models;
        public int runtime, vc, pair;
        public long? free;
        public long reserve, written;
    }
    public sealed class Writers
    {
        public Prompt[] saved, original;
        public string keepDetails, loaded;
        public int runtime, readable;
        public Model[] models;
    }
    public sealed class State
    {
        public Prefs settings;
        public int saved, cpu, ready, loading, writable, writingPack;
        public long? writerLimit,cleanupRamLimit;
        public Speech speech;
        public Writers lab;
        public string writer, device;
        public object[][] buttons, inputs, recent, book, suggestions;
        public long[][] stats;
        public Model Find(string key) => speech.models.Concat(lab.models).FirstOrDefault(m => m.key == key);
    }
    public sealed class BindingInfo
    {
        public int id, count, known, finish, media, mouse;
        public string label;
    }
    public sealed class Message
    {
        public State state;
        public string page, live, toast, input, partial, tentative, draft, savedRule, sample, heard, ruleWarning, ruleError;
        public string toolNotice, toolPermit, buttonTest, buttonEnd, buttonSaved, sessionPermit, sessionControl, answer, request;
        public BindingInfo button;
        public int level, remaining, writing, writingId, labTest, labRecording, learning, sleep, themeChanged, streamLag, x, y;
        public int? envelope;
        public string labDownload, queued, labInstallError, labInstalled, modelKey, setupResult;
        public int stopping, selected, updateReady;
        public long bytes, ms, loadMs, rewriteMs;
        public string labSaved, labSaveError, labHeard, labCaptureError, labResult, labError, device;
    }

    internal sealed class Bridge
    {
        private readonly Stream input = Console.OpenStandardInput();
        private readonly Stream output = Console.OpenStandardOutput();
        private readonly Window owner;
        private readonly Action<Message> receive;
        private readonly DataContractJsonSerializer parser = new DataContractJsonSerializer(typeof(Message),
            new DataContractJsonSerializerSettings { MaxItemsInObjectGraph = 2000000 });
        private volatile bool stopped;
        internal bool Ended { get; private set; } // the app itself has quit

        public Bridge(Window owner, Action<Message> receive)
        {
            this.owner = owner;
            this.receive = receive;
        }
        public void Attach()
        {
            var hwnd = new WindowInteropHelper(owner).Handle;
            HwndSource.FromHwnd(hwnd).AddHook(Media);
            var reader = new Thread(Read) { IsBackground = true, Name = "Recorder state" };
            reader.Start();
            Send("@window", hwnd.ToInt64());
        }
        private IntPtr Media(IntPtr w, int m, IntPtr wp, IntPtr lp, ref bool handled)
        {
            if (m == 0x0319)
            {
                int command = (int)((lp.ToInt64() >> 16) & 0xfff);
                if (command >= 11 && command <= 14 || command == 46 || command == 47)
                {
                    Send("@media", command);
                    handled = true;
                    return new IntPtr(1);
                }
            }
            return IntPtr.Zero;
        }
        private void End()
        {
            if (stopped) return;
            stopped = true;
            owner.Dispatcher.BeginInvoke(new Action(() => { Ended = true; owner.Close(); }));
        }
        public void Send(params object[] fields)
        {
            if (stopped) return;
            var command = String.Join("\x1f", fields.Select(f =>
                Convert.ToString(f, CultureInfo.InvariantCulture).Replace('\x1f', ' ').Replace('\0', ' ')));
            byte[] payload = Encoding.Unicode.GetBytes(command);
            if (payload.Length == 0 || payload.Length > 2 * 1024 * 1024) return;
            try
            {
                var header = BitConverter.GetBytes(payload.Length);
                output.Write(header, 0, header.Length);
                output.Write(payload, 0, payload.Length);
                output.Flush();
            }
            catch (IOException) { End(); }
        }
        private void Read()
        {
            try
            {
                var reader = new BinaryReader(input);
                while (!stopped)
                {
                    int n = reader.ReadInt32();
                    if (n <= 0 || n > 64 * 1024 * 1024 || (n & 1) != 0) break;
                    byte[] frame = reader.ReadBytes(n);
                    if (frame.Length != n) break;
                    var json = Encoding.Convert(Encoding.Unicode, Encoding.UTF8, frame);
                    Message message;
                    using (var stream = new MemoryStream(json)) message = (Message)parser.ReadObject(stream);
                    owner.Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(() => receive(message)));
                }
            }
            catch (IOException) { }
            catch (System.Runtime.Serialization.SerializationException) { }
            catch (System.Xml.XmlException) { }
            finally { End(); }
        }
    }
}
