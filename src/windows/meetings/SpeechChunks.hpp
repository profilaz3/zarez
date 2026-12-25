#pragma once
#include "SessionAudio.hpp"
#include <cmath>

namespace meetings {
// Live microphone input, scanned exactly once. Keep a little lead-in and
// hangover, and flush the last word even when Stop arrives mid-sentence.
class SpeechChunks {
    static constexpr size_t frame=rate/50,lead=frame*25,gap=frame*40,limit=rate*14;
    size_t cursor=0,begin=0,voiced=0,last=0,used=0;
    double floor=30;
public:
    template<class Deliver>
    void feed(Samples& audio,bool finish,Deliver deliver) {
        auto flush=[&](size_t end) {
            if (voiced>=8 && begin<end) deliver(audio.read(begin,end));
            voiced=0;
            used=end;
        };
        while (cursor+frame<=audio.size()) {
            double energy=0;
            for (size_t i=cursor;i<cursor+frame;++i) energy+=double(audio.at(i))*audio.at(i);
            double rms=std::sqrt(energy/frame);
            double threshold=std::clamp(2.5*floor,55.,450.);
            if (rms>threshold) {
                if (!voiced) begin=std::max(used,cursor>lead?cursor-lead:0);
                ++voiced;
                last=cursor+frame;
            } else floor=.96*floor+.04*rms;
            cursor+=frame;
            if (!voiced) continue;
            if (cursor>=last+gap) flush(last+lead);
            else if (cursor-begin>=limit) flush(cursor);
        }
        if (finish&&voiced) flush(audio.size());
        // Never free the partially filled page that is still being appended.
        audio.releaseThrough(voiced?begin:cursor>lead?cursor-lead:0);
    }
};
} // namespace meetings
