#define NOMINMAX
#include "channel.hpp"
#include "engine.hpp"
#include "writing/writing.hpp"

int speechWorker(bool cpu,const assets::Model& weights) {
    using namespace channel;
    HANDLE in=GetStdHandle(STD_INPUT_HANDLE),out=GetStdHandle(STD_OUTPUT_HANDLE);
    if (GetFileType(in)!=FILE_TYPE_PIPE || GetFileType(out)!=FILE_TYPE_PIPE) return 1;
    try {
        Engine engine;
        auto memory=[&](Budget* reading=nullptr) -> writing::SpeechMemory {
            MEMORYSTATUSEX ram{};
            ram.dwLength=sizeof(ram);
            if ((cpu || engine.shared) && !GlobalMemoryStatusEx(&ram)) return {};
            if (cpu) return {ram.ullTotalPhys,ram.ullAvailPhys};
            auto free=engine.freeOnDevice(reading?&reading->gpuTotal:nullptr);
            if (reading) reading->gpuFree=free;
            return {engine.gpuTotal,engine.shared?std::min<uint64_t>(free,ram.ullAvailPhys):free};
        };
        // Two replies: the memory plan as soon as the device is known, then
        // the end of loading. The desktop can start a writer in between.
        bool open=true;
        writing::SpeechMemory before;
        engine.load(cpu,weights,[&] {
            before=memory();
            const auto budget=before.budget(weights,cpu);
            open=send(out,"+"+std::to_string(budget)+"\n"+engine.device);
        });
        const auto credit=before.creditAfter(memory(),weights.bytes);
        if (!open || !send(out,"+ready")) return 2;
        Request req{};
        while (transfer(in,&req,sizeof(req),false)) {
            if (req.operation==Operation::Budget) {
                Budget report;
                report.writerBytes=memory(&report).budget(weights,cpu,credit);
                if (req.count || !transfer(out,&report,sizeof(report),true)) return 3;
                continue;
            }
            if (req.count>rate*1030 || req.operation>Operation::Microphone) return 3;
            if (req.operation>=Operation::Begin && req.operation<=Operation::Reset && req.count>maxBlock) return 3;
            Audio audio(req.count);
            if (!transfer(in,audio.data(),audio.size()*sizeof(short),false)) break;
            req.language[sizeof(req.language)-1]='\0';
            std::string reply="+";
            switch (req.operation) {
                case Operation::Clean: case Operation::Verbatim:
                    reply+=engine.infer(audio,req.operation==Operation::Clean,req.hint());
                    break;
                case Operation::Meeting: case Operation::Microphone:
                    reply+=engine.meeting(audio,req.operation==Operation::Microphone);
                    break;
                case Operation::Begin: case Operation::Reset:
                    if (req.count) return 3;
                    if (req.operation==Operation::Begin) engine.beginStream();
                    else engine.resetStream();
                    break;
                case Operation::Feed: case Operation::Finish: {
                    auto change=engine.stream(audio,req.operation==Operation::Finish);
                    reply+=change.stable;
                    reply+='\0';
                    reply+=change.preview;
                    break;
                }
                default: return 3;
            }
            if (!send(out,reply)) break;
        }
        return 0;
    } catch (const std::exception& e) {
        send(out,std::string("-")+e.what());
        return 4;
    }
}
