#include "indicator.hpp"
#include <cassert>

int main() {
    using namespace indicator;
    assert(clockText(0)==L"00:00");
    assert(clockText(59999)==L"00:59");
    assert(clockText(120123)==L"02:00");
    assert(clockText(123*60000)==L"123:00");
    assert((Frame{State::Recording,L"",L""}.live()));
    assert((!Frame{State::Preview,L"",L""}.live()));
    assert((!Frame{State::Processing,L"",L""}.live()));
    assert(interval(State::Recording,true)==32 && !interval(State::Recording,false));
    assert(interval(State::Processing,false)>=200 && interval(State::Processing,true)>=32);
    for (auto state:{State::Preview,State::Info,State::Success,State::Warning,State::Cancel}) {
        assert(interval(state,true)==0 && interval(state,false)==0);
    }
    Waveform w;
    short mute[12]={}, full[]={-32768,32767};
    w.push(mute,12,1);
    assert(w.at(51).back()==0);
    w.push(full,2,100);
    assert(w.at(100).back()==0 && w.at(125).back()==.5f && w.at(150).back()==1.f);
    w.push(nullptr,0,150);
    assert(w.at(175).back()==.5f);
    assert(w.at(200)[Waveform::count-2]==1.f);
    for(int i=0;i<Waveform::count;++i) w.push(mute,12);
    assert(w.levels==Waveform::Levels{});
    w.push(full,2,200);
    w.clear();
    assert(w.at(205)==Waveform::Levels{});
    for(unsigned dpi:{96,144,192,384}) for(unsigned size:{0,1,2}) {
        auto a=place(-1200,-200,0,600,panelWidth+2*panelMargin,panelHeight+2*panelMargin,dpi,size,true);
        auto b=place(-1200,-200,0,600,panelWidth+2*panelMargin,panelHeight+2*panelMargin,dpi,size,false);
        assert(a.width<=1200 && a.height<=800 && a.top>=-200 && a.top<=b.top);
        assert(b.width==a.width && a.left==b.left && b.top+b.height<=600);
        assert(a.left>=-1200 && a.left+a.width<=0);
    }
    return 0;
}
