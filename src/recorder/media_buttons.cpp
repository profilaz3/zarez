#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <atomic>
#include <wrl/client.h>
#include <roapi.h>
#include <winstring.h>
#include <eventtoken.h>
#include <systemmediatransportcontrolsinterop.h>
#include "media_buttons.hpp"

// Bluetooth AVRCP on Windows can use the system media session directly,
// without generating any VK_MEDIA_* event. Register only on explicit opt-in.
// No audio player, loopback or silent audio stream is needed.
namespace media_buttons {
namespace abi {
// These interfaces have external implementations in the Windows runtime.
// They must have external linkage even though the consuming code is private.

// The MinGW 11 SDK provides the Win32 interop interface but omits these
// Windows.Media contracts. These are the ABI prefixes in SDK windows.media.h,
// through the last method we call. Keep methods in Windows metadata order.
enum class Button : int { Play, Pause, Stop, Record, FastForward, Rewind, Next, Previous };
enum class Status : int { Closed=0, Playing=3, Paused=4 };
constexpr IID controlsId={0x99fa3ff4,0x1742,0x42a6,{0x90,0x2e,0x08,0x7d,0x41,0xf9,0x65,0xec}};
constexpr IID handlerId={0x0557e996,0x7b23,0x5bae,{0xaa,0x81,0xea,0x0d,0x67,0x11,0x43,0xa4}};
struct Music : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_Title(HSTRING*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_Title(HSTRING)=0;
};
struct Display : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_Type(int*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_Type(int)=0;
    virtual HRESULT STDMETHODCALLTYPE get_AppMediaId(HSTRING*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_AppMediaId(HSTRING)=0;
    virtual HRESULT STDMETHODCALLTYPE get_Thumbnail(IInspectable**)=0;
    virtual HRESULT STDMETHODCALLTYPE put_Thumbnail(IInspectable*)=0;
    virtual HRESULT STDMETHODCALLTYPE get_MusicProperties(Music**)=0;
    virtual HRESULT STDMETHODCALLTYPE get_VideoProperties(IInspectable**)=0;
    virtual HRESULT STDMETHODCALLTYPE get_ImageProperties(IInspectable**)=0;
    virtual HRESULT STDMETHODCALLTYPE CopyFromFileAsync(int,IInspectable*,IInspectable**)=0;
    virtual HRESULT STDMETHODCALLTYPE ClearAll()=0;
    virtual HRESULT STDMETHODCALLTYPE Update()=0;
};
struct Args : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_Button(Button*)=0;
};
struct Controls;
struct Handler : IUnknown {
    virtual HRESULT STDMETHODCALLTYPE Invoke(Controls*,Args*)=0;
};
struct Controls : IInspectable {
    virtual HRESULT STDMETHODCALLTYPE get_PlaybackStatus(Status*)=0;
    virtual HRESULT STDMETHODCALLTYPE put_PlaybackStatus(Status)=0;
    virtual HRESULT STDMETHODCALLTYPE get_DisplayUpdater(Display**)=0;
    virtual HRESULT STDMETHODCALLTYPE get_SoundLevel(int*)=0;
#define BUTTON_PROPERTY(name) \
    virtual HRESULT STDMETHODCALLTYPE get_Is##name##Enabled(boolean*)=0; \
    virtual HRESULT STDMETHODCALLTYPE put_Is##name##Enabled(boolean)=0;
    BUTTON_PROPERTY()
    BUTTON_PROPERTY(Play)
    BUTTON_PROPERTY(Stop)
    BUTTON_PROPERTY(Pause)
    BUTTON_PROPERTY(Record)
    BUTTON_PROPERTY(FastForward)
    BUTTON_PROPERTY(Rewind)
    BUTTON_PROPERTY(Previous)
    BUTTON_PROPERTY(Next)
    BUTTON_PROPERTY(ChannelUp)
    BUTTON_PROPERTY(ChannelDown)
#undef BUTTON_PROPERTY
    virtual HRESULT STDMETHODCALLTYPE add_ButtonPressed(Handler*,EventRegistrationToken*)=0;
    virtual HRESULT STDMETHODCALLTYPE remove_ButtonPressed(EventRegistrationToken)=0;
};

} // namespace abi
namespace {
using namespace abi;
using Microsoft::WRL::ComPtr;

struct Pressed final : Handler {
    std::atomic<ULONG> refs{1};
    const HWND owner;
    const unsigned generation;
    Pressed(HWND window,unsigned id):owner(window),generation(id){}
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID iid,void** object) override {
        if (!object) return E_POINTER;
        *object=nullptr;
        if (iid!=IID_IUnknown && iid!=handlerId && iid!=IID_IAgileObject) return E_NOINTERFACE;
        *object=static_cast<Handler*>(this);
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override {
        auto count=--refs;
        if (!count) delete this;
        return count;
    }
    HRESULT STDMETHODCALLTYPE Invoke(Controls*,Args* args) override {
        Button button;
        if (args && SUCCEEDED(args->get_Button(&button)))
            PostMessageW(owner,message,generation,LPARAM(button));
        return S_OK;
    }
};

ComPtr<Controls> session;
EventRegistrationToken token{};
unsigned revision=0, currentMask=0;
bool live=false, selecting=false, initialized=false;
void disconnect() {
    ++revision;
    if (session) {
        session->remove_ButtonPressed(token);
        session->put_PlaybackStatus(Status::Closed);
        session->put_IsEnabled(false);
        session.Reset();
    }
}
bool connect(HWND owner) {
    if (!initialized) {
        if (FAILED(RoInitialize(RO_INIT_SINGLETHREADED))) return false;
        initialized=true;
    }
    const wchar_t name[]=L"Windows.Media.SystemMediaTransportControls";
    HSTRING id=nullptr;
    if (FAILED(WindowsCreateString(name,ARRAYSIZE(name)-1,&id))) return false;
    ComPtr<ISystemMediaTransportControlsInterop> interop;
    auto hr=RoGetActivationFactory(id,__uuidof(ISystemMediaTransportControlsInterop),
        reinterpret_cast<void**>(interop.GetAddressOf()));
    WindowsDeleteString(id);
    if (FAILED(hr) || !interop) return false;
    ComPtr<Controls> next;
    if (FAILED(interop->GetForWindow(owner,controlsId,reinterpret_cast<void**>(next.GetAddressOf()))) || !next)
        return false;
    ComPtr<Handler> listener;
    listener.Attach(new Pressed(owner,++revision));
    if (FAILED(next->add_ButtonPressed(listener.Get(),&token))) return false;
    session=std::move(next);
    return true;
}
void describe(const wchar_t* title) {
    ComPtr<Display> display;
    ComPtr<Music> music;
    if (FAILED(session->get_DisplayUpdater(display.GetAddressOf())) || !display ||
        FAILED(display->put_Type(1)) || FAILED(display->get_MusicProperties(music.GetAddressOf())) || !music) return;
    HSTRING value=nullptr;
    if (SUCCEEDED(WindowsCreateString(title,UINT32(wcslen(title)),&value))) {
        music->put_Title(value);
        WindowsDeleteString(value);
        display->Update();
    }
}
} // namespace

void update(HWND owner,unsigned mask,bool recording,bool setup) {
    if (mask==currentMask && recording==live && setup==selecting) return;
    currentMask=mask;
    live=recording;
    if (!mask || setup!=selecting) disconnect();
    selecting=setup;
    if (!mask || (!session && !connect(owner))) return;
    const bool toggle=mask&bit(buttons::play);
    if (FAILED(session->put_IsPlayEnabled(toggle)) || FAILED(session->put_IsPauseEnabled(toggle)) ||
        FAILED(session->put_IsStopEnabled((mask&bit(buttons::stop))!=0)) ||
        FAILED(session->put_IsNextEnabled((mask&bit(buttons::next))!=0)) ||
        FAILED(session->put_IsPreviousEnabled((mask&bit(buttons::previous))!=0)) ||
        FAILED(session->put_IsEnabled(true)) ||
        FAILED(session->put_PlaybackStatus(recording?Status::Playing:Status::Paused))) {
        disconnect();
        return;
    }
    // Metadata is intentionally generic, even on the system lock screen.
    describe(setup?L"Cohere Dictation · Button setup":
        recording?L"Cohere Dictation · Recording":L"Cohere Dictation · Ready");
}
bool ready() { return session!=nullptr; }
void shutdown() {
    disconnect();
    currentMask=0;
    if (initialized) { RoUninitialize(); initialized=false; }
}
bool decode(WPARAM generation,LPARAM value,buttons::Code& code,buttons::Signal& signal) {
    if (!ready() || generation!=revision) return false;
    signal=buttons::Signal::Toggle;
    switch (Button(value)) {
    case Button::Play: code=buttons::play; signal=buttons::Signal::Play; break;
    case Button::Pause: code=buttons::play; signal=buttons::Signal::Pause; break;
    case Button::Next: code=buttons::next; break;
    case Button::Previous: code=buttons::previous; break;
    case Button::Stop: code=buttons::stop; break;
    default:return false;
    }
    return (bit(code)&currentMask)!=0;
}
bool appCommand(LPARAM lp,buttons::Code& code,buttons::Signal& signal) {
    signal=buttons::Signal::Toggle;
    switch (GET_APPCOMMAND_LPARAM(lp)) {
    case APPCOMMAND_MEDIA_PLAY_PAUSE: code=buttons::play; break;
    case APPCOMMAND_MEDIA_PLAY: code=buttons::play; signal=buttons::Signal::Play; break;
    case APPCOMMAND_MEDIA_PAUSE: code=buttons::play; signal=buttons::Signal::Pause; break;
    case APPCOMMAND_MEDIA_STOP: code=buttons::stop; break;
    case APPCOMMAND_MEDIA_NEXTTRACK: code=buttons::next; break;
    case APPCOMMAND_MEDIA_PREVIOUSTRACK: code=buttons::previous; break;
    case APPCOMMAND_VOLUME_MUTE: code=VK_VOLUME_MUTE; break;
    case APPCOMMAND_VOLUME_DOWN: code=VK_VOLUME_DOWN; break;
    case APPCOMMAND_VOLUME_UP: code=VK_VOLUME_UP; break;
    default:return false;
    }
    return true;
}
} // namespace media_buttons
