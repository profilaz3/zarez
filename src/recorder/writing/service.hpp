#pragma once
#include <atomic>
#include "../client.hpp"
#include "../places.hpp"
#include "prompt_file.hpp"

namespace writing {
inline std::wstring wideName(const std::string& s) { return {s.begin(),s.end()}; }
inline bool fileAt(const std::wstring& path,uint64_t bytes=0) {
    WIN32_FILE_ATTRIBUTE_DATA info{};
    if (!GetFileAttributesExW(path.c_str(),GetFileExInfoStandard,&info) ||
        info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY) return false;
    auto size=(uint64_t(info.nFileSizeHigh)<<32)|info.nFileSizeLow;
    return bytes?size==bytes:size>0;
}
inline std::wstring folderFor(const assets::Model& model) {
    return ModelClient::weightsFolder+(model.speech()?L"":L"Writing\\");
}
inline bool speechRuntime() {
    const auto& at=places::program;
    return fileAt(at+L"transcribe.dll") && fileAt(at+L"ggml.dll") &&
           fileAt(at+L"ggml-base.dll") && fileAt(at+L"ggml-cpu-x64.dll");
}
inline bool file(const std::wstring& path) { return fileAt(places::program+L"Writing\\"+path); }
inline bool runtimePresent() {
    return file(L"llama.dll") && file(L"ggml.dll") && file(L"ggml-base.dll") &&
        file(L"CPU\\ggml-cpu-x64.dll") && file(L"libomp.dll");
}

inline bool localWeights(const assets::Model& profile) {
    return fileAt(folderFor(profile)+wideName(profile.file),profile.bytes);
}
inline uint64_t systemCleanupBudget() {
    MEMORYSTATUSEX ram{};
    ram.dwLength=sizeof(ram);
    if (!GlobalMemoryStatusEx(&ram)) return 0;
    return cleanupRamBudget(ram.ullTotalPhys,ram.ullAvailPhys);
}
inline bool installed(const Prompt& prompt) {
    auto profile=prompt.profile();
    return profile && localWeights(*profile) && runtimePresent();
}

inline std::string encode(const std::wstring& text) {
    if (text.size()>maxBytes) return {};
    int n=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),int(text.size()),nullptr,0,nullptr,nullptr);
    if (n<=0 || size_t(n)>maxBytes) return {};
    std::string utf8(n,0);
    if (!WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,text.data(),int(text.size()),utf8.data(),n,nullptr,nullptr)) return {};
    return utf8;
}
inline std::wstring decode(const std::string& text,bool forInsertion=true) {
    int n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text.data(),int(text.size()),nullptr,0);
    if (!n) return {};
    std::wstring wide(n,0),out;
    if (!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,text.data(),int(text.size()),wide.data(),n)) return {};
    if (!forInsertion) return wide;
    for (wchar_t c:wide) {
        if (c==L'\r') continue;
        if (c==L'\n') {
            while (!out.empty() && (out.back()==L' ' || out.back()==L'\t')) out.pop_back();
            out+=L'\r';
        }
        out+=c;
    }
    return out;
}

struct Reply {
    std::wstring text,device;
    std::string problem;
    unsigned loadMs=0,rewriteMs=0;
};
// Automatic, history and test requests share the same protocol and cancellation.
// Only the UI thread changes active, device, itemId and started. The other
// thread publishes its reply through std::thread::join().
class Service {
    ModelClient client;
    bool priming=false;
    std::atomic<bool> cancelled{false};
public:
    PromptFile prompts;
    Prompt job;
    std::string loadedKey;
    bool available=false,expired=false,testing=false;
    Prompt cleanup=cleanupPrompt();
    const Prompt& prompt(Mode m) const { return m==Mode::Cleanup?cleanup:prompts.config.get(m); }
    bool ready(Mode m) const { return enabled(m) && installed(prompt(m)); }
    // Selected text needs a general writer. Prefer the one the user chose for
    // Polish or Summarize, then any other on this PC.
    const Profile* general() const {
        if (!runtimePresent()) return nullptr;
        auto usable=[](const Profile* p) { return p && !cleanupOnly(p->format) && localWeights(*p); };
        for (auto m:{Mode::Polish,Mode::Summary})
            if (auto p=prompts.config.get(m).profile();usable(p)) return p;
        if (usable(&defaultWriter)) return &defaultWriter;
        for (const auto& p:models) if (usable(&p)) return &p;
        return nullptr;
    }
    void refresh() { available=ready(Mode::Cleanup) || ready(Mode::Polish) || ready(Mode::Summary); }
    Mode preference=Mode::Off,active=Mode::Off;
    unsigned itemId=0;
    uint64_t started=0,lastUse=0;
    std::wstring device;
    Reply reply;
    bool running() const { return enabled(active); }
    bool loaded() const { return priming || !device.empty(); }
    bool preparing() const { return priming; }
    bool skipping() const { return cancelled.load(); }
    std::optional<channel::Budget> idleMemory(bool probe) {
        if (running() || priming || device!=L"GPU") return {};
        auto reading=client.takeBudget();
        if (probe) client.checkBudget(true);
        return reading;
    }
    void release(bool wait=false) {
        if (priming) client.interrupt();
        priming=false;
        client.release(wait);
        device.clear();
        loadedKey.clear();
    }
    // Load a writer while the user is still speaking. Never wait here for the
    // worker's greeting. If startup fails, the regular path retries when
    // there is a transcript. Idle and cancel release it too.
    void preload(const std::wstring& path,const Profile& profile,Placement target,uint64_t now) {
        if (running() || !target.keepSpeech || loadedKey==profile.key || !localWeights(profile) || !runtimePresent()) return;
        release();
        try {
            client.start(path,target.cpu,profile,!target.cpu);
            priming=true;
            loadedKey=profile.key;
            lastUse=now;
        } catch (...) { release(); }
    }
    void prepare(Mode m,unsigned id,uint64_t now,const Prompt* custom=nullptr) {
        testing=custom!=nullptr && !forSelection(m);
        job=custom?*custom:prompt(m);
        if (loadedKey!=job.model) release();
        active=m;
        itemId=id;
        started=now;
        expired=false;
        cancelled=false;
        reply={};
    }
    void skip(bool timeout=false) {
        if (!running()) return;
        if (!cancelled) expired=timeout;
        cancelled=true;
        client.interrupt();
    }
    void run(const std::wstring& path,bool cpu,const std::wstring& source) {
        auto text=encode(source);
        reply.device=device;
        if (text.empty()) { reply.problem="length"; return; }
        const auto request=packet(active,job,text);
        if (request.empty()) { reply.problem="input"; return; }
        // Retry once on CPU if the GPU process dies, e.g. driver failure.
        bool onCpu=cpu || device==L"CPU";
        bool pending=priming;
        for (;;) {
            if (cancelled) return;
            try {
                if (reply.device.empty()) {
                    const auto t=GetTickCount64();
                    const bool takePending=std::exchange(pending,false);
                    const auto backend=takePending?client.ready():client.launch(path,onCpu,*job.profile());
                    reply.device=backend=="GPU"?L"GPU":L"CPU";
                    reply.loadMs+=unsigned(GetTickCount64()-t);
                }
                if (cancelled) return;
                const auto t=GetTickCount64();
                auto out=client.transform(request);
                reply.rewriteMs=unsigned(GetTickCount64()-t);
                if (forSelection(active)) reply.text=decode(selectionResult(active,out,text));
                else if (acceptable(job,out,text)) reply.text=decode(out);
                if (reply.text.empty()) reply.problem="output";
                return;
            } catch (const std::exception& e) {
                std::string reason=e.what();
                if (reason=="length" || reason=="input" || reason=="output" || reason=="incomplete") {
                    reply.problem=reason;
                    return;
                }
                client.release();
                reply.device.clear();
                if (onCpu || reason=="pack" || cancelled) {
                    reply.problem=reason;
                    return;
                }
                onCpu=true;
            }
        }
    }
    void settle(uint64_t now) {
        active=Mode::Off;
        itemId=0;
        if (cancelled) { release(); reply.text.clear(); }
        else if (reply.device.empty()) release();
        else { priming=false;device=reply.device;loadedKey=job.model; }
        job={};
        testing=false;
        lastUse=now;
    }
    const wchar_t* issue() const {
        if (expired) return L"Writing timed out";
        if (cancelled) return L"Writing skipped";
        if (reply.problem=="length") return L"Prompt and text are too long";
        if (reply.problem=="input") return L"Check the prompt and sample";
        if (reply.problem=="output" || reply.problem=="incomplete") return L"No usable draft";
        return L"Writing unavailable";
    }
};
} // namespace writing
