#pragma once
#include <array>
#include <functional>
#include <memory>
#include <thread>
#include <utility>
#include <shlwapi.h>
#include "corrections.hpp"
#include "selection.hpp"

// Reads and replaces the selection of another app. Everything runs on the
// recorder's window thread except accessibility queries: a slow provider
// must never hold up the keyboard hook, which lives on the same thread.
namespace selected {
using std::wstring;
constexpr UINT Answered=WM_APP+24, Timer=13;

struct Reading {
    enum class Editable { Unknown, Yes, No };
    wstring text;
    Editable editable=Editable::Unknown;
    bool password=false,terminal=false,busy=false;
    // A terminal can run what it receives and Java editors share one window
    // class with their terminals. Those selections always get a preview.
    bool direct=true;
    bool replaceable() const { return direct && !terminal && editable!=Editable::No; }
};
inline wstring className(HWND w) {
    wchar_t name[128]{};
    if (w) GetClassNameW(w,name,128);
    return name;
}
inline HWND focusIn(HWND w) {
    GUITHREADINFO info{sizeof(info)};
    return w && GetGUIThreadInfo(GetWindowThreadProcessId(w,nullptr),&info)?info.hwndFocus:nullptr;
}
inline bool held(std::initializer_list<int> keys) {
    for (int k:keys) if (GetAsyncKeyState(k)&0x8000) return true;
    return false;
}
// Ctrl+Insert copies like Ctrl+C but never interrupts a running command.
inline bool sendChord(WORD key,bool extended) {
    INPUT keys[4]{};
    for (auto& k:keys) k.type=INPUT_KEYBOARD;
    keys[0].ki.wVk=keys[3].ki.wVk=VK_LCONTROL;
    keys[1].ki.wVk=keys[2].ki.wVk=key;
    keys[1].ki.dwFlags=extended?KEYEVENTF_EXTENDEDKEY:0;
    keys[2].ki.dwFlags=keys[1].ki.dwFlags|KEYEVENTF_KEYUP;
    keys[3].ki.dwFlags=KEYEVENTF_KEYUP;
    for (auto& k:keys) k.ki.wScan=WORD(MapVirtualKeyW(k.ki.wVk,MAPVK_VK_TO_VSC));
    return SendInput(4,keys,sizeof(INPUT))==4;
}

inline bool openClipboard(HWND owner) {
    for (int i=0;i<5;++i) {
        if (OpenClipboard(owner)) return true;
        Sleep(8);
    }
    return false;
}
// What the user had on the clipboard, in every format held in memory. GDI
// handles are left out because Windows derives them from these formats.
class Saved {
    std::vector<std::pair<UINT,std::vector<BYTE>>> items;
    static bool memory(UINT f) {
        return f && f!=CF_BITMAP && f!=CF_METAFILEPICT && f!=CF_PALETTE && f!=CF_ENHMETAFILE &&
            !(f>=CF_OWNERDISPLAY && f<=CF_DSPENHMETAFILE) && !(f>=CF_PRIVATEFIRST && f<=CF_GDIOBJLAST);
    }
public:
    static void put(UINT format,const void* data,size_t bytes) {
        auto block=GlobalAlloc(GMEM_MOVEABLE,bytes);
        if (!block) return;
        if (auto p=GlobalLock(block)) {
            memcpy(p,data,bytes);
            GlobalUnlock(block);
            if (SetClipboardData(format,block)) return;
        }
        GlobalFree(block);
    }
    // Ask clipboard history and sync tools to ignore a temporary value.
    static void exclude() {
        const DWORD no=0;
        for (auto name:{L"ExcludeClipboardContentFromMonitorProcessing",L"CanIncludeInClipboardHistory",L"CanUploadToCloudClipboard"})
            put(RegisterClipboardFormatW(name),&no,sizeof(no));
    }
    bool take(HWND owner) {
        items.clear();
        // Reading from an app that hangs would freeze the keyboard with it.
        const auto from=GetClipboardOwner();
        if ((from && IsHungAppWindow(from)) || !openClipboard(owner)) return false;
        size_t total=0;
        for (UINT f=EnumClipboardFormats(0);f;f=EnumClipboardFormats(f)) {
            if (!memory(f)) continue;
            auto block=GetClipboardData(f);
            const auto bytes=block?GlobalSize(block):0;
            if (!bytes || total+bytes>256u*1024*1024) continue;
            if (auto p=static_cast<const BYTE*>(GlobalLock(block))) {
                items.emplace_back(f,std::vector<BYTE>(p,p+bytes));
                total+=bytes;
                GlobalUnlock(block);
            }
        }
        CloseClipboard();
        return true;
    }
    void restore(HWND owner) {
        if (!openClipboard(owner)) return;
        EmptyClipboard();
        for (auto& item:items) put(item.first,item.second.data(),item.second.size());
        if (!items.empty()) exclude();
        CloseClipboard();
        items.clear();
    }
};
inline wstring clipboardText(bool& wholeLine) {
    wstring text;
    wchar_t name[128];
    for (UINT f=EnumClipboardFormats(0);f;f=EnumClipboardFormats(f)) {
        if (f<0xc000 || !GetClipboardFormatNameW(f,name,128)) continue;
        if (selection::lineCopy(name)) wholeLine=true;
        if (wcsstr(name,L"Web Custom MIME Data Format")) {
            auto block=GetClipboardData(f);
            if (auto p=block?static_cast<const char*>(GlobalLock(block)):nullptr) {
                wholeLine=wholeLine || selection::emptyWebCopy(p,GlobalSize(block));
                GlobalUnlock(block);
            }
        }
    }
    auto block=GetClipboardData(CF_UNICODETEXT);
    if (auto p=block?static_cast<const wchar_t*>(GlobalLock(block)):nullptr) {
        const auto limit=GlobalSize(block)/sizeof(wchar_t);
        text.assign(p,wcsnlen(p,std::min(limit,selection::maxText+1)));
        GlobalUnlock(block);
    }
    return text;
}

// Runs on its own thread.
inline Reading query(DWORD process) {
    using correction::Ptr;
    Reading out;
    Ptr<IUIAutomation> api;
    Ptr<IUIAutomationElement> field;
    BOOL password=FALSE;
    int pid=0,count=0;
    if (FAILED(CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,IID_IUIAutomation,(void**)&api.p)) || !api.p ||
        FAILED(api->GetFocusedElement(&field.p)) || !field.p ||
        FAILED(field->get_CurrentProcessId(&pid)) || DWORD(pid)!=process) return out;
    out.password=SUCCEEDED(field->get_CurrentIsPassword(&password)) && password;
    if (out.password) return out;
    BSTR text=nullptr;
    if (SUCCEEDED(field->get_CurrentClassName(&text)) && text) {
        out.terminal=selection::terminalElement(text);
        SysFreeString(text);
        text=nullptr;
    }
    Ptr<IUIAutomationValuePattern> value;
    BOOL locked=FALSE;
    if (SUCCEEDED(field->GetCurrentPatternAs(UIA_ValuePatternId,IID_IUIAutomationValuePattern,(void**)&value.p)) && value.p &&
        SUCCEEDED(value->get_CurrentIsReadOnly(&locked)))
        out.editable=locked?Reading::Editable::No:Reading::Editable::Yes;
    Ptr<IUIAutomationTextPattern> pattern;
    Ptr<IUIAutomationTextRangeArray> ranges;
    Ptr<IUIAutomationTextRange> range;
    if (FAILED(field->GetCurrentPatternAs(UIA_TextPatternId,IID_IUIAutomationTextPattern,(void**)&pattern.p)) || !pattern.p ||
        FAILED(pattern->GetSelection(&ranges.p)) || !ranges.p || FAILED(ranges->get_Length(&count)) || count!=1 ||
        FAILED(ranges->GetElement(0,&range.p)) || !range.p ||
        FAILED(range->GetText(int(selection::maxText)+1,&text)) || !text) return out;
    out.text.assign(text,SysStringLen(text));
    SysFreeString(text);
    VARIANT only;
    VariantInit(&only);
    if (SUCCEEDED(range->GetAttributeValue(40015 /* UIA_IsReadOnlyAttributeId */,&only)) && only.vt==VT_BOOL)
        out.editable=only.boolVal?Reading::Editable::No:Reading::Editable::Yes;
    VariantClear(&only);
    return out;
}

// One reading at a time: a direct message for plain Windows fields, then
// accessibility, then a copy with the user's clipboard put back.
class Reader {
    struct Shared { Reading reading; };
    enum class Step { Idle, Query, Keys, Copy } step=Step::Idle;
    HWND owner=nullptr,window=nullptr,field=nullptr;
    unsigned id=0;
    uint64_t since=0;
    DWORD sequence=0;
    std::shared_ptr<Shared> pending;
    Reading reading;
    bool rich=false;
    Saved saved;
    std::function<void(Reading)> done;
    bool there() const { return GetForegroundWindow()==window && focusIn(window)==field; }
    void next(Step to) { step=to; since=GetTickCount64(); }
    void finish() {
        KillTimer(owner,Timer);
        step=Step::Idle;
        ++id;
        pending.reset();
        if (!selection::plain(reading.text)) reading.text.clear();
        auto call=std::move(done);
        done=nullptr;
        if (call) call(std::move(reading));
    }
    bool nativeField() {
        const auto cls=className(field);
        rich=StrStrIW(cls.c_str(),L"richedit")!=nullptr;
        if (!rich && lstrcmpiW(cls.c_str(),L"Edit")) return false;
        const auto style=GetWindowLongW(field,GWL_STYLE);
        reading.password=(style&ES_PASSWORD)!=0;
        reading.editable=style&ES_READONLY?Reading::Editable::No:Reading::Editable::Yes;
        // Offsets in rich text do not match its plain text.
        if (rich) return reading.password;
        DWORD from=0,to=0;
        DWORD_PTR n=0;
        if (reading.password || !correction::message(field,EM_GETSEL,WPARAM(&from),LPARAM(&to),n) || from>=to ||
            !correction::message(field,WM_GETTEXTLENGTH,0,0,n) || n>4000000 || to>n) return true;
        std::vector<wchar_t> all(n+1);
        if (correction::message(field,WM_GETTEXT,all.size(),LPARAM(all.data()),n) && n>=to)
            reading.text.assign(all.data()+from,std::min<size_t>(to-from,selection::maxText+1));
        return true;
    }
public:
    bool active() const { return step!=Step::Idle; }
    void start(HWND host,HWND from,HWND focus,std::function<void(Reading)> then) {
        cancel();
        owner=host;window=from;field=focus;done=std::move(then);
        reading={};rich=false;
        const auto cls=className(window);
        reading.terminal=selection::terminalWindow(cls);
        reading.direct=cls.rfind(L"SunAwt",0)!=0;
        if (!window) { finish(); return; }
        if (nativeField()) { finish(); return; }
        DWORD pid=0;
        GetWindowThreadProcessId(field?field:window,&pid);
        pending=std::make_shared<Shared>();
        next(Step::Query);
        SetTimer(owner,Timer,20,nullptr);
        try {
            std::thread([shared=pending,host,token=id,pid] {
                const auto com=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
                shared->reading=query(pid);
                if (SUCCEEDED(com)) CoUninitialize();
                PostMessageW(host,Answered,token,0);
            }).detach();
        } catch (...) { pending.reset(); next(Step::Keys); }
    }
    void answered(WPARAM token) {
        if (step!=Step::Query || token!=id || !pending) return;
        const bool terminal=reading.terminal,direct=reading.direct;
        const auto editable=reading.editable;
        reading=std::move(pending->reading);
        if (reading.editable==Reading::Editable::Unknown) reading.editable=editable;
        reading.terminal=reading.terminal || terminal;
        reading.direct=direct;
        // Only a copy can read some editors. Never send keys to a shell.
        if (reading.password || reading.terminal || (!selection::blank(reading.text) && selection::plain(reading.text))) finish();
        else { reading.text.clear(); next(Step::Keys); }
    }
    void tick() {
        const auto waited=GetTickCount64()-since;
        if (step==Step::Query) {
            if (waited<900) return;
            ++id; // The provider can still answer. Nobody is listening.
            pending.reset();
            if (reading.terminal) finish(); else next(Step::Keys);
            return;
        }
        if (step==Step::Keys) {
            if (!there() || waited>2000) { finish(); return; }
            if (held({VK_SHIFT,VK_MENU,VK_LWIN,VK_RWIN})) return;
            if (!saved.take(owner)) { reading.busy=true; finish(); return; }
            sequence=GetClipboardSequenceNumber();
            // Do not wait for the field. Emptying the clipboard makes it ask the
            // last owner, and after a restore that is this thread.
            if (rich?!PostMessageW(field,WM_COPY,0,0):!sendChord(VK_INSERT,true)) { finish(); return; }
            next(Step::Copy);
            return;
        }
        if (step!=Step::Copy) return;
        const bool changed=GetClipboardSequenceNumber()!=sequence;
        if (!changed) { if (waited>700) finish(); return; }
        if (!OpenClipboard(owner)) { if (waited>1500) { saved.restore(owner); finish(); } return; }
        bool wholeLine=false;
        auto text=clipboardText(wholeLine);
        CloseClipboard();
        // Some apps empty the clipboard first and add the text a moment later.
        if (text.empty() && waited<700) return;
        saved.restore(owner);
        if (!wholeLine) reading.text=std::move(text);
        finish();
    }
    void cancel() {
        if (step==Step::Idle) return;
        if (step==Step::Copy && GetClipboardSequenceNumber()!=sequence) saved.restore(owner);
        KillTimer(owner,Timer);
        ++id;
        step=Step::Idle;
        pending.reset();
        done=nullptr;
    }
};

// Replaces the selection, or inserts at the caret. A paste is one undo step
// in every editor. The text is rendered on request, so we know when the app
// took it and never put the old clipboard back too early.
class Paster {
    enum class Step { Idle, Keys, Sent } step=Step::Idle;
    HWND owner=nullptr,window=nullptr,field=nullptr;
    wstring text;
    uint64_t since=0,taken=0;
    Saved saved;
    std::function<void(bool)> done;
    void finish(bool ok) {
        KillTimer(owner,Timer);
        step=Step::Idle;
        text.clear();
        auto call=std::move(done);
        done=nullptr;
        if (call) call(ok);
    }
public:
    bool active() const { return step!=Step::Idle; }
    void start(HWND host,HWND to,HWND focus,const wstring& value,std::function<void(bool)> then) {
        if (active()) { if (then) then(false); return; }
        owner=host;window=to;field=focus;done=std::move(then);
        text=selection::windowsLines(value);
        taken=0;
        if (!window || GetForegroundWindow()!=window || focusIn(window)!=field) { finish(false); return; }
        if (correction::native(field)) {
            const auto style=GetWindowLongW(field,GWL_STYLE);
            finish(!(style&ES_READONLY) && (text.find(L'\n')==wstring::npos || style&ES_MULTILINE) &&
                   correction::replace(field,L"",text));
            return;
        }
        step=Step::Keys;
        since=GetTickCount64();
        SetTimer(owner,Timer,20,nullptr);
    }
    void tick() {
        const auto now=GetTickCount64();
        if (step==Step::Keys) {
            if (GetForegroundWindow()!=window || focusIn(window)!=field || now-since>3000) { finish(false); return; }
            if (held({VK_CONTROL,VK_SHIFT,VK_MENU,VK_LWIN,VK_RWIN})) return;
            if (!saved.take(owner)) { finish(false); return; }
            if (!openClipboard(owner)) { finish(false); return; }
            EmptyClipboard();
            SetClipboardData(CF_UNICODETEXT,nullptr);
            Saved::exclude();
            CloseClipboard();
            step=Step::Sent;
            since=now;
            if (!sendChord('V',false)) { saved.restore(owner); finish(false); }
            return;
        }
        if (step!=Step::Sent || (taken?now-taken<600:now-since<4000)) return;
        // Something else on the clipboard belongs to the user now.
        if (GetClipboardOwner()==owner) saved.restore(owner);
        finish(taken!=0);
    }
    // WM_RENDERFORMAT. The clipboard is already open for the reader.
    void render(UINT format) {
        if (step!=Step::Sent || format!=CF_UNICODETEXT) return;
        Saved::put(CF_UNICODETEXT,text.c_str(),(text.size()+1)*sizeof(wchar_t));
        if (!taken) taken=GetTickCount64();
    }
    // Quitting during a paste must not leave a promise nobody can keep.
    void close() {
        if (step!=Step::Sent) return;
        if (GetClipboardOwner()==owner) saved.restore(owner);
        done=nullptr;
        finish(false);
    }
};
} // namespace selected
