#pragma once
#include <windows.h>
#include <mmdeviceapi.h>
#include <audioclient.h>
#include <tlhelp32.h>
#include <wrl/client.h>
#include <atomic>
#include <string>
#include <vector>

// Capture the sound of one program and its child processes. Windows 10
// version 2004 added this. Older versions report failure and the caller
// falls back to the whole output.
namespace meetings {
namespace process_audio {
// From audioclientactivationparams.h, which MinGW does not ship.
struct Activation { int kind; DWORD process; int mode; };
constexpr int processLoopback=1,includeTree=0;
constexpr auto device=L"VAD\\Process_Loopback";

// The browser process owns every tab and its audio service.
inline std::vector<DWORD> roots(const std::wstring& name) {
    struct Row { DWORD id,parent; };
    std::vector<Row> rows;
    HANDLE all=CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS,0);
    if (all==INVALID_HANDLE_VALUE) return {};
    PROCESSENTRY32W entry{};
    entry.dwSize=sizeof entry;
    for (BOOL more=Process32FirstW(all,&entry);more;more=Process32NextW(all,&entry))
        if (!lstrcmpiW(entry.szExeFile,name.c_str())) rows.push_back({entry.th32ProcessID,entry.th32ParentProcessID});
    CloseHandle(all);
    std::vector<DWORD> result;
    for (const auto& row:rows) {
        bool child=false;
        for (const auto& other:rows) child|=other.id==row.parent && other.id!=row.id;
        if (!child) result.push_back(row.id);
    }
    return result;
}

class Ready final:public IActivateAudioInterfaceCompletionHandler,public IAgileObject {
    std::atomic<ULONG> references{1};
public:
    HANDLE done=CreateEventW(nullptr,TRUE,FALSE,nullptr);
    ~Ready() { CloseHandle(done); }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++references; }
    ULONG STDMETHODCALLTYPE Release() override {
        const ULONG left=--references;
        if (!left) delete this;
        return left;
    }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override {
        if (id==__uuidof(IUnknown) || id==__uuidof(IActivateAudioInterfaceCompletionHandler))
            *out=static_cast<IActivateAudioInterfaceCompletionHandler*>(this);
        else if (id==__uuidof(IAgileObject)) *out=static_cast<IAgileObject*>(this);
        else { *out=nullptr;return E_NOINTERFACE; }
        AddRef();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE ActivateCompleted(IActivateAudioInterfaceAsyncOperation*) override {
        SetEvent(done);
        return S_OK;
    }
};

inline Microsoft::WRL::ComPtr<IAudioClient> open(DWORD process) {
    using Microsoft::WRL::ComPtr;
    using Activate=HRESULT(WINAPI*)(LPCWSTR,REFIID,PROPVARIANT*,IActivateAudioInterfaceCompletionHandler*,
        IActivateAudioInterfaceAsyncOperation**);
    ComPtr<IAudioClient> client;
    HMODULE library=LoadLibraryExW(L"mmdevapi.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);
    auto activate=library?reinterpret_cast<Activate>(reinterpret_cast<void*>(GetProcAddress(library,"ActivateAudioInterfaceAsync"))):nullptr;
    if (!activate) return client;
    Activation request{processLoopback,process,includeTree};
    PROPVARIANT options{};
    options.vt=VT_BLOB;
    options.blob.cbSize=sizeof request;
    options.blob.pBlobData=reinterpret_cast<BYTE*>(&request);
    ComPtr<Ready> handler;
    handler.Attach(new Ready);
    ComPtr<IActivateAudioInterfaceAsyncOperation> operation;
    if (FAILED(activate(device,__uuidof(IAudioClient),&options,handler.Get(),operation.GetAddressOf())) || !operation ||
        WaitForSingleObject(handler->done,4000)!=WAIT_OBJECT_0) return client;
    HRESULT status=E_FAIL;
    ComPtr<IUnknown> unknown;
    if (FAILED(operation->GetActivateResult(&status,unknown.GetAddressOf())) || FAILED(status) || !unknown) return client;
    unknown.As(&client);
    return client;
}
} // namespace process_audio
} // namespace meetings
