// Run next to Zarez.exe with an installed model and 16 kHz mono s16le speech.
// This probe directly exercises the released worker, using no audio devices.
#define NOMINMAX
#include "../../writing/service.hpp"
#include <chrono>
#include <cstring>
#include <fstream>
#include <iostream>
#include <iterator>
#include <string_view>

int main(int argc,char** argv) try {
    const bool endurance=argc==5 && std::string_view(argv[4])=="--long";
    if (argc!=4 && !endurance) return 1;
    const auto* model=speech::find(argv[1]);
    const bool cpu=std::string_view(argv[2])=="cpu";
    if (!model || !writing::localWeights(*model) || (!cpu && std::string_view(argv[2])!="gpu")) return 2;
    std::ifstream input(argv[3],std::ios::binary);
    std::string raw{std::istreambuf_iterator<char>(input),std::istreambuf_iterator<char>()};
    if (raw.size()%sizeof(short) || raw.size()<rate*sizeof(short)*4 || raw.size()>rate*sizeof(short)*90) return 3;
    Audio clip(raw.size()/sizeof(short));
    std::memcpy(clip.data(),raw.data(),raw.size());
    ModelClient worker;
    std::cout<<model->key<<" "<<argv[2]<<'\n'<<worker.launch(L".\\Zarez.exe",cpu,*model)<<std::endl;
    if (!speech::streams(model)) {
        try { worker.beginStream(); }
        catch(const std::runtime_error& e) {
            std::cout<<"refused "<<e.what()<<std::endl;
            return std::string_view(e.what()).find("cannot start Continuous")!=std::string_view::npos?0:4;
        }
        return 5;
    }
    constexpr size_t block=rate*160/1000;
    using namespace std::chrono;
    if (endurance) {
        // Feed the full recording limit without a reset. Include two seconds
        // of silence between repetitions to exercise the continuous cache.
        const size_t duration=17*60*rate,period=clip.size()+2*rate;
        auto started=steady_clock::now();
        worker.beginStream();
        size_t last=0,printed=0,updates=0,worst=0,letters=0;
        for (size_t offset=0;offset<duration;offset+=block) {
            Audio part(std::min(block,duration-offset));
            for (size_t i=0;i<part.size();++i) {
                auto at=(offset+i)%period;
                if (at<clip.size()) part[i]=clip[at];
            }
            auto delta=worker.stream(part,false);
            if (!delta.stable.empty()) {
                worst=std::max(worst,offset-last);
                last=offset;
                ++updates;
                letters+=delta.stable.size();
            }
            if (offset-printed>=60*rate) {
                std::cout<<offset/rate<<" s, "<<updates<<" updates, "<<letters<<" bytes"<<std::endl;
                printed=offset;
            }
        }
        auto final=worker.stream({},true);
        worst=std::max(worst,duration-last);
        if (!final.preview.empty() || worst>period*2 || !updates)
            throw std::runtime_error("Decoder stopped emitting live text before the recording limit");
        auto cost=duration_cast<milliseconds>(steady_clock::now()-started).count();
        std::cout<<"PASS 1020 seconds, one stream, "<<updates<<" updates, last "<<last*1000/rate
            <<" ms, largest gap "<<worst*1000/rate<<" ms, decoder "<<cost<<" ms"<<std::endl;
        return 0;
    }
    auto decode=[&](const Audio& audio,bool verbose,bool shortTail) {
        auto started=steady_clock::now();
        worker.beginStream();
        size_t first=0,updates=0;
        std::string text;
        for (size_t offset=0;offset<audio.size();) {
            size_t end=std::min(audio.size(),offset+block);
            if (shortTail && end==audio.size()) break;
            auto delta=worker.stream(Audio(audio.begin()+offset,audio.begin()+end),false);
            if (!delta.stable.empty()) {
                if (!first) first=end;
                ++updates;
                text+=delta.stable;
                if (verbose) std::cout<<"audio "<<end*1000/rate<<" ms  ["<<delta.stable<<"]\n";
            }
            offset=end;
        }
        size_t tail=shortTail?((audio.size()-1)/block+1)*block-block:audio.size();
        auto finish=worker.stream(Audio(audio.begin()+tail,audio.end()),true);
        if (!finish.preview.empty()) throw std::runtime_error("Final preview leaked");
        text+=finish.stable;
        auto cost=duration_cast<milliseconds>(steady_clock::now()-started).count();
        if (verbose) {
            std::cout<<"duration "<<audio.size()*1000/rate<<" ms, decoder "<<cost<<" ms, first committed at "
                <<first*1000/rate<<" ms of input, "<<updates<<" pre-stop updates\n"
                <<"stream original ["<<text<<"]"<<std::endl;
            if (first==0 || first*2>=audio.size() || updates<2) throw std::runtime_error("No early output");
        }
        return text;
    };
    auto result=decode(clip,true,true);
    if (result.empty()) return 6;
    worker.beginStream();
    for (size_t i=0;i<rate*3;i+=block) worker.stream(Audio(clip.begin()+i,clip.begin()+i+block),false);
    worker.resetStream();
    auto silence=decode(Audio(rate*2,0),false,false);
    if (!silence.empty()) { std::cout<<"unexpected text after reset ["<<silence<<"]\n";return 7; }
    auto again=decode(clip,false,false);
    if (again!=result) { std::cout<<"changed after reset ["<<again<<"]\n";return 8; }
    auto offline=worker.infer(clip,true,"en");
    std::cout<<"Standard ["<<offline<<"]"<<std::endl;
    if (offline.empty()) return 9;
    std::cout<<"PASS, tail and empty flush agree, cancellation reset, silence and Standard reuse passed."<<std::endl;
    return 0;
} catch (const std::exception& e) {
    std::cerr<<"failed "<<e.what()<<'\n';
    return 10;
}
