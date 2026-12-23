// Optional integration test. Run in an isolated, unpacked Windows build with
// the verified speech and cleanup files. The audio fixture is synthetic mono
// 16 kHz signed 16-bit PCM. No microphone, settings or history are accessed.
#define NOMINMAX
#include <windows.h>
#include <algorithm>
#include <cassert>
#include <cstring>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string>
#include "writing/service.hpp"

int main(int argc,char** argv) {
    using namespace writing;
    if (argc<4) return 2;
    const std::wstring exe=decode(argv[1],false);
    const auto* profile=findModel(argv[2]);
    const bool forceCpu=argc>=5 && std::string(argv[4])=="--cpu";
    bool cpu=forceCpu;
    assert(profile && cleanupOnly(profile->format) && installed(cleanupPrompt(*profile)));
    assert(localWeights(speech::original));
    std::ifstream stream(argv[3],std::ios::binary);
    const std::string pcm{std::istreambuf_iterator<char>(stream),std::istreambuf_iterator<char>()};
    assert(!pcm.empty() && pcm.size()%sizeof(short)==0 && pcm.size()<16000*2*60);
    Audio audio(pcm.size()/sizeof(short));
    std::memcpy(audio.data(),pcm.data(),pcm.size());
    ModelClient engine;
    auto launch=engine.launchSpeech(exe,speech::original,cpu);
    auto budget=std::stoull(launch);
    std::cout<<"Speech "<<launch.substr(launch.find('\n')+1)<<" | budget "<<budget<<" bytes"<<std::endl;
    const auto plan=placement(*profile,cpu,budget,cpu?0:systemCleanupBudget());
    assert(cpu==forceCpu && plan.keepSpeech);
    std::cout<<"Cleanup on "<<(plan.cpu?"CPU":"GPU")<<std::endl;

    Service s;
    s.cleanup=cleanupPrompt(*profile);
    auto now=[](){return GetTickCount64();};
    s.preload(exe,*profile,placement(*profile,cpu,profile->bytes-1,0),now());
    assert(!s.loaded());
    // Exercise cancellation while a child is still loading.
    s.preload(exe,*profile,plan,now());
    assert(s.preparing() && !s.running());
    s.release();
    assert(!s.loaded() && s.loadedKey.empty());
    auto started=now();
    s.preload(exe,*profile,plan,now());
    std::cout<<"Start request "<<now()-started<<" ms"<<std::endl;
    assert(s.preparing());
    for (int i=0;i<3;++i) {
        auto t=now();
        auto transcript=engine.infer(audio,true,"en");
        auto recognizeMs=now()-t;
        assert(transcript.find("Thursday")!=std::string::npos);
        s.prepare(Mode::Cleanup,0,now());
        s.run(exe,plan.cpu,decode(transcript));
        s.settle(now());
        std::cout<<"Pass "<<i+1<<" | speech "<<recognizeMs<<" ms | waiting for cleanup "<<s.reply.loadMs
                 <<" ms | edit "<<s.reply.rewriteMs<<" ms | "<<encode(s.device)<<std::endl;
        std::cout<<encode(s.reply.text)<<std::endl;
        assert(!s.preparing() && s.loadedKey==profile->key);
        assert(s.device==(plan.cpu?L"CPU":L"GPU"));
        assert(!i || !s.reply.loadMs);
        assert(s.reply.text.find(L"Thursday")!=std::wstring::npos);
        assert(s.reply.text.find(L"notes")!=std::wstring::npos);
        assert(s.reply.text.find(L"questions")!=std::wstring::npos);
        if (i<2) s.preload(exe,*profile,plan,now());
        assert(!s.preparing());
    }
    s.release();
    engine.release();
    assert(!s.loaded());
    std::cout<<"Three speech and cleanup cycles passed."<<std::endl;
}
