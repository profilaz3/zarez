#define NOMINMAX
#define _UNICODE
#include "studio/vendor/webview.h"
#include <wrl/client.h>
#include <atomic>
#include <deque>
#include "desktop.hpp"

namespace desktop {
using Microsoft::WRL::ComPtr;
using Loader=webview::detail::mswebview2::loader;
HWND window=nullptr;
namespace {
HWND owner=nullptr;
ComPtr<ICoreWebView2Controller> controller;
ComPtr<ICoreWebView2> page;
unsigned generation=0;
wstring destination;
std::deque<wstring> pending;
bool loaded=false;
constexpr unsigned error=WM_APP+17;
Loader& loader() { static Loader l; return l; }

template<class Interface,class First,class Second>
struct Callback final: Interface {
    std::atomic<ULONG> refs{1};
    IID iid;
    std::function<void(First,Second)> fn;
    unsigned token=generation;
    Callback(REFIID type,std::function<void(First,Second)> f):iid(type),fn(std::move(f)){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id,void** out) override {
        if (!out) return E_POINTER;
        *out=nullptr;
        if (id!=iid && id!=IID_IUnknown) return E_NOINTERFACE;
        *out=static_cast<Interface*>(this); AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override { ULONG n=--refs; if (!n) delete this; return n; }
    HRESULT STDMETHODCALLTYPE Invoke(First a,Second b) override {
        if (token==generation && window) fn(a,b);
        return S_OK;
    }
};
template<class I,class A,class B>
ComPtr<I> listener(REFIID iid,void (*fn)(A,B)) {
    ComPtr<I> obj;
    obj.Attach(new Callback<I,A,B>(iid,fn));
    return obj;
}
#define LISTENER(type,fn) listener<type>(IID_##type,fn)
void fail() { if (window) PostMessageW(window,error,0,0); }
void resize() {
    if (!controller) return;
    RECT rect{};
    GetClientRect(window,&rect);
    controller->put_Bounds(rect);
    controller->put_IsVisible(!IsIconic(window));
}
bool local(LPWSTR uri) {
    bool valid=uri && !lstrcmpW(uri,L"about:blank");
    CoTaskMemFree(uri);
    return valid;
}
void receive(ICoreWebView2*,ICoreWebView2WebMessageReceivedEventArgs* e) {
    LPWSTR source=nullptr,raw=nullptr;
    if (FAILED(e->get_Source(&source)) || !local(source)) return;
    if (FAILED(e->TryGetWebMessageAsString(&raw)) || !raw) return;
    if (wcslen(raw)<=512000 && pending.size()<32 && PostMessageW(owner,action,generation,0)) {
        pending.emplace_back(raw);
        if (pending.back()==L"init") {
            loaded=true;
            send(L"{\"page\":\""+destination+L"\"}");
        }
    }
    CoTaskMemFree(raw);
}
void blockNavigation(ICoreWebView2*,ICoreWebView2NavigationStartingEventArgs* e) {
    LPWSTR uri=nullptr;
    if (loaded || FAILED(e->get_Uri(&uri)) || !local(uri)) e->put_Cancel(TRUE);
}
void blockPopup(ICoreWebView2*,ICoreWebView2NewWindowRequestedEventArgs* e) { e->put_Handled(TRUE); }
void controllerCreated(HRESULT hr,ICoreWebView2Controller* created) {
    if (FAILED(hr) || !created) { fail(); return; }
    controller=created;
    if (FAILED(controller->get_CoreWebView2(page.GetAddressOf())) || !page) { fail(); return; }
    ComPtr<ICoreWebView2Controller4> newer;
    if (SUCCEEDED(controller->QueryInterface(IID_ICoreWebView2Controller4,
        reinterpret_cast<void**>(newer.GetAddressOf())))) newer->put_AllowExternalDrop(FALSE);
    ComPtr<ICoreWebView2Settings> settings;
    if (SUCCEEDED(page->get_Settings(settings.GetAddressOf())) && settings) {
        settings->put_AreDevToolsEnabled(FALSE);
        settings->put_AreDefaultContextMenusEnabled(FALSE);
        settings->put_IsStatusBarEnabled(FALSE);
        settings->put_AreHostObjectsAllowed(FALSE);
        settings->put_IsZoomControlEnabled(FALSE);
        settings->put_IsWebMessageEnabled(TRUE);
        ComPtr<ICoreWebView2Settings4> privacy;
        if (SUCCEEDED(settings->QueryInterface(IID_ICoreWebView2Settings4,
            reinterpret_cast<void**>(privacy.GetAddressOf())))) {
            privacy->put_IsGeneralAutofillEnabled(FALSE);
            privacy->put_IsPasswordAutosaveEnabled(FALSE);
        }
    }
    EventRegistrationToken t{};
    if (FAILED(page->add_WebMessageReceived(LISTENER(ICoreWebView2WebMessageReceivedEventHandler,receive).Get(),&t)) ||
        FAILED(page->add_NavigationStarting(LISTENER(ICoreWebView2NavigationStartingEventHandler,blockNavigation).Get(),&t)) ||
        FAILED(page->add_NewWindowRequested(LISTENER(ICoreWebView2NewWindowRequestedEventHandler,blockPopup).Get(),&t))) {
        fail(); return;
    }
    HRSRC r=FindResourceW(nullptr,MAKEINTRESOURCEW(20),RT_RCDATA);
    auto handle=r?LoadResource(nullptr,r):nullptr;
    auto bytes=handle?static_cast<const char*>(LockResource(handle)):nullptr;
    int n=r?int(SizeofResource(nullptr,r)):0;
    if (!bytes || !n) { fail(); return; }
    wstring doc(n,L'\0');
    int chars=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,bytes,n,doc.data(),n);
    doc.resize(chars);
    resize();
    if (!chars || FAILED(page->NavigateToString(doc.c_str()))) { fail(); return; }
    if (GetForegroundWindow()==window) controller->MoveFocus(COREWEBVIEW2_MOVE_FOCUS_REASON_PROGRAMMATIC);
}
void environmentCreated(HRESULT hr,ICoreWebView2Environment* env) {
    if (FAILED(hr) || !env || FAILED(env->CreateCoreWebView2Controller(window,
        LISTENER(ICoreWebView2CreateCoreWebView2ControllerCompletedHandler,controllerCreated).Get()))) fail();
}
#undef LISTENER
LRESULT CALLBACK proc(HWND h,UINT msg,WPARAM wp,LPARAM lp) {
    switch(msg) {
    case WM_APPCOMMAND:
        if (SendMessageW(owner,msg,wp,lp)) return TRUE;
        break;
    case WM_SIZE: resize(); return 0;
    case WM_MOVE: if (controller) controller->NotifyParentWindowPositionChanged(); break;
    case WM_SETFOCUS:
        if (controller) controller->MoveFocus(COREWEBVIEW2_MOVE_FOCUS_REASON_PROGRAMMATIC);
        break;
    case WM_GETMINMAXINFO:
        reinterpret_cast<MINMAXINFO*>(lp)->ptMinTrackSize={560,500}; return 0;
    case WM_TIMER: if (wp==1 && !loaded) fail(); KillTimer(h,1); return 0;
    case error:
        DestroyWindow(h);
        PostMessageW(owner,unavailable,0,0);
        return 0;
    case WM_DESTROY:
        ++generation; window=nullptr; loaded=false; pending.clear();
        if (controller) controller->Close();
        page.Reset(); controller.Reset();
        PostMessageW(owner,closed,0,0);
        return 0;
    }
    return DefWindowProcW(h,msg,wp,lp);
}
} // namespace
bool ready() { return window && loaded && page; }
bool take(WPARAM token,wstring& request) {
    if (!ready() || token!=generation || pending.empty()) return false;
    request=std::move(pending.front());
    pending.pop_front();
    return true;
}
void send(const wstring& json) { if (ready()) page->PostWebMessageAsJson(json.c_str()); }
void close() { if (window) DestroyWindow(window); }
bool openCard(HWND) { return false; }
void sendCard(const wstring&) {}
void closeCard() {}
bool takeCard(WPARAM,wstring&) { return false; }
bool installed() {
    LPWSTR version=nullptr;
    auto hr=loader().get_available_browser_version_string(nullptr,&version);
    bool found=SUCCEEDED(hr) && version && version[0];
    CoTaskMemFree(version);
    return found;
}
void open(HWND host,const wstring& route) {
    owner=host;
    destination=route;
    if (window) {
        if (IsIconic(window)) ShowWindow(window,SW_RESTORE);
        SetForegroundWindow(window);
        send(L"{\"page\":\""+route+L"\"}");
        return;
    }
    auto inst=GetModuleHandleW(nullptr);
    WNDCLASSW wc{};
    wc.hInstance=inst; wc.lpfnWndProc=proc; wc.lpszClassName=L"CohereWorkspace";
    wc.hIcon=LoadIconW(inst,MAKEINTRESOURCEW(1)); wc.hCursor=LoadCursorW(nullptr,IDC_ARROW);
    wc.hbrBackground=HBRUSH(COLOR_WINDOW+1);
    RegisterClassW(&wc);
    RECT area{};
    SystemParametersInfoW(SPI_GETWORKAREA,0,&area,0);
    auto dc=GetDC(nullptr); auto dpi=GetDeviceCaps(dc,LOGPIXELSY); ReleaseDC(nullptr,dc);
    int w=std::min(int(area.right-area.left-28),MulDiv(1180,dpi,96));
    int h=std::min(int(area.bottom-area.top-36),MulDiv(848,dpi,96));
    ++generation;
    window=CreateWindowW(wc.lpszClassName,L"Cohere Dictation",WS_OVERLAPPEDWINDOW|WS_CLIPCHILDREN,
        (area.left+area.right-w)/2,(area.top+area.bottom-h)/2,w,h,nullptr,nullptr,inst,nullptr);
    if (!window) { PostMessageW(host,unavailable,0,0); return; }
    ShowWindow(window,SW_SHOWNORMAL); SetForegroundWindow(window);
    wchar_t path[MAX_PATH]{};
    if (FAILED(SHGetFolderPathW(nullptr,CSIDL_LOCAL_APPDATA|CSIDL_FLAG_CREATE,nullptr,0,path))) { fail(); return; }
    wstring folder=wstring(path)+L"\\CohereDictation";
    CreateDirectoryW(folder.c_str(),nullptr);
    folder+=L"\\View";
    SetTimer(window,1,20000,nullptr);
    if (FAILED(loader().create_environment_with_options(nullptr,folder.c_str(),nullptr,
        listener<ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler>(
            IID_ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler,environmentCreated).Get()))) fail();
}
} // namespace desktop
