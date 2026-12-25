#pragma once
#include <windows.h>
#include <cstdint>
#include <string>
#include "audio.hpp"

namespace channel {
struct Budget {
    uint64_t writerBytes=0, gpuTotal=0, gpuFree=0;
};
static_assert(sizeof(Budget)==24);
// A single outstanding request per pair of anonymous pipes. Never put
// audio, text or handles on the command line or in temporary files.
// The old Windows client sent a third DWORD, 0 for English or 1 for
// auto-detect. A specific language uses up to three ASCII bytes instead.
// Values 0 and 1 remain the old clean flag for a complete recording.
enum class Operation:DWORD { Verbatim=0, Clean=1, Begin, Feed, Finish, Reset, Meeting, Microphone, Budget };
constexpr unsigned maxBlock=2*rate;
struct Request {
    DWORD count;
    Operation operation;
    char language[4];
    const char* hint() const {
        return language[0]==0?"en":language[0]==1?"auto":language;
    }
};
static_assert(sizeof(Request)==3*sizeof(DWORD));
inline bool transfer(HANDLE h,void* data,size_t bytes,bool writing) {
    auto p=static_cast<char*>(data);
    while (bytes) {
        DWORD n=0;
        DWORD part=DWORD(bytes>65536 ? 65536 : bytes);
        if (!(writing ? WriteFile(h,p,part,&n,nullptr) : ReadFile(h,p,part,&n,nullptr)) || !n) return false;
        p+=n;
        bytes-=n;
    }
    return true;
}
inline bool send(HANDLE h,const std::string& text) {
    DWORD n=DWORD(text.size());
    return transfer(h,&n,sizeof(n),true) && transfer(h,const_cast<char*>(text.data()),n,true);
}
inline bool receive(HANDLE h,std::string& text) {
    DWORD n;
    if (!transfer(h,&n,sizeof(n),false) || n>4*1024*1024) return false;
    text.resize(n);
    return transfer(h,text.data(),n,false);
}
}
