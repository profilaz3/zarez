// Draw into the actual layered-window DIB without a window, microphone or model.
#define NOMINMAX
#include "../../indicator_window.hpp"
#include <cassert>
#include <fstream>
#include <iostream>
#include <chrono>
#include <cstring>
#include <iomanip>
#include <sstream>

using namespace indicator;

// Optional RGBA captures for the visual review. The Windows bitmap is
// premultiplied, so undo the multiplication exactly once on export.
static void save(const Surface& s,const std::string& name) {
    std::ofstream file(name+".tga",std::ios::binary);
    unsigned char header[18]={0,0,2};
    header[12]=s.w&255;header[13]=s.w>>8;
    header[14]=s.h&255;header[15]=s.h>>8;
    header[16]=32;header[17]=0x28;
    file.write(reinterpret_cast<char*>(header),sizeof header);
    for (int i=0;i<s.w*s.h;++i) {
        auto p=s.data[i];
        if (p.a) {
            auto channel=[&](int c){return static_cast<unsigned char>(std::min(255,(255*c+p.a/2)/p.a));};
            p.r=channel(p.r);p.g=channel(p.g);p.b=channel(p.b);
        }
        file.write(reinterpret_cast<const char*>(&p),sizeof p);
    }
    assert(file.good());
}

int main(int argc,char** argv) {
    bool exportArt=argc==2 && std::string(argv[1])=="--screens";
    Canvas canvas;
    Waveform sound;
    sound.levels={.02f,.21f,.5f,.72f,.45f,.26f,.13f,.04f,.19f,.4f,.34f,.81f,
        1.f,.67f,.29f,.66f,.44f,.27f,.16f,.03f,.56f,.85f,.42f,.23f,.09f};
    RECT work{-1024,0,0,768};
    const std::pair<std::string,Frame> frames[]={
        {"recording",{State::Recording,L"Recording",L"Tap left Alt to stop",26000}},
        {"remote",{State::Recording,L"Recording",L"Press again to stop",368000}},
        {"long",{State::Recording,L"Recording",L"Headset microphone \u00b7 Bluetooth hands-free device",7380000}},
        {"preview",{State::Preview,L"Preview",L"Microphone off",0}},
        {"waiting",{State::Reconnecting,L"Reconnecting",L"Microphone unavailable",41000}},
        {"transcribing",{State::Processing,L"Transcribing",L"Microphone off",26000}},
        {"polishing",{State::Processing,L"Polishing",L"Esc to skip",2000}},
        {"done",{State::Success,L"Copied to clipboard",L""}},
        {"cancel",{State::Cancel,L"Discarded",L""}},
        {"info",{State::Info,L"Paused",L""}},
        {"warning",{State::Warning,L"Check microphone access",L""}}
    };
    int checked=0;
    static_assert(resolveTheme(0,true)==Theme::Light && resolveTheme(0,false)==Theme::Dark);
    static_assert(resolveTheme(6,true)==Theme::Light && resolveTheme(999,false)==Theme::Dark);
    static_assert(resolveTheme(1,false)==Theme::Light && resolveTheme(2,true)==Theme::Dark);
    const std::string suffix[]={"","-light","-dark","-frost","-contrast","-graphite"};
    static_assert(std::size(suffix)==maxAppearance+1);
    for(unsigned id=1;id<=maxAppearance;++id) {
        const Theme theme=resolveTheme(id,true);
        canvas.setTheme(theme);
        const auto style=panelStyle(theme);
        for (auto& scene:frames) {
            for (unsigned dpi:{96,144,192,384}) for (unsigned size:{0,1,2}) {
                const auto& frame=scene.second;
                auto view=canvas.draw(frame,sound,600,size,false,work,dpi);
                const Surface& s=canvas.bitmap();
                assert(view.left>=work.left && view.left+view.width<=work.right);
                assert(view.top>=work.top && view.top+view.height<=work.bottom);
                assert(s.w>0 && s.h>0 && s.w==view.width && s.h==view.height);
                assert(s.data[0].a==0 && s.data[(s.h/2)*s.w+s.w/2].a==255);
                if (frame.hasClock() && dpi==96 && size==1) {
                    assert(s.w==panelWidth+panelMargin*2 && s.h==panelHeight+panelMargin*2);
                    if (frame.state==State::Recording) {
                        // The three-part silhouette must retain clear gaps on every surface.
                        auto sample=[&](int x,int y){return s.data[(y+panelMargin)*s.w+x+panelMargin];};
                        auto mark=[&](Pixel p){
                            Color ink(style.mark);
                            return std::abs(p.r-ink.r)<15 && std::abs(p.g-ink.g)<15 && std::abs(p.b-ink.b)<15;
                        };
                        assert(mark(sample(20,26)) && mark(sample(27,26)) && mark(sample(39,26)));
                        assert(!mark(sample(24,26)) && !mark(sample(31,26)) && !mark(sample(21,15)));
                        assert(style.dark?sample(21,15).g<60:sample(21,15).g>238);
                        assert(theme==Theme::Contrast?sample(5,5).a==255:sample(5,5).a<230);
                    }
                }
                if (exportArt && size==1 && dpi==192)
                    save(s,scene.first+suffix[id]);
                ++checked;
            }
        }
    }
    // Static frames must not touch the bitmap. Motion preferences change
    // immediately, and clocks and real microphone levels remain live.
    auto recording=frames[0].second;
    auto measure=[&](Frame f,const Waveform& audio,uint64_t tick){canvas.draw(f,audio,tick,1,false,work,96);};
    Waveform quiet;
    // Changing palettes on an otherwise identical frame must rebuild the
    // bitmap even when both themes are light. Re-selecting it does no work.
    for(auto id:{Theme::Light,Theme::Frost,Theme::Contrast,Theme::Graphite,Theme::Dark}) {
        bool changed=canvas.setTheme(id);
        assert(changed);
        measure(recording,quiet,600);
        assert(canvas.changed());
        changed=canvas.setTheme(id);
        assert(!changed);
        measure(recording,quiet,600);
        assert(!canvas.changed());
    }
    canvas.setTheme(Theme::Light);
    measure(recording,quiet,600);
    assert(canvas.changed());
    for(unsigned i=1;i<=30;++i) {
        measure(recording,quiet,600+32*i);
        assert(!canvas.changed());
    }
    recording.elapsed+=1000;
    measure(recording,quiet,1600);assert(canvas.changed());
    measure(recording,sound,1650);assert(canvas.changed());
    canvas.setMotion(false);
    auto processing=frames[5].second;
    measure(processing,quiet,1700);
    auto copy=canvas.bitmap().data;
    size_t count=canvas.bitmap().w*canvas.bitmap().h;
    std::vector<Pixel> still(copy,copy+count);
    measure(processing,quiet,2300);
    assert(!canvas.changed() && !std::memcmp(still.data(),copy,count*sizeof(Pixel)));
    canvas.setMotion(true);
    measure(processing,quiet,2500);
    assert(canvas.changed() && std::memcmp(still.data(),copy,count*sizeof(Pixel)));
    // Optional motion proof for the offline gallery. Feed the same peak
    // detector and software renderer as the app with 16 kHz mono PCM.
    if(argc==3 && std::string(argv[1])=="--motion") {
        constexpr int captureMs=50,videoMs=40,stopMs=3200,writingMs=4240,finishMs=5400;
        RECT area{0,0,1920,1080};
        // Preserve the two original filenames for the earlier design gallery.
        const char* prefix[]={"","day-","night-","frost-","contrast-","graphite-"};
        static_assert(std::size(prefix)==maxAppearance+1);
        for(unsigned id=1;id<=maxAppearance;++id) {
            std::ifstream input(argv[2],std::ios::binary);
            if(!input)return 2;
            Waveform audio;
            Canvas motion;
            motion.setTheme(resolveTheme(id,true));
            motion.setMotion(true);
            int next=captureMs;
            for(int t=0;t<finishMs;t+=videoMs) {
                while(next<=t && next<stopMs) {
                    std::array<short,16*captureMs> samples{};
                    if(!input.read(reinterpret_cast<char*>(samples.data()),sizeof samples))return 3;
                    audio.push(samples.data(),samples.size(),next);
                    next+=captureMs;
                }
                auto frame=frames[t<stopMs?0:t<writingMs?5:6].second;
                frame.elapsed=std::min(t,stopMs);
                motion.draw(frame,audio,t,1,false,area,192);
                std::ostringstream filename;
                filename<<prefix[id]<<std::setfill('0')<<std::setw(3)<<t/videoMs;
                save(motion.bitmap(),filename.str());
            }
        }
    }
    if(argc==2 && std::string(argv[1])=="--bench") {
        for(unsigned id=1;id<=maxAppearance;++id)for(unsigned dpi:{96,192,288}) {
            canvas.setTheme(resolveTheme(id,true));
            for(auto scene:{State::Recording,State::Processing}) {
                auto f=scene==State::Recording?recording:processing;
                RECT screen{0,0,2560,1440};
                canvas.draw(f,sound,0,1,false,screen,dpi);
                const int frames=500;
                auto start=std::chrono::steady_clock::now();
                for(int i=0;i<frames;++i) {
                    std::rotate(sound.levels.begin(),sound.levels.begin()+1,sound.levels.end());
                    f.elapsed+=interval(scene,true);
                    canvas.draw(f,sound,f.elapsed,1,false,screen,dpi);
                }
                auto ms=std::chrono::duration<double,std::milli>(std::chrono::steady_clock::now()-start).count();
                std::cout<<suffix[id].substr(1)<<" "<<(scene==State::Recording?"record":"process")<<" "<<dpi<<"dpi "
                    <<ms/frames<<" ms per draw ("<<frames<<" frames)\n";
            }
        }
    }
    auto tray=Canvas::recordingIcon();
    assert(tray);
    DestroyIcon(tray);
    canvas.reset();
    assert(canvas.bitmap().data==nullptr);
    std::cout<<checked<<" indicator renders passed\n";
}

