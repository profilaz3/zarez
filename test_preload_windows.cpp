#define NOMINMAX
#include <windows.h>
#include <cassert>
#include <iostream>
#include "writing/service.hpp"

// test_preload_windows.exe HOST.exe WRITER [--cpu], in an app folder with that writer.
// Compares a writer loaded after the transcript with one loaded during a recording.
int wmain(int argc,wchar_t** argv) {
    using namespace writing;
    assert(argc>=3);
    const auto* profile=findModel(encode(argv[2]));
    assert(profile && localWeights(*profile) && runtimePresent());
    const bool cpu=argc>3 && !wcscmp(argv[3],L"--cpu");
    const Placement both{true,cpu},turns{false,cpu};
    auto now=[]{return GetTickCount64();};
    Service s;
    auto prompt=cleanupOnly(profile->format)?cleanupPrompt(*profile):defaults(Mode::Polish);
    prompt.model=profile->key;
    const auto task=cleanupOnly(profile->format)?Mode::Cleanup:Mode::Polish;
    auto write=[&](const char* label) {
        const auto t=now();
        s.prepare(task,0,now(),&prompt);
        s.run(argv[1],cpu,L"Um, please send the notes to Sarah on Thursday.");
        s.settle(now());
        std::cout<<label<<" | wait for model "<<s.reply.loadMs<<" ms | write "<<s.reply.rewriteMs<<" ms | total "
                 <<now()-t<<" ms | "<<encode(s.device)<<" | "<<encode(s.reply.text)<<s.reply.problem<<std::endl;
        assert(s.reply.text.find(L"Thursday")!=std::wstring::npos && !s.preparing() && s.loadedKey==profile->key);
        return s.reply.loadMs;
    };
    s.preload(argv[1],*profile,turns,now());
    assert(!s.loaded());
    const auto after=write("Loaded after the transcript");
    assert(after);
    s.release();
    // A cancelled recording stops a worker that is still loading.
    s.preload(argv[1],*profile,both,now());
    assert(s.preparing());
    s.release();
    assert(!s.loaded() && s.loadedKey.empty());
    const auto t=now();
    s.preload(argv[1],*profile,both,now());
    assert(s.preparing() && now()-t<500);
    s.preload(argv[1],*profile,both,now()); // already on its way
    Sleep(5000);
    const auto during=write("Loaded during a 5 s recording");
    assert(during<=after);
    s.preload(argv[1],*profile,both,now());
    assert(!s.preparing() && !write("Next dictation"));
    s.release();
    std::cout<<"Writer head start passed."<<std::endl;
    return 0;
}
