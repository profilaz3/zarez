// Windows-only integration test. Substitute only the WinRT activation factory.
// Exercise the recorder's real callback, message queue, registration and
// teardown even on environments without a running system media service.
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <cassert>
#include <cstdio>
HRESULT WINAPI testFactory(HSTRING,REFIID,void**);
#define RoGetActivationFactory testFactory
#include "media_buttons.cpp"
#undef RoGetActivationFactory

namespace test {
using namespace media_buttons::abi;
using Microsoft::WRL::ComPtr;
using buttons::Signal;
using buttons::Code;
HWND owner;

template<class Interface> struct Fake : Interface {
    ULONG refs=1;
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID,void**) override { return E_NOINTERFACE; }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override { assert(refs>1); return --refs; }
    HRESULT STDMETHODCALLTYPE GetIids(ULONG*,IID**) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetRuntimeClassName(HSTRING*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetTrustLevel(TrustLevel*) override { return E_NOTIMPL; }
};
struct Event : Fake<Args> {
    Button value;
    HRESULT STDMETHODCALLTYPE get_Button(Button* out) override { *out=value; return S_OK; }
};
struct Session : Fake<Controls> {
    Status state=Status::Closed;
    ComPtr<Handler> listener;
    unsigned adds=0,removes=0;
    bool rejectNext=false;
    HRESULT STDMETHODCALLTYPE get_PlaybackStatus(Status* out) override { *out=state; return S_OK; }
    HRESULT STDMETHODCALLTYPE put_PlaybackStatus(Status s) override { state=s; return S_OK; }
    HRESULT STDMETHODCALLTYPE get_DisplayUpdater(Display**) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE get_SoundLevel(int*) override { return E_NOTIMPL; }
#define PROP(n) \
    boolean n##Enabled=false; \
    HRESULT STDMETHODCALLTYPE get_Is##n##Enabled(boolean* b) override { *b=n##Enabled;return S_OK; } \
    HRESULT STDMETHODCALLTYPE put_Is##n##Enabled(boolean b) override { n##Enabled=b;return S_OK; }
    PROP() PROP(Play) PROP(Stop) PROP(Pause) PROP(Record) PROP(FastForward)
    PROP(Rewind) PROP(Previous) PROP(Next) PROP(ChannelUp) PROP(ChannelDown)
#undef PROP
    HRESULT STDMETHODCALLTYPE add_ButtonPressed(Handler* handler,EventRegistrationToken* t) override {
        if (rejectNext) { rejectNext=false; return E_NOTIMPL; }
        assert(!listener);
        void* typed=nullptr;
        assert(handler->QueryInterface(handlerId,&typed)==S_OK && typed==handler);
        static_cast<Handler*>(typed)->Release();
        listener=handler;
        t->value=++adds;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE remove_ButtonPressed(EventRegistrationToken t) override {
        assert(listener && t.value==adds);
        listener.Reset(); ++removes;
        return S_OK;
    }
    MSG send(Button button) {
        assert(listener);
        Event e;
        e.value=button;
        assert(listener->Invoke(this,&e)==S_OK);
        MSG m{};
        using media_buttons::message;
        assert(PeekMessageW(&m,owner,message,message,PM_REMOVE));
        return m;
    }
} session;
struct Factory : Fake<ISystemMediaTransportControlsInterop> {
    HRESULT STDMETHODCALLTYPE GetForWindow(HWND h,REFIID iid,void** out) override {
        assert(owner==h && iid==controlsId);
        *out=static_cast<Controls*>(&session);
        session.AddRef();
        return S_OK;
    }
} factory;
void expect(Button button,Code code,Signal signal=Signal::Toggle) {
    auto m=session.send(button);
    Signal s{};
    Code k=0;
    assert(media_buttons::decode(m.wParam,m.lParam,k,s) && k==code && signal==s);
}
void rejected(MSG m) {
    Signal s{};
    Code k=0;
    assert(!media_buttons::decode(m.wParam,m.lParam,k,s));
}
} // namespace test

HRESULT WINAPI testFactory(HSTRING id,REFIID iid,void** out) {
    assert(!wcscmp(WindowsGetStringRawBuffer(id,nullptr),L"Windows.Media.SystemMediaTransportControls"));
    assert(iid==__uuidof(ISystemMediaTransportControlsInterop));
    *out=static_cast<ISystemMediaTransportControlsInterop*>(&test::factory);
    test::factory.AddRef();
    return S_OK;
}
int main() {
    using namespace test;
    using media_buttons::update;
    using media_buttons::ready;
    using media_buttons::bit;
    assert(SUCCEEDED(CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED)));
    owner=CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE,L"STATIC",L"Test",WS_POPUP,
        0,0,1,1,nullptr,nullptr,GetModuleHandleW(nullptr),nullptr);
    assert(owner && !ready());
    update(owner,0,false,false);
    assert(!ready() && session.adds==0);
    update(owner,15,false,true);
    assert(ready() && session.Enabled && session.state==Status::Paused);
    assert(session.PlayEnabled && session.PauseEnabled && session.NextEnabled && session.PreviousEnabled && session.StopEnabled);
    expect(Button::Play,buttons::play,Signal::Play);
    expect(Button::Pause,buttons::play,Signal::Pause);
    expect(Button::Stop,buttons::stop);
    expect(Button::Next,buttons::next);
    expect(Button::Previous,buttons::previous);
    rejected(session.send(Button::Record));
    auto stale=session.send(Button::Play);
    update(owner,bit(buttons::play),false,false);
    assert(session.adds==2 && session.removes==1);
    rejected(stale);
    rejected(session.send(Button::Next));
    assert(session.PlayEnabled && session.PauseEnabled && !session.NextEnabled && !session.PreviousEnabled && !session.StopEnabled);
    expect(Button::Play,buttons::play,Signal::Play);
    update(owner,bit(buttons::play),true,false);
    assert(session.state==Status::Playing && session.adds==2);
    expect(Button::Pause,buttons::play,Signal::Pause);
    auto late=session.send(Button::Pause);
    update(owner,0,false,false);
    assert(!ready() && !session.Enabled && session.state==Status::Closed);
    rejected(late);
    session.rejectNext=true;
    update(owner,15,false,true);
    assert(!ready());
    Code code=0;
    Signal signal=Signal::Play;
    assert(media_buttons::appCommand(MAKELPARAM(0,APPCOMMAND_MEDIA_PLAY_PAUSE),code,signal));
    assert(code==buttons::play && signal==Signal::Toggle);
    assert(media_buttons::appCommand(MAKELPARAM(0,APPCOMMAND_MEDIA_PAUSE),code,signal));
    assert(code==buttons::play && signal==Signal::Pause);
    update(owner,bit(buttons::stop),true,false);
    assert(ready() && session.StopEnabled && !session.PlayEnabled && !session.PauseEnabled);
    media_buttons::shutdown();
    assert(session.adds==session.removes && !session.listener && session.refs==1 && factory.refs==1);
    DestroyWindow(owner);
    CoUninitialize();
    puts("Simulated Windows media session and real event queue passed.");
}
