#pragma once
#include <windows.h>
#include <vector>
#include "indicator.hpp"
#include "windows/indicator_mark.hpp"

namespace indicator {
// Premultiplied BGRA for UpdateLayeredWindow. The shadow has real alpha,
// so no colour key, desktop capture, compositor effects or GPU are needed.
struct Pixel { unsigned char b,g,r,a; };
struct Color {
    float r,g,b;
    constexpr Color(int rgb):r((rgb>>16)&255),g((rgb>>8)&255),b(rgb&255){}
    constexpr Color(float r,float g,float b):r(r),g(g),b(b){}
};
inline float unit(float a) { return std::clamp(a,0.f,1.f); }
inline Color mix(Color a,Color b,float u) {
    return {a.r+(b.r-a.r)*u,a.g+(b.g-a.g)*u,a.b+(b.b-a.b)*u};
}
inline void over(Pixel& p,Color c,float alpha) {
    float a=unit(alpha), rest=1-a;
    auto byte=[](float v){return static_cast<unsigned char>(v+.5f);};
    p={byte(p.b*rest+c.b*a),byte(p.g*rest+c.g*a),byte(p.r*rest+c.r*a),byte(p.a*rest+255*a)};
}
class Surface {
    HBITMAP bitmap=nullptr;
    HGDIOBJ old=nullptr;
public:
    HDC dc=nullptr;
    Pixel* data=nullptr;
    int w=0,h=0;
    Surface()=default;
    Surface(const Surface&)=delete;
    Surface& operator=(const Surface&)=delete;
    ~Surface() { reset(); }
    HICON asIcon() const {
        if (!bitmap) return nullptr;
        std::vector<WORD> zeros(((w+15)/16)*h);
        HBITMAP mask=CreateBitmap(w,h,1,1,zeros.data());
        if (!mask) return nullptr;
        SelectObject(dc,old);
        ICONINFO info{TRUE,0,0,mask,bitmap};
        HICON icon=CreateIconIndirect(&info);
        SelectObject(dc,bitmap);
        DeleteObject(mask);
        return icon;
    }
    void reset() {
        if (old) SelectObject(dc,old);
        if (bitmap) DeleteObject(bitmap);
        if (dc) DeleteDC(dc);
        dc=nullptr; data=nullptr; old=bitmap=nullptr; w=h=0;
    }
    bool create(int width,int height) {
        if (width==w && height==h && data) return true;
        reset();
        BITMAPINFO info{};
        auto& b=info.bmiHeader;
        b.biSize=sizeof(b); b.biWidth=width; b.biHeight=-height;
        b.biPlanes=1; b.biBitCount=32; b.biCompression=BI_RGB;
        dc=CreateCompatibleDC(nullptr);
        if (dc) bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,reinterpret_cast<void**>(&data),nullptr,0);
        if (!bitmap || !data || !(old=SelectObject(dc,bitmap))) { reset(); return false; }
        w=width; h=height;
        return true;
    }
};

// Cache a supersampled text mask until the string, font or DPI changes.
// Drawing GDI text directly onto an ARGB bitmap would discard its alpha.
struct Label {
    std::vector<unsigned char> ink;
    wstring text;
    int w=0,h=0,em=0,limit=0;
    bool bold=false;
    void set(const wstring& value,float scale,int maxWidth,int height,int size,int weight) {
        const int zoom=3;
        int pixels=int(std::lround(size*scale*zoom));
        int rows=int(std::lround(height*scale));
        const int available=int(std::lround(maxWidth*scale));
        if (value==text && pixels==em && rows==h && limit==available && (weight>FW_NORMAL)==bold) return;
        *this={};
        limit=available;
        if (value.empty() || available<1 || rows<1) return;
        Surface mask;
        if (!mask.create(available*zoom,rows*zoom)) return;
        HFONT face=CreateFontW(-pixels,0,0,0,weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,
             OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,ANTIALIASED_QUALITY,DEFAULT_PITCH,L"Segoe UI");
        auto old=SelectObject(mask.dc,face);
        SIZE extent{};
        GetTextExtentPoint32W(mask.dc,value.c_str(),int(value.size()),&extent);
        w=std::min(available,int((extent.cx+zoom-1)/zoom)+2);
        h=rows; em=pixels; text=value; bold=weight>FW_NORMAL;
        RECT box{0,0,w*zoom,rows*zoom};
        std::fill_n(mask.data,mask.w*mask.h,Pixel{});
        SetBkMode(mask.dc,TRANSPARENT); SetTextColor(mask.dc,RGB(255,255,255));
        DrawTextW(mask.dc,value.c_str(),int(value.size()),&box,
                  DT_VCENTER|DT_SINGLELINE|DT_NOPREFIX|DT_END_ELLIPSIS);
        SelectObject(mask.dc,old); DeleteObject(face);
        GdiFlush();
        ink.resize(w*h);
        for (int y=0;y<h;++y) for (int x=0;x<w;++x) {
            unsigned sum=0;
            for (int dy=0;dy<zoom;++dy) for (int dx=0;dx<zoom;++dx)
                sum+=mask.data[(y*zoom+dy)*mask.w+x*zoom+dx].r;
            ink[y*w+x]=static_cast<unsigned char>((sum+4)/9);
        }
    }
    void draw(Surface& image,int x,int y,Color color) const {
        if (x<0 || y<0 || x+w>image.w || y+h>image.h) return;
        for (int j=0;j<h;++j) for (int i=0;i<w;++i) {
            auto a=ink[j*w+i];
            if (a) over(image.data[(y+j)*image.w+x+i],color,a/255.f);
        }
    }
};

// Integer colours keep the cached, premultiplied bitmap independent of WPF.
// Radii are in DIP and are clamped to half the height for short notifications.
struct PanelStyle {
    int top,bottom,rimTop,rimBottom;
    int text,subtext,rule;
    int mark,waveStart,waveEnd,info,neutral;
    float radius;
    bool dark;
};
constexpr PanelStyle panelStyle(Theme id) {
    switch(id) {
    case Theme::Dark:
        return {0x2b2a29,0x1e1e1d,0x575451,0x343331, 0xfaf8f4,0xb9b7b0,0x504e4b,
                0xff7045,0xffab84,0xff6b41,0xff936e,0xe5e1dc,30,true};
    case Theme::Frost:
        return {0xffffff,0xf3f7fe,0xd9e7f8,0xb5cbe9, 0x0b1931,0x435575,0xcddbed,
                0x092f64,0x619ff1,0x145ecb,0x1157bc,0x344764,20,false};
    case Theme::Contrast:
        return {0xffffff,0xffffff,0xc3c6c9,0xb1b4b7, 0x17181a,0x515457,0xc9ccd0,
                0xf24b20,0x525458,0x18191b,0xb8320f,0x343538,10,false};
    case Theme::Graphite:
        return {0x2a2d30,0x15181b,0x525a61,0x353c42, 0xf5f6f8,0xb7bec5,0x41474e,
                0x9ce6c8,0xc2f4dc,0x79d4ad,0xabefd1,0xd0d6de,30,true};
    default:
        return {0xffffff,0xfcfbf8,0xf3f1ed,0xdad7cf, 0x1c1c1b,0x65635e,0xe0ddd8,
                0xf54b22,0xff895a,0xe9390f,0xcc3a11,0x454441,30,false};
    }
}

// Coordinates are device-independent pixels within the pill. Only the
// small animated shapes are rasterized again on each microphone tick.
class Canvas {
    float margin=panelMargin;
    float scale=1;
    Surface image;
    Label title,caption,timer;
    std::vector<Pixel> base;
    State previous=State::Info;
    bool motion=true;
    Theme theme=Theme::Light;
    PanelStyle style=panelStyle(theme);
    uint64_t entered=0, lastSecond=~uint64_t{0};
    Waveform::Levels lastLevels{};
    Placement lastPlacement{};
    bool painted=false,forceNext=true,finishingIntro=false;
    int px(float x) const { return int(std::lround((x+margin)*scale)); }
    float coverage(float distance) const { return unit(.5f-distance*scale); }
    template<class F>
    void paint(float x0,float y0,float x1,float y1,F f) {
        int l=std::max(0,px(x0)-1), r=std::min(image.w,px(x1)+1);
        int t=std::max(0,px(y0)-1), b=std::min(image.h,px(y1)+1);
        for (int y=t;y<b;++y) {
            float yy=(y+.5f)/scale-margin;
            for (int x=l;x<r;++x) f(image.data[y*image.w+x],(x+.5f)/scale-margin,yy);
        }
    }
    static float length(float dx,float dy) { return std::sqrt(dx*dx+dy*dy); }
    void line(float x0,float y0,float x1,float y1,float radius,Color color,float alpha=1) {
        float dx=x1-x0,dy=y1-y0,d=dx*dx+dy*dy;
        paint(std::min(x0,x1)-radius,std::min(y0,y1)-radius,
              std::max(x0,x1)+radius,std::max(y0,y1)+radius,[&](Pixel& p,float x,float y){
            x-=x0; y-=y0;
            auto t=d>0 ? unit((x*dx+y*dy)/d) : 0;
            over(p,color,alpha*coverage(length(x-t*dx,y-t*dy)-radius));
        });
    }
    void dot(float x,float y,float r,Color c,float a=1) { line(x,y,x,y,r,c,a); }
    Color accent(State state) const {
        switch (state) {
        case State::Recording: case State::Preview: return style.mark;
        case State::Reconnecting: case State::Warning: return style.dark?0xffb657:0xa7560d;
        case State::Success: return style.dark?0x71d5a2:0x19764e;
        case State::Cancel: return style.subtext;
        case State::Info: return style.info;
        default: return style.neutral;
        }
    }
    static constexpr float anchor=33.f,mid=panelHeight*.5f;
    // Rasterize the comma once, at device DPI, then keep it in the static
    // background. The two separate strokes below can follow the microphone
    // without redrawing the outline or reloading a Windows icon every tick.
    template<size_t N>
    void comma(const ControlPoint (&path)[N],float cx,float cy,float factor,Color color) {
        constexpr int zoom=4;
        int x0=std::max(0,px(cx-11*factor)-1), y0=std::max(0,px(cy-26*factor)-1);
        int x1=std::min(image.w,px(cx+26*factor)+1), y1=std::min(image.h,px(cy+26*factor)+1);
        Surface mask;
        if (x1<=x0 || y1<=y0 || !mask.create((x1-x0)*zoom,(y1-y0)*zoom)) return;
        std::fill_n(mask.data,mask.w*mask.h,Pixel{});
        POINT points[N];
        for (size_t i=0;i<N;++i) {
            points[i].x=std::lround(((cx+margin+(path[i].x-32)*factor)*scale-x0)*zoom);
            points[i].y=std::lround(((cy+margin+(path[i].y-32)*factor)*scale-y0)*zoom);
        }
        auto brush=SelectObject(mask.dc,GetStockObject(WHITE_BRUSH));
        if (BeginPath(mask.dc) && PolyBezier(mask.dc,points,N) && EndPath(mask.dc)) FillPath(mask.dc);
        GdiFlush();
        SelectObject(mask.dc,brush);
        for (int y=y0;y<y1;++y) for (int x=x0;x<x1;++x) {
            unsigned sum=0;
            auto src=mask.data+((y-y0)*mask.w+(x-x0))*zoom;
            for (int j=0;j<zoom;++j) for (int i=0;i<zoom;++i) sum+=src[j*mask.w+i].r;
            if(sum) over(image.data[y*image.w+x],color,sum/(255.f*zoom*zoom));
        }
    }
    void strokes(float cx,float cy,float factor,Color color,float one,float two,bool tray=false) {
        auto bar=[&](float offset,float extent) {
            auto x=cx+offset*factor,y=cy-6.5f*factor;
            line(x,y-extent*factor,x,y+extent*factor,(tray?4.f:3.5f)*factor,color);
        };
        bar(tray?-20.f:-18.5f,(tray?2.6f:3.5f)+4.4f*one);
        bar(-8.f,9.5f+5.6f*two);
    }
    void background(int width,int height,State state) {
        float r=std::min(style.radius,height*.5f);
        auto hue=accent(state);
        paint(-margin,-margin,width+margin,height+margin,[&](Pixel& p,float x,float y){
            p={};
            float u=x-std::clamp(x,r,width-r);
            auto edge=[&](float py){return length(u,py-std::clamp(py,r,height-r))-r;};
            float sd=edge(y), shade=std::max(0.f,edge(y-4.5f));
            if(shade<19)over(p,0x181611,(style.dark?.30f:.16f)*std::exp(-shade*shade/98));
            if(sd>1.f/scale)return;
            float vertical=unit(y/height);
            auto body=mix(style.top,style.bottom,vertical);
            auto rim=mix(style.rimTop,style.rimBottom,vertical);
            over(p,mix(rim,body,coverage(sd+.95f)),coverage(sd));
        });
        if (state==State::Recording || state==State::Preview || state==State::Processing)
            comma(markOutline,anchor,mid,.67f,hue);
        base.assign(image.data,image.data+image.w*image.h);
        previous=state;
    }
    void icon(State state,float center,const Waveform::Levels& levels,uint64_t now) {
        auto hue=accent(state);
        if (state==State::Recording || state==State::Preview || state==State::Processing) {
            bool reacting=motion && state==State::Recording;
            float a=reacting?levels[Waveform::count-3]:0, b=reacting?levels.back():0;
            if(motion && state==State::Processing) {
                float turn=float(now%1250)/1250.f;
                a=.8f*std::sin(turn*6.2831853f);
                b=.7f*std::sin(turn*6.2831853f-1.8f);
            }
            strokes(anchor,mid,.67f,hue,a,b);
        } else if (state==State::Reconnecting) {
            float t=motion?float(now%1650)/1650.f:0.f;
            float attenuation=.72f+.28f*std::cos(6.2831853f*t);
            line(anchor-11,mid+9,anchor,mid-11,1.5f,hue,attenuation);
            line(anchor+11,mid+9,anchor,mid-11,1.5f,hue,attenuation);
            line(anchor-11,mid+9,anchor+11,mid+9,1.5f,hue,attenuation);
            line(anchor,mid-3,anchor,mid+1,1.4f,hue);
            dot(anchor,mid+5,1.35f,hue);
        } else {
            float x=center+1,y=center;
            dot(x,y,15,hue,.15f);
            if (state==State::Success) {
                line(x-6,y,x-1.7f,y+4.3f,1.35f,hue);
                line(x-1.7f,y+4.3f,x+6.3f,y-4.2f,1.35f,hue);
            } else if (state==State::Cancel) {
                line(x-4.5f,y-4.5f,x+4.5f,y+4.5f,1.2f,hue);
                line(x-4.5f,y+4.5f,x+4.5f,y-4.5f,1.2f,hue);
            } else {
                int dir=state==State::Info ? -1 : 1;
                line(x,y-dir*6,x,y+dir*1.5f,1.35f,hue);
                dot(x,y+dir*6,1.58f,hue);
            }
        }
    }
    void wave(const Waveform::Levels& levels,float textRight) {
        // Older samples fade toward the caption. Preserve the newest data
        // next to the clock even when a long device name takes more room.
        constexpr float start=172.f,step=4.25f;
        int first=std::max(0,int(std::ceil((textRight+12-start)/step)));
        if(Waveform::count-first<5)return;
        for(int i=first;i<Waveform::count;++i) {
            float x=start+i*step;
            float s=float(i-first)/(Waveform::count-1-first);
            float strength=levels[i];
            float h=14.6f*strength;
            auto color=mix(style.waveStart,style.waveEnd,s);
            line(x,mid-h,x,mid+h,theme==Theme::Contrast?.99f:1.28f,color,(.4f+.6f*unit(s*3))*(.58f+.42f*unit(strength*6)));
        }
    }
    void working(float textRight,uint64_t now) {
        if(!motion)return;
        float left=std::max(textRight+21,182.f);
        if (left>241)return;
        float step=(272-left)/14;
        float pulse=(now%1450)/1450.f*1.58f-.29f;
        for(int i=0;i<15;i++) {
            float t=i/14.f;
            float u=unit(1.f-std::abs(t-pulse)*3.7f);
            u=u*u*(3-2*u);
            dot(left+step*i,mid,1.05f+.65f*u,accent(State::Processing),.16f+.60f*u);
        }
    }
public:
    static HICON recordingIcon() {
        Canvas badge;
        badge.margin=0;
        badge.scale=1;
        if (!badge.image.create(32,32))return nullptr;
        std::fill_n(badge.image.data,32*32,Pixel{});
        badge.comma(trayOutline,16,16,.61f,0xf54b22);
        badge.strokes(16,16,.61f,0xf54b22,0,0,true);
        return badge.image.asIcon();
    }
    void setMotion(bool value) { if(motion!=value){motion=value;forceNext=true;} }
    void readMotion() {
        BOOL animate=TRUE;
        setMotion(!SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION,0,&animate,0)||animate);
    }
    bool motionEnabled() const { return motion; }
    void reset() {
        image.reset();
        painted=false; entered=0;
        title={}; caption={}; timer={};
        std::vector<Pixel>().swap(base);
    }
    bool setTheme(Theme value) {
        if (theme==value)return false;
        theme=value;
        style=panelStyle(theme);
        base.clear();
        return true;
    }
    bool previewing() const {return previous==State::Preview && image.data!=nullptr;}
    const Surface& bitmap() const { return image; }
    bool changed() const {return painted;}
    Placement draw(const Frame& f,const Waveform& input,uint64_t now,
                   unsigned size,bool top,RECT r,unsigned dpi) {
        if (!f.hasClock()) title.set(f.title,1.f,530,36,16,FW_NORMAL);
        const int width=f.hasClock()?panelWidth:std::clamp(title.w+82,188,612);
        const int height=f.hasClock()?panelHeight:54;
        auto layout=place(r.left,r.top,r.right,r.bottom,width+2*panelMargin,height+2*panelMargin,dpi,size,top);
        if (layout.width<=0 || layout.height<=0) return {};
        bool rebuild=image.w!=layout.width||image.h!=layout.height||scale!=layout.scale||
            f.state!=previous||base.empty();
        auto levels=motion?input.at(now):input.levels;
        bool timed=motion&&(f.state==State::Processing||f.state==State::Reconnecting);
        if(!rebuild && !timed && f.hasClock() && title.text==f.title && caption.text==f.caption &&
            lastSecond==f.elapsed/1000 && lastLevels==levels && lastPlacement.left==layout.left &&
            lastPlacement.top==layout.top && !forceNext) {
            painted=false;
            return layout;
        }
        painted=true;
        forceNext=false;
        lastLevels=levels;lastPlacement=layout;lastSecond=f.elapsed/1000;
        if (rebuild) {
            scale=layout.scale;
            if (!image.create(layout.width,layout.height)) return {};
            background(width,height,f.state);
        } else std::copy(base.begin(),base.end(),image.data);
        icon(f.state,height*.5f,levels,now);
        if (f.hasClock()) {
            title.set(f.title,scale,214,22,16,FW_SEMIBOLD);
            caption.set(f.caption,scale,214,19,12,FW_NORMAL);
            timer.set(clockText(f.elapsed),scale,68,36,17,FW_SEMIBOLD);
            float textEnd=60+std::max(caption.w,title.w)/scale;
            if (f.state==State::Recording || f.state==State::Preview)wave(levels,textEnd);
            else if(f.state==State::Processing)working(textEnd,now);
            line(289,19,289,41,.5f,style.rule);
            title.draw(image,px(60),px(9),style.text);
            caption.draw(image,px(60),px(31),style.subtext);
            timer.draw(image,px(327)-timer.w/2,px(12),style.text);
        } else {
            title.set(f.title,scale,width-75,36,16,FW_NORMAL);
            title.draw(image,px(56),px(9),style.text);
        }
        return layout;
    }
    bool render(const Frame& f,const Waveform& input,uint64_t now,
                HWND window,unsigned size,bool top,HMONITOR monitor,unsigned dpi) {
        MONITORINFO screen{sizeof(MONITORINFO),{},{},0};
        if (!GetMonitorInfoW(monitor,&screen)) return false;
        auto layout=draw(f,input,now,size,top,screen.rcWork,dpi);
        if (!layout.width) return false;
        bool opening=!IsWindowVisible(window);
        if(opening)entered=now;
        bool intro=motion && (f.live()||f.state==State::Processing) && now-entered<=145;
        if(!painted && !opening && !intro && !finishingIntro)return true;
        finishingIntro=intro;
        SIZE dimensions{layout.width,layout.height};
        POINT xy{layout.left,layout.top},origin{};
        BLENDFUNCTION blend{AC_SRC_OVER,0,255,AC_SRC_ALPHA};
        if(intro) {
            float u=unit(1.f-float(now-entered)/145.f);
            xy.y+=int(std::lround((top?-4:4)*layout.scale*u*u));
            blend.SourceConstantAlpha=static_cast<BYTE>(255-40*u*u);
        }
        bool ok=UpdateLayeredWindow(window,nullptr,&xy,&dimensions,image.dc,&origin,0,&blend,ULW_ALPHA)!=FALSE;
        if (ok && opening)
            SetWindowPos(window,HWND_TOPMOST,0,0,0,0,SWP_NOMOVE|SWP_NOSIZE|SWP_SHOWWINDOW|SWP_NOACTIVATE);
        return ok;
    }
};
} // namespace indicator
