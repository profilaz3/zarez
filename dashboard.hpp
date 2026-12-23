#pragma once
#include "metrics.hpp"
#include <windows.h>
#include <string>

namespace dashboard {
using std::wstring;
using std::to_wstring;
inline HWND window;
inline Log stats;
inline unsigned page=0;
inline bool saved=true;
inline wstring device=L"Model asleep";
inline double scale=1;
inline int px(int v){return int(v*scale+0.5);}
inline void refresh() { if(window) InvalidateRect(window,nullptr,FALSE); }
inline wstring number(double value,int digits=0) {
    wchar_t out[64]; swprintf(out,64,L"%.*f",digits,value); return out;
}
inline wstring ms(unsigned v) { return v<1000?to_wstring(v)+L" ms":number(v/1000.,2)+L" s"; }
inline void paint(HWND hwnd) {
    PAINTSTRUCT ps;
    auto screen=BeginPaint(hwnd,&ps);
    RECT rc; GetClientRect(hwnd,&rc);
    auto dc=CreateCompatibleDC(screen);
    auto bmp=CreateCompatibleBitmap(screen,rc.right,rc.bottom);
    auto prev=SelectObject(dc,bmp);
    SetBkMode(dc,TRANSPARENT);
    const COLORREF bg=RGB(16,22,33),card=RGB(29,39,55),ink=RGB(242,247,252),
        muted=RGB(166,184,205),mint=RGB(97,229,192),blue=RGB(137,191,255);
    auto box=[&](int x,int y,int w,int h,COLORREF color){
        RECT r{px(x),px(y),px(x+w),px(y+h)};
        auto brush=CreateSolidBrush(color);
        FillRect(dc,&r,brush);
        DeleteObject(brush);
    };
    auto text=[&](int x,int y,int w,int size,COLORREF color,const wstring& s,int weight=400){
        auto ft=CreateFontW(-px(size),0,0,0,weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,0,0,
            CLEARTYPE_QUALITY,DEFAULT_PITCH,L"Segoe UI");
        auto old=SelectObject(dc,ft);
        SetTextColor(dc,color);
        RECT r{px(x),px(y),px(x+w),px(y+size+10)};
        DrawTextW(dc,s.c_str(),-1,&r,DT_SINGLELINE|DT_VCENTER|DT_END_ELLIPSIS|DT_NOPREFIX);
        SelectObject(dc,old);
        DeleteObject(ft);
    };
    box(0,0,860,600,bg);
    text(30,16,400,26,ink,L"Dictation statistics",600);
    text(460,21,370,15,mint,device,500);
    const auto& rows=stats.rows;
    size_t n=rows.size();
    uint64_t totalWords=0,recording=0,work=0,audio=0;
    for (auto& r:rows) {totalWords+=r.words; recording+=r.recording; work+=r.processing; audio+=r.audio;}
    text(30,54,795,14,muted,n?L"Last "+to_wstring(n)+(n==1?L" recording":L" recordings")+L"     /     "+
        number(recording/60000.,1)+L" min recorded     /     "+to_wstring(totalWords)+L" words     /     95th percentile delay  "+ms(stats.percentile(95)):
        L"Your first completed dictation will appear here.");
    auto metric=[&](int i,const wchar_t* title,const wstring& val,COLORREF c){
        int x=30+i*203;
        box(x,94,191,92,card);
        text(x+15,103,164,14,muted,title);
        text(x+15,130,164,26,c,n?val:L"\u2014",600);
    };
    metric(0,L"Median finish delay",ms(stats.percentile(50)),mint);
    metric(1,L"Dictation pace",number(totalWords*60000./std::max<uint64_t>(1,recording))+L" wpm",ink);
    metric(2,L"Processing pace",number(totalWords*60000./std::max<uint64_t>(1,work))+L" wpm",ink);
    metric(3,L"Audio speed",number(double(audio)/std::max<uint64_t>(1,work),1)+L"\u00d7",blue);
    constexpr unsigned perPage=6;
    if (page*perPage>=n) page=0;
    text(30,204,230,17,ink,L"Individual recordings",600);
    if(n) text(245,206,365,14,blue,L"Click a row for the full timing breakdown");
    text(686,204,144,14,muted,L"Page "+to_wstring(page+1)+L" of "+to_wstring(std::max<size_t>(1,(n+5)/6)));
    int pos[]={39,165,244,311,383,448,531,623,718,835};
    const wchar_t* head[]={L"Date & time",L"Audio",L"Words",L"Chars",L"WPM",L"Load",L"Process",L"Finish",L"Speed"};
    for(int j=0;j<9;j++) text(pos[j],238,pos[j+1]-pos[j],13,muted,head[j],600);
    for (unsigned i=0;i<perPage && i+page*perPage<n;++i) {
        auto& r=rows[i+page*perPage];
        int y=266+i*31;
        if (!(i%2)) box(30,y,800,31,card);
        wchar_t stamp[48];
        swprintf(stamp,48,L"%02u/%02u  %02u:%02u  %ls",r.date/100%100,r.date%100,r.time/10000,r.time/100%100,r.live?L"C":L"S");
        wstring values[]={stamp,number(r.recording/1000.,1)+L" s",to_wstring(r.words),to_wstring(r.length),
            number(r.wpm()),r.load?ms(r.load):L"Warm",ms(r.processing),ms(r.delay),number(r.speed(),1)+L"\u00d7"};
        for(int j=0;j<9;j++) text(pos[j],y+3,pos[j+1]-pos[j]-3,14,j==7?mint:ink,values[j]);
    }
    text(30,466,800,14,muted,L"Finish measures time from stop to output. Processing can overlap recording in Continuous mode.");
    text(30,489,800,14,muted,L"S   Standard       C   Continuous       Speed   Processed audio divided by recognition time");
    text(30,542,430,13,saved?muted:RGB(255,166,125),saved?L"Up to 100 recordings saved locally. No transcript text.":L"Could not write the statistics file.");
    BitBlt(screen,0,0,rc.right,rc.bottom,dc,0,0,SRCCOPY);
    SelectObject(dc,prev); DeleteObject(bmp); DeleteDC(dc); EndPaint(hwnd,&ps);
}
inline void details(HWND w,Measure r) {
    wstring body=wstring(L"Cohere Transcribe 2   /   2B Q8_0   /   ")+(r.cpu?L"CPU":L"Vulkan GPU")+
        L"\n16 kHz mono   /   "+(r.live?L"Continuous":L"Standard")+L"   /   "+to_wstring(r.parts)+
        (r.parts==1?L" recognition pass":L" recognition passes")+
        L"\n\n"+to_wstring(r.words)+L" words   /   "+to_wstring(r.length)+L" characters"+
        L"\nDictation pace     "+number(r.wpm())+L" wpm"+
        L"\nProcessing pace     "+number(r.words*60000./std::max(1u,r.processing))+L" wpm"+
        L"\nAudio speed     "+number(r.speed(),1)+L" times real time"+
        L"\n\nRecording length     "+ms(r.recording)+
        L"\nAudio sent to model     "+ms(r.audio)+
        L"\nModel load     "+(r.load?ms(r.load):L"Already loaded")+
        L"\nRecognition     "+ms(r.processing)+
        (r.writingMs?L"\nWriting     "+ms(r.writingMs)+L"   /   "+to_wstring(r.outputWords)+L" output words":L"")+
        L"\nStop to output     "+ms(r.delay)+
        L"\nStart to output     "+ms(r.recording+r.delay)+
        L"\n\nLoading and recognition can overlap recording.";
    MessageBoxW(w,body.c_str(),L"Recording details",MB_OK);
}
inline LRESULT CALLBACK proc(HWND w,UINT m,WPARAM p,LPARAM l) {
    switch(m) {
        case WM_LBUTTONUP: {
            int x=int(LOWORD(l)/scale), y=int(HIWORD(l)/scale);
            if (x>=30 && x<830 && y>=266 && y<452) {
                size_t i=6*page+(y-266)/31;
                if (i<stats.rows.size()) details(w,stats.rows[i]);
            }
            return 0;
        }
        case WM_PAINT: paint(w); return 0;
        case WM_ERASEBKGND: return 1;
        case WM_DESTROY: window=nullptr; return 0;
        case WM_COMMAND:
            if (LOWORD(p)==1 && page) --page;
            if (LOWORD(p)==2 && (page+1)*6<stats.rows.size()) ++page;
            if (LOWORD(p)==3 && MessageBoxW(w,L"Clear all saved statistics? Dictation history stays unchanged.",
                L"Reset statistics",MB_YESNO|MB_DEFBUTTON2|MB_ICONQUESTION)==IDYES) {
                stats.rows.clear(); page=0; saved=stats.save();
            }
            refresh(); return 0;
    }
    return DefWindowProcW(w,m,p,l);
}
inline void show() {
    if (!window) {
        HINSTANCE h=GetModuleHandleW(nullptr);
        WNDCLASSW wc{};
        wc.hInstance=h; wc.lpszClassName=L"CohereMetrics"; wc.lpfnWndProc=proc;
        wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
        wc.hIcon=LoadIconW(h,MAKEINTRESOURCEW(1)); RegisterClassW(&wc);
        RECT work; SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0);
        auto dc=GetDC(nullptr);
        scale=std::min({GetDeviceCaps(dc,LOGPIXELSY)/96.,(work.right-work.left-26)/860.,(work.bottom-work.top-60)/600.});
        ReleaseDC(nullptr,dc);
        constexpr DWORD style=WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX|WS_CLIPCHILDREN;
        RECT r{0,0,px(860),px(600)};
        AdjustWindowRect(&r,style,FALSE);
        int x=r.right-r.left,y=r.bottom-r.top;
        window=CreateWindowW(wc.lpszClassName,L"Cohere Dictation  /  Statistics",style,
            (work.left+work.right-x)/2,(work.top+work.bottom-y)/2,x,y,nullptr,nullptr,h,nullptr);
        if (!window) return;
        auto button=[&](int x,int width,const wchar_t* label,INT_PTR id) {
            auto b=CreateWindowW(L"BUTTON",label,WS_CHILD|WS_VISIBLE|WS_TABSTOP|BS_PUSHBUTTON,
                px(x),px(538),px(width),px(33),window,(HMENU)id,h,nullptr);
            SendMessageW(b,WM_SETFONT,(WPARAM)GetStockObject(DEFAULT_GUI_FONT),TRUE);
        };
        button(476,108,L"Newer",1); button(594,108,L"Older",2); button(712,118,L"Reset stats",3);
    }
    ShowWindow(window,SW_RESTORE);
    SetForegroundWindow(window);
}
}
