// Run next to Zarez.exe with Multitalker installed. Use 16 kHz mono s16le
// fixtures with speech near both ends. No recording, downloads or settings.
#define NOMINMAX
#include "../../writing/service.hpp"
#include <chrono>
#include <fstream>
#include <iostream>
#include <set>
#include <sstream>
#include <string_view>

int main(int argc,char** argv) try {
    if (argc<3 || argc>4) return 1;
    const bool cpu=std::string_view(argv[1])=="cpu";
    const auto* model=speech::find("speech-multi");
    if ((!cpu && std::string_view(argv[1])!="gpu") || !model || !writing::localWeights(*model)) return 2;
    ModelClient worker;
    std::cout<<worker.launch(L".\\Zarez.exe",cpu,*model)<<std::endl;
    for (int file=2;file<argc;++file) {
        const bool mic=file==3;
        std::ifstream input(argv[file],std::ios::binary|std::ios::ate);
        const auto bytes=std::streamoff(input.tellg());
        if (bytes<=0 || bytes>900*rate*2 || bytes%2) return 3;
        Audio clip(size_t(bytes)/sizeof(short));
        input.seekg(0);
        if (!input.read(reinterpret_cast<char*>(clip.data()),bytes)) return 4;
        using namespace std::chrono;
        auto start=steady_clock::now();
        auto result=worker.meeting(clip,mic);
        auto cost=duration_cast<milliseconds>(steady_clock::now()-start).count();
        auto durationMs=bytes*500/rate;
        std::istringstream lines(result);
        std::set<int> speakers;
        size_t rows=0;
        int first=-1,last=-1;
        for (std::string row;std::getline(lines,row);) {
            std::istringstream parse(row);
            int time,who;
            if (!(parse>>time>>who) || parse.get()!='\t' || parse.peek()==EOF || time<0 ||
                time<last || time>durationMs+500 || (mic?who!=-1:(who<0||who>4))) return 5;
            if (who) speakers.insert(who);
            if (!rows++) first=time;
            last=time;
        }
        std::cout<<result<<(mic?"mic":"output")<<" "<<durationMs<<" ms, "<<rows<<" turns, "
                 <<speakers.size()<<" labels, first "<<first<<" ms, last "<<last<<" ms, "
                 <<"decoder "<<cost<<" ms"<<std::endl;
        if (!rows || speakers.empty() || first>30000 || last+30000<durationMs) return 6;
    }
    return 0;
} catch (const std::exception& e) {
    std::cerr<<e.what()<<std::endl;
    return 7;
}
