#pragma once
#include "../../recorder/windows_audio.hpp"
#include "SessionAudio.hpp"
#include "ProcessAudio.hpp"
#include <stdexcept>

namespace meetings {
using Microsoft::WRL::ComPtr;
using std::runtime_error;
using std::wstring;

inline microphone::Inputs outputs() {
    microphone::Inputs result;
    auto devices=microphone::enumerator();
    ComPtr<IMMDeviceCollection> endpoints;
    ComPtr<IMMDevice> primary;
    UINT count=0;
    if (!devices || FAILED(devices->EnumAudioEndpoints(eRender,DEVICE_STATE_ACTIVE,endpoints.GetAddressOf()))
        || !endpoints || FAILED(endpoints->GetCount(&count))) return result;
    wstring preferred;
    if (SUCCEEDED(devices->GetDefaultAudioEndpoint(eRender,eMultimedia,primary.GetAddressOf())) && primary)
        preferred=microphone::idOf(primary.Get());
    for (UINT i=0;i<count;++i) {
        ComPtr<IMMDevice> endpoint;
        if (FAILED(endpoints->Item(i,endpoint.GetAddressOf())) || !endpoint) continue;
        auto id=microphone::idOf(endpoint.Get());
        if (id.empty()) continue;
        microphone::Input info{id,{},preferred==id};
        microphone::describe(endpoint.Get(),info);
        if (info.name.empty()) info.name=L"Output "+std::to_wstring(i+1);
        result.push_back(std::move(info));
    }
    return result;
}

// WASAPI's per-packet QPC timestamps are expressed in 100-nanosecond
// units. The two endpoints may have different latency, packet size and
// clocks. Never compact a gap in loopback when the speakers go quiet.
inline uint64_t timestamp() {
    LARGE_INTEGER counter{},frequency{};
    if (!QueryPerformanceCounter(&counter) || !QueryPerformanceFrequency(&frequency) || frequency.QuadPart<=0)
        throw runtime_error("Windows audio timing is unavailable.");
    return uint64_t(counter.QuadPart/frequency.QuadPart)*10000000+
           uint64_t(counter.QuadPart%frequency.QuadPart)*10000000/uint64_t(frequency.QuadPart);
}

class Track {
    ComPtr<IAudioClient> client;
    ComPtr<IAudioCaptureClient> reader;
    bool playing=false,firstPacket=true,program=false;
    int peak=0;
    static constexpr size_t jitter=rate/20;
    void ready(bool single) {
        program=single;
        firstPacket=true;
        peak=0;
    }
public:
    Samples samples;
    bool gaps=false;
    Track()=default;
    Track(const Track&)=delete;
    Track& operator=(const Track&)=delete;
    ~Track() { close(); }
    void close() {
        if (playing && client) client->Stop();
        playing=false;
        reader.Reset();
        client.Reset();
    }
    void open(const wstring& id,bool output) {
        auto devices=microphone::enumerator();
        ComPtr<IMMDevice> device;
        ComPtr<IMMEndpoint> endpoint;
        EDataFlow kind=eAll;
        if (!devices || id.empty() || FAILED(devices->GetDevice(id.c_str(),device.GetAddressOf())) || !device ||
            FAILED(device.As(&endpoint)) || !endpoint || FAILED(endpoint->GetDataFlow(&kind)) ||
            kind!=(output?eRender:eCapture))
            throw runtime_error("The selected audio device is unavailable. Refresh devices and choose again.");
        if (FAILED(device->Activate(IID_IAudioClient,CLSCTX_ALL,nullptr,reinterpret_cast<void**>(client.GetAddressOf()))) || !client)
            throw runtime_error("Cannot use this audio device. Check Windows audio settings.");
        WAVEFORMATEX pcm{WAVE_FORMAT_PCM,1,rate,rate*2,2,16,0};
        DWORD flags=AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY;
        if (output) flags|=AUDCLNT_STREAMFLAGS_LOOPBACK;
        if (FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,flags,4000000,0,&pcm,nullptr)) ||
            FAILED(client->GetService(IID_IAudioCaptureClient,reinterpret_cast<void**>(reader.GetAddressOf()))) || !reader)
            throw runtime_error(output?"This output cannot open a shared loopback stream. Select another playback device.":
                "Cannot open the microphone. Check Windows permissions or turn it off.");
        ready(false);
    }
    // One program instead of a device. Needs exactly one running browser,
    // otherwise the sound of another profile could go missing unnoticed.
    bool openProgram(const wstring& name) {
        const auto roots=process_audio::roots(name);
        if (roots.size()!=1) return false;
        client=process_audio::open(roots.front());
        WAVEFORMATEX pcm{WAVE_FORMAT_PCM,1,rate,rate*2,2,16,0};
        if (!client || FAILED(client->Initialize(AUDCLNT_SHAREMODE_SHARED,AUDCLNT_STREAMFLAGS_LOOPBACK|
                AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,4000000,0,&pcm,nullptr)) ||
            FAILED(client->GetService(IID_IAudioCaptureClient,reinterpret_cast<void**>(reader.GetAddressOf()))) || !reader) {
            close();
            return false;
        }
        ready(true);
        return true;
    }
    void start() {
        if (!client || FAILED(client->Start())) throw runtime_error("Windows could not start the selected device.");
        playing=true;
    }
    int level() { return std::exchange(peak,0); }
    bool receive(const Clock& clock,uint64_t now) {
        if (!playing) return false;
        const auto origin=clock.origin();
        for (unsigned packet=0;packet<128;++packet) {
            BYTE* data=nullptr;
            UINT32 frames=0;
            DWORD flags=0;
            UINT64 qpc=0;
            auto hr=reader->GetBuffer(&data,&frames,&flags,nullptr,&qpc);
            if (FAILED(hr)) return false;
            if (!frames) return true;
            bool synced=!(flags&AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR) && qpc>=origin && qpc<=now+1000000;
            auto start=synced?asSamples(clock.offset()+qpc-origin):samples.size();
            if (!synced && (firstPacket || (flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY))) {
                auto end=asSamples(clock.elapsed(now));
                if (end>frames) start=end-frames;
            }
            // A program stream may carry no timestamps and sends nothing while
            // the program is quiet. Follow the clock once it falls behind.
            if (!synced && program) {
                const auto end=asSamples(clock.elapsed(now));
                if (end>samples.size()+frames+rate/3) start=end-frames;
            }
            if (start>samples.size()+jitter) samples.silenceTo(start);
            // Some drivers report a discontinuity in the very first packet.
            if (!firstPacket && (flags&AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY) && samples.size()>rate) gaps=true;
            firstPacket=false;
            const size_t count=std::min<size_t>(frames,sampleLimit-samples.size());
            if (!data || (flags&AUDCLNT_BUFFERFLAGS_SILENT)) samples.append(nullptr,count);
            else {
                auto p=reinterpret_cast<const short*>(data);
                for (size_t i=0;i<count;++i) peak=std::max(peak,std::abs(int(p[i])));
                samples.append(p,count);
            }
            if (FAILED(reader->ReleaseBuffer(frames))) return false;
        }
        return true;
    }
};
} // namespace meetings
