#pragma once
#include <algorithm>
#include <array>
#include <cmath>
#include <cstdint>
#include <string>

namespace indicator {
using std::wstring;
constexpr int panelWidth=370, panelHeight=60, panelMargin=20;
// Shared with the desktop Appearance setting. Zero is reserved for Windows.
enum class Theme : unsigned { Light=1, Dark=2, Frost=3, Contrast=4, Graphite=5 };
constexpr unsigned maxAppearance=static_cast<unsigned>(Theme::Graphite);
constexpr Theme resolveTheme(unsigned value,bool windowsLight) {
    return value && value<=maxAppearance ? static_cast<Theme>(value) : windowsLight?Theme::Light:Theme::Dark;
}
enum class State { Recording, Reconnecting, Processing, Preview, Info, Success, Warning, Cancel };
struct Frame {
    State state;
    wstring title,caption;
    uint64_t elapsed=0;
    bool live() const { return state==State::Recording || state==State::Reconnecting; }
    bool hasClock() const { return live() || state==State::Processing || state==State::Preview; }
};
// Preview and notifications never need an animation timer. With reduced
// motion, the live capture tick already supplies the levels and the clock.
inline unsigned interval(State state,bool motion) {
    switch(state) {
    case State::Recording:return motion?32:0;
    case State::Reconnecting:return motion?50:0;
    case State::Processing:return motion?40:250;
    default:return 0;
    }
}
inline wstring clockText(uint64_t elapsedMs) {
    auto two=[](uint64_t value){ return (value<10?L"0":L"")+std::to_wstring(value); };
    auto s=elapsedMs/1000;
    return two(s/60)+L":"+two(s%60);
}
inline double sizeFactor(unsigned size) {
    return size==0 ? .82 : size==2 ? 1.28 : 1.;
}

// One column for each capture tick. Use only the new PCM frames from the
// microphone, before Continuous mode hands them to the streaming decoder.
class Waveform {
public:
    static constexpr int count=25;
    using Levels=std::array<float,count>;
    Levels levels{}, prior{};
    uint64_t updated=0;
    void clear() { levels.fill(0.f); prior=levels; updated=0; }
    Levels at(uint64_t now) const {
        if (!updated || now>=updated+50) return levels;
        float u=now<=updated ? 0.f : float(now-updated)/50.f;
        u=u*u*(3.f-2.f*u);
        Levels out{};
        for(int i=0;i<count;++i) out[i]=prior[i]+u*(levels[i]-prior[i]);
        return out;
    }
    void push(const short* data,size_t countSamples,uint64_t now=0) {
        prior=at(now);
        updated=now;
        float v=0;
        if (countSamples) {
            double sum=0;
            for (size_t i=0;i<countSamples;++i) {
                double sample=data[i]/32768.;
                sum+=sample*sample;
            }
            // Map speech to a logarithmic display. Absolute silence has no
            // moving bars, even when the recording indicator is pulsing.
            auto db=10*std::log10(std::max(1.e-10,sum/countSamples));
            v=float(std::clamp((db+55.)/43.,0.,1.));
            v*=v;
        }
        std::move(levels.begin()+1,levels.end(),levels.begin());
        levels.back()=v;
    }
};

struct Placement { int left,top,width,height; float scale; };
inline Placement place(int left,int top,int right,int bottom,int width,int height,
                       unsigned dpi,unsigned size,bool atTop) {
    const float scale=std::min({float(dpi/96.*sizeFactor(size)),
        float(right-left)/width,float(bottom-top)/height});
    const int w=int(std::lround(width*scale)), h=int(std::lround(height*scale));
    const int gap=std::min(int(std::lround(13*scale)),std::max(0,bottom-top-h));
    return {left+(right-left-w)/2,atTop?top+gap:bottom-gap-h,w,h,scale};
}
} // namespace indicator
