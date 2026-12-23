#pragma once
#include "SessionAudio.hpp"
#include <cmath>
#include <vector>

namespace meetings {
// Split speech at pauses for models that return text without times. Each
// piece keeps its real start, so a transcript row lines up with the call.
struct Piece { size_t from,to; };
inline std::vector<Piece> phrases(const Audio& pcm) {
    constexpr size_t frame=rate*30/1000;
    constexpr size_t gap=20,longest=900,padding=5,shortest=6; // 600 ms, 27 s, 150 ms, 180 ms
    const size_t count=pcm.size()/frame;
    if (!count) return pcm.empty()?std::vector<Piece>{}:std::vector<Piece>{{0,pcm.size()}};
    std::vector<float> level(count);
    for (size_t i=0;i<count;++i) {
        double sum=0;
        for (size_t n=0;n<frame;++n) sum+=double(pcm[i*frame+n])*pcm[i*frame+n];
        level[i]=float(std::sqrt(sum/frame));
    }
    // Follow the room. Quiet frames set the floor, loud ones the scale.
    auto sorted=level;
    std::sort(sorted.begin(),sorted.end());
    const float floor=sorted[count/10],loud=sorted[count*95/100];
    const float threshold=std::max(40.f,std::min(floor*2.5f+20.f,loud*.25f));
    std::vector<Piece> result;
    auto add=[&](size_t from,size_t to) {
        from=from>padding?from-padding:0;
        to=std::min(count,to+padding);
        if (!result.empty()) from=std::max(from,result.back().to/frame);
        result.push_back({from*frame,to==count?pcm.size():to*frame});
    };
    size_t start=0,last=0;
    bool open=false;
    for (size_t i=0;i<=count;++i) {
        const bool voiced=i<count && level[i]>=threshold;
        if (voiced) {
            if (!open) { open=true;start=i; }
            last=i;
        }
        if (!open) continue;
        if (i==count || i-last>=gap) {
            if (last+1-start>=shortest) add(start,last+1);
            open=false;
        } else if (i+1-start>=longest) {
            // No pause for 27 seconds. Cut at the quietest recent frame.
            size_t cut=i;
            for (size_t n=i-longest/4;n<=i;++n) if (level[n]<level[cut]) cut=n;
            if (cut<=start) cut=i;
            result.push_back({std::max(start>padding?(start-padding)*frame:0,result.empty()?0:result.back().to),cut*frame});
            start=cut;
        }
    }
    return result;
}
}
