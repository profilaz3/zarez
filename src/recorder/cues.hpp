#pragma once
#include <windows.h>
#include <mmsystem.h>
#include <array>
#include <cmath>
#include <cstdint>
#include <cstring>

namespace cues {
// Short, softly tapered notes. PlaySound's async memory buffer must live
// until playback ends. One immutable buffer per cue also avoids file I/O.
enum class Tone { Start, Finish, Unavailable };
struct Chime {
    static constexpr unsigned rate=24000, note=2040, gap=480, length=2*note+gap;
    std::array<unsigned char,44+length*2> bytes{};
    Chime(double first,double second) {
        auto word=[&](unsigned at,uint32_t x,int n=4){
            for(int i=0;i<n;++i) bytes[at+i]=static_cast<unsigned char>(x>>(8*i));
        };
        std::memcpy(bytes.data(),"RIFF",4);
        word(4,bytes.size()-8);
        std::memcpy(bytes.data()+8,"WAVEfmt ",8);
        word(16,16); word(20,1,2); word(22,1,2); word(24,rate);
        word(28,rate*2); word(32,2,2); word(34,16,2);
        std::memcpy(bytes.data()+36,"data",4);
        word(40,length*2);
        auto write=[&](unsigned start,double hz) {
            for(unsigned i=0;i<note;++i) {
                const double phase=3.141592653589793*i;
                const double env=std::sin(phase/note);
                auto sample=int(5800*env*env*std::sin(2*phase*hz/rate));
                word(44+2*(i+start),uint16_t(sample),2);
            }
        };
        write(0,first); write(note+gap,second);
    }
};
inline void play(Tone tone) {
    static const Chime start(622,932),finish(932,622),unavailable(330,277);
    const auto& sound=tone==Tone::Start?start:tone==Tone::Finish?finish:unavailable;
    PlaySoundW(reinterpret_cast<LPCWSTR>(sound.bytes.data()),nullptr,SND_MEMORY|SND_ASYNC|SND_NODEFAULT);
}
} // namespace cues
