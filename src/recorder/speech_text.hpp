#pragma once
#include "audio.hpp"
#include <algorithm>
#include <cstdlib>
#include <string>
#include <vector>

namespace speech {
// Pick a quiet 20 ms frame in the final quarter of a window. Leave at
// least half a second for the last call so a tiny tail isn't lost.
inline size_t windowLength(const short* samples,size_t remaining,size_t limit) {
    if (!limit || remaining<=limit) return remaining;
    constexpr size_t frame=rate/50;
    const auto last=std::min(limit,remaining-std::min<size_t>(rate/2,limit/4));
    size_t best=std::string::npos,cut=limit;
    for (size_t end=last;end>limit*3/4 && end>=frame;end-=frame) {
        size_t score=0;
        for (size_t i=end-frame;i<end;++i) score+=std::abs(int(samples[i]));
        if (score<best) { best=score;cut=end-frame/2; }
        if (best==0) break;
    }
    return cut;
}

inline std::string plainText(const char* raw) {
    std::string text=raw?raw:"";
    for (auto& c:text) if (static_cast<unsigned char>(c)<32 || c==127) c=' ';
    const auto begin=text.find_first_not_of(' ');
    if (begin==text.npos) return {};
    return text.substr(begin,text.find_last_not_of(' ')-begin+1);
}

class SpeakerTurns {
    // The diarizer uses arbitrary slot numbers. Number people by their
    // first appearance in a recording and preserve that mapping on return.
    std::vector<int> slots;
    int active=-2;
public:
    std::string text;
    void append(int speaker,const char* raw) {
        auto line=plainText(raw);
        if (line.empty()) return;
        if (active!=speaker) {
            active=speaker;
            if (!text.empty()) text+="\r\n";
            if (speaker==-1) text+="Microphone:";
            else if (speaker==0) text+="Unclear:";
            else {
                const auto pos=std::find(slots.begin(),slots.end(),speaker);
                const auto number=1+std::distance(slots.begin(),pos);
                if (pos==slots.end()) slots.push_back(speaker);
                text+="Speaker "+std::to_string(number)+":";
            }
        }
        if (!text.empty()) text+=' ';
        text+=line;
    }
};
} // namespace speech
