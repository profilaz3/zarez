// Opt-in integration test. Run beside Zarez.exe with the selected model files.
// Speech takes synthetic 16 kHz mono signed 16-bit PCM. Writers use a fixed
// sentence. No recorder settings, history, downloads or audio devices.
#define NOMINMAX
#include "../../writing/service.hpp"
#include <cstring>
#include <fstream>
#include <iostream>
#include <iterator>

int main(int argc,char** argv) try {
    using namespace writing;
    if (argc<3) return 1;
    const bool cpu=std::string_view(argv[2])=="cpu";
    if (!cpu && std::string_view(argv[2])!="gpu") return 1;
    const std::wstring app=L".\\Zarez.exe";
    std::cout<<argv[1]<<" "<<argv[2]<<std::endl;
    if (const auto* choice=speech::find(argv[1])) {
        if (argc!=5 || !localWeights(*choice) || !speech::supportsLanguage(choice->key,argv[3])) return 2;
        std::ifstream sample(argv[4],std::ios::binary);
        std::string bytes{std::istreambuf_iterator<char>(sample),std::istreambuf_iterator<char>()};
        if (bytes.empty() || bytes.size()%sizeof(short) || bytes.size()>sizeof(short)*rate*90) return 3;
        Audio audio(bytes.size()/sizeof(short));
        std::memcpy(audio.data(),bytes.data(),bytes.size());
        ModelClient worker;
        auto info=worker.launch(app,cpu,*choice);
        std::cout<<info<<std::endl;
        auto transcript=worker.infer(audio,true,argv[3]);
        std::cout<<transcript<<std::endl;
        if (transcript.empty()) return 4;
        std::fill(audio.begin(),audio.end(),0);
        if (!worker.infer(audio,false,argv[3]).empty()) return 5;
        return 0;
    }
    const auto* profile=findModel(argv[1]);
    if (argc!=3 || !profile || !localWeights(*profile)) return 2;
    Service writer;
    for (auto mode:{Mode::Cleanup,Mode::Polish,Mode::Summary}) {
        if ((mode==Mode::Cleanup)!=cleanupOnly(profile->format)) continue;
        auto prompt=mode==Mode::Cleanup?cleanupPrompt(*profile):originalPrompt(mode,*profile);
        writer.prepare(mode,0,GetTickCount64(),&prompt);
        writer.run(app,cpu,L"Um please send the meeting notes to Sarah before lunch on Friday.");
        writer.settle(GetTickCount64());
        std::cout<<encode(writer.reply.device)<<" "<<writer.reply.problem<<" "<<encode(writer.reply.text)<<std::endl;
        if (!writer.reply.problem.empty() || writer.reply.text.empty()) return 6;
        if (writer.reply.device!=(cpu?L"CPU":L"GPU")) return 7;
    }
    return 0;
} catch(const std::exception& ex) {
    std::cerr<<ex.what()<<std::endl;
    return 8;
}
