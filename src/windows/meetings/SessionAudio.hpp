#pragma once
#include "../../recorder/audio.hpp"
#include <algorithm>
#include <cstdint>
#include <limits>
#include <stdexcept>
#include <utility>

namespace meetings {
constexpr unsigned previewSeconds=15*60;
constexpr unsigned sessionSeconds=2*60*60;
constexpr size_t sampleLimit=size_t(sessionSeconds)*rate;
constexpr uint64_t ticksPerSecond=10000000; // WASAPI timestamp units
inline size_t asSamples(uint64_t ticks) {
    return size_t(std::min<uint64_t>(ticks,sessionSeconds*ticksPerSecond)*rate/ticksPerSecond);
}
inline size_t millis(size_t samples) { return samples/(rate/1000); }

// The wall clock never advances the audio timeline while the devices are
// closed. Timestamp each resumed stream relative to its new start.
class Clock {
    uint64_t started,prior=0;
    bool stopped=false;
public:
    explicit Clock(uint64_t now):started(now) {}
    uint64_t origin() const { return started; }
    uint64_t offset() const { return prior; }
    bool paused() const { return stopped; }
    uint64_t elapsed(uint64_t now) const {
        return prior+(stopped||now<=started?0:now-started);
    }
    void pause(uint64_t now) {
        prior=elapsed(now);
        stopped=true;
    }
    void resume(uint64_t now) {
        if (!stopped) return;
        started=now;
        stopped=false;
    }
};

// Two hours at 16 kHz is 220 MiB per track. Grow in two-second blocks
// instead of doubling a single vector and copying a whole call at once.
// Drop each block once its text is delivered.
class Samples {
    static constexpr size_t block=2*rate;
    std::vector<Audio> pages;
    size_t used=0,first=0;
public:
    size_t size() const { return used; }
    bool empty() const { return !used; }
    void append(const short* src,size_t count) {
        count=std::min(count,sampleLimit-used);
        while (count) {
            if (used%block==0) {
                Audio page;
                page.reserve(block);
                pages.emplace_back(std::move(page));
            }
            auto take=std::min(block-used%block,count);
            if (src) {
                pages.back().insert(pages.back().end(),src,src+take);
                src+=take;
            } else pages.back().insert(pages.back().end(),take,0);
            count-=take;
            used+=take;
        }
    }
    void silenceTo(size_t until) {
        if (until>used) append(nullptr,until-used);
    }
    short at(size_t i) const {
        return i>=used||i/block<first?0:pages[i/block][i%block];
    }
    Audio read(size_t begin,size_t end) const {
        end=std::min(used,end);
        if (end<=begin) return {};
        if (begin/block<first) throw std::logic_error("This audio section was already processed.");
        Audio result;
        result.reserve(end-begin);
        while (begin<end) {
            const auto& page=pages[begin/block];
            auto pos=begin%block,take=std::min(end-begin,block-pos);
            result.insert(result.end(),page.begin()+pos,page.begin()+pos+take);
            begin+=take;
        }
        return result;
    }
    void releaseThrough(size_t end) {
        size_t last=end>=used?pages.size():end/block;
        while (first<last) Audio().swap(pages[first++]);
    }
};

inline bool audible(const Audio& audio) {
    return std::any_of(audio.begin(),audio.end(),[](short s){return s>30 || s< -30;});
}

// Choose one cut for BOTH devices. Their samples have the same origin.
// Prefer the lowest combined 80 ms of energy near the boundary. Never
// duplicate context or leave an unreasonably short tail to decode.
inline size_t sectionEnd(const Samples& output,const Samples& local,size_t begin,
                         size_t end,bool meeting) {
    const size_t target=size_t(meeting?previewSeconds:3*60)*rate;
    if (end<=begin || end-begin<=target) return end;
    constexpr size_t window=rate*80/1000;
    // Leave space for a real last utterance. When there is a quiet gap
    // exactly on the nominal boundary, do not lose 40 ms on every cut.
    constexpr size_t minimumTail=30*rate,searchRange=12*rate;
    const auto last=std::min(begin+target,end-minimumTail);
    size_t cut=last;
    uint64_t best=std::numeric_limits<uint64_t>::max();
    for (size_t center=last;center>last-searchRange;center-=window/2) {
        uint64_t energy=0;
        for (size_t i=center-window/2;i<center+window/2;++i) {
            int a=output.at(i),b=local.at(i);
            energy+=uint64_t(a*a)+uint64_t(b*b);
            if (energy>=best) break;
        }
        if (energy<best) {best=energy;cut=center;}
        if (!best) break;
    }
    return cut;
}
} // namespace meetings
