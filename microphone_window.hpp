#pragma once
#include <cmath>
#include "windows_audio.hpp"
#include "metrics.hpp"

namespace microphone {
class Picker {
    static constexpr int width=580,height=490;
    static constexpr auto bg=RGB(16,22,33), surface=RGB(27,37,53), row=RGB(22,31,45),
        mint=RGB(105,230,193), ink=RGB(241,246,252), muted=RGB(165,184,206), border=RGB(60,76,95);
    enum { List=101, Test, Refresh=1, Level=2 };
    void (*save)();
    Device test;
    HFONT normal=nullptr,bold=nullptr,title=nullptr,small=nullptr;
    HBRUSH brush=nullptr;
    double scale=1;
    Inputs choices;
    bool missing=false,testing=false,heard=false;
    uint64_t end=0;
    wstring feedback;
    int px(int v) const { return int(std::lround(scale*v)); }
    RECT area(int x,int y,int w,int h) const { return {px(x),px(y),px(x+w),px(y+h)}; }
    HWND item(int id) const { return GetDlgItem(window,id); }
    static void fill(HDC dc,RECT r,COLORREF color) {
        HBRUSH b=CreateSolidBrush(color);
        FillRect(dc,&r,b);
        DeleteObject(b);
    }
    void label(HDC dc,RECT r,const wstring& s,HFONT font,COLORREF color,UINT align=DT_LEFT) const {
        auto old=SelectObject(dc,font);
        SetBkMode(dc,TRANSPARENT); SetTextColor(dc,color);
        DrawTextW(dc,s.c_str(),int(s.size()),&r,DT_SINGLELINE|DT_VCENTER|DT_NOPREFIX|DT_END_ELLIPSIS|align);
        SelectObject(dc,old);
    }
    void paint() const {
        PAINTSTRUCT paint{};
        HDC dc=BeginPaint(window,&paint);
        auto image=CreateCompatibleDC(dc);
        auto bitmap=CreateCompatibleBitmap(dc,px(width),px(height));
        auto old=SelectObject(image,bitmap);
        fill(image,area(0,0,width,height),bg);
        label(image,area(24,12,320,38),L"Microphone",title,ink);
        label(image,area(360,19,195,26),testing?L"Testing":L"Saved automatically",small,testing?mint:muted,DT_RIGHT);
        label(image,area(25,52,530,22),L"Auto follows the Windows default and tries other available inputs.",normal,muted);
        label(image,area(25,74,530,22),L"Choose a specific microphone to use only that device.",normal,muted);
        fill(image,area(23,110,534,202),border);
        fill(image,area(24,328,532,86),surface);
        wstring name;
        if (testing) name=test.waiting()?L"Reconnecting...":test.active.name;
        else if (!feedback.empty()) name=feedback;
        else if (missing) name=L"Selected microphone is disconnected";
        else if (choices.size()<=1) name=L"No active recording device";
        else name=L"Input level";
        label(image,area(39,335,367,24),name,bold,ink);
        auto now=nowMs();
        int seconds=end>now?int((end-now+999)/1000):0;
        label(image,area(413,335,128,24),testing?std::to_wstring(seconds)+L" s left":L"Mic off",small,testing?mint:muted,DT_RIGHT);
        double db=test.peak?20*std::log10(double(test.peak)/32768.):-80.;
        for (int i=0;i<42;i++)
            fill(image,area(39+i*12,366,9,12),!testing || db<=-60+i*(60./42)?border:
                i>=40?RGB(255,139,131):i>=35?RGB(255,204,111):mint);
        label(image,area(39,383,506,24),testing?L"Speak normally. Test audio is discarded.":L"Test for 10 seconds without loading the speech model.",small,muted);
        BitBlt(dc,0,0,px(width),px(height),image,0,0,SRCCOPY);
        SelectObject(image,old); DeleteObject(bitmap); DeleteDC(image);
        EndPaint(window,&paint);
    }
    bool draw(const DRAWITEMSTRUCT& d) const {
        HDC dc=d.hDC;
        RECT r=d.rcItem;
        if (d.CtlID==List) {
            if (d.itemID>=choices.size()) return true;
            const auto& choice=choices[d.itemID];
            bool selected=d.itemState&ODS_SELECTED;
            fill(dc,r,selected?RGB(32,68,77):row);
            if (selected) fill(dc,{r.left,r.top,r.left+px(3),r.bottom},mint);
            wstring tag=choice.standard?L"Windows default":missing && d.itemID==1?L"Disconnected":L"";
            RECT text=r; text.left+=px(14); text.right-=px(tag.empty()?14:154);
            label(dc,text,choice.name,selected?bold:normal,selected?mint:ink);
            r.right-=px(12);
            label(dc,r,tag,small,missing && d.itemID==1?RGB(255,147,150):muted,DT_RIGHT);
        } else {
            bool done=d.CtlID==IDOK,disabled=d.itemState&ODS_DISABLED;
            fill(dc,r,d.itemState&ODS_SELECTED?RGB(58,113,125):done?mint:RGB(44,59,80));
            label(dc,r,done?L"Done":testing?L"Stop test":L"Test microphone",bold,
                disabled?muted:done?bg:ink,DT_CENTER);
            if (d.itemState&ODS_FOCUS) { InflateRect(&r,-3,-3); DrawFocusRect(dc,&r); }
        }
        return true;
    }
    void refresh() {
        auto available=enumerate();
        std::stable_sort(available.begin(),available.end(),[](auto& a,auto& b) {
            return a.priority()<b.priority();
        });
        Inputs next{{L"",L"Auto",false}};
        bool absent=!selection.id.empty() && std::none_of(available.begin(),available.end(),
                                       [&](const auto& d){return d.id==selection.id;});
        if (absent) next.push_back(selection);
        next.insert(next.end(),available.begin(),available.end());
        if (next==choices && absent==missing) return;
        missing=absent;
        feedback.clear();
        HWND list=item(List);
        SendMessageW(list,WM_SETREDRAW,FALSE,0);
        SendMessageW(list,LB_RESETCONTENT,0,0);
        choices=std::move(next);
        for (size_t i=0;i<choices.size();++i) {
            const auto& d=choices[i];
            SendMessageW(list,LB_ADDSTRING,0,LPARAM(d.name.c_str()));
            if (d.id==selection.id) SendMessageW(list,LB_SETCURSEL,i,0);
        }
        SendMessageW(list,WM_SETREDRAW,TRUE,0);
        EnableWindow(item(Test),testing || (!missing && !available.empty()));
        InvalidateRect(list,nullptr,FALSE);
        InvalidateRect(window,nullptr,FALSE);
    }
    void stop(wstring msg={}) {
        KillTimer(window,Level);
        test.close();
        test.samples.clear();
        testing=false; feedback=std::move(msg);
        SetWindowTextW(item(Test),L"Test microphone");
        EnableWindow(item(Test),!missing && choices.size()>1);
        InvalidateRect(item(Test),nullptr,FALSE);
        InvalidateRect(window,nullptr,FALSE);
    }
    void toggle() {
        if (testing) { stop(); return; }
        if (!test.open(selection.id,nowMs())) {
            stop(L"Cannot open input. Check microphone access."); return;
        }
        testing=true; heard=false;
        end=nowMs()+10000;
        SetTimer(window,Level,50,nullptr);
        SetWindowTextW(item(Test),L"Stop test");
        InvalidateRect(item(Test),nullptr,FALSE);
        InvalidateRect(window,nullptr,FALSE);
    }
    void tick() {
        if (!testing) return;
        auto now=nowMs();
        if (now>=end) { stop(heard?L"Test complete. Signal detected.":L"No signal. Check mute or try another input."); return; }
        if (test.read(now)==State::Lost) { stop(L"Microphone disconnected"); return; }
        heard=heard || test.peak>100;
        test.samples.clear();
        auto box=area(24,328,532,86); InvalidateRect(window,&box,FALSE);
    }
    void create(HINSTANCE instance) {
        auto font=[&](int size,int weight) {
            return CreateFontW(-px(size),0,0,0,weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,0,0,CLEARTYPE_QUALITY,DEFAULT_PITCH,L"Segoe UI");
        };
        normal=font(15,FW_NORMAL); small=font(14,FW_NORMAL); bold=font(15,FW_SEMIBOLD); title=font(26,FW_SEMIBOLD);
        brush=CreateSolidBrush(row);
        auto list=CreateWindowW(L"LISTBOX",L"",WS_CHILD|WS_VISIBLE|WS_TABSTOP|WS_VSCROLL|LBS_NOTIFY|LBS_OWNERDRAWFIXED|LBS_HASSTRINGS|LBS_NOINTEGRALHEIGHT,
            px(24),px(111),px(532),px(200),window,HMENU(List),instance,nullptr);
        SendMessageW(list,LB_SETITEMHEIGHT,0,px(40));
        for (int id:{int(Test),IDOK}) {
            bool done=id==IDOK;
            CreateWindowW(L"BUTTON",done?L"Done":L"Test microphone",WS_CHILD|WS_VISIBLE|WS_TABSTOP|BS_OWNERDRAW,
                px(done?441:24),px(432),px(done?115:170),px(36),window,HMENU(INT_PTR(id)),instance,nullptr);
        }
        refresh();
        SetTimer(window,Refresh,1200,nullptr);
    }
    LRESULT message(UINT msg,WPARAM wp,LPARAM lp) {
        switch (msg) {
        case WM_CREATE: create(reinterpret_cast<CREATESTRUCTW*>(lp)->hInstance); return 0;
        case WM_CTLCOLORLISTBOX: return LRESULT(brush);
        case WM_ERASEBKGND: return TRUE;
        case WM_DRAWITEM: return draw(*reinterpret_cast<DRAWITEMSTRUCT*>(lp));
        case WM_PAINT: paint(); return 0;
        case WM_TIMER: if (wp==Refresh) refresh(); else if (wp==Level) tick(); return 0;
        case WM_ACTIVATE: if (LOWORD(wp)==WA_INACTIVE && testing) stop(); break;
        case WM_COMMAND:
            if (LOWORD(wp)==List && HIWORD(wp)==LBN_SELCHANGE) {
                auto i=size_t(SendMessageW(item(List),LB_GETCURSEL,0,0));
                if (i<choices.size() && selection.id!=choices[i].id) {
                    stop();
                    selection=choices[i];
                    selection.standard=false;
                    save();
                    refresh();
                }
            } else if (LOWORD(wp)==Test) toggle();
            else if (LOWORD(wp)==IDOK || LOWORD(wp)==IDCANCEL) DestroyWindow(window);
            return 0;
        case WM_DESTROY:
            stop();
            KillTimer(window,Refresh);
            DeleteObject(brush); DeleteObject(normal); DeleteObject(bold); DeleteObject(title); DeleteObject(small);
            choices.clear();
            return 0;
        case WM_NCDESTROY: {
            auto w=window; window=nullptr;
            return DefWindowProcW(w,msg,wp,lp);
        }
        }
        return DefWindowProcW(window,msg,wp,lp);
    }
    static LRESULT CALLBACK proc(HWND w,UINT msg,WPARAM wp,LPARAM lp) {
        auto self=reinterpret_cast<Picker*>(GetWindowLongPtrW(w,GWLP_USERDATA));
        if (msg==WM_NCCREATE) {
            self=static_cast<Picker*>(reinterpret_cast<CREATESTRUCTW*>(lp)->lpCreateParams);
            SetWindowLongPtrW(w,GWLP_USERDATA,LONG_PTR(self));
            self->window=w;
        }
        return self?self->message(msg,wp,lp):DefWindowProcW(w,msg,wp,lp);
    }
public:
    Input selection;
    HWND window=nullptr;
    explicit Picker(void (*onSave)()):save(onSave){}
    void hide() { if (window) DestroyWindow(window); }
    void show() {
        if (!window) {
            auto instance=GetModuleHandleW(nullptr);
            WNDCLASSW wc{};
            wc.hInstance=instance; wc.lpfnWndProc=proc; wc.lpszClassName=L"CohereMicrophone";
            wc.hIcon=LoadIconW(instance,MAKEINTRESOURCEW(1)); wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
            RegisterClassW(&wc);
            RECT work{}; SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0);
            auto dc=GetDC(nullptr);
            scale=std::min({GetDeviceCaps(dc,LOGPIXELSY)/96.,(work.right-work.left-28.)/width,(work.bottom-work.top-62.)/height});
            ReleaseDC(nullptr,dc);
            constexpr DWORD style=WS_CAPTION|WS_SYSMENU|WS_CLIPCHILDREN;
            RECT r=area(0,0,width,height);
            AdjustWindowRect(&r,style,FALSE);
            int x=r.right-r.left,y=r.bottom-r.top;
            if (!CreateWindowW(wc.lpszClassName,L"Cohere Dictation  /  Microphone",style,
                (work.left+work.right-x)/2,(work.top+work.bottom-y)/2,x,y,nullptr,nullptr,instance,this)) {
                MessageBoxW(nullptr,L"Cannot open microphone settings.",L"Cohere Dictation",MB_ICONERROR);
                return;
            }
        }
        ShowWindow(window,SW_RESTORE);
        SetForegroundWindow(window); SetFocus(item(List));
    }
};
} // namespace microphone
