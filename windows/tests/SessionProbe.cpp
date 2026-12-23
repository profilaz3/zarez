// Exercise the same memory store, section boundaries, model worker and
// per-track transcription as Capture.exe, using prerecorded test speech.
// This test binary and the fixture paths are excluded from the app.
#define NOMINMAX
#include "../meetings/Transcribe.hpp"
#include <chrono>
#include <fstream>
#include <iostream>
using namespace meetings;

Audio fixture(const std::string& file) {
    std::ifstream in(file,std::ios::binary|std::ios::ate);
    const auto bytes=std::streamoff(in.tellg());
    if (bytes<=0 || bytes%2 || bytes>std::streamoff(sampleLimit*2)) throw std::runtime_error("Check PCM file.");
    Audio data(size_t(bytes)/sizeof(short));
    in.seekg(0);
    if (!in.read(reinterpret_cast<char*>(data.data()),bytes)) throw std::runtime_error("Cannot read PCM.");
    return data;
}
void fill(Samples& track,const Audio& data,size_t total) {
    while (track.size()<total) track.append(data.data(),std::min(total-track.size(),data.size()));
}
int main(int argc,char** argv) try {
    if (argc<5||argc>6) return 2;
    size_t total=size_t(std::stoul(argv[3]))*rate;
    if (!total||total>sampleLimit) return 3;
    auto model=speech::find(argv[1]);
    Selection selection{model,argc==6,false,std::string(argv[2])=="cpu","en"};
    selection.check();
    Transcriber decoder(L".\\Zarez.exe",selection);
    Samples local,output;
    fill(selection.meeting?output:local,fixture(argv[4]),total);
    if (selection.meeting) fill(local,fixture(argv[5]),total);
    auto started=std::chrono::steady_clock::now();
    size_t last=0,sections=0,bytes=0,withMic=0,withOther=0;
    auto success=transcribeSections(decoder,output,local,
        [&](size_t begin,size_t end,size_t duration){
            if (begin!=last||end<=last||duration!=total||end-begin>previewSeconds*rate)
                throw std::runtime_error("Out-of-order section.");
            std::cout<<"Section "<<(sections+1)<<" ["<<millis(begin)<<","<<millis(end)<<"]"<<std::endl;
        },[](size_t){return false;},
        [&](size_t,size_t end,const std::string& text){
            if (text.empty()) throw std::runtime_error("Missing speech.");
            bool mic=false,remote=false;
            if (selection.meeting) {
                std::istringstream rows(text);
                std::string row;
                while (std::getline(rows,row)) {
                    auto at=row.find('\t');
                    if (at==row.npos) throw std::runtime_error("Bad speaker row.");
                    if (row.substr(at,4)=="\t-1\t") mic=true;
                    else remote=true;
                }
            }
            withMic+=mic;
            withOther+=remote;
            last=end;sections++;bytes+=text.size();
            if (end==total&&!selection.meeting)
                std::cout<<"  Fixture ending: "<<text.substr(text.size()>120?text.size()-120:0)<<std::endl;
            std::cout<<"  "<<text.size()<<" bytes, output="<<remote<<", mic="<<mic
                     <<", "<<(decoder.cpu()?"CPU":"GPU")<<", "
                     <<std::chrono::duration_cast<std::chrono::seconds>(std::chrono::steady_clock::now()-started).count()
                     <<"s elapsed."<<std::endl;
        });
    if (!success||last!=total||!bytes||(selection.meeting&&(withMic!=sections||withOther!=sections))) return 4;
    std::cout<<"Passed "<<sections<<" sections, "<<last<<" frames/track, "<<bytes<<" bytes of speech."<<std::endl;
    return 0;
} catch (const std::exception& e) {std::cerr<<e.what()<<std::endl;return 5;}
