using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace VoiceDesktop
{
    // Plays the WAV files Zarez writes. It uses the basic Windows audio
    // output, so it also works where Windows Media Player is not installed.
    internal sealed class AudioPlayer : IDisposable
    {
        private const int Buffers=4;
        private readonly string path;
        private readonly long dataStart,dataBytes;
        private readonly int rate;
        private readonly object gate=new object();
        private Thread thread;
        private AutoResetEvent wake;
        private IntPtr device;
        private volatile bool stopping;
        private long origin; // bytes from the start of the audio

        // Both are raised on the playback thread.
        internal event Action Ended,Failed;
        internal int Length=>Ms(dataBytes);
        internal bool Playing=>thread!=null;

        internal AudioPlayer(string file)
        {
            path=file;
            using(var reader=new BinaryReader(File.OpenRead(file)))
            {
                long size=reader.BaseStream.Length;
                if(size<44||reader.ReadUInt32()!=0x46464952)throw new InvalidDataException();
                reader.ReadUInt32();
                if(reader.ReadUInt32()!=0x45564157)throw new InvalidDataException();
                while(reader.BaseStream.Position+8<=size)
                {
                    uint id=reader.ReadUInt32(),length=reader.ReadUInt32();
                    long at=reader.BaseStream.Position;
                    if(id==0x20746d66)
                    {
                        if(reader.ReadUInt16()!=1||reader.ReadUInt16()!=1)throw new InvalidDataException();
                        rate=reader.ReadInt32();
                        reader.ReadInt32();reader.ReadUInt16();
                        if(reader.ReadUInt16()!=16||rate<8000||rate>48000)throw new InvalidDataException();
                    }
                    else if(id==0x61746164)
                    {
                        dataStart=at;dataBytes=Math.Min(length,size-at)&~1L;
                        break;
                    }
                    reader.BaseStream.Position=Math.Min(size,at+length+(length&1));
                }
            }
            if(rate==0||dataBytes==0)throw new InvalidDataException();
        }
        private int Ms(long bytes)=>(int)(bytes*1000/(rate*2));
        internal int Position
        {
            get{lock(gate)return Ms(Math.Min(dataBytes,origin+Played()));}
            set
            {
                bool resume=Playing;
                Pause();
                origin=Math.Max(0,Math.Min(dataBytes,(long)value*rate/1000*2));
                if(resume)Play();
            }
        }
        // Call with the lock held.
        private long Played()
        {
            if(device==IntPtr.Zero)return 0;
            var time=new Time{type=4};
            if(waveOutGetPosition(device,ref time,Marshal.SizeOf(typeof(Time)))!=0)return 0;
            return time.type==4?time.value:time.type==2?time.value*2L:time.type==1?time.value*(long)rate/1000*2:0;
        }
        internal void Play()
        {
            if(thread!=null)return;
            if(origin>=dataBytes)origin=0;
            stopping=false;
            thread=new Thread(Run){IsBackground=true,Name="Playback"};
            thread.Start();
        }
        internal void Pause()
        {
            if(thread==null)return;
            stopping=true;
            lock(gate)wake?.Set();
            thread.Join();
            thread=null;
        }
        public void Dispose()=>Pause();

        private void Run()
        {
            var headers=new IntPtr[Buffers];
            int bytes=rate/5*2,headerSize=Marshal.SizeOf(typeof(Header));
            var chunk=new byte[bytes];
            bool ended=false,failed=false;
            using(var signal=new AutoResetEvent(false))
            try
            {
                using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
                {
                    stream.Position=dataStart+origin;
                    long left=dataBytes-origin;
                    var format=new Format{tag=1,channels=1,rate=rate,bytesPerSecond=rate*2,align=2,bits=16};
                    lock(gate)
                    {
                        if(waveOutOpen(out device,-1,ref format,signal.SafeWaitHandle.DangerousGetHandle(),IntPtr.Zero,0x50000)!=0)
                        {device=IntPtr.Zero;throw new IOException();}
                        wake=signal;
                    }
                    for(int i=0;i<Buffers;i++)
                    {
                        headers[i]=Marshal.AllocHGlobal(headerSize+bytes);
                        Marshal.StructureToPtr(new Header{data=headers[i]+headerSize,length=bytes},headers[i],false);
                        if(waveOutPrepareHeader(device,headers[i],headerSize)!=0)throw new IOException();
                    }
                    var queued=new bool[Buffers];
                    while(!stopping)
                    {
                        bool busy=false;
                        for(int i=0;i<Buffers;i++)
                        {
                            if(queued[i]&&(Marshal.ReadInt32(headers[i],FlagsAt)&1)==0){busy=true;continue;}
                            queued[i]=false;
                            int count=left>0?stream.Read(chunk,0,(int)Math.Min(bytes,left)):0;
                            if(count<=0){left=0;continue;}
                            left-=count;
                            Marshal.Copy(chunk,0,headers[i]+headerSize,count);
                            Marshal.WriteInt32(headers[i],LengthAt,count);
                            if(waveOutWrite(device,headers[i],headerSize)!=0)throw new IOException();
                            queued[i]=busy=true;
                        }
                        if(!busy){ended=true;break;}
                        signal.WaitOne(500);
                    }
                }
            }
            catch(Exception e) when(e is IOException||e is UnauthorizedAccessException){failed=true;}
            finally
            {
                lock(gate)
                {
                    wake=null;
                    if(device!=IntPtr.Zero)
                    {
                        origin=ended?dataBytes:Math.Min(dataBytes,origin+Played());
                        waveOutReset(device);
                        foreach(var header in headers)if(header!=IntPtr.Zero)waveOutUnprepareHeader(device,header,headerSize);
                        waveOutClose(device);
                        device=IntPtr.Zero;
                    }
                }
                foreach(var header in headers)if(header!=IntPtr.Zero)Marshal.FreeHGlobal(header);
            }
            if(!stopping){if(failed)Failed?.Invoke();else if(ended)Ended?.Invoke();}
        }

        [StructLayout(LayoutKind.Sequential,Pack=2)] private struct Format
        {
            internal short tag,channels;internal int rate,bytesPerSecond;internal short align,bits,extra;
        }
        [StructLayout(LayoutKind.Sequential)] private struct Header
        {
            internal IntPtr data;internal int length,recorded;internal IntPtr user;internal int flags,loops;internal IntPtr next,reserved;
        }
        private static readonly int FlagsAt=(int)Marshal.OffsetOf(typeof(Header),"flags"),LengthAt=(int)Marshal.OffsetOf(typeof(Header),"length");
        [StructLayout(LayoutKind.Sequential)] private struct Time { internal int type;internal uint value,extra; }
        [DllImport("winmm.dll")] private static extern int waveOutOpen(out IntPtr device,int id,ref Format format,IntPtr callback,IntPtr data,int flags);
        [DllImport("winmm.dll")] private static extern int waveOutPrepareHeader(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] private static extern int waveOutUnprepareHeader(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] private static extern int waveOutWrite(IntPtr device,IntPtr header,int size);
        [DllImport("winmm.dll")] private static extern int waveOutReset(IntPtr device);
        [DllImport("winmm.dll")] private static extern int waveOutClose(IntPtr device);
        [DllImport("winmm.dll")] private static extern int waveOutGetPosition(IntPtr device,ref Time time,int size);
    }
}
