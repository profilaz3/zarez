#pragma once
#include <windows.h>
#include <initguid.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <functiondiscoverykeys_devpkey.h>
#include <wrl/client.h>
#include "microphone.hpp"

namespace microphone {
using Microsoft::WRL::ComPtr;

// Enumerate capture endpoints only. The persistent key is GetId(), never a
// list position, device number, or the possibly duplicated friendly name.
inline ComPtr<IMMDeviceEnumerator> enumerator() {
    ComPtr<IMMDeviceEnumerator> devices;
    CoCreateInstance(CLSID_MMDeviceEnumerator,nullptr,CLSCTX_INPROC_SERVER,
                     IID_IMMDeviceEnumerator,reinterpret_cast<void**>(devices.GetAddressOf()));
    return devices;
}
inline wstring idOf(IMMDevice* device) {
    LPWSTR id=nullptr;
    if (FAILED(device->GetId(&id)) || !id) return {};
    wstring result=id;
    CoTaskMemFree(id);
    return result;
}
inline void describe(IMMDevice* device,Input& d) {
    ComPtr<IPropertyStore> properties;
    if (FAILED(device->OpenPropertyStore(STGM_READ,properties.GetAddressOf()))) return;
    PROPVARIANT value{};
    if (SUCCEEDED(properties->GetValue(PKEY_Device_FriendlyName,&value)) &&
        value.vt==VT_LPWSTR && value.pwszVal) d.name=value.pwszVal;
    PropVariantClear(&value);
    if (SUCCEEDED(properties->GetValue(PKEY_AudioEndpoint_FormFactor,&value)) && value.vt==VT_UI4)
        d.voiceInput=value.ulVal==Microphone || value.ulVal==Headset || value.ulVal==Handset;
    PropVariantClear(&value);
}
inline wstring preferred(IMMDeviceEnumerator* devices) {
    if (!devices) return {};
    ComPtr<IMMDevice> device;
    for (auto role:{eConsole,eMultimedia,eCommunications}) {
        if (SUCCEEDED(devices->GetDefaultAudioEndpoint(eCapture,role,device.ReleaseAndGetAddressOf())) && device)
            return idOf(device.Get());
    }
    return {};
}
inline Inputs enumerate() {
    auto devices=enumerator();
    ComPtr<IMMDeviceCollection> found;
    UINT count=0;
    if (!devices || FAILED(devices->EnumAudioEndpoints(eCapture,DEVICE_STATE_ACTIVE,found.GetAddressOf())) ||
        !found || FAILED(found->GetCount(&count))) return {};
    auto main=preferred(devices.Get());
    Inputs all;
    for (UINT i=0;i<count;++i) {
        ComPtr<IMMDevice> device;
        if (FAILED(found->Item(i,device.GetAddressOf())) || !device) continue;
        auto id=idOf(device.Get());
        if (id.empty()) continue;
        Input d{id,{},id==main};
        describe(device.Get(),d);
        if (d.name.empty()) d.name=L"Recording device "+std::to_wstring(i+1);
        all.push_back(std::move(d));
    }
    // Disambiguate otherwise identical models in a stable order.
    std::sort(all.begin(),all.end(),[](const auto& a,const auto& b){
        return a.name==b.name?a.id<b.id:a.name<b.name;
    });
    for (size_t start=0,end;start<all.size();start=end) {
        end=start+1;
        while (end<all.size() && all[end].name==all[start].name) ++end;
        if (end-start>1)
            for (size_t i=start;i<end;++i) all[i].name+=L" ("+std::to_wstring(i-start+1)+L")";
    }
    return all;
}

// All WASAPI calls use the app's COM apartment. Shared mode lets the audio
// engine convert the endpoint's native channel count and rate to 16 kHz mono.
class WindowsCapture {
    ComPtr<IAudioClient> stream;
    ComPtr<IAudioCaptureClient> capture;
public:
    Inputs inputs() { return enumerate(); }
    wstring defaultId() { return preferred(enumerator().Get()); }
    bool connect(const Input& d,Audio& samples) {
        auto devices=enumerator();
        ComPtr<IMMDevice> device;
        ComPtr<IAudioClient> next;
        ComPtr<IAudioCaptureClient> reader;
        if (!devices || FAILED(devices->GetDevice(d.id.c_str(),device.GetAddressOf())) || !device ||
            FAILED(device->Activate(IID_IAudioClient,CLSCTX_ALL,nullptr,
                                     reinterpret_cast<void**>(next.GetAddressOf()))) || !next) return false;
        WAVEFORMATEX format{WAVE_FORMAT_PCM,1,rate,rate*2,2,16,0};
        if (FAILED(next->Initialize(AUDCLNT_SHAREMODE_SHARED,
                AUDCLNT_STREAMFLAGS_AUTOCONVERTPCM|AUDCLNT_STREAMFLAGS_SRC_DEFAULT_QUALITY,
                2400000,0,&format,nullptr)) ||
            FAILED(next->GetService(IID_IAudioCaptureClient,reinterpret_cast<void**>(reader.GetAddressOf()))) ||
            !reader || FAILED(next->Start())) return false;
        disconnect(samples);
        stream=std::move(next);
        capture=std::move(reader);
        return true;
    }
    bool receive(Audio& samples) {
        // Bound the work in a single timer callback even on a faulty driver.
        if (!capture) return false;
        for (int packet=0;packet<512;++packet) {
            BYTE* data=nullptr;
            UINT32 frames=0;
            DWORD flags=0;
            auto hr=capture->GetBuffer(&data,&frames,&flags,nullptr,nullptr);
            if (FAILED(hr)) return false;
            if (!frames) return true;
            if (!data || (flags&AUDCLNT_BUFFERFLAGS_SILENT)) samples.insert(samples.end(),frames,0);
            else {
                auto p=reinterpret_cast<const short*>(data);
                samples.insert(samples.end(),p,p+frames);
            }
            if (FAILED(capture->ReleaseBuffer(frames))) return false;
        }
        return true;
    }
    void disconnect(Audio& samples) {
        if (stream) {
            stream->Stop();
            receive(samples);
            capture.Reset();
            stream.Reset();
        }
    }
};
using Device=Recorder<WindowsCapture>;
} // namespace microphone
