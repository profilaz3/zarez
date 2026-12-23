// Included in the recorder namespace. All routing and state changes take
// place on its UI thread. Hooks only decide if a button is reserved and
// enqueue an action. They never open a microphone or contact WebView2.
namespace remote {
using buttons::Code;
using buttons::Result;
using buttons::Signal;
using std::wstring;
HHOOK mouseHook=nullptr;
buttons::Controllers pads;
uint64_t deadline=0;
bool refreshing=false;
bool expired=false;
struct Pending { Code code; Result result; HWND target; };
std::deque<Pending> pending;
LRESULT CALLBACK pointer(int,WPARAM,LPARAM);

bool inFront() {
    return desktop::window && GetForegroundWindow()==desktop::window && !IsIconic(desktop::window);
}
buttons::State state() {
    const bool blocked=locked || quitting || sessionBusy() || menuOpen || (controls.choosing ? expired || !inFront() :
        !speechModel || paused || learning || studio::until || (picker.window && GetForegroundWindow()==picker.window) ||
        (lexicon::window && GetForegroundWindow()==lexicon::window));
    return {mode!=Idle,busy,blocked};
}
void refresh() {
    if (refreshing) return;
    refreshing=true;
    const bool active=!expired && !locked && !quitting && !sessionBusy() && ((speechModel && !paused) || controls.choosing);
    pads.enable(panel,active && controls.wantsPad());
    bool needMouse=active && (controls.wantsMouse() || (rightCtrl.down && rightCtrl.alone));
    if (needMouse && !mouseHook)
        mouseHook=SetWindowsHookExW(WH_MOUSE_LL,pointer,GetModuleHandleW(nullptr),0);
    else if (!needMouse && mouseHook && !controls.consumed[4] && !controls.consumed[5] && !controls.consumed[6]) {
        UnhookWindowsHookEx(mouseHook);
        mouseHook=nullptr;
    }
    unsigned mask=0;
    if (active && ((!learning && !studio::until) || controls.choosing)) {
        for (Code key=buttons::next;key<=buttons::play;++key)
            if (controls.accepts(key,mode!=Idle)) mask|=media_buttons::bit(key);
    }
    media_buttons::update(panel,mask,mode!=Idle || (controls.choosing && studio::until),controls.choosing);
    refreshing=false;
}
void release() {
    pads.enable(panel,false);
    if (mouseHook) UnhookWindowsHookEx(mouseHook);
    mouseHook=nullptr;
    media_buttons::shutdown();
}
void report() {
    if (!controls.choosing) return;
    auto id=controls.candidate;
    auto existing=controls.assigned.find(id);
    desktop::send(L"{\"button\":{\"id\":"+std::to_wstring(id)+
        L",\"label\":"+studio::q(id?buttons::label(id):L"")+
        L",\"count\":"+std::to_wstring(controls.checks)+
        L",\"known\":"+std::to_wstring(existing!=nullptr)+
        L",\"finish\":"+std::to_wstring(!existing?0:existing->finishOnly?1:existing->selection?2:0)+
        L",\"media\":"+std::to_wstring(media_buttons::ready())+
        L",\"mouse\":"+std::to_wstring(mouseHook!=nullptr)+L"}}");
}
void leave(const wchar_t* reason=nullptr) {
    if (!controls.choosing) return;
    studio::stopMeter();
    KillTimer(panel,Deadline);
    expired=false;
    controls.leave();
    pending.clear();
    refresh();
    if (reason) studio::event(L"buttonEnd",reason);
}
void tick() {
    if (!controls.choosing) return;
    if (!inFront() || locked) leave(L"focus");
    else if (!controls.candidate && !expired && nowMs()>=deadline) {
        // Release temporary hooks. Keep the old bindings suspended until
        // the user closes or retries the picker, so a late tap stays safe.
        expired=true;
        refresh();
        studio::event(L"buttonEnd",L"timeout");
    }
}
void listen(Code id) {
    if (!inFront() || locked || busy || mode || quitting) { studio::event(L"buttonEnd",L"focus"); return; }
    if (id && !controls.assigned.find(id) && id!=buttons::play) return;
    KillTimer(panel,Hold);
    alt.chord();
    studio::stopMeter();
    pending.clear();
    controls.listen(id);
    expired=false;
    deadline=nowMs()+20000;
    if (!SetTimer(panel,Deadline,200,nullptr)) { leave(L"focus"); return; }
    refresh();
    report();
}
bool handle(const std::vector<wstring>& a) {
    const auto& action=a[0];
    if (action==L"buttonClose") { leave(); return true; }
    if (action==L"buttonMic") {
        if (controls.choosing && controls.candidate && inFront()) {
            if (studio::until) studio::stopMeter();
            else studio::startMeter();
        }
        return true;
    }
    if (action!=L"buttonListen" && action!=L"buttonSave" && action!=L"buttonRemove") return false;
    if (a.size()<2 || a[1].empty() || a[1].size()>5 || a[1].find_first_not_of(L"0123456789")!=wstring::npos)
        return true;
    auto id=Code(std::stoul(a[1]));
    if (action==L"buttonListen") { listen(id); return true; }
    if (!controls.choosing || !id || id!=controls.candidate || !inFront() || mode || busy) return true;
    const bool remove=action==L"buttonRemove";
    if (remove) controls.assigned.erase(id);
    else if (a.size()!=3 || !controls.assigned.set(id,a[2]==L"1",a[2]==L"2")) {
        studio::notify(L"Could not save this button. Remove another button first.");
        return true;
    }
    leave();
    saveSettings();
    studio::event(L"buttonSaved",remove?L"Button released":buttons::label(id)+L" assigned");
    studio::sync();
    return true;
}
bool queue(Code code,Result result) {
    if (result==Result::Pass) return false;
    if (result!=Result::Consume && pending.size()<12 && PostMessageW(panel,Dispatch,0,0))
        pending.push_back({code,result,GetForegroundWindow()});
    return true;
}
bool physical(Code vk,bool up) {
    if (!buttons::valid(vk) || (!controls.choosing && controls.assigned.list.empty() &&
        !controls.consumed[buttons::key(vk)])) return false;
    // Modifiers only matter on key down. Releasing Ctrl before the key on
    // a Ctrl shortcut must still consume the paired key up.
    auto code=vk|(up?0:buttons::modifiers());
    return queue(code,controls.physical(code,up,state(),nowMs()));
}
LRESULT CALLBACK pointer(int n,WPARAM msg,LPARAM data) {
    // Ctrl with a click or the wheel belongs to the app under the pointer.
    if (n==HC_ACTION && rightCtrl.alone && msg!=WM_MOUSEMOVE) {
        KillTimer(panel,SelectionHold);
        schedule(rightCtrl.chord());
    }
    if (n==HC_ACTION && (msg==WM_MBUTTONDOWN || msg==WM_MBUTTONUP ||
        msg==WM_XBUTTONDOWN || msg==WM_XBUTTONUP)) {
        auto& mouse=*reinterpret_cast<MSLLHOOKSTRUCT*>(data);
        bool up=msg==WM_MBUTTONUP || msg==WM_XBUTTONUP;
        auto vk=(msg==WM_MBUTTONUP || msg==WM_MBUTTONDOWN)?VK_MBUTTON:
            HIWORD(mouse.mouseData)==XBUTTON1?VK_XBUTTON1:VK_XBUTTON2;
        if (mouse.flags&LLMHF_INJECTED) return CallNextHookEx(nullptr,n,msg,data);
        if (!up && alt.alone) {
            KillTimer(panel,Hold);
            schedule(alt.chord());
        }
        if (physical(vk,up)) {
            if (up) PostMessageW(panel,Refresh,0,0);
            return 1;
        }
    }
    return CallNextHookEx(nullptr,n,msg,data);
}
bool media(UINT msg,WPARAM wp,LPARAM lp) {
    Code code=0;
    Signal signal=Signal::Toggle;
    if (!(msg==WM_APPCOMMAND ? media_buttons::appCommand(lp,code,signal) :
        media_buttons::decode(wp,lp,code,signal))) return false;
    return queue(code,controls.press(code,signal,state(),nowMs()));
}
bool interactive() {
    // A headset can receive transport commands from the Windows lock
    // screen. Only allow new capture on this user's active desktop.
    auto desktop=OpenInputDesktop(0,FALSE,DESKTOP_READOBJECTS);
    if (!desktop) return false;
    wchar_t current[256]{},active[256]{};
    DWORD needed;
    bool ok=GetUserObjectInformationW(desktop,UOI_NAME,active,sizeof(active),&needed) &&
        GetUserObjectInformationW(GetThreadDesktop(GetCurrentThreadId()),UOI_NAME,current,sizeof(current),&needed) &&
        !lstrcmpiW(active,current);
    CloseDesktop(desktop);
    return ok;
}
void dispatch() {
    if (pending.empty()) return;
    auto press=pending.front();
    pending.pop_front();
    if (state().blocked) return;
    if (controls.choosing) {
        if (press.result==Result::Show && press.code==controls.candidate) {
            bool checked=studio::until!=0;
            if (checked) studio::stopMeter();
            refresh(); report();
            if (checked) studio::event(L"buttonTest",studio::heardSound?
                L"Button worked. The microphone picked up sound.":
                L"Button worked. No mic signal detected. Try speaking during the test.");
        }
        return;
    }
    const auto* binding=controls.assigned.find(press.code);
    if (!binding) return;
    if (press.result==Result::Finish && mode) {
        if (press.code&0xf00) releaseDeadline=nowMs()+2000;
        finish();
    } else if (press.result==Result::Begin && !mode && !busy && !binding->finishOnly &&
               press.target && press.target==GetForegroundWindow() && interactive()) {
        begin(Toggled,false,true,false,binding->selection);
        if (!mode && sounds) cues::play(cues::Tone::Unavailable);
    } else if (press.result==Result::Busy && sounds && !mode) {
        cues::play(cues::Tone::Unavailable);
    }
}
} // namespace remote
