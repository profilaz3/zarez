#pragma once
#include "audio.hpp"
#include <algorithm>
#include <cstdlib>
#include <cstdint>
#include <string>
#include <vector>

namespace microphone {
using std::wstring;
struct Input {
    wstring id,name;
    bool standard=false,voiceInput=false;
    bool operator==(const Input& other) const {
        return id==other.id && name==other.name && standard==other.standard && voiceInput==other.voiceInput;
    }
    int priority() const { return standard?0:voiceInput?1:2; }
};
using Inputs=std::vector<Input>;

// Older INI files may use the system ANSI code page. Preserve opaque Windows
// endpoint IDs and friendly names, even with quotes or non-ASCII characters.
inline wstring encode(const wstring& s) {
    wstring hex;
    for (auto c:s)
        for (int i=12;i>=0;i-=4) hex+=L"0123456789ABCDEF"[(c>>i)&15];
    return hex;
}
inline wstring decode(const wstring& hex) {
    wstring result;
    if (hex.size()%4) return {};
    unsigned n=0;
    for (size_t i=0;i<hex.size();++i) {
        auto digit=wstring(L"0123456789ABCDEF").find(hex[i]);
        if (digit==wstring::npos) return {};
        n=n*16+unsigned(digit);
        if (i%4==3) {
            if (!n) return {};
            result+=wchar_t(n);
            n=0;
        }
    }
    return result;
}

enum class State { Live, Switched, Waiting, Lost };

// A session owns exactly one chosen capture stream. Only Auto can change
// devices. The backend opens a replacement before closing a healthy stream.
template<class Backend>
class Recorder {
    Backend backend;
    wstring selected,lastDefault;
    uint64_t nextCheck=0,lastPacket=0,deadline=0;
    static constexpr unsigned retryMs=400, graceMs=4000, stallMs=2200;

    bool choose(uint64_t now,const wstring& failed) {
        auto devices=backend.inputs();
        lastDefault.clear();
        for (auto& d:devices) if (d.standard) lastDefault=d.id;
        // Prefer the Windows default. Give another input a chance before
        // retrying the one that just failed, even if it is still listed.
        std::stable_sort(devices.begin(),devices.end(),[](const Input& a,const Input& b){
            return a.priority()<b.priority();
        });
        for (auto& d:devices) {
            if (!selected.empty() && d.id!=selected) continue;
            if (d.id==failed) continue;
            if (backend.connect(d,samples)) {
                active=d;
                lastPacket=now;
                nextCheck=now+1000;
                return true;
            }
        }
        return false;
    }
public:
    Audio samples;
    Input active;
    int peak=0;
    bool waiting() const { return active.id.empty(); }
    bool open(const wstring& id,uint64_t now) {
        close();
        samples.clear();
        selected=id;
        deadline=0;
        return choose(now,{});
    }
    State read(uint64_t now) {
        peak=peak*3/4;
        if (!waiting()) {
            auto before=samples.size();
            bool ok=backend.receive(samples);
            if (samples.size()!=before) {
                lastPacket=now;
                deadline=0;
                for (auto i=before;i<samples.size();++i)
                    peak=std::max(peak,std::abs(int(samples[i])));
            }
            if (ok && now-lastPacket<stallMs) {
                if (selected.empty() && now>=nextCheck) {
                    nextCheck=now+1000;
                    auto id=backend.defaultId();
                    if (!id.empty() && id!=lastDefault) {
                        if (id==active.id) lastDefault=id;
                        else for (auto& d:backend.inputs()) {
                            if (d.id==id && backend.connect(d,samples)) {
                                active=d;
                                lastDefault=id;
                                lastPacket=now;
                                peak=0;
                                return State::Switched;
                            }
                        }
                    }
                }
                return State::Live;
            }
            // Silent packets count as live audio. Only an actual stream
            // error or a lack of packets starts recovery.
            auto failed=active.id;
            close();
            if (!deadline) deadline=now+graceMs;
            if (now>=deadline) return State::Lost;
            if (choose(now,failed)) return State::Switched;
            nextCheck=now+retryMs;
        }
        if (now>=deadline) return State::Lost;
        if (now>=nextCheck) {
            nextCheck=now+retryMs;
            if (choose(now,{})) return State::Switched;
        }
        return State::Waiting;
    }
    void close() {
        backend.disconnect(samples);
        active={};
        peak=0;
    }
};
} // namespace microphone
