#pragma once
#include "SessionAudio.hpp"
#include "../../recorder/channel.hpp"
#include <string>
#include <stdexcept>
#include <initguid.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <wrl/client.h>

// Audio on disk. A recording in progress is written as headerless 16 kHz
// mono PCM so a crash leaves everything that was written so far.
namespace meetings {
class File {
    HANDLE h=INVALID_HANDLE_VALUE;
public:
    File()=default;
    File(const std::wstring& path,bool write) {
        h=CreateFileW(path.c_str(),write?GENERIC_WRITE:GENERIC_READ,FILE_SHARE_READ,nullptr,
            write?CREATE_ALWAYS:OPEN_EXISTING,FILE_ATTRIBUTE_NORMAL,nullptr);
    }
    File(const File&)=delete;
    File& operator=(const File&)=delete;
    ~File() { close(); }
    explicit operator bool() const { return h!=INVALID_HANDLE_VALUE; }
    void close() { if (*this) CloseHandle(h); h=INVALID_HANDLE_VALUE; }
    bool write(const void* data,size_t bytes) {
        DWORD count=0;
        return !bytes || (*this && WriteFile(h,data,DWORD(bytes),&count,nullptr) && count==bytes);
    }
    size_t read(void* data,size_t bytes) {
        DWORD count=0;
        return *this && ReadFile(h,data,DWORD(bytes),&count,nullptr)?count:0;
    }
    bool rewind(LONGLONG at) {
        LARGE_INTEGER to{};
        to.QuadPart=at;
        return SetFilePointerEx(h,to,nullptr,FILE_BEGIN);
    }
    unsigned long long size() const {
        LARGE_INTEGER n{};
        return GetFileSizeEx(h,&n)?(unsigned long long)n.QuadPart:0;
    }
};

// Follows one track. A full disk stops the backup, never the recording.
class Spool {
    File file;
    size_t done=0;
    bool ok=true;
public:
    Spool(const std::wstring& path,bool wanted):file(wanted?path:L"",true),ok(!wanted || bool(file)) {}
    bool healthy() const { return ok; }
    void follow(const Samples& samples) {
        if (!file || !ok) return;
        while (done<samples.size()) {
            const auto end=std::min(samples.size(),done+size_t(rate)*4);
            const auto pcm=samples.read(done,end);
            if (!file.write(pcm.data(),pcm.size()*sizeof(short))) { ok=false;return; }
            done=end;
        }
    }
    void close() { file.close(); }
};

inline void loadPcm(const std::wstring& path,Samples& samples) {
    File file(path,false);
    Audio block(rate*2);
    for (;;) {
        const auto count=file.read(block.data(),block.size()*sizeof(short))/sizeof(short);
        if (!count) return;
        samples.append(block.data(),count);
    }
}

// One WAV for playback. The two tracks share a clock, so mixing them
// sample by sample keeps the transcript times valid.
class WaveFile {
    File file;
    std::wstring target,draft;
    unsigned long long bytes=0;
    bool ok;
    bool header() {
        struct Header {
            char riff[4]={'R','I','F','F'}; uint32_t total=0; char wave[8]={'W','A','V','E','f','m','t',' '};
            uint32_t size=16; uint16_t kind=1,channels=1; uint32_t hz=rate,speed=rate*2; uint16_t align=2,bits=16;
            char data[4]={'d','a','t','a'}; uint32_t length=0;
        } h;
        static_assert(sizeof(Header)==44,"WAV header layout");
        h.total=uint32_t(36+bytes); h.length=uint32_t(bytes);
        return file.write(&h,sizeof h);
    }
public:
    explicit WaveFile(const std::wstring& path):file(path+L".tmp",true),target(path),draft(path+L".tmp"),ok(bool(file) && header()) {}
    void append(const Audio& pcm) {
        ok=ok && file.write(pcm.data(),pcm.size()*sizeof(short));
        bytes+=pcm.size()*sizeof(short);
    }
    bool finish() {
        ok=ok && file.rewind(0) && header();
        file.close();
        ok=ok && MoveFileExW(draft.c_str(),target.c_str(),MOVEFILE_REPLACE_EXISTING);
        if (!ok) DeleteFileW(draft.c_str());
        return ok;
    }
};
inline Audio mix(Audio a,const Audio& b) {
    if (a.size()<b.size()) a.resize(b.size());
    for (size_t i=0;i<b.size();++i) a[i]=short(std::clamp(int(a[i])+int(b[i]),-32768,32767));
    return a;
}
inline bool keepAudio(const std::wstring& folder) {
    File output(folder+L"\\output.pcm",false),mic(folder+L"\\mic.pcm",false);
    // Transcribing kept audio again leaves the WAV as it is.
    if (!output && !mic) return File(folder+L"\\audio.wav",false).size()!=0;
    WaveFile wave(folder+L"\\audio.wav");
    for (;;) {
        Audio a(rate*4),b(rate*4);
        a.resize(output.read(a.data(),a.size()*sizeof(short))/sizeof(short));
        b.resize(mic.read(b.data(),b.size()*sizeof(short))/sizeof(short));
        if (a.empty() && b.empty()) break;
        wave.append(mix(std::move(a),b));
    }
    return wave.finish();
}
inline void removeSpool(const std::wstring& folder) {
    DeleteFileW((folder+L"\\output.pcm").c_str());
    DeleteFileW((folder+L"\\mic.pcm").c_str());
}

// Windows N ships without these libraries. Load them on first use so
// recording works there too.
struct MediaPlatform {
    HMODULE core=LoadLibraryExW(L"mfplat.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    HMODULE files=LoadLibraryExW(L"mfreadwrite.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    template<class F> static F* find(HMODULE library,const char* name) {
        return library?reinterpret_cast<F*>(reinterpret_cast<void*>(GetProcAddress(library,name))):nullptr;
    }
    decltype(&::MFStartup) start=find<decltype(::MFStartup)>(core,"MFStartup");
    decltype(&::MFShutdown) stop=find<decltype(::MFShutdown)>(core,"MFShutdown");
    decltype(&::MFCreateMediaType) type=find<decltype(::MFCreateMediaType)>(core,"MFCreateMediaType");
    decltype(&::MFCreateSourceReaderFromURL) open=find<decltype(::MFCreateSourceReaderFromURL)>(files,"MFCreateSourceReaderFromURL");
    bool ready=start && stop && type && open && SUCCEEDED(start(MF_VERSION,MFSTARTUP_LITE));
    ~MediaPlatform() { if (ready) stop(); }
};

// Decode the first audio track of any file Windows can read. The codecs
// come from Windows, so the supported formats match the user's version.
template<class Progress>
inline void importMedia(const std::wstring& path,Samples& samples,Progress progress) {
    using Microsoft::WRL::ComPtr;
    MediaPlatform platform;
    if (!platform.ready) throw std::runtime_error("Windows media support is unavailable. Install the Media Feature Pack.");
    ComPtr<IMFSourceReader> reader;
    if (FAILED(platform.open(path.c_str(),nullptr,reader.GetAddressOf())) || !reader)
        throw std::runtime_error("Windows cannot open this file. Try MP3, M4A, WAV or MP4.");
    constexpr DWORD track=DWORD(MF_SOURCE_READER_FIRST_AUDIO_STREAM);
    reader->SetStreamSelection(DWORD(MF_SOURCE_READER_ALL_STREAMS),FALSE);
    if (FAILED(reader->SetStreamSelection(track,TRUE))) throw std::runtime_error("This file has no audio track.");
    ComPtr<IMFMediaType> wanted;
    if (FAILED(platform.type(wanted.GetAddressOf()))) throw std::runtime_error("Windows media support is unavailable.");
    wanted->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Audio);
    wanted->SetGUID(MF_MT_SUBTYPE,MFAudioFormat_PCM);
    wanted->SetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE,16);
    wanted->SetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND,rate);
    wanted->SetUINT32(MF_MT_AUDIO_NUM_CHANNELS,1);
    wanted->SetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT,2);
    wanted->SetUINT32(MF_MT_AUDIO_AVG_BYTES_PER_SECOND,rate*2);
    if (FAILED(reader->SetCurrentMediaType(track,nullptr,wanted.Get())))
        throw std::runtime_error("Windows cannot decode the audio in this file.");
    PROPVARIANT value;
    PropVariantInit(&value);
    unsigned long long length=0;
    if (SUCCEEDED(reader->GetPresentationAttribute(DWORD(MF_SOURCE_READER_MEDIASOURCE),MF_PD_DURATION,&value)) && value.vt==VT_UI8)
        length=value.uhVal.QuadPart;
    PropVariantClear(&value);
    if (length>(unsigned long long)(sessionSeconds)*ticksPerSecond+ticksPerSecond)
        throw std::runtime_error("This file is longer than two hours. Split it and import each part.");
    for (;;) {
        DWORD flags=0;
        LONGLONG at=0;
        ComPtr<IMFSample> sample;
        if (FAILED(reader->ReadSample(track,0,nullptr,&flags,&at,sample.GetAddressOf())) || (flags&MF_SOURCE_READERF_ERROR))
            throw std::runtime_error("Windows stopped decoding this file. It may be damaged.");
        if (sample) {
            ComPtr<IMFMediaBuffer> buffer;
            BYTE* data=nullptr;
            DWORD bytes=0;
            if (FAILED(sample->ConvertToContiguousBuffer(buffer.GetAddressOf())) || FAILED(buffer->Lock(&data,nullptr,&bytes)))
                throw std::runtime_error("Windows could not read the decoded audio.");
            samples.append(reinterpret_cast<const short*>(data),bytes/sizeof(short));
            buffer->Unlock();
            if (!progress(samples.size(),length)) return;
        }
        if (flags&MF_SOURCE_READERF_ENDOFSTREAM) break;
        if (samples.size()>=sampleLimit) break;
    }
}
} // namespace meetings
