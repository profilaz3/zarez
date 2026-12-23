#pragma once
#include <windows.h>
#include <cmath>
#include "dictionary_file.hpp"
#include "dictation.hpp"
#include "language.hpp"
#include "voice_edits.hpp"

namespace lexicon {
using std::wstring;
using dictionary::none;
using dictionary::Book;
using dictionary::Entry;
inline dictionary::Library library;
inline HWND window=nullptr;
struct Actions {
    Recent& recent;
    const bool& previews;
    const bool& commands;
    bool (*copy)(const wstring&);
    void (*record)();
    void (*cancel)();
    void (*saveSettings)();
};
enum Id { Search=100, List, New, Heard, Written, Correction, Shortcut, Record,
          Save, Remove, Toggle, Sample, Output, Choose, Use, Copy };
constexpr int width=942,height=664;
constexpr auto bg=RGB(16,22,33), panel=RGB(27,37,53), input=RGB(12,19,30),
    ink=RGB(241,246,252), muted=RGB(165,184,206), mint=RGB(105,230,193),
    blue=RGB(150,202,255), red=RGB(255,156,149), edge=RGB(55,72,93),
    selected=RGB(32,68,77), button=RGB(44,59,80);

class Editor {
    Actions actions;
    HBRUSH inputBrush=CreateSolidBrush(input);
    HFONT body=nullptr, bold=nullptr, title=nullptr, small=nullptr;
    double scale=1;
    size_t index=none;
    bool shortcut=false, loading=false, training=false, browsing=false, bad=false;
    wstring note;
    int px(int n) const { return int(std::lround(n*scale)); }
    RECT rect(int x,int y,int w,int h) const { return {px(x),px(y),px(x+w),px(y+h)}; }
    HWND ctrl(int id) const { return GetDlgItem(window,id); }
    static void fill(HDC dc,const RECT& r,COLORREF color) {
        auto b=CreateSolidBrush(color); FillRect(dc,&r,b); DeleteObject(b);
    }
    void box(HDC dc,RECT r,COLORREF color,int radius=7) const {
        auto b=CreateSolidBrush(color);
        auto old=SelectObject(dc,b),pen=SelectObject(dc,GetStockObject(NULL_PEN));
        RoundRect(dc,r.left,r.top,r.right,r.bottom,px(radius*2),px(radius*2));
        SelectObject(dc,pen); SelectObject(dc,old); DeleteObject(b);
    }
    void label(HDC dc,RECT r,const wstring& text,HFONT f,COLORREF c,UINT align=DT_LEFT) const {
        auto old=SelectObject(dc,f);
        SetBkMode(dc,TRANSPARENT); SetTextColor(dc,c);
        DrawTextW(dc,text.c_str(),int(text.size()),&r,DT_NOPREFIX|DT_SINGLELINE|DT_END_ELLIPSIS|DT_VCENTER|align);
        SelectObject(dc,old);
    }
    void paint() {
        PAINTSTRUCT ps{};
        auto screen=BeginPaint(window,&ps);
        auto dc=CreateCompatibleDC(screen);
        auto bmp=CreateCompatibleBitmap(screen,px(width),px(height));
        auto prior=SelectObject(dc,bmp);
        fill(dc,rect(0,0,width,height),bg);
        label(dc,rect(26,13,515,35),L"Personal dictionary",title,ink);
        label(dc,rect(27,48,680,21),L"Teach Cohere how to write names, technical terms and frequently used phrases.",body,muted);
        label(dc,rect(685,24,110,34),library.enabled?L"Active":L"Paused",bold,library.enabled?mint:muted,DT_RIGHT);
        box(dc,rect(24,86,294,554),panel,12);
        box(dc,rect(334,86,584,293),panel,12);
        box(dc,rect(334,395,584,245),panel,12);
        label(dc,rect(42,101,152,30),L"Saved entries  ("+std::to_wstring(library.book().entries.size())+L")",bold,ink);
        label(dc,rect(42,141,66,33),L"Search",body,muted);
        if (!IsWindowVisible(ctrl(List))) {
            if (library.book().entries.empty()) {
                label(dc,rect(45,201,245,25),L"Add your first entry",bold,ink);
                label(dc,rect(45,232,245,24),L"Type or record a phrase, then",body,muted);
                label(dc,rect(45,254,245,24),L"enter your preferred spelling.",body,muted);
                fill(dc,rect(45,300,245,1),edge);
                label(dc,rect(45,319,245,23),L"Example correction",small,blue);
                label(dc,rect(45,350,245,25),L"get hub    \u2192    GitHub",bold,ink);
                label(dc,rect(45,400,245,23),L"Example shortcut",small,blue);
                label(dc,rect(45,430,245,25),L"my sign off    \u2192    Best wishes,",bold,ink);
            } else label(dc,rect(45,205,245,26),L"No matching entries",body,muted);
        }
        label(dc,rect(355,143,315,25),L"What Cohere heard",bold,ink);
        label(dc,rect(355,219,140,23),L"Write instead",bold,ink);
        label(dc,rect(506,219,390,23),shortcut?L"Can include line breaks":L"Use your exact spelling and capitals",small,muted,DT_RIGHT);
        label(dc,rect(355,322,321,40),note,small,bad?red:mint);
        label(dc,rect(355,404,195,36),L"Test and correct",bold,ink);
        label(dc,rect(355,445,540,24),L"Type a sentence or select a phrase below to add a correction.",small,muted);
        label(dc,rect(355,542,366,35),L"Preview",bold,mint);
        for (int id:{Search,Heard,Written,Sample,Output}) {
            RECT r; GetWindowRect(ctrl(id),&r);
            MapWindowPoints(nullptr,window,reinterpret_cast<POINT*>(&r),2);
            InflateRect(&r,px(9),px(7));
            box(dc,r,GetFocus()==ctrl(id)?mint:edge);
            InflateRect(&r,-1,-1);
            box(dc,r,input);
        }
        BitBlt(screen,0,0,px(width),px(height),dc,0,0,SRCCOPY);
        SelectObject(dc,prior); DeleteObject(bmp); DeleteDC(dc); EndPaint(window,&ps);
    }
    void draw(const DRAWITEMSTRUCT& d) {
        auto dc=d.hDC;
        auto r=d.rcItem;
        bool active=d.itemState&ODS_SELECTED;
        if (d.CtlID==List) {
            if (d.itemID==UINT(-1)) return;
            auto i=size_t(d.itemData);
            if (i>=library.book().entries.size()) return;
            auto& e=library.book().entries[i];
            fill(dc,r,active?selected:panel);
            if (active) fill(dc,{r.left,r.top,r.left+px(3),r.bottom},mint);
            RECT first{r.left+px(11),r.top+px(5),r.right-px(e.shortcut?86:9),r.top+px(28)};
            label(dc,first,e.heard,bold,active?mint:ink);
            if (e.shortcut) label(dc,{r.right-px(85),first.top,r.right-px(8),first.bottom},L"Shortcut",small,blue,DT_RIGHT);
            auto sample=e.written.substr(0,e.written.find(L'\r'));
            label(dc,{first.left,r.top+px(27),r.right-px(10),r.bottom-px(4)},sample,body,muted);
            if (d.itemState&ODS_FOCUS) DrawFocusRect(dc,&r);
            return;
        }
        bool primary=d.CtlID==Save;
        bool kind=d.CtlID==Shortcut || d.CtlID==Correction;
        bool on=kind && ((d.CtlID==Shortcut)==shortcut);
        bool stop=d.CtlID==Record && training;
        bool off=d.itemState&ODS_DISABLED;
        fill(dc,r,d.CtlID==Toggle?bg:panel);
        auto color=off?panel:active?edge:primary?mint:stop?red:on?selected:button;
        box(dc,r,color);
        wchar_t name[64]{};
        GetWindowTextW(d.hwndItem,name,64);
        label(dc,r,name,bold,off?muted:active?ink:primary||stop?input:on?mint:d.CtlID==Remove?red:ink,DT_CENTER);
        if (d.itemState&ODS_FOCUS) { InflateRect(&r,-3,-3); DrawFocusRect(dc,&r); }
    }
    void invalidate() const { InvalidateRect(window,nullptr,FALSE); }
    void say(wstring message,bool error=false) {
        note=std::move(message); bad=error; invalidate();
    }
    wstring get(int id) const {
        HWND w=ctrl(id);
        wstring s(GetWindowTextLengthW(w)+1,0);
        s.resize(GetWindowTextW(w,s.data(),int(s.size())));
        return s;
    }
    void put(int id,const wstring& s) { SetWindowTextW(ctrl(id),s.c_str()); }
    void enable(int id,bool yes) { EnableWindow(ctrl(id),yes); }
    void focus(int id) {
        SetFocus(ctrl(id));
        SendMessageW(ctrl(id),EM_SETSEL,0,-1);
    }
    void buttonAt(int id,const wchar_t* text,int x,int y,int w,int h=34) {
        auto c=CreateWindowW(L"BUTTON",text,WS_CHILD|WS_VISIBLE|WS_TABSTOP|BS_OWNERDRAW,
            px(x),px(y),px(w),px(h),window,(HMENU)INT_PTR(id),GetModuleHandleW(nullptr),nullptr);
        SendMessageW(c,WM_SETFONT,WPARAM(body),FALSE);
    }
    void field(int id,int x,int y,int w,int h,int limit,bool multi=false) {
        DWORD style=WS_CHILD|WS_VISIBLE|WS_TABSTOP|ES_NOHIDESEL;
        if (multi) style|=ES_MULTILINE|ES_AUTOVSCROLL|ES_WANTRETURN|WS_VSCROLL;
        else style|=ES_AUTOHSCROLL;
        if (id==Output) style|=ES_READONLY;
        auto c=CreateWindowW(L"EDIT",L"",style,px(x+9),px(y+7),px(w-18),px(h-14),
                             window,(HMENU)INT_PTR(id),GetModuleHandleW(nullptr),nullptr);
        SendMessageW(c,WM_SETFONT,WPARAM(body),FALSE);
        SendMessageW(c,EM_SETLIMITTEXT,limit,0);
    }
    void makeControls() {
        auto font=[&](int size,int weight) {
            return CreateFontW(-px(size),0,0,0,weight,FALSE,FALSE,FALSE,DEFAULT_CHARSET,0,0,
                               CLEARTYPE_QUALITY,DEFAULT_PITCH,L"Segoe UI");
        };
        body=font(15,400); bold=font(15,600); title=font(27,600); small=font(14,400);
        buttonAt(Toggle,L"Pause",810,24,106);
        buttonAt(New,L"+ New",206,100,94);
        field(Search,104,141,196,34,160);
        auto list=CreateWindowW(L"LISTBOX",nullptr,WS_CHILD|WS_VISIBLE|WS_TABSTOP|WS_VSCROLL|
            LBS_OWNERDRAWFIXED|LBS_HASSTRINGS|LBS_NOTIFY|LBS_NOINTEGRALHEIGHT,
            px(39),px(186),px(264),px(438),window,(HMENU)INT_PTR(List),GetModuleHandleW(nullptr),nullptr);
        SendMessageW(list,LB_SETITEMHEIGHT,0,px(54));
        buttonAt(Correction,L"Correction",355,100,118);
        buttonAt(Shortcut,L"Shortcut",479,100,105);
        buttonAt(Record,L"Record phrase",742,100,154);
        field(Heard,355,171,541,38,dictionary::maxHeard);
        field(Written,355,248,541,64,dictionary::maxWritten,true);
        buttonAt(Remove,L"Delete",676,327,82);
        buttonAt(Save,L"Save entry",768,327,128);
        buttonAt(Choose,L"Recent dictations",574,409,166);
        buttonAt(Use,L"Use selection",750,409,146);
        field(Sample,355,472,541,66,150000,true);
        buttonAt(Copy,L"Copy result",771,545,125,30);
        field(Output,355,581,541,48,1000000,true);
    }
    Entry draft() const { return {get(Heard),get(Written),shortcut}; }
    bool dirty() const {
        auto e=draft();
        if (index==none) return !e.heard.empty() || !e.written.empty();
        const auto& saved=library.book().entries.at(index);
        return e.heard!=saved.heard || e.written!=saved.written || e.shortcut!=saved.shortcut;
    }
    bool discard() const {
        return !dirty() || MessageBoxW(window,L"Discard the unsaved changes to this entry?",
            L"Personal dictionary",MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2)==IDYES;
    }
    void highlight() {
        HWND list=ctrl(List);
        int n=int(SendMessageW(list,LB_GETCOUNT,0,0));
        for(int j=0;j<n;++j) if (size_t(SendMessageW(list,LB_GETITEMDATA,j,0))==index) {
            SendMessageW(list,LB_SETCURSEL,j,0); return;
        }
        SendMessageW(list,LB_SETCURSEL,WPARAM(-1),0);
    }
    void populate() {
        HWND list=ctrl(List);
        auto query=dictionary::key(get(Search));
        SendMessageW(list,WM_SETREDRAW,FALSE,0);
        SendMessageW(list,LB_RESETCONTENT,0,0);
        const auto& entries=library.book().entries;
        for (size_t i=entries.size();i-->0;) {
            auto& e=entries[i];
            if (!query.empty() && dictionary::key(e.heard).find(query)==wstring::npos &&
                dictionary::key(e.written).find(query)==wstring::npos) continue;
            auto row=SendMessageW(list,LB_ADDSTRING,0,LPARAM(e.heard.c_str()));
            if (row>=0) SendMessageW(list,LB_SETITEMDATA,row,i);
        }
        highlight();
        SendMessageW(list,WM_SETREDRAW,TRUE,0);
        ShowWindow(list,SendMessageW(list,LB_GETCOUNT,0,0)>0?SW_SHOWNA:SW_HIDE);
        InvalidateRect(list,nullptr,TRUE);
        invalidate();
    }
    void preview() {
        if (loading || !window) return;
        KillTimer(window,1);
        auto sample=get(Sample);
        auto rule=draft();
        Book test=library.book();
        wstring warning;
        if (!rule.heard.empty() && !rule.written.empty()) warning=test.set(index,rule);
        if (warning.empty() && actions.commands && !rule.heard.empty() &&
            (voice::parse(rule.heard)!=voice::Command::Text || voice::edit::parse(rule.heard)))
            warning=L"Voice commands take priority here.";
        if (sample.empty()) sample=dictionary::trim(rule.heard);
        wstring output;
        if (!sample.empty()) {
            dictionary::Matcher candidate(test);
            output=candidate.apply(sample);
        }
        put(Output,output);
        enable(Copy,!output.empty() && !training);
        if (!warning.empty()) say(warning,true);
        else if (!rule.heard.empty() && rule.written.empty()) say(L"Enter the text you want instead.");
        else if (rule.heard.empty() && !rule.written.empty()) say(L"Type or record the phrase first.");
        else say(shortcut?L"Say this phrase on its own.":L"Matches whole words, ignoring case.");
    }
    void select(size_t position) {
        loading=true;
        index=position;
        Entry e=index==none?Entry{}:library.book().entries[index];
        shortcut=e.shortcut;
        put(Heard,e.heard);
        put(Written,e.written);
        enable(Remove,index!=none);
        put(Save,index==none?L"Save entry":L"Save changes");
        InvalidateRect(ctrl(Shortcut),nullptr,TRUE); InvalidateRect(ctrl(Correction),nullptr,TRUE);
        highlight();
        loading=false;
        preview();
    }
    void save() {
        Book next=library.book();
        auto error=next.set(index,draft());
        if (error.empty()) error=library.save(std::move(next));
        if (!error.empty()) { say(error,true); return; }
        auto pos=index==none?library.book().entries.size()-1:index;
        put(Search,L""); populate(); select(pos);
        say(library.enabled?L"Saved on this computer.":L"Saved. Your dictionary is paused.");
    }
    void remove() {
        if (index==none) return;
        if (MessageBoxW(window,L"Delete this dictionary entry?",L"Personal dictionary",
                        MB_YESNO|MB_ICONQUESTION|MB_DEFBUTTON2)!=IDYES) return;
        Book next=library.book();
        next.entries.erase(next.entries.begin()+index);
        auto error=library.save(std::move(next));
        if (!error.empty()) { say(error,true); return; }
        select(none); populate(); say(L"Entry deleted.");
    }
    void useSelection() {
        DWORD a=0,b=0;
        SendMessageW(ctrl(Sample),EM_GETSEL,WPARAM(&a),LPARAM(&b));
        if (a==b) { SetFocus(ctrl(Sample)); say(L"Select the misheard words first.",true); return; }
        auto s=dictionary::selection(get(Sample).substr(a,b-a));
        if (s.empty() || s.size()>dictionary::maxHeard || s.find_first_of(L"\r\n\t")!=wstring::npos) {
            say(L"Select a short phrase on one line.",true); return;
        }
        if (!discard()) return;
        put(Search,L"");
        auto i=library.book().find(s);
        select(i);
        if (i==none) put(Heard,s);
        focus(Written);
    }
    void chooseRecent() {
        if (actions.recent.entries.empty()) { say(L"No recent dictations yet."); return; }
        HMENU menu=CreatePopupMenu();
        for (size_t i=0;i<actions.recent.entries.size();++i)
            AppendMenuW(menu,MF_STRING,1+i,actions.recent.label(i,actions.previews).c_str());
        RECT r; GetWindowRect(ctrl(Choose),&r);
        int choice=TrackPopupMenu(menu,TPM_RETURNCMD|TPM_RIGHTBUTTON,r.left,r.bottom,0,window,nullptr);
        DestroyMenu(menu);
        if (choice>0 && size_t(choice)<=actions.recent.entries.size()) review(choice-1);
    }
    void command(int id,int code) {
        if (loading) return;
        if (code==EN_SETFOCUS || code==EN_KILLFOCUS) { invalidate(); return; }
        if (id==Record && code==BN_CLICKED) { actions.record(); return; }
        if (training) return;
        if (id==List && code==LBN_SELCHANGE) {
            auto row=SendMessageW(ctrl(List),LB_GETCURSEL,0,0);
            if (row<0) return;
            auto pos=size_t(SendMessageW(ctrl(List),LB_GETITEMDATA,row,0));
            if (pos!=index && pos<library.book().entries.size()) {
                if (discard()) select(pos); else highlight();
            }
            return;
        }
        if (code==EN_CHANGE) {
            if (id==Search) populate();
            else if (id==Sample || id==Heard || id==Written) SetTimer(window,1,100,nullptr);
            return;
        }
        if (code==EN_MAXTEXT) { say(L"This field is at its length limit.",true); return; }
        if (code!=BN_CLICKED) return;
        switch(id) {
        case New:
            if (discard()) { put(Search,L""); select(none); focus(Heard); }
            break;
        case Save: save(); break;
        case Remove: remove(); break;
        case Toggle:
            library.enabled=!library.enabled;
            actions.saveSettings();
            sync();
            break;
        case Correction: case Shortcut:
            shortcut=id==Shortcut;
            InvalidateRect(ctrl(Correction),nullptr,TRUE); InvalidateRect(ctrl(Shortcut),nullptr,TRUE);
            preview();
            break;
        case Copy:
            preview();
            say(actions.copy(get(Output))?L"Preview copied to clipboard.":L"Clipboard unavailable.");
            break;
        case Use: useSelection(); break;
        case Choose: chooseRecent(); break;
        case IDCANCEL: PostMessageW(window,WM_CLOSE,0,0); break;
        case IDOK: save(); break;
        }
    }
    LRESULT handle(HWND w,UINT m,WPARAM p,LPARAM l) {
        switch (m) {
        case WM_CREATE:
            window=w; loading=true;
            makeControls(); populate(); select(none); sync();
            return 0;
        case WM_PAINT: paint(); return 0;
        case WM_ERASEBKGND: return 1;
        case WM_CTLCOLORSTATIC: case WM_CTLCOLOREDIT: case WM_CTLCOLORLISTBOX:
            SetTextColor(HDC(p),ink); SetBkColor(HDC(p),input);
            return LRESULT(inputBrush);
        case WM_MEASUREITEM:
            reinterpret_cast<MEASUREITEMSTRUCT*>(l)->itemHeight=px(54); return TRUE;
        case WM_DRAWITEM: draw(*reinterpret_cast<DRAWITEMSTRUCT*>(l)); return TRUE;
        case WM_COMMAND: command(LOWORD(p),HIWORD(p)); return 0;
        case WM_TIMER: if (p==1) preview(); return 0;
        case WM_CLOSE:
            if (training) { actions.cancel(); return 0; }
            if (discard()) DestroyWindow(w);
            return 0;
        case WM_DESTROY:
            KillTimer(w,1);
            window=nullptr; browsing=false; training=false;
            for (auto f:{body,bold,title,small}) DeleteObject(f);
            note.clear();
            return 0;
        }
        return DefWindowProcW(w,m,p,l);
    }
    static LRESULT CALLBACK proc(HWND w,UINT m,WPARAM p,LPARAM l) {
        if (m==WM_NCCREATE)
            SetWindowLongPtrW(w,GWLP_USERDATA,LONG_PTR(reinterpret_cast<CREATESTRUCTW*>(l)->lpCreateParams));
        auto self=reinterpret_cast<Editor*>(GetWindowLongPtrW(w,GWLP_USERDATA));
        return self?self->handle(w,m,p,l):DefWindowProcW(w,m,p,l);
    }
public:
    explicit Editor(Actions callbacks):actions(callbacks) {}
    ~Editor() { DeleteObject(inputBrush); }
    void sync() {
        if (!window) return;
        put(Toggle,library.enabled?L"Pause":L"Enable");
        enable(Choose,!training && !actions.recent.entries.empty());
        invalidate();
    }
    void review(size_t i) {
        if (i>=actions.recent.entries.size() || training) return;
        browsing=true;
        put(Sample,actions.recent.entries[i].text);
        SetFocus(ctrl(Sample)); SendMessageW(ctrl(Sample),EM_SETSEL,0,0);
        preview();
        say(L"Highlight the error, then use selection.");
    }
    void clearReview() {
        if (window && browsing) {
            put(Sample,L""); browsing=false; preview();
        }
        sync();
    }
    void recording(bool on,bool processing=false) {
        if (!window) return;
        training=on;
        KillTimer(window,1);
        for (int id:{Search,List,New,Heard,Written,Correction,Shortcut,Save,Remove,Toggle,Sample,Use,Copy})
            enable(id,!on);
        enable(Remove,!on && index!=none);
        enable(Record,!processing);
        put(Record,processing?L"Working...":on?L"Stop recording":L"Record phrase");
        sync();
        if (on) say(processing?L"Recognizing the phrase...":L"Listening for up to 12 seconds.");
        else preview();
    }
    void recorded(const wstring& recognized) {
        if (!window) return;
        recording(false);
        auto phrase=dictionary::selection(recognized);
        if (phrase.empty() || phrase.size()>dictionary::maxHeard) {
            say(phrase.empty()?L"No phrase heard. Try again.":L"Try a shorter phrase.",true);
            return;
        }
        put(Heard,phrase);
        focus(Written);
        preview();
    }
    void error(const wstring& text) { if (window) say(text,true); }
    bool route(MSG& msg) {
        if (msg.message==WM_KEYDOWN && (GetKeyState(VK_CONTROL)&0x8000) &&
            !(GetKeyState(VK_MENU)&0x8000)) {
            if (msg.wParam=='A') {
                int id=GetDlgCtrlID(msg.hwnd);
                if (id==Heard || id==Written || id==Search || id==Sample || id==Output) {
                    SendMessageW(msg.hwnd,EM_SETSEL,0,-1); return true;
                }
            }
            if (msg.wParam=='S' && !training) { save(); return true; }
        }
        return IsDialogMessageW(window,&msg)!=FALSE;
    }
    void show(bool fromHistory) {
        if (!library.available()) {
            MessageBoxW(nullptr,L"Check PersonalDictionary.tsv in the data folder (%LOCALAPPDATA%\\Zarez). The file could not be read. Fix or move it, then restart. Your file was left unchanged.",L"Personal dictionary",MB_ICONWARNING);
            return;
        }
        if (!window) {
            HINSTANCE h=GetModuleHandleW(nullptr);
            WNDCLASSW wc{};
            wc.hInstance=h; wc.lpszClassName=L"CohereDictionary"; wc.lpfnWndProc=proc;
            wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
            wc.hIcon=LoadIconW(h,MAKEINTRESOURCEW(1));
            RegisterClassW(&wc);
            RECT work; SystemParametersInfoW(SPI_GETWORKAREA,0,&work,0);
            auto dc=GetDC(nullptr);
            scale=std::min({GetDeviceCaps(dc,LOGPIXELSY)/96.,(work.right-work.left-26.)/width,(work.bottom-work.top-60.)/height});
            ReleaseDC(nullptr,dc);
            constexpr DWORD style=WS_OVERLAPPED|WS_CAPTION|WS_SYSMENU|WS_MINIMIZEBOX|WS_CLIPCHILDREN;
            RECT r=rect(0,0,width,height);
            AdjustWindowRect(&r,style,FALSE);
            int x=r.right-r.left,y=r.bottom-r.top;
            if (!CreateWindowW(wc.lpszClassName,L"Cohere Dictation  /  Personal dictionary",style,
                (work.left+work.right-x)/2,(work.top+work.bottom-y)/2,x,y,nullptr,nullptr,h,this)) {
                MessageBoxW(nullptr,L"Could not open the dictionary.",L"Cohere Dictation",MB_ICONERROR);
                return;
            }
        }
        ShowWindow(window,SW_RESTORE); SetForegroundWindow(window);
        if (fromHistory) review(0); else SetFocus(ctrl(Heard));
    }
};
} // namespace lexicon
