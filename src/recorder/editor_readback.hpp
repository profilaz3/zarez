#pragma once
#include "correction_learning.hpp"
#include "selected_text.hpp"
#include <atomic>
#include <memory>
#include <thread>

namespace spellingHints {
// Opt-in, one read at the next dictation in the same field. Never watch
// keystrokes, read the clipboard or select anything in the target app.
inline wstring readBack(HWND window,HWND field,size_t length) {
    if (!field || GetForegroundWindow()!=window || selected::focusIn(window)!=field ||
        selection::terminalWindow(selected::className(window))) return {};
    if (selected::className(field)==L"Edit" && !correction::native(field)) return {};
    if (correction::native(field)) {
        DWORD_PTR n=0;
        DWORD caret=0,end=0;
        if (!correction::message(field,EM_GETSEL,WPARAM(&caret),LPARAM(&end),n) || caret!=end || !caret) return {};
        if (!correction::message(field,EM_LINEINDEX,WPARAM(-1),0,n) || n>caret || caret-n>1024) return {};
        const size_t count=caret-n;
        wchar_t text[1025]{};
        text[0]=wchar_t(count);
        if (!correction::message(field,EM_LINEFROMCHAR,caret,0,n) ||
            !correction::message(field,EM_GETLINE,n,LPARAM(text),n) || n!=count || !correction::native(field)) return {};
        const size_t take=std::min(count,length);
        return wstring(text+count-take,take);
    }
    using correction::Ptr;
    Ptr<IUIAutomation> api;
    Ptr<IUIAutomationElement> current;
    Ptr<IUIAutomationTextPattern> pattern;
    Ptr<IUIAutomationTextRangeArray> ranges;
    Ptr<IUIAutomationTextRange> range;
    BOOL password=TRUE;int pid=0,count=0,delta=0;DWORD expected=0;
    GetWindowThreadProcessId(field,&expected);
    if (FAILED(CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,IID_IUIAutomation,(void**)&api.p)) || !api.p ||
        FAILED(api->GetFocusedElement(&current.p)) || !current.p ||
        FAILED(current->get_CurrentProcessId(&pid)) || DWORD(pid)!=expected ||
        FAILED(current->get_CurrentIsPassword(&password)) || password) return {};
    BSTR name=nullptr;
    if (FAILED(current->get_CurrentClassName(&name)) || !name) return {};
    const bool terminal=selection::terminalElement(name);
    SysFreeString(name);
    if (terminal ||
        FAILED(current->GetCurrentPatternAs(UIA_TextPatternId,IID_IUIAutomationTextPattern,(void**)&pattern.p)) || !pattern.p ||
        FAILED(pattern->GetSelection(&ranges.p)) || !ranges.p || FAILED(ranges->get_Length(&count)) || count!=1 ||
        FAILED(ranges->GetElement(0,&range.p)) || !range.p ||
        FAILED(range->CompareEndpoints(TextPatternRangeEndpoint_Start,range.p,TextPatternRangeEndpoint_End,&delta)) || delta ||
        FAILED(range->MoveEndpointByUnit(TextPatternRangeEndpoint_Start,TextUnit_Character,-int(length),&delta))) return {};
    BSTR text=nullptr;
    if (FAILED(range->GetText(int(length)+1,&text)) || !text) return {};
    wstring snippet(text,SysStringLen(text));SysFreeString(text);
    return snippet;
}
class Readback {
    struct Pending {
        Change change;
        unsigned id=0;
        std::atomic<bool> ready{false};
    };
    std::shared_ptr<Pending> work;
    uint64_t when=0;
public:
    void cancel() { work.reset(); }
    void start(HWND window,HWND field,unsigned id,const wstring& before) {
        if (before.size()<12 || before.size()>500 || work) return;
        work=std::make_shared<Pending>();when=GetTickCount64();
        try {
            std::thread([out=work,window,field,id,before] {
                auto com=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
                try {
                    auto snippet=readBack(window,field,before.size()+44);
                    if (GetForegroundWindow()==window && selected::focusIn(window)==field) {
                        out->change=inField(before,snippet);
                        out->id=id;
                    }
                } catch (...) {}
                if (SUCCEEDED(com)) CoUninitialize();
                out->ready=true;
            }).detach();
        } catch (...) { cancel(); }
    }
    bool take(Suggestions& hints,const dictionary::Book& book) {
        if (!work) return false;
        if (GetTickCount64()-when>3000) cancel();
        if (!work || !work->ready) return false;
        auto item=std::move(work);
        return hints.editors && hints.add(item->change,item->id,book);
    }
};
}
