#define NOMINMAX
#include <cassert>
#include "client.hpp"
#include "writing/writing.hpp"

// The child implements the real pipe protocol with repeatable memory pressure.
// Test both an idle reply and a dictation that arrives before the UI can poll.
int writerChild() {
    using namespace channel;
    const auto in=GetStdHandle(STD_INPUT_HANDLE),out=GetStdHandle(STD_OUTPUT_HANDLE);
    assert(send(out,"+GPU"));
    std::string packet;
    while (receive(in,packet)) {
        if (packet.empty()) {
            Budget snap{0,12ULL<<30,512ULL<<20};
            if (!transfer(out,&snap,sizeof(snap),true)) break;
        } else if (!send(out,"+Written")) break;
    }
    return 0;
}
int child() {
    using namespace channel;
    const auto in=GetStdHandle(STD_INPUT_HANDLE),out=GetStdHandle(STD_OUTPUT_HANDLE);
    assert(send(out,"+0\nTest GPU") && send(out,"+ready"));
    Request req{};
    unsigned probes=0;
    while (transfer(in,&req,sizeof(req),false)) {
        assert(!req.count);
        if (req.operation==Operation::Budget) {
            Budget bytes{(++probes%2)?writing::defaultWriter.bytes:0,12ULL<<30,1ULL<<30};
            Sleep(30);
            if (!transfer(out,&bytes,sizeof(bytes),true)) return 0; // Parent released while checking.
        } else {
            assert(req.operation==Operation::Clean);
            assert(send(out,"+A complete transcript."));
        }
    }
    return 0;
}
int main(int argc,char** argv) {
    if (argc>1 && std::string(argv[1])=="--writing-worker") return writerChild();
    if (argc>1) return child();
    wchar_t path[MAX_PATH]{};
    assert(GetModuleFileNameW(nullptr,path,MAX_PATH));
    ModelClient speech;
    const auto& nano=*speech::find("speech-nano");
    assert(speech.launch(path,false,nano)=="0\nTest GPU");
    assert(speech.checkBudget());
    assert(!speech.checkBudget());
    std::optional<channel::Budget> limit;
    for (int i=0;i<500 && !limit;++i) {
        Sleep(10);
        limit=speech.takeBudget();
    }
    assert(limit && limit->gpuTotal==12ULL<<30 && limit->writerBytes==writing::defaultWriter.bytes && !speech.takeBudget());
    for (auto expected:{uint64_t(0),writing::defaultWriter.bytes}) {
        assert(speech.checkBudget());
        assert(speech.infer({},true,"en")=="A complete transcript.");
        auto reply=speech.takeBudget();assert(reply && reply->writerBytes==expected);
    }
    assert(speech.checkBudget());
    speech.release();
    assert(!speech.takeBudget());
    assert(speech.launch(path,false,nano)=="0\nTest GPU");
    assert(speech.infer({},true,"en")=="A complete transcript.");
    speech.release();
    ModelClient writer;
    assert(writer.launch(path,false,writing::defaultWriter)=="GPU");
    assert(writer.checkBudget(true));
    assert(writer.transform("test")=="Written");
    assert(!writer.takeBudget());
    assert(writer.checkBudget(true));
    for (int i=0;i<500;++i) {
        if (auto read=writer.takeBudget()) {
            assert(read->gpuTotal==12ULL<<30 && read->gpuFree==512ULL<<20);
            writer.release();
            return 0;
        }
        Sleep(10);
    }
    return 1;
}
