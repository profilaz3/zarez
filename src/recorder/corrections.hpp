#pragma once
#include <initguid.h>
#include <uiautomation.h>
#include <string>
#include <vector>

namespace correction {
using std::wstring;
template<class T> struct Ptr {
    T* p=nullptr;
    ~Ptr(){ if (p) p->Release(); }
    T* operator->() const { return p; }
};
inline bool native(HWND hwnd) {
    wchar_t cls[64]{};
    GetClassNameW(hwnd,cls,64);
    return !lstrcmpiW(cls,L"Edit") && !(GetWindowLongW(hwnd,GWL_STYLE)&ES_PASSWORD);
}
inline bool message(HWND w,UINT id,WPARAM a,LPARAM b,DWORD_PTR& result) {
    return SendMessageTimeoutW(w,id,a,b,SMTO_ABORTIFHUNG|SMTO_BLOCK,250,&result)!=0;
}
inline bool nativeSuffix(HWND w,const wstring& old,DWORD& caret) {
    DWORD_PTR n=0;
    DWORD end=0;
    if (!message(w,EM_GETSEL,WPARAM(&caret),LPARAM(&end),n) || caret!=end || caret<old.size() ||
        !message(w,WM_GETTEXTLENGTH,0,0,n) || n>2000000 || caret>n) return false;
    std::vector<wchar_t> buf(n+1);
    return message(w,WM_GETTEXT,buf.size(),LPARAM(buf.data()),n) && n>=caret &&
        old.compare(0,old.size(),buf.data()+caret-old.size(),old.size())==0;
}
inline bool replace(HWND w,const wstring& old,const wstring& text) {
    DWORD_PTR n=0;
    if (!old.empty()) {
        DWORD caret=0;
        if (!nativeSuffix(w,old,caret) || !message(w,EM_SETSEL,caret-old.size(),caret,n)) return false;
    }
    return message(w,EM_REPLACESEL,TRUE,LPARAM(text.c_str()),n);
}
// For non-Edit controls, use the accessibility provider to verify the
// actual text next to a collapsed caret. Never guess a Backspace count.
inline bool exactRange(const wstring& old,bool select) {
    if (old.empty() || old.size()>65535) return false;
    Ptr<IUIAutomation> api;
    Ptr<IUIAutomationElement> field;
    Ptr<IUIAutomationTextPattern> pattern;
    Ptr<IUIAutomationTextRangeArray> selection;
    Ptr<IUIAutomationTextRange> range;
    BOOL password=TRUE;
    int count=0,delta=0;
    if (FAILED(CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,
        IID_IUIAutomation,(void**)&api.p)) || !api.p ||
        FAILED(api->GetFocusedElement(&field.p)) || !field.p ||
        FAILED(field->get_CurrentIsPassword(&password)) || password ||
        FAILED(field->GetCurrentPatternAs(UIA_TextPatternId,IID_IUIAutomationTextPattern,(void**)&pattern.p)) || !pattern.p ||
        FAILED(pattern->GetSelection(&selection.p)) || !selection.p ||
        FAILED(selection->get_Length(&count)) || count!=1 ||
        FAILED(selection->GetElement(0,&range.p)) || !range.p ||
        FAILED(range->CompareEndpoints(TextPatternRangeEndpoint_Start,range.p,TextPatternRangeEndpoint_End,&delta)) || delta ||
        FAILED(range->MoveEndpointByUnit(TextPatternRangeEndpoint_Start,TextUnit_Character,-int(old.size()),&delta))) return false;
    BSTR actual=nullptr;
    if (FAILED(range->GetText(-1,&actual)) || !actual) return false;
    bool match=old.compare(0,old.size(),actual,SysStringLen(actual))==0;
    SysFreeString(actual);
    return match && (!select || SUCCEEDED(range->Select()));
}
inline bool immediatelyAfter(HWND w,const wstring& previous) {
    if (!w || previous.empty()) return false;
    DWORD caret=0;
    return native(w) ? nativeSuffix(w,previous,caret) : exactRange(previous,false);
}
}
