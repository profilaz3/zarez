#define _UNICODE
#define NOMINMAX
#include <windows.h>
#include <shellapi.h>
#include <shellscalingapi.h>
#include <mmsystem.h>
#include <array>
#include <set>
#include <thread>
#include "client.hpp"
#include "model_memory.hpp"
#include "stream_session.hpp"
#include "stream_text.hpp"
#include "writing/download.hpp"
#include "system.hpp"
#include "earlier.hpp"
#include "language.hpp"
#include "voice_edits.hpp"
#include "corrections.hpp"
#include "selected_text.hpp"
#include "editor_readback.hpp"
#include "dashboard.hpp"
#include "alt.hpp"
#include "dictation.hpp"
#include "history_file.hpp"
#include "dictionary_window.hpp"
#include "microphone_window.hpp"
#include "indicator_window.hpp"
#include "desktop.hpp"
#include <wtsapi32.h>
#include "button_labels.hpp"
#include "controller_buttons.hpp"
#include "media_buttons.hpp"
#include "cues.hpp"
int speechWorker(bool cpu,const assets::Model&);
int writingWorker(bool cpu,const writing::Profile&,bool prime=false);

namespace {
constexpr UINT Tray = WM_APP+1, Key = WM_APP+2, Complete = WM_APP+3;
constexpr UINT Tick = 1, Hide = 2, Hold = 3;
constexpr int maxSeconds = 1020;
#include "brand.hpp"
#define MODEL_NAME APP_TITLE
using desktop::appearance;
constexpr UINT Loaded = WM_APP+4;
const wchar_t appName[] = MODEL_NAME;
HWND panel;
HHOOK hook;
using indicator::State;
indicator::Canvas overlay;
indicator::Waveform waveform;
unsigned indicatorSize=1, screenDpi=96;
HMONITOR dpiMonitor=nullptr;
unsigned panelDpi=96;
bool indicatorTop=false;
constexpr UINT Animate=5;
unsigned animationPeriod=0;
NOTIFYICONDATAW icon{};
HICON idleIcon=nullptr,recordingIcon=nullptr;
UINT taskbarCreated;
UINT googleMeetOpen;
std::wstring loadError, deviceName;
ModelClient engine;
const assets::Model* speechModel=nullptr;
bool speechCpu=false,loadedCpu=false;
std::string cpuWorker; // set by the inference thread after a move to the CPU
writing::Service writer;
writing::ModelDownload installer;
writing::Session writingSession;
writing::Drafts drafts;
bool suppressOutput=false,sampling=false;
uint64_t writingBudget=0,cleanupRamLimit=0;
bool waitingForBudget=false;
uint64_t lastBudgetCheck=0;
uint64_t lastWriterCheck=0;
memory::Pressure speechPressure,writerPressure;
constexpr uint64_t budgetIntervalMs=4000;
constexpr UINT Written=WM_APP+22, WriterTimer=11;
std::wstring exePath, workerPath;
std::wstring dataFolder, bringFrom; // bringFrom: another copy whose data replaces this one after closing
std::wstring greeting; // shown once the desktop is open
bool cpu=false, resident=false, loading=false, commands=true;
bool planned=false; // the loading speech worker has reported its memory plan
constexpr UINT Planned=WM_APP+51;
std::string speechPlan; // set by the loading thread, read after it ends
writing::Placement placementFor(const writing::Profile& model) {
    if (!resident && !planned) return {false,cpu};
    return writing::placement(model,cpu || (speechCpu && writing::cleanupOnly(model.format)),
                              writingBudget,cleanupRamLimit);
}
unsigned idleMinutes=5;
constexpr UINT IdleTimer=4;
uint64_t lastUse=0, stopped=0, launched=0;
unsigned elapsed=0;
Measure metrics;
HWND previousTarget=nullptr, previousFocus=nullptr;
bool editedPrevious=false, commandOnly=false;
void modelState() {
    dashboard::device=!speechModel?L"Download a speech model":loading?L"Loading speech model...":resident?deviceName:
        (speechCpu?L"Speech asleep   /   CPU on demand":L"Speech asleep   /   GPU on demand");
    dashboard::refresh();
}
void unloadSpeech() {
    engine.release();
    speechPressure={};
    resident=planned=waitingForBudget=false;
    modelState();
}
void unload() { unloadSpeech(); writer.release(); writerPressure={}; }
std::wstring wide(const std::string& text);
void describeWorker(const std::string& response) {
    const auto line=response.find('\n');
    if (line==std::string::npos) throw std::runtime_error("Invalid speech worker response.");
    writingBudget=std::stoull(response.substr(0,line));
    waitingForBudget=false;
    lastBudgetCheck=GetTickCount64();
    deviceName=wide(response.substr(line+1));
}
bool clean=true;
std::string speechLanguage="en";

std::thread worker;
std::wstring result, sessionText;
Recent recent;
live::Session liveAudio;
live::Transcript liveWords;
bool liveCapture=false;
std::wstring streamingError,typedSoFar;
std::deque<Audio> jobs;
bool continuous=false, sounds=true, clipboardOnly=false, preview=true;
void setContinuous(bool enabled) {
    continuous=enabled && speech::streams(speechModel);
    if (continuous && writer.loaded()) writer.release();
}
writing::Mode automaticWriting() { return writing::forDictation(writer.preference,continuous); }
bool discarded=false, historyOnly=false, sessionFailed=false;
bool failed, paused, busy, quitting;
Capture mode=Idle;
// Right Ctrl on its own edits or asks about selected text. Shortcuts that
// use it keep working in the same way as those with left Alt.
AltKey alt,rightCtrl;
bool selectionKey=true;
constexpr UINT SelectionHold=14;
Gesture gesture=Gesture::TapOrHold;
bool menuOpen=false;
bool learning=false, smartSpacing=true;
spellingHints::Suggestions suggestions;
spellingHints::Readback readback;
uint64_t deliveredAt=0;
unsigned lastCorrectionId=0;
bool previousJoined=false, joined=false;
std::wstring editNotice, sessionUndo, previousUndo;
uint64_t noticeUntil=0;
DWORD previousClipboard=0;
std::shared_ptr<const dictionary::Matcher> sessionRules;
bool copyText(const std::wstring&);
void saveSettings();
microphone::Picker picker(saveSettings);
microphone::Device recorder;
uint64_t showInputUntil=0;
bool micLost=false, inApp=false, previousApp=false;
bool hasDesktop=false;
// The recording page uses its own device and decoder process. Reserve
// input here, where the global Alt hook, tray and remote buttons agree.
enum class RecordingTask { None, Opening, Capturing, Paused, Processing, Notes, Tools };
RecordingTask recordingTask=RecordingTask::None;
enum class ToolKind { Other, VoiceTest, Translate };
ToolKind activeTool=ToolKind::Other;
bool microphoneTool() { return recordingTask==RecordingTask::Tools && activeTool!=ToolKind::Other; }
// Until the desktop saves or discards a draft, route Quit there first.
// Only the dirty bit crosses the bridge. The recording text stays local.
bool pendingRecordingDraft=false;
bool inSession() { return recordingTask!=RecordingTask::None; }
// Capture only stores audio, so ordinary dictation stays available while a
// meeting records. Decoding and drafting need the memory for their models.
bool sessionBusy() {
    return inSession() && recordingTask!=RecordingTask::Capturing && recordingTask!=RecordingTask::Paused;
}
const wchar_t* recordingStatus() {
    switch (recordingTask) {
        case RecordingTask::Capturing:return L"Recording";
        case RecordingTask::Paused:return L"Recording paused";
        case RecordingTask::Processing:return L"Transcribing recording";
        case RecordingTask::Tools:return activeTool==ToolKind::Translate?L"Live translation":
            activeTool==ToolKind::VoiceTest?L"Testing your voice":L"Working in Zarez";
        case RecordingTask::Notes:return L"Drafting meeting notes";
        default:return L"Opening recording";
    }
}
buttons::Router controls;
bool locked=false, fromButton=false;
constexpr UINT WaitForKeys=9;
uint64_t releaseDeadline=0;
namespace remote {
constexpr UINT Dispatch=WM_APP+19, Refresh=WM_APP+20, Deadline=8;
bool handle(const std::vector<std::wstring>&);
void refresh();
void leave(const wchar_t*);
}
constexpr UINT OpenApp=WM_APP+8, SyncApp=WM_APP+9;
namespace aside { void start(); void end(); void heard(const std::wstring&); void written(bool,const std::wstring&); bool pasting(); bool asking(); }
namespace studio { void notify(const std::wstring&); void stopMeter(); void stream(); void event(const std::wstring&,const std::wstring&); }
void toggleLearning();
void cancelLearning();
lexicon::Editor dictionaryEditor({recent,preview,commands,copyText,toggleLearning,cancelLearning,saveSettings});
void endLearning() {
    learning=false;
    dictionaryEditor.recording(false);
}

const wchar_t* gestureNames[] = { L"Tap or hold", L"Tap to toggle only", L"Hold to talk only" };
Gesture activeGesture() { return continuous ? Gesture::TapOnly : gesture; }
const wchar_t* hint() {
    if (!speechModel) return L"Open Models to set up dictation";
    if (!controls.leftAlt) {
        for (const auto& b:controls.assigned.list)
            if (!b.finishOnly) return L"Press a dictation button";
        return L"Click the microphone in Dictation";
    }
    if (continuous) return L"Continuous   /   Tap left Alt";
    if (gesture==Gesture::TapOnly) return L"Tap left Alt to toggle";
    if (gesture==Gesture::HoldOnly) return L"Hold left Alt to talk";
    return L"Tap or hold left Alt";
}
void updateTray() {
    if (!icon.hWnd) return;
    icon.hIcon=((mode && !recorder.waiting()) || recordingTask==RecordingTask::Capturing || microphoneTool()) && recordingIcon ? recordingIcon : idleIcon;
    const wchar_t* state=quitting ? L"Closing" : !hook ? L"Loading..." :
        inSession()?recordingStatus():
        paused ? L"Paused" : mode ? (recorder.waiting()?L"Reconnecting":L"Recording") :
        writer.running()?writing::status(writer.active):busy ? L"Transcribing" : hint();
    std::wstring tip=std::wstring(appName)+L"  |  "+state;
    if (!inSession() && speechModel && speech::hasStyle(speechModel->key))
        tip+=clean?L"  |  Clean":L"  |  Verbatim";
    if (writing::enabled(automaticWriting()) && !writer.running())
        tip+=!writer.ready(writer.preference)?L"  |  Writing unavailable":
            writer.preference==writing::Mode::Cleanup?L"  |  Clean up":
            writer.preference==writing::Mode::Polish?L"  |  Polish":L"  |  Summarize";
    lstrcpynW(icon.szTip,tip.c_str(),128);
    Shell_NotifyIconW(NIM_MODIFY,&icon);
    PostMessageW(panel,remote::Refresh,0,0);
    if (desktop::ready()) PostMessageW(panel,SyncApp,0,0);
}
constexpr auto settings = L".\\CohereDictation.ini";
void findSpeechModel() {
    wchar_t saved[40]{};
    GetPrivateProfileStringW(L"Dictation",L"SpeechModel",L"",saved,40,settings);
    const auto* selected=writing::speechRuntime()?speech::choose(writing::encode(saved),writing::localWeights):nullptr;
    if (selected!=speechModel) {
        speechModel=selected;
        speechCpu=cpu;
        if (!speech::streams(selected)) continuous=false;
        if (selected && !speech::supportsLanguage(selected->key,speechLanguage))
            speechLanguage=speech::englishOnly(selected->key)?"en":"auto";
        unloadSpeech();
        updateTray();
    }
}
void previewIndicator();
void indicatorAppearance() {
    DWORD light=1, bytes=sizeof(light);
    if (!appearance)
        RegGetValueW(HKEY_CURRENT_USER,L"Software\\Microsoft\\Windows\\CurrentVersion\\Themes\\Personalize",
            L"AppsUseLightTheme",RRF_RT_REG_DWORD,nullptr,&light,&bytes);
    // A preview has no frame timer. Redraw it immediately for either a
    // tile selection or a change to the Windows app preference.
    if (overlay.setTheme(indicator::resolveTheme(appearance,light!=0)) && overlay.previewing())
        previewIndicator();
}
void loadSettings() {
    findSpeechModel();
    auto read=[](const wchar_t* field,unsigned fallback) {
        return GetPrivateProfileIntW(L"Dictation",field,fallback,settings);
    };
    auto readName=[](const wchar_t* name) {
        wchar_t hex[8192]{};
        GetPrivateProfileStringW(L"Dictation",name,L"",hex,8192,settings);
        return microphone::decode(hex);
    };
    appearance=read(L"Appearance",0);
    if (appearance>indicator::maxAppearance) appearance=0;
    indicatorAppearance();
    picker.selection={readName(L"MicId"),readName(L"MicName")};
    if (!picker.selection.id.empty() && picker.selection.name.empty()) picker.selection.name=L"Saved microphone";
    auto size=read(L"IndicatorSize",1);
    indicatorSize=size<=2?size:1;
    indicatorTop=read(L"IndicatorTop",0)!=0;
    controls.leftAlt=read(L"LeftAlt",1)!=0;
    selectionKey=read(L"SelectionKey",1)!=0;
    wchar_t shortcuts[512]{};
    GetPrivateProfileStringW(L"Dictation",L"Buttons",L"",shortcuts,512,settings);
    controls.assigned.load(shortcuts);
    auto g=read(L"Gesture",0);
    if (g<=2) gesture=static_cast<Gesture>(g);
    writer.prompts.load(writing::localWeights(writing::legacyBolt),
                        writing::localWeights(writing::previousWriter),
                        writing::localWeights(writing::defaultWriter));
    wchar_t cleanup[64]{};
    GetPrivateProfileStringW(L"Dictation",L"CleanupModel",L"",cleanup,64,settings);
    const auto* cleaner=writing::findModel(writing::encode(cleanup));
    if (cleaner && writing::cleanupOnly(cleaner->format))
        writer.cleanup=writing::cleanupPrompt(*cleaner);
    writer.refresh();
    writer.preference=writing::mode(read(L"Writing",0));
    clean=read(L"Clean",1)!=0;
    wchar_t savedLanguage[12]{};
    GetPrivateProfileStringW(L"Dictation",L"SpeechLanguage",L"",savedLanguage,12,settings);
    const auto requested=writing::encode(savedLanguage);
    speechLanguage=read(L"AutoLanguage",0)?"auto":"en";
    if (speechModel && speech::supportsLanguage(speechModel->key,requested)) speechLanguage=requested;
    if (speechModel && speech::englishOnly(speechModel->key)) speechLanguage="en";
    setContinuous(read(L"Continuous",0)!=0);
    sounds=read(L"Sounds",1)!=0;
    clipboardOnly=read(L"ClipboardOnly",0)!=0;
    preview=read(L"Previews",1)!=0;
    smartSpacing=read(L"SmartSpacing",1)!=0;
    commands=read(L"VoiceCommands",1)!=0;
    lexicon::library.enabled=read(L"Dictionary",1)!=0;
    suggestions.enabled=read(L"SuggestCorrections",1)!=0;
    suggestions.editors=read(L"CheckLastInsert",0)!=0;
    wchar_t idleValue[32]{};
    GetPrivateProfileStringW(L"Dictation",L"IdleMinutes",L"5",idleValue,32,settings);
    idleMinutes=memory::fromSettings(idleValue);
    recent.resize(read(L"HistorySize",50));
    history::keep=read(L"KeepHistory",1)!=0;
    history::load(recent);
}
void display(const std::wstring& text,int ms=0,State state=State::Info);
void saveSettings() {
    updateTray();
    auto write=[](const wchar_t* field,unsigned value) {
        return WritePrivateProfileStringW(L"Dictation",field,std::to_wstring(value).c_str(),settings);
    };
    if (!WritePrivateProfileStringW(L"Dictation",L"MicId",microphone::encode(picker.selection.id).c_str(),settings) ||
        !WritePrivateProfileStringW(L"Dictation",L"MicName",microphone::encode(picker.selection.name).c_str(),settings) ||
        !WritePrivateProfileStringW(L"Dictation",L"Buttons",controls.assigned.serialize().c_str(),settings) ||
        !write(L"Appearance",appearance) ||
        !write(L"LeftAlt",controls.leftAlt) || !write(L"SelectionKey",selectionKey) || !write(L"Writing",unsigned(writer.preference)) ||
        !write(L"IndicatorSize",indicatorSize) || !write(L"IndicatorTop",indicatorTop) ||
        !write(L"Gesture",static_cast<unsigned>(gesture)) || !write(L"Clean",clean) ||
        !write(L"AutoLanguage",speechLanguage!="en") ||
        !WritePrivateProfileStringW(L"Dictation",L"SpeechLanguage",writing::wideName(speechLanguage).c_str(),settings) ||
        !write(L"Continuous",continuous) ||
        !write(L"Sounds",sounds) || !write(L"ClipboardOnly",clipboardOnly) ||
        !write(L"Previews",preview) || !write(L"HistorySize",recent.limit) || !write(L"KeepHistory",history::keep) ||
        !write(L"VoiceCommands",commands) || !write(L"IdleMinutes",idleMinutes) ||
        !write(L"SuggestCorrections",suggestions.enabled) || !write(L"CheckLastInsert",suggestions.editors) ||
        !write(L"SmartSpacing",smartSpacing) || !write(L"Dictionary",lexicon::library.enabled))
        display(L"Folder is read-only. Changes apply until quit.",3600,State::Warning);
}
HWND target, focus;
uint64_t started;
std::wstring lastTime;
const wchar_t* style() { return clean ? L"Clean" : L"Verbatim"; }
std::wstring wide(const std::string& text) {
    int size = MultiByteToWideChar(CP_UTF8,0,text.data(),int(text.size()),nullptr,0);
    std::wstring out(size, L' ');
    MultiByteToWideChar(CP_UTF8,0,text.data(),int(text.size()),out.data(),size);
    return out;
}

void hideIndicator() {
    animationPeriod=0;
    KillTimer(panel,Animate);
    KillTimer(panel,Hide);
    ShowWindow(panel,SW_HIDE);
    overlay.reset();
}
void present(const indicator::Frame& frame,int ms=0) {
    KillTimer(panel,Hide);
    if (ms) SetTimer(panel,Hide,ms,nullptr);
    unsigned msPerFrame=indicator::interval(frame.state,overlay.motionEnabled());
    if (msPerFrame!=animationPeriod) {
        KillTimer(panel,Animate);
        animationPeriod=msPerFrame && SetTimer(panel,Animate,msPerFrame,nullptr)?msPerFrame:0;
    }
    auto monitor=MonitorFromWindow(GetForegroundWindow(),MONITOR_DEFAULTTOPRIMARY);
    if (frame.state==State::Preview) {
        POINT cursor;
        if (GetCursorPos(&cursor)) monitor=MonitorFromPoint(cursor,MONITOR_DEFAULTTOPRIMARY);
    }
    unsigned dpi=screenDpi;
    if (dpiMonitor!=monitor) {
        UINT x=0,y=0;
        panelDpi=SUCCEEDED(GetDpiForMonitor(monitor,MDT_EFFECTIVE_DPI,&x,&y))&&x?x:screenDpi;
        dpiMonitor=monitor;
    }
    dpi=panelDpi;
    if (!overlay.render(frame,waveform,nowMs(),panel,indicatorSize,indicatorTop,monitor,dpi))
        hideIndicator();
}
void display(const std::wstring& text,int ms,State state) {
    present({state,text,{}},ms);
}
void previewIndicator() {
    // A fixed sample is only used by the explicitly labeled tray preview.
    waveform.levels={.04f,.15f,.35f,.74f,.6f,.36f,.19f,.08f,.02f,.12f,.37f,.63f,
        .91f,.48f,.76f,.32f,.38f,.21f,.06f,.40f,.67f,.91f,.52f,.22f,.12f};
    present({State::Preview,L"Preview",L"Microphone off"},3400);
    waveform.clear();
}
void processing() {
    if (writer.running()) {
        present({State::Processing,writer.skipping()?L"Skipping":writing::status(writer.active),
                 L"Esc to skip",nowMs()-writer.started});
        return;
    }
    present({State::Processing,loading?L"Loading model":L"Transcribing",
             L"Microphone off",metrics.recording});
}

HWND focusedControl(HWND w) {
    GUITHREADINFO info{sizeof(info)};
    return w && GetGUIThreadInfo(GetWindowThreadProcessId(w,nullptr),&info) ? info.hwndFocus : nullptr;
}
bool modified() {
    for (int k : {VK_CONTROL,VK_MENU,VK_SHIFT,VK_LWIN,VK_RWIN})
        if (GetAsyncKeyState(k)&0x8000) return true;
    return false;
}
bool copyText(const std::wstring& lastText) {
    if (lastText.empty()) return false;
    size_t bytes = (lastText.size()+1)*sizeof(wchar_t);
    HGLOBAL block = GlobalAlloc(GMEM_MOVEABLE,bytes);
    if (!block) return false;
    void* p = GlobalLock(block);
    if (!p) { GlobalFree(block); return false; }
    memcpy(p,lastText.c_str(),bytes);
    GlobalUnlock(block);
    bool ok = false;
    if (OpenClipboard(panel)) {
        ok = EmptyClipboard() && SetClipboardData(CF_UNICODETEXT,block);
        CloseClipboard();
    }
    if (!ok) GlobalFree(block);
    return ok;
}

enum class Insertion { Done, FocusChanged, Blocked };
Insertion insertText(const std::wstring& lastText,HWND window=target,HWND field=focus) {
    // Never send Enter or Tab as commands. The transcript contains printable text only.
    std::array<INPUT,128> keys{};
    for (size_t pos=0; pos<lastText.size();) {
        if (!window || GetForegroundWindow()!=window || focusedControl(window)!=field || modified()) {
            return Insertion::FocusChanged;
        }
        UINT count = 0;
        while (pos<lastText.size() && count+2<=keys.size()) {
            if (IS_HIGH_SURROGATE(lastText[pos]) && count+4>keys.size()) break;
            auto c = lastText[pos++];
            keys[count].type = INPUT_KEYBOARD;
            keys[count].ki.wScan = c;
            keys[count].ki.dwFlags = KEYEVENTF_UNICODE;
            keys[count+1] = keys[count];
            keys[count+1].ki.dwFlags |= KEYEVENTF_KEYUP;
            count += 2;
        }
        if (SendInput(count,keys.data(),sizeof(INPUT)) != count) {
            return Insertion::Blocked;
        }
    }
    return Insertion::Done;
}

bool sameField() {
    return target && GetForegroundWindow()==target && focusedControl(target)==focus && !modified();
}
bool sendPair(WORD key,bool ctrl=false) {
    INPUT keys[4]{};
    int n=0;
    auto add=[&](WORD code,bool up) {
        auto& k=keys[n++];
        k.type=INPUT_KEYBOARD;
        k.ki.wVk=code;
        if (up) k.ki.dwFlags=KEYEVENTF_KEYUP;
    };
    if(ctrl) add(VK_CONTROL,false);
    add(key,false); add(key,true);
    if(ctrl) add(VK_CONTROL,true);
    return sameField() && SendInput(n,keys,sizeof(INPUT))==UINT(n);
}
Insertion changeText(const std::wstring& before,const std::wstring& after) {
    size_t keep=0;
    while (keep<before.size() && keep<after.size() && before[keep]==after[keep]) ++keep;
    auto remove=before.substr(keep), add=after.substr(keep);
    if (remove.empty() && add.empty()) return Insertion::Done;
    if (!sameField()) return Insertion::FocusChanged;
    bool lines=add.find(L'\n')!=std::wstring::npos;
    if (remove.empty() && !lines) return insertText(add);
    if (correction::native(focus)) {
        if (lines && !(GetWindowLongW(focus,GWL_STYLE)&ES_MULTILINE)) return Insertion::FocusChanged;
        return correction::replace(focus,remove,add) ? Insertion::Done : Insertion::FocusChanged;
    }
    if (!remove.empty() && (!correction::exactRange(remove,true) || !sameField())) return Insertion::FocusChanged;
    if (add.empty()) return sendPair(VK_BACK) ? Insertion::Done : Insertion::FocusChanged;
    // Never synthesize Enter in a chat box. Paste actual line breaks.
    if (lines) return copyText(add) && sendPair('V',true) ? Insertion::Done : Insertion::FocusChanged;
    return insertText(add);
}

// A voice edit can only touch our current transcript or the latest one at
// its original caret. There is no document search, simulated Ctrl+Z or LLM.
void editSpeech(const voice::edit::Request& request) {
    using namespace voice::edit;
    auto notice=[](const wchar_t* message) {
        editNotice=message;
        noticeUntil=nowMs()+2400;
    };
    const bool prior=sessionText.empty();
    if (historyOnly || (prior && (editedPrevious || commandOnly || recent.entries.empty()))) {
        notice(L"No dictation here to edit");
        return;
    }
    if (clipboardOnly && prior &&
        (!previousClipboard || previousClipboard!=GetClipboardSequenceNumber())) {
        notice(L"No matching dictation on the clipboard");
        return;
    }
    if (!clipboardOnly && prior && (inApp?!previousApp:(target!=previousTarget || focus!=previousFocus))) {
        notice(L"Return to the last dictation to edit it");
        return;
    }
    const auto& original=prior?recent.entries.front().text:sessionText;
    auto next=original;
    switch (run(next,request,prior?previousUndo:sessionUndo,sessionRules.get())) {
    case Outcome::Missing: notice(L"Could not find those words in the dictation"); return;
    case Outcome::NoUndo: notice(L"No recent voice edit to undo"); return;
    case Outcome::Unchanged: notice(L"Already written that way"); return;
    case Outcome::Applied: break;
    }
    bool leading=prior?previousJoined:joined;
    if (!clipboardOnly && !inApp && !writingSession.defer(prior || editedPrevious)) {
        auto oldText=leading?L" "+original:original;
        auto newText=leading && !next.empty()?L" "+next:next;
        if (!sameField() || !correction::immediatelyAfter(focus,oldText) ||
            changeText(oldText,newText)!=Insertion::Done) {
            if (!prior) historyOnly=true;
            notice(L"Text or caret changed. Edit skipped.");
            return;
        }
        if (liveCapture) typedSoFar=next;
    } else if (clipboardOnly && prior && next.empty()) {
        notice(L"Edit skipped to keep the clipboard intact");
        return;
    }
    if (request.kind==Kind::Replace && lexicon::library.enabled) {
        lastCorrectionId=prior?recent.entries.front().id:recent.nextId;
        if (suggestions.add(spellingHints::spelling(request.from,request.to),lastCorrectionId,lexicon::library.book()))
            studio::notify(L"Review a suggested spelling in Dictionary.");
    } else if (request.kind==Kind::Undo) suggestions.undo(lastCorrectionId);
    sessionUndo=request.kind==Kind::Undo || next.empty()?L"":original;
    sessionText=std::move(next);
    joined=leading && !sessionText.empty();
    if (prior) editedPrevious=true;
    commandOnly=sessionText.empty();
    notice(request.kind==Kind::Undo?L"Edit undone":L"Dictation edited");
}

void remember(DWORD clipboard=0) {
    SYSTEMTIME now;
    GetLocalTime(&now);
    wchar_t time[16];
    swprintf(time,16,L"%02u:%02u:%02u",unsigned(now.wHour),unsigned(now.wMinute),unsigned(now.wSecond));
    if (!discarded && !sessionFailed && !editedPrevious && !sessionText.empty()) {
        metrics.date=now.wYear*10000+now.wMonth*100+now.wDay;
        metrics.time=now.wHour*10000+now.wMinute*100+now.wSecond;
        metrics.words=voice::words(drafts.source(sessionText));
        metrics.length=unsigned(drafts.source(sessionText).size());
        metrics.writtenAs=unsigned(drafts.delivered);
        metrics.outputWords=voice::words(sessionText);
        metrics.delay=unsigned(nowMs()-stopped);
        dashboard::stats.add(metrics);
        dashboard::saved=dashboard::stats.save();
        dashboard::page=0;
        dashboard::refresh();
        lastTime=std::to_wstring(metrics.words)+(metrics.words==1?L" word":L" words")+
            L"   \u00b7   "+dashboard::number(metrics.wpm())+
            L" wpm   \u00b7   "+dashboard::ms(metrics.delay)+L" to finish";
    }
    previousApp=inApp && !sessionText.empty();
    previousTarget=(historyOnly || clipboardOnly || inApp || sessionText.empty())?nullptr:target;
    previousFocus=focus;
    deliveredAt=previousTarget?nowMs():0;
    previousJoined=joined;
    previousClipboard=clipboard;
    previousUndo=std::move(sessionUndo);
    if (editedPrevious && !recent.entries.empty()) recent.entries.pop_front();
    recent.add(std::move(sessionText),time,std::move(drafts));
    drafts={};
    dictionaryEditor.sync();
    if (desktop::ready()) PostMessageW(panel,SyncApp,0,0);
    sessionText.clear();
}

// The microphone owns the live state while the decoder runs.
void showTime() {
    auto now=nowMs();
    if (recorder.waiting()) {
        present({State::Reconnecting,L"Reconnecting",L"Microphone unavailable",now-started});
        return;
    }
    std::wstring caption;
    if (now<showInputUntil) caption=recorder.active.name;
    else if (now<noticeUntil && !editNotice.empty()) caption=editNotice;
    else if (sampling) caption=L"Writing test · Sample only";
    else if (learning) caption=L"Dictionary phrase";
    else if (aside::asking()) caption=L"Say what to do with the text";
    else if (inApp && !clipboardOnly) caption=continuous?L"Continuous · History":L"Saving to history";
    else if (historyOnly) caption=L"History only";
    else if (sessionFailed) caption=L"Transcription failed";
    else if (fromButton) caption=L"Press again to stop";
    else if (continuous && clipboardOnly) caption=L"Continuous / Clipboard";
    else if (continuous) caption=L"Continuous mode";
    else if (mode==Held) caption=L"Release left Alt";
    else caption=controls.leftAlt?L"Tap left Alt to stop":L"Press a button to stop";
    present({State::Recording,L"Recording",caption,now-started});
}

bool canDictate() {
    if (sessionBusy()) return false;
    if (!speechModel || !writing::localWeights(*speechModel)) findSpeechModel();
    if (speechModel) return true;
    if (hasDesktop) desktop::open(panel,L"models");
    else PostMessageW(panel,desktop::unavailable,0,0);
    return false;
}
void processNext();
void prepareWriter();
// During inference only the worker thread owns the pipe. Once joined, a
// pending limit is available even when Stop beat the next microphone tick.
bool collectBudget(bool idle=false) {
    if (!waitingForBudget || busy || !resident) return false;
    const auto fresh=engine.takeBudget();
    if (!fresh) return false;
    waitingForBudget=false;
    if (idle && !mode && !speechCpu && speechPressure.observe(fresh->gpuTotal,fresh->gpuFree,nowMs())) {
        unload();
        return true;
    }
    if (writer.loaded()) return false; // resident weights are already paid for
    const auto old=writingBudget,oldRam=cleanupRamLimit;
    writingBudget=fresh->writerBytes;
    cleanupRamLimit=speechCpu?0:writing::systemCleanupBudget();
    // Repaint only when a placement actually changes. Small fluctuations in
    // free memory must not reset focus or scroll position in the desktop.
    for (const auto& profile:writing::models) {
        const auto previous=writing::placement(profile,cpu || (speechCpu && writing::cleanupOnly(profile.format)),old,oldRam);
        const auto current=placementFor(profile);
        if (previous.keepSpeech!=current.keepSpeech || previous.cpu!=current.cpu) return true;
    }
    return false;
}
void checkBudget(bool idle=false) {
    if (!resident || busy || waitingForBudget || (writer.loaded() && !idle)) return;
    lastBudgetCheck=nowMs();
    waitingForBudget=engine.checkBudget();
}
// Never start a GPU context to check memory. The idle workers know which
// adapters hold their weights, including a writer used without dictation.
bool idleMemory(uint64_t now) {
    if (mode || busy || loading || writer.running() || quitting) return false;
    bool changed=collectBudget(true);
    if (writer.preparing()) { writer.release(); changed=true; }
    if (writer.device==L"GPU") {
        const bool probe=now-lastWriterCheck>=memory::Pressure::interval;
        auto reading=writer.idleMemory(probe);
        if (probe) lastWriterCheck=now;
        if (reading && writerPressure.observe(reading->gpuTotal,reading->gpuFree,now)) {
            unload();
            return true;
        }
    } else writerPressure={};
    if (resident && !speechCpu && now-lastBudgetCheck>=memory::Pressure::interval) checkBudget(true);
    else if (resident && speechCpu && !locked && !continuous && now-lastBudgetCheck>=budgetIntervalMs &&
             desktop::ready() && IsWindowVisible(desktop::window) && !IsIconic(desktop::window))
        checkBudget();
    return changed;
}
void begin(Capture key,bool learn=false,bool button=false,bool sample=false,bool select=false) {
    if (locked || controls.choosing || aside::pasting() || !canDictate()) return;
    speechPressure=writerPressure={};
    fromButton=button;
    releaseDeadline=0;
    studio::stopMeter();
    target=GetForegroundWindow();
    inApp=sample || (desktop::window && desktop::window==target);
    focus=focusedControl(target);
    if (!learn && !sample && !select && !inApp && suggestions.enabled && suggestions.editors &&
        lexicon::library.enabled && previousTarget && target==previousTarget && focus==previousFocus &&
        !recent.entries.empty() && deliveredAt && nowMs()-deliveredAt<120000) {
        readback.start(target,focus,recent.entries.front().id,recent.entries.front().text);
        deliveredAt=0;
    }
    if (!learn && !sample && !select && continuous && !speech::streams(speechModel)) {
        display(L"Select a streaming speech model.",5000,State::Warning);
        return;
    }
    picker.hide();
    if (!recorder.open(picker.selection.id,nowMs())) {
        display(picker.selection.id.empty()?L"No usable input. Check microphone access.":L"Selected mic unavailable. Try Microphone > Auto.",5500,State::Warning);
        return;
    }
    aside::end();
    joined=false;
    sampling=sample;
    learning=learn;
    liveCapture=continuous && !learn && !sample && !select;
    liveAudio.clear();
    liveWords.clear();
    streamingError.clear();
    typedSoFar.clear();
    suppressOutput=false;
    drafts={};
    writingSession={};
    const auto automatic=automaticWriting();
    const bool rewrite=!learn && !sample && !select && writing::enabled(automatic);
    if (writer.loaded()) {
        // A previous test or another output mode can leave a different
        // writer cached. Release it before asking what the new one can use.
        const auto* current=writing::findModel(writer.loadedKey);
        const auto* wanted=select?writer.general():rewrite?writer.prompt(automatic).profile():nullptr;
        if (continuous || !current || (wanted && writer.loadedKey!=wanted->key) || !placementFor(*current).keepSpeech)
            writer.release();
    }
    collectBudget();
    if (select || rewrite) checkBudget();
    if (rewrite) {
        if (resident && !speechCpu && !writer.loaded()) cleanupRamLimit=writing::systemCleanupBudget();
        writer.refresh();
        if (writer.ready(automatic)) writingSession.requested=automatic;
        else studio::notify(L"Writing pack missing. Keeping the original transcript.");
    }
    if (learning && !inApp) dictionaryEditor.recording(true);
    sessionRules=learning?nullptr:lexicon::library.snapshot();
    discarded=historyOnly=sessionFailed=editedPrevious=commandOnly=false;
    metrics={};
    metrics.live=liveCapture;
    metrics.cpu=speechCpu;
    sessionText.clear();
    editNotice.clear();
    sessionUndo.clear();
    waveform.clear();
    mode=key;
    updateTray();
    started=nowMs();
    micLost=false;
    showInputUntil=picker.selection.id.empty() && !recorder.active.standard ? started+2600 : 0;
    SetTimer(panel,Tick,50,nullptr);
    if (!resident) {
        busy=loading=true;
        modelState();
        launched=nowMs();
        loadError.clear();
        planned=false;
        writingBudget=cleanupRamLimit=0;
        worker=std::thread([model=speechModel,preferCpu=speechCpu] {
            try {
                loadedCpu=preferCpu;
                speechPlan=engine.launchSpeech(workerPath,*model,loadedCpu,[](const std::string& plan,bool onCpu) {
                    PostMessageW(panel,Planned,WPARAM(std::strtoull(plan.c_str(),nullptr,10)),onCpu);
                });
            }
            catch (const std::exception& e) { loadError=wide(e.what()); engine.release(); }
            PostMessageW(panel,Loaded,0,0);
        });
    }
    if (select) aside::start();
    if (!mode) return; // nothing was selected
    if (resident && liveCapture) processNext();
    showTime();
    studio::stream();
    if (sounds) {
        if (!controls.assigned.list.empty()) cues::play(cues::Tone::Start);
        else PlaySoundW(L"SystemAsterisk",nullptr,SND_ALIAS|SND_ASYNC|SND_NODEFAULT);
    }
}

#include "writing/actions.hpp"

// The inference thread owns the decoder until Stop or Discard. Capture,
// history and text insertion remain on the recorder message loop.
void processNext() {
    if (busy) return;
    if (liveCapture) {
        busy=true;
        failed=false;
        result.clear();
        worker=std::thread([] {
            try { liveAudio.run(engine); }
            catch (const std::exception& error) { streamingError=wide(error.what());failed=true; }
            elapsed=liveAudio.processing;
            PostMessageW(panel,Complete,0,0);
        });
    } else if (!jobs.empty()) {
        busy=true;
        updateTray();
        if (!mode) processing();
        auto audio=std::move(jobs.front());
        jobs.pop_front();
        metrics.audio+=unsigned(audio.size()*1000/rate);
        ++metrics.parts;
        cpuWorker.clear();
        worker=std::thread([audio=std::move(audio), useClean=clean, language=speechLanguage,
                            model=speechModel, retry=!speechCpu]() mutable {
            auto start=nowMs();
            failed=false;
            try { result=wide(engine.infer(audio,useClean,language)); }
            catch (...) { result.clear(); failed=true; }
            // A graphics driver can accept the model and still fail to run
            // it. The words are already spoken, so decode them on the CPU.
            if (failed && retry) {
                try {
                    cpuWorker=engine.launch(workerPath,true,*model);
                    if (cpuWorker.find('\n')==std::string::npos) throw std::runtime_error("Invalid speech worker response.");
                    result=wide(engine.infer(audio,useClean,language));
                    failed=false;
                } catch (...) { result.clear(); cpuWorker.clear(); }
            }
            elapsed=unsigned(nowMs()-start);
            PostMessageW(panel,Complete,0,0);
        });
    } else if (!mode) {
        updateTray();
        if (sessionText.empty()) {
            if (editedPrevious) remember();
            if (!editNotice.empty() && !sessionFailed) {
                display(editNotice,3000);
                return;
            }
            if (commandOnly && !sessionFailed) {
                display(historyOnly?L"Could not verify the text. Nothing deleted.":L"Command processed",2200);
                return;
            }
            display(sessionFailed ? L"Transcription failed" : micLost ? L"Mic disconnected. No speech detected." : L"No speech detected",3000,State::Warning);
            return;
        }
        std::wstring crowded; // the writer has no room next to speech
        if (writingSession.defer(editedPrevious)) {
            if (writingSession.shouldWrite(editedPrevious,sessionFailed || micLost || locked || suppressOutput,
                                           voice::words(sessionText))) {
                // Never unload speech to make room. Deliver the transcript instead.
                const auto* profile=writer.prompt(writingSession.requested).profile();
                if (!profile || placementFor(*profile).keepSpeech) {
                    writingSession.attempted=true;
                    startWriting(writingSession.requested,sessionText);
                    return;
                }
                crowded=L"Not enough memory for "+writing::wideName(profile->name)+L". Original kept.";
                studio::notify(crowded+L" Zarez will check again next time.");
            }
            deliverDraft();
        }
        if (suppressOutput || locked) {
            historyOnly=true;
            remember();
            display(L"Saved to recent dictations",2600,State::Info);
            return;
        }
        if (clipboardOnly) {
            if (editedPrevious && (!previousClipboard || previousClipboard!=GetClipboardSequenceNumber())) {
                sessionText.clear();
                sessionUndo.clear();
                display(L"Clipboard changed. Edit skipped.",3200,State::Warning);
                return;
            }
            bool copied=copyText(sessionText);
            remember(copied?GetClipboardSequenceNumber():0);
            display(!copied ? L"Clipboard busy. Use Copy last text." :
                    micLost ? L"Mic disconnected. Captured text copied." :
                    sessionFailed ? L"Partial transcript copied" : L"Copied to clipboard",3200,
                    !copied || micLost || sessionFailed?State::Warning:State::Success);
            return;
        }
        remember();
        if (inApp && !micLost && !sessionFailed) { display(L"Saved to recent dictations",1600,State::Success); return; }
        if (!editNotice.empty() && !sessionFailed && !historyOnly) display(editNotice,2600);
        else if (editedPrevious && !historyOnly) display(L"Last dictation edited",1900,State::Success);
        else if (sessionFailed) display(L"Part of the recording failed. Check Recent dictations.",5000,State::Warning);
        else if (historyOnly) display(L"Typing stopped. Use Copy last text in the tray.",5500,State::Warning);
        else if (micLost) display(L"Mic disconnected. Finished the captured audio.",3900,State::Warning);
        else if (!crowded.empty()) display(crowded,3300,State::Warning);
        else display(lastTime,1700,State::Success);
    }
}

void finish(bool cancel=false,bool byVoice=false) {
    stopped=lastUse=nowMs();
    metrics.recording=unsigned(stopped-started);
    KillTimer(panel,Tick);
    recorder.close();
    mode=Idle;
    updateTray();
    if (sounds) {
        if (!controls.assigned.list.empty()) cues::play(cancel?cues::Tone::Unavailable:cues::Tone::Finish);
        else PlaySoundW(L"SystemDefault",nullptr,SND_ALIAS|SND_ASYNC|SND_NODEFAULT);
    }
    if (cancel) {
        if (writer.preparing()) writer.release();
        if (sampling) { sampling=false; studio::event(L"labCaptureError",L"Sample recording cancelled."); }
        if (learning) endLearning();
        aside::end();
        jobs.clear();
        discarded=true;
        if (liveCapture) liveAudio.cancel();
        liveWords.clear();
        recorder.samples.clear();
        // Discard provisional and deferred text, including any suffix
        // recognized after losing focus. Never delete from another app.
        sessionText=std::move(typedSoFar);
        sessionUndo.clear();
        if (!sessionText.empty()) {
            remember();
            display(L"Stopped. Delivered words kept in history.",2600,State::Cancel);
        } else {
            if (editedPrevious && !historyOnly && !inApp && !clipboardOnly) remember();
            display(L"Recording cancelled",1700,State::Cancel);
        }
        return;
    }
    if (liveCapture) {
        if (byVoice) {
            liveAudio.cancel();
            liveWords.clear();
            recorder.samples.clear();
        } else liveAudio.push(recorder.samples,true);
    } else if (recorder.samples.size()<rate/5) {
        recorder.samples.clear();
        aside::end();
        if (learning) endLearning();
        if (sampling) { sampling=false; studio::event(L"labCaptureError",L"No audio captured. Try recording a longer sample."); }
        discarded=true;
        display(micLost?L"Mic disconnected. No audio captured.":L"Recording too short",2500,State::Warning);
        return;
    } else jobs.push_back(std::move(recorder.samples));
    if (learning && !inApp) dictionaryEditor.recording(true,true);
    if (busy) processing();
    processNext();
    prepareWriter();
}

void toggleLearning() {
    if (learning && mode) { finish(); return; }
    if (paused || mode || busy || quitting || !lexicon::window) {
        dictionaryEditor.error(paused?L"Resume dictation to record a phrase.":L"Finish the current dictation first.");
        return;
    }
    begin(Toggled,true);
}
void cancelLearning() {
    if (!learning) return;
    if (mode) finish(true);
    else {
        jobs.clear();
        discarded=true;
        endLearning();
        display(L"Phrase cancelled",1800,State::Cancel);
    }
}
#include "studio_bridge.hpp"
#include "selection_actions.hpp"

// Load the writer while the user is still speaking, next to the speech model,
// so it is ready with the transcript. Called at each point where the last
// missing condition can become true. Starts at most one worker a recording.
void prepareWriter() {
    if (writingSession.prepared || liveCapture || discarded || sampling || learning || quitting || writer.running()) return;
    // Leave short taps alone. After Stop, only continue for accepted audio.
    if (mode ? recorder.waiting() || nowMs()-started<300 : !busy && jobs.empty()) return;
    // A request about selected text needs a selection first.
    const auto* profile=aside::job.active?(aside::asking() && aside::job.read?writer.general():nullptr):
        writing::enabled(writingSession.requested)?writer.prompt(writingSession.requested).profile():nullptr;
    if (!profile || (!resident && !planned)) return;
    collectBudget();
    if (waitingForBudget) return;
    const auto target=placementFor(*profile);
    // The RAM left for a separate cleaner is only known once speech is loaded.
    if (!resident && !target.keepSpeech) return;
    writingSession.prepared=true;
    writer.preload(workerPath,*profile,target,nowMs());
}

enum class Delivery { Continue, Stop, Handled };
Delivery acceptText(const live::Piece& piece) {
    if (piece.whole && commands) {
        if (auto request=voice::edit::parse(piece.text)) {
            editSpeech(request);
            return Delivery::Continue;
        }
    }
    auto cmd=commands && piece.whole?voice::parse(piece.text):voice::Command::Text;
    const bool backwards=cmd==voice::Command::Scratch || cmd==voice::Command::Undo;
    std::wstring previous=recent.entries.empty()?L"":recent.entries.front().text;
    if (backwards && sessionText.empty() && !commandOnly && !clipboardOnly &&
        !previous.empty() && (inApp?previousApp:(target==previousTarget && focus==previousFocus))) {
        sessionText=previous;
        joined=previousJoined;
        editedPrevious=true;
    }
    bool unavailable=(backwards && sessionText.empty()) ||
        (cmd==voice::Command::Paste && previous.empty());
    auto before=sessionText;
    bool stop=false;
    if (piece.whole)
        stop=voice::dictate(sessionText,piece.text,previous,commands,sessionRules.get(),&writingSession.literal);
    else live::append(sessionText,piece,commands,sessionRules.get());
    if (before!=sessionText) {
        editNotice.clear();
        sessionUndo.clear();
    }
    commandOnly=commands && cmd!=voice::Command::Text && sessionText.empty();
    if (unavailable && !mode) {
        updateTray();
        display(L"No matching dictation for that command",2600,State::Warning);
        return Delivery::Handled;
    }
    if (!historyOnly && !clipboardOnly && !inApp && !suppressOutput && !locked &&
        !writingSession.defer(editedPrevious)) {
        // Add a separator only at the verified end of our own last
        // sentence. Keep the separator out of history and statistics.
        if (before.empty() && smartSpacing && !editedPrevious &&
            target==previousTarget && focus==previousFocus &&
            voice::needsSpace(previous,sessionText) && sameField())
            joined=correction::immediatelyAfter(focus,previous);
        const auto inserted=changeText(joined && !before.empty()?L" "+before:before,
                                       joined && !sessionText.empty()?L" "+sessionText:sessionText);
        if (sessionText.empty()) joined=false;
        historyOnly=inserted!=Insertion::Done;
        if (liveCapture && !historyOnly) typedSoFar=sessionText;
        if (editedPrevious && historyOnly) {
            sessionText.clear();
            editedPrevious=false;
            commandOnly=true;
        }
        if (inserted==Insertion::Blocked && !continuous && !sessionText.empty() && copyText(sessionText)) {
            remember();
            display(L"Typing blocked. Full text copied to clipboard.",5500,State::Warning);
            updateTray();
            return Delivery::Handled;
        }
    }
    return stop?Delivery::Stop:Delivery::Continue;
}

// Every desktop update is a view. Only the append-only prefix reaches
// commands, the user's document, history, or the optional writer.
bool receiveLive() {
    auto changes=liveAudio.take();
    if (changes.empty()) return false;
    for (const auto& packet:changes) {
        const auto pieces=liveWords.add(wide(packet.text.stable),wide(packet.text.preview),
                                        packet.boundary,commands,sessionRules.get());
        for (const auto& piece:pieces) {
            const auto delivery=acceptText(piece);
            if (delivery==Delivery::Stop) {
                if (mode) finish(false,true);
                return false;
            }
            if (delivery==Delivery::Handled) return true;
        }
    }
    if (mode && desktop::ready() && !suppressOutput && !locked) {
        auto tail=liveWords.tail();
        desktop::send(L"{\"partial\":"+studio::q(sessionText)+L",\"tentative\":"+studio::q(tail)+L"}");
    }
    return false;
}

void schedule(Action action) {
    if (action!=Action::None) PostMessageW(panel,Key,static_cast<WPARAM>(action),0);
}
#include "button_control.hpp"

bool otherModifier() {
    for (int v : {VK_CONTROL,VK_SHIFT,VK_RMENU,VK_LWIN,VK_RWIN,
                  VK_LBUTTON,VK_RBUTTON,VK_MBUTTON,VK_XBUTTON1,VK_XBUTTON2})
        if (GetAsyncKeyState(v)&0x8000) return true;
    return false;
}

// The original Alt-down reaches Windows immediately so shortcuts keep
// their native modifier. Only a solo release needs menu suppression.
// An unassigned key masks Alt menu activation, then releases Alt normally.
bool soloRelease(DWORD scan) {
    INPUT keys[3]{};
    for (auto& k:keys) k.type=INPUT_KEYBOARD;
    keys[0].ki.wVk=keys[1].ki.wVk=0xE8;
    keys[1].ki.dwFlags=KEYEVENTF_KEYUP;
    keys[2].ki.wVk=VK_LMENU;
    keys[2].ki.wScan=static_cast<WORD>(scan);
    keys[2].ki.dwFlags=KEYEVENTF_KEYUP;
    return SendInput(3,keys,sizeof(INPUT))==3;
}
LRESULT CALLBACK shortcut(int code, WPARAM msg, LPARAM data) {
    static bool cancelling=false;
    if (code==HC_ACTION) {
        auto& k=*reinterpret_cast<KBDLLHOOKSTRUCT*>(data);
        const bool up=msg==WM_KEYUP || msg==WM_SYSKEYUP;
        // Some headset drivers synthesize media keys. Dictation's own
        // character, undo and paste events must never trigger a binding.
        if (!(k.flags&LLKHF_INJECTED) || buttons::media(k.vkCode) ||
            (k.vkCode>=VK_F13 && k.vkCode<=VK_F24)) {
            if (k.vkCode==VK_RCONTROL) {
                if (!up) {
                    // Nothing else may be down, or this is part of a shortcut.
                    const bool alone=!rightCtrl.down && selectionKey && speechModel && !controls.choosing && !locked && !sessionBusy() &&
                        !paused && !menuOpen && !quitting && (aside::asking()?mode!=Idle:mode==Idle && !busy) &&
                        (!picker.window || GetForegroundWindow()!=picker.window) &&
                        (!lexicon::window || GetForegroundWindow()!=lexicon::window) && !otherModifier() && !(GetAsyncKeyState(VK_LMENU)&0x8000);
                    if (!rightCtrl.down && rightCtrl.press(alone)) {
                        PostMessageW(panel,remote::Refresh,0,0); // watch for a click with Ctrl held
                        if (mode==Idle) SetTimer(panel,SelectionHold,AltKey::delay,nullptr);
                    } else rightCtrl.down=true;
                } else {
                    KillTimer(panel,SelectionHold);
                    if (auto action=rightCtrl.release(Gesture::TapOrHold);action!=Action::None)
                        PostMessageW(panel,Key,static_cast<WPARAM>(action),2);
                    PostMessageW(panel,remote::Refresh,0,0);
                }
                if (alt.alone) { KillTimer(panel,Hold); schedule(alt.chord()); }
            } else if (k.vkCode==VK_LMENU || (k.vkCode==VK_MENU && !(k.flags & LLKHF_EXTENDED))) {
                if (!up) {
                    if (rightCtrl.alone) { KillTimer(panel,SelectionHold); schedule(rightCtrl.chord()); }
                    if (alt.press(speechModel && controls.leftAlt && !controls.choosing && !locked && !sessionBusy() &&
                         !paused && (!busy || mode) && !menuOpen && !quitting &&
                         (!picker.window || GetForegroundWindow()!=picker.window) &&
                         (mode || !lexicon::window || GetForegroundWindow()!=lexicon::window) && !otherModifier())
                        && mode==Idle && activeGesture()!=Gesture::TapOnly)
                        SetTimer(panel,Hold,AltKey::delay,nullptr);
                } else {
                    KillTimer(panel,Hold);
                    const bool solo=alt.alone;
                    auto action=alt.release(activeGesture());
                    bool masked=solo && soloRelease(k.scanCode);
                    schedule(action);
                    if (masked) return 1;
                }
            } else if (k.vkCode==VK_ESCAPE && (cancelling || (!up && (mode || writer.running() || aside::cardOpen) && !menuOpen && !modified()))) {
                if (!up && !cancelling) PostMessageW(panel,Key,0,1);
                cancelling=!up;
                return 1;
            } else {
                if (!up && alt.alone) {
                    KillTimer(panel,Hold);
                    schedule(alt.chord());
                }
                if (!up && rightCtrl.alone) {
                    KillTimer(panel,SelectionHold);
                    schedule(rightCtrl.chord());
                }
                if (remote::physical(k.vkCode,up)) return 1;
                if (!up && ((liveCapture && !discarded) || (writer.running() && !writer.testing && !writer.itemId)) &&
                    !inApp && !clipboardOnly &&
                    ((k.vkCode>='0' && k.vkCode<='Z') || k.vkCode==VK_BACK || k.vkCode==VK_DELETE ||
                     k.vkCode==VK_RETURN || k.vkCode==VK_SPACE || k.vkCode==VK_TAB ||
                     (k.vkCode>=VK_OEM_1 && k.vkCode<=VK_OEM_3) || (k.vkCode>=VK_OEM_4 && k.vkCode<=VK_OEM_8) ||
                     (k.vkCode>=VK_PRIOR && k.vkCode<=VK_DOWN)))
                    historyOnly=true;
            }
        }
    }
    return CallNextHookEx(nullptr,code,msg,data);
}

void menu() {
    if (menuOpen) return;
    if (quitting) {
        // A stuck graphics driver must not keep the app open forever.
        menuOpen=true;
        if (MessageBoxW(nullptr,L"Zarez is still saving your last dictation. Close now without it?",appName,
                        MB_ICONQUESTION|MB_YESNO|MB_DEFBUTTON2|MB_SETFOREGROUND)==IDYES) engine.close();
        menuOpen=false;
        return;
    }
    menuOpen=true;
    KillTimer(panel,Hold);
    schedule(alt.chord());
    POINT pt;
    GetCursorPos(&pt);
    HMENU m = CreatePopupMenu();
    if (!inSession() && !continuous && !mode && !busy) writer.refresh();
    enum Command {
        Copy=1, Pause, Help, Quit, Clean, Verbatim, English, Detect,
        TapHold, Tap, HoldOnly, Cancel, Standard, Continuous, Clear, Sounds,
        Preview, Type, Clipboard, Stop, Stats, Commands, Launch, SleepNow, Retention=30, Size=40, Dictionary=50, Teach, EnableDictionary, SmartSpacing, Microphone,
        Small, Regular, Large, Top, Bottom, PreviewIndicator, Open, Preferences, Buttons, LeftAlt, PlayToggle, PlayFinish, PlayOff,
        KeepOriginal, Polish, Summary, Cleanup, SkipWriting, CopyOriginal, Models, ResumeRecording, MeetSettings, Item=100
    };
    auto add=[](HMENU popup,UINT id,const wchar_t* label,bool enabled=true,bool checked=false) {
        AppendMenuW(popup,(enabled?MF_STRING:MF_GRAYED)|(checked?MF_CHECKED:0),id,label);
    };
    auto submenu=[](HMENU parent,const wchar_t* name,bool enabled=true) {
        auto child=CreatePopupMenu();
        AppendMenuW(parent,MF_POPUP|(enabled?MF_ENABLED:MF_GRAYED),reinterpret_cast<UINT_PTR>(child),name);
        return child;
    };
    auto divider=[](HMENU popup) { AppendMenuW(popup,MF_SEPARATOR,0,nullptr); };
    auto radio=[](HMENU popup,UINT first,UINT last,UINT selected) {
        CheckMenuRadioItem(popup,first,last,selected,MF_BYCOMMAND);
    };
    const bool idle=!mode && !busy && !inSession();
    if (inSession()) {
        add(m,Open,recordingTask==RecordingTask::Tools?L"Open " APP_TITLE:L"Open recording");
        if (microphoneTool()) add(m,Stop,activeTool==ToolKind::Translate?L"Stop translation":L"Stop and compare");
        if (recordingTask==RecordingTask::Capturing) add(m,Pause,L"Pause recording");
        if (recordingTask==RecordingTask::Paused) add(m,ResumeRecording,L"Resume recording",!locked);
        if (recordingTask==RecordingTask::Capturing || recordingTask==RecordingTask::Paused)
            add(m,Stop,L"Finish recording");
    } else if (hasDesktop) {
        add(m,Open,L"Open " APP_TITLE,idle);
        if (mode==Toggled) add(m,Stop,L"Finish dictation");
        if (mode) add(m,Cancel,liveCapture?L"Cancel remaining dictation":L"Discard recording");
        if (writer.running()) add(m,SkipWriting,(writer.itemId || writer.testing)?L"Cancel writing":L"Keep original");
        add(m,Pause,paused?L"Resume dictation":L"Pause dictation",idle);
        divider(m);
        add(m,Standard,L"Standard",idle);
        add(m,Continuous,speech::streams(speechModel)?L"Continuous":L"Continuous (streaming model required)",idle && speech::streams(speechModel));
        radio(m,Standard,Continuous,continuous?Continuous:Standard);
        if (!continuous) {
            auto output=submenu(m,L"After recording",idle);
            add(output,KeepOriginal,L"Original");
            add(output,Cleanup,L"Clean up",writer.ready(writing::Mode::Cleanup));
            add(output,Polish,L"Polish",writer.ready(writing::Mode::Polish));
            add(output,Summary,L"Summarize",writer.ready(writing::Mode::Summary));
            radio(output,KeepOriginal,Cleanup,KeepOriginal+unsigned(writer.preference));
        }
        divider(m);
        auto history=submenu(m,L"Copy recent",idle && !recent.entries.empty());
        for (size_t i=0;i<std::min(size_t(20),recent.entries.size());++i)
            add(history,Item+UINT(i),recent.label(i,preview).c_str());
        if (!recent.entries.empty()) {
            if (!recent.entries.front().drafts.original.empty()) add(history,CopyOriginal,L"Last original");
            divider(history);
            add(history,Clear,L"Clear history");
        }
        auto shortcuts=submenu(m,L"Tools",idle);
        add(shortcuts,Microphone,L"Microphone");
        add(shortcuts,Buttons,L"Dictation buttons");
        add(shortcuts,Dictionary,L"Dictionary");
        add(shortcuts,Help,L"Voice commands");
        add(shortcuts,Stats,L"Statistics");
        add(shortcuts,Models,L"Models");
        add(shortcuts,MeetSettings,L"Google Meet…");
        divider(shortcuts);
        add(shortcuts,SleepNow,L"Release memory",resident || writer.loaded());
        add(m,Preferences,L"Settings",idle);
    } else
    {
    add(m,Open,L"Open Dictation",idle);
    if (hasDesktop) add(m,Models,L"Models and downloads...",idle);
    if (mode==Toggled) add(m,Stop,L"Finish dictation");
    if (mode) add(m,Cancel,L"Cancel recording");
    if (writer.running()) add(m,SkipWriting,(writer.itemId || writer.testing)?L"Cancel writing":L"Skip writing and keep original");
    if (mode && !recorder.waiting()) {
        std::wstring label;
        for (auto c:recorder.active.name) { label+=c; if (c==L'&') label+=c; }
        add(m,0,label.c_str(),false);
    }
    add(m,Microphone,L"Microphone...",idle);
    if (hasDesktop) add(m,Buttons,L"Dictation buttons...",idle);
    else {
        auto buttonsMenu=submenu(m,L"Dictation buttons",idle);
        add(buttonsMenu,LeftAlt,L"Use left Alt",true,controls.leftAlt);
        divider(buttonsMenu);
        add(buttonsMenu,0,L"Headphones / Play and Pause",false);
        auto play=controls.assigned.find(buttons::play);
        add(buttonsMenu,PlayToggle,L"Start and stop");
        add(buttonsMenu,PlayFinish,L"Finish only");
        add(buttonsMenu,PlayOff,L"Off");
        radio(buttonsMenu,PlayToggle,PlayOff,!play?PlayOff:play->finishOnly?PlayFinish:PlayToggle);
    }
    add(m,Dictionary,L"Personal dictionary...",idle);
    add(m,Stats,L"Statistics...",idle);
    add(m,Copy,L"Copy last text",!recent.entries.empty() && idle);
    if (!recent.entries.empty() && !recent.entries.front().drafts.original.empty())
        add(m,CopyOriginal,L"Copy last original",idle);
    auto history=submenu(m,L"Recent dictations",idle);
    if (recent.entries.empty()) add(history,0,L"No dictations yet",false);
    else {
        add(history,0,L"Select a dictation to copy",false);
        for (size_t i=0;i<std::min(size_t(20),recent.entries.size());++i)
            add(history,Item+UINT(i),recent.label(i,preview).c_str());
        divider(history);
        add(history,Teach,L"Teach a correction...");
        add(history,Clear,L"Clear history");
    }
    divider(m);
    add(m,Standard,L"Standard",idle);
    add(m,Continuous,speech::streams(speechModel)?L"Continuous":L"Continuous (streaming model required)",idle && speech::streams(speechModel));
    radio(m,Standard,Continuous,continuous ? Continuous : Standard);
    if (!continuous) {
        auto keys=submenu(m,L"Left Alt behavior",idle);
        for (unsigned i=0;i<3;++i) add(keys,TapHold+i,gestureNames[i]);
        radio(keys,TapHold,HoldOnly,TapHold+static_cast<unsigned>(gesture));
    }
    divider(m);
    if (speechModel && speech::hasStyle(speechModel->key)) {
        add(m,Clean,L"Clean  -  remove fillers and repeats",idle,clean);
        add(m,Verbatim,L"Verbatim  -  keep spoken wording",idle,!clean);
    }
    if (!continuous) {
        auto writingMenu=submenu(m,L"Writing",idle);
        add(writingMenu,KeepOriginal,L"Off  -  original transcript");
        add(writingMenu,Cleanup,L"Clean up  -  fillers and corrections",writer.ready(writing::Mode::Cleanup));
        add(writingMenu,Polish,L"Polish  -  clear message",writer.ready(writing::Mode::Polish));
        add(writingMenu,Summary,L"Summarize  -  shorter message",writer.ready(writing::Mode::Summary));
        radio(writingMenu,KeepOriginal,Cleanup,KeepOriginal+unsigned(writer.preference));
        if (!writer.available) add(writingMenu,0,L"Writing pack missing",false);
    }
    if (hasDesktop) add(m,Preferences,L"Settings...",idle);
    else {
    auto options=submenu(m,L"Settings",idle);
    if (speechModel && speech::englishOnly(speechModel->key)) add(options,0,L"English only",false);
    else if (speechModel && speech::autoOnly(speechModel->key)) add(options,0,L"Detect language",false);
    else {
        add(options,English,L"English");
        add(options,Detect,L"Detect language");
        if (speechLanguage=="en" || speechLanguage=="auto")
            radio(options,English,Detect,speechLanguage=="auto"?Detect:English);
    }
    divider(options);
    add(options,Type,L"Type in the active field");
    add(options,Clipboard,L"Copy to clipboard only");
    radio(options,Type,Clipboard,clipboardOnly ? Clipboard : Type);
    divider(options);
    auto limit=submenu(options,L"History size");
    for (unsigned i=0;i<std::size(Recent::sizes);++i) {
        auto n=Recent::sizes[i];
        add(limit,Size+i,(L"Keep last "+std::to_wstring(n)).c_str(),true,n==recent.limit);
    }
    add(options,Preview,L"Show text previews in history",true,preview);
    add(options,Sounds,L"Start and stop sounds",true,sounds);
    auto indicatorMenu=submenu(options,L"Recording indicator");
    add(indicatorMenu,Small,L"Small");
    add(indicatorMenu,Regular,L"Standard");
    add(indicatorMenu,Large,L"Large");
    radio(indicatorMenu,Small,Large,Small+indicatorSize);
    divider(indicatorMenu);
    add(indicatorMenu,Top,L"Top center");
    add(indicatorMenu,Bottom,L"Bottom center");
    radio(indicatorMenu,Top,Bottom,indicatorTop?Top:Bottom);
    divider(indicatorMenu);
    add(indicatorMenu,PreviewIndicator,L"Preview indicator");
    divider(options);
    add(options,SmartSpacing,L"Smart spacing between dictations",true,smartSpacing);
    add(options,Commands,L"Voice commands (English)",true,commands);
    add(options,EnableDictionary,L"Apply personal dictionary",lexicon::library.available(),lexicon::library.enabled);
    add(options,Launch,L"Start with Windows",true,startsWithWindows());
    auto idleMenu=submenu(options,L"Release model after");
    constexpr auto retentionNames=std::array{L"5 minutes",L"10 minutes",L"30 minutes",L"1 hour",L"2 hours",L"Never"};
    static_assert(retentionNames.size()==std::size(memory::durations));
    for (size_t i=0;i<retentionNames.size();++i)
        add(idleMenu,Retention+UINT(i),retentionNames[i],true,idleMinutes==memory::durations[i]);
    add(options,SleepNow,L"Release models now",resident || writer.loaded());
    }
    divider(m);
    add(m,Pause,paused?L"Resume dictation":L"Pause dictation",idle);
    add(m,Help,L"How to dictate",idle);
    }
    divider(m);
    add(m,Quit,L"Quit",!inSession());
    SetForegroundWindow(panel);
    UINT cmd=TrackPopupMenu(m,TPM_RETURNCMD|TPM_RIGHTBUTTON,pt.x,pt.y,0,panel,nullptr);
    DestroyMenu(m);
    menuOpen=false;
    PostMessageW(panel,WM_NULL,0,0);
    if (inSession()) {
        if (cmd==Open) PostMessageW(panel,OpenApp,0,0);
        if (cmd==Stop || cmd==Pause) studio::event(L"sessionControl",cmd==Stop?L"finish":L"pause");
        if (cmd==ResumeRecording && recordingTask==RecordingTask::Paused && !locked)
            studio::event(L"sessionControl",L"resume");
        return;
    }
    if (cmd==Quit) { PostMessageW(panel,WM_CLOSE,0,0); return; }
    if (cmd==SkipWriting && writer.running()) { writer.skip(); return; }
    if ((cmd==Cancel || cmd==Stop) && mode) { finish(cmd==Cancel); return; }
    if (!cmd || !idle || mode || busy) return;
    if (cmd==Open) { PostMessageW(panel,OpenApp,0,0); return; }
    if (cmd>=KeepOriginal && cmd<=Cleanup) {
        if (continuous) return;
        writer.preference=writing::mode(cmd-KeepOriginal);
        if (cmd==KeepOriginal) writer.release();
        saveSettings();
        return;
    }
    if (hasDesktop) {
        const wchar_t* page=cmd==Models?L"models":cmd==Buttons?L"buttons":cmd==Preferences?L"settings":cmd==Stats?L"stats":cmd==Microphone?L"mic":
            cmd==Dictionary?L"book":cmd==Teach?L"teach":cmd==Help?L"commands":cmd==MeetSettings?L"googleMeet":nullptr;
        if (page) { desktop::open(panel,page); return; }
    }
    if (cmd==LeftAlt || (cmd>=PlayToggle && cmd<=PlayOff)) {
        if (cmd==LeftAlt) controls.leftAlt=!controls.leftAlt;
        else if (cmd==PlayOff) controls.assigned.erase(buttons::play);
        else controls.assigned.set(buttons::play,cmd==PlayFinish);
        saveSettings();
        display(cmd==PlayOff?L"Headphone button released":cmd==PlayFinish?L"Play / Pause finishes recording":hint(),2400);
        return;
    }
    if (cmd>=Small && cmd<=PreviewIndicator) {
        if (cmd<=Large) indicatorSize=cmd-Small;
        else if (cmd<=Bottom) indicatorTop=cmd==Top;
        previewIndicator();
        if (cmd!=PreviewIndicator) saveSettings();
        return;
    }
    if (cmd==Microphone) { picker.show(); return; }
    if (cmd==Stats) { dashboard::show(); return; }
    if (cmd==Dictionary || cmd==Teach) { dictionaryEditor.show(cmd==Teach); return; }
    if (cmd==EnableDictionary) {
        lexicon::library.enabled=!lexicon::library.enabled;
        dictionaryEditor.sync();
        display(lexicon::library.enabled?L"Personal dictionary enabled":L"Personal dictionary paused",2200);
        saveSettings(); return;
    }
    if (cmd==SmartSpacing) {
        smartSpacing=!smartSpacing;
        display(smartSpacing ? L"Smart spacing on" : L"Smart spacing off",1800);
        saveSettings(); return;
    }
    if (cmd==Commands) {
        commands=!commands;
        display(commands?L"Voice commands on":L"Voice commands off",2200);
        saveSettings(); return;
    }
    if (cmd==Launch) {
        bool on=!startsWithWindows();
        display(!setStartup(on,exePath,cpu)?L"Could not change startup setting":
            on?L"Start with Windows enabled":L"Start with Windows disabled",2500);
        return;
    }
    if (cmd==SleepNow) { unload(); display(L"Models released",2000); return; }
    if (cmd>=Retention && cmd<Retention+std::size(memory::durations)) {
        idleMinutes=memory::durations[cmd-Retention];
        display(idleMinutes?L"Release after "+std::to_wstring(idleMinutes)+L" minutes idle":L"Idle release off",2200);
        saveSettings(); return;
    }
    if (cmd==CopyOriginal && !recent.entries.empty()) {
        const auto& original=recent.entries.front().drafts.original;
        if (!original.empty()) display(copyText(original)?L"Original copied":L"Clipboard unavailable. Try again.",2200);
        return;
    }
    if (cmd==Copy || cmd>=Item) {
        size_t index=cmd==Copy ? 0 : cmd-Item;
        if (index<recent.entries.size())
            display(copyText(recent.entries[index].text)?L"Copied to clipboard":L"Clipboard unavailable. Try again.",2200);
        return;
    }
    if (cmd==Clear) {
        suggestions.clear();readback.cancel();
        recent.entries.clear(); previousTarget=nullptr;
        previousUndo.clear(); sessionUndo.clear(); previousClipboard=0;
        dictionaryEditor.clearReview();
        studio::sync();
        display(L"Dictation history cleared",2000);
        return;
    }
    if (cmd==Pause) {
        paused=!paused;
        updateTray();
        display(paused ? L"Dictation paused" : hint(),2300);
        return;
    }
    if (cmd==Help) {
        MessageBoxW(nullptr,
           L"Use Dictation buttons in the tray menu to enable left Alt or Play / Pause. By default you can tap left Alt to start and again to finish, or hold it to talk in Standard mode.\n\n"
           L"Continuous uses Parakeet Unified, Parakeet Multitalker or Voxtral Mini Realtime. Tap to start or finish. "
           L"Escape discards pending audio. Delivered words stay in history. Stay in the same text field.\n\n"
           L"Say commands as separate phrases: new paragraph, new line, scratch that (last sentence), undo dictation, repeat previous dictation, period, comma, question mark, exclamation mark or stop listening. Disable under Settings for literal text.\n\n"
           L"Microphone > Auto follows the Windows default and can switch to another input if needed. Select one device to lock it. Test microphone checks its level.\n\n"
           L"Pause before and after a voice edit. Try replace Monday with Tuesday, capitalize last word, uppercase last word, lowercase last word, delete last word or undo edit. Keep the caret after your dictation.\n\n"
           L"Personal dictionary lets you correct spellings or expand a shortcut spoken on its own. Select Teach a correction in Recent dictations to learn from an earlier message.\n\n"
           L"Choose Recent dictations to copy a session. History stays on this PC unless you turn that off in Settings. "
           L"Clipboard-only mode copies the complete text when you finish.",appName,MB_OK);
        return;
    }
    if (cmd==Standard || cmd==Continuous) {
        setContinuous(cmd==Continuous);
        display(hint(),2300);
    } else if (cmd>=TapHold && cmd<=HoldOnly) {
        gesture=static_cast<Gesture>(cmd-TapHold);
        display(hint(),2300);
    } else if (cmd>=Clean && cmd<=Detect) {
        if (cmd<=Verbatim) clean=cmd==Clean;
        else speechLanguage=cmd==Detect?"auto":"en";
        display(cmd<=Verbatim?style():cmd==Detect?L"Auto language":L"English",2200);
    } else if (cmd>=Size && cmd<Size+std::size(Recent::sizes)) {
        recent.resize(Recent::sizes[cmd-Size]);
        display(L"Keep last "+std::to_wstring(recent.limit)+L" in memory",2100);
    } else if (cmd==Sounds) {
        sounds=!sounds;
        display(sounds?L"Sounds on":L"Sounds off",2000);
    } else if (cmd==Preview) {
        preview=!preview;
        display(preview?L"Text previews on":L"Text previews hidden",2000);
    } else if (cmd==Type || cmd==Clipboard) {
        clipboardOnly=cmd==Clipboard;
        display(clipboardOnly?L"Copy to clipboard when finished":L"Type in the active field",2200);
    }
    saveSettings();
}
LRESULT CALLBACK windowProc(HWND w, UINT msg, WPARAM wp, LPARAM lp) {
    // The route flags only control window activation. The desktop obtains
    // the recording mode from the verified bridge and its local preference.
    if (googleMeetOpen && msg==googleMeetOpen && wp>0 && wp<=0x7fffffff && (lp==0 || lp==1)) {
        if (hasDesktop) desktop::open(panel,(lp?L"auto-meet-":L"meet-")+std::to_wstring(wp));
        return 0;
    }
    if (icon.hWnd && taskbarCreated && msg==taskbarCreated) {
        Shell_NotifyIconW(NIM_ADD,&icon); return 0;
    }
    switch (msg) {
    case remote::Dispatch: remote::dispatch(); return 0;
    case remote::Refresh: remote::refresh(); return 0;
    case WM_INPUT_DEVICE_CHANGE:
        if (wp==GIDC_REMOVAL) remote::pads.forget(reinterpret_cast<HANDLE>(lp));
        return 0;
    case WM_INPUT:
        remote::pads.input(reinterpret_cast<HRAWINPUT>(lp),[](buttons::Code code){
            remote::queue(code,controls.press(code,buttons::Signal::Toggle,remote::state(),nowMs()));
        });
        break; // DefWindowProc cleans up foreground raw input.
    case media_buttons::message:
    case WM_APPCOMMAND:
        if (remote::media(msg,wp,lp)) return TRUE;
        break;
    case WM_WTSSESSION_CHANGE:
        if (wp==WTS_SESSION_LOCK || wp==WTS_CONSOLE_DISCONNECT || wp==WTS_REMOTE_DISCONNECT) {
            locked=true;deliveredAt=0;readback.cancel();
            if (inSession()) studio::event(L"sessionControl",L"lock");
            if (mode || (busy && !writer.itemId)) suppressOutput=true;
            remote::leave(L"focus");
            studio::stopMeter();
            if (writer.testing) writer.skip();
            // Nobody can press Stop on the lock screen, so the microphone closes.
            if (mode) {
                historyOnly=true;
                finish(learning || sampling || aside::asking());
            }
        } else if (wp==WTS_SESSION_UNLOCK || wp==WTS_CONSOLE_CONNECT || wp==WTS_REMOTE_CONNECT) {
            locked=false;
            if (inSession()) studio::event(L"sessionControl",L"unlock");
        }
        remote::refresh();
        return 0;
    case WM_DISPLAYCHANGE:
    case WM_DPICHANGED:
        dpiMonitor=nullptr;
        break;
    case WM_THEMECHANGED:
    case WM_SETTINGCHANGE:
        dpiMonitor=nullptr;
        overlay.readMotion();
        indicatorAppearance();
        if (desktop::ready() && !appearance) desktop::send(L"{\"themeChanged\":1}");
        break;
    case OpenApp:
        if (hasDesktop) desktop::open(panel,(inSession()||pendingRecordingDraft)?L"recordings":speechModel?L"home":L"models");
        else PostMessageW(panel,desktop::unavailable,0,0);
        return 0;
    case SyncApp: studio::sync(); return 0;
    case desktop::action: {
        std::wstring request;
        if (desktop::take(wp,request)) studio::handle(request);
        else if (desktop::takeCard(wp,request)) aside::card(request);
        return 0;
    }
    case desktop::closed:
        if (recordingTask==RecordingTask::Tools) {
            ModelClient::weightsFolder=places::modelFolder(dataFolder);
            findSpeechModel();writer.refresh();
        }
        pendingRecordingDraft=false;
        if (inSession()) {
            recordingTask=RecordingTask::None;
            remote::refresh();
            updateTray();
        }
        remote::leave(nullptr);
        studio::stopMeter();
        if (mode && inApp) finish(true);
        if (writer.testing) writer.skip();
        if (sampling) { discarded=true; jobs.clear(); sampling=false; }
        return 0;
    case desktop::unavailable:
        hasDesktop=false;
        MessageBoxW(nullptr,L"Couldn't open the window. Extract the complete app or run Setup again. "
            L"On older Windows versions, install Microsoft .NET Framework 4.8.",appName,MB_OK|MB_ICONINFORMATION);
        // Let a fresh installation discover a repaired runtime on restart.
        if (!speechModel && !mode && !busy && !installer.current) PostMessageW(panel,WM_CLOSE,0,0);
        return 0;
    case WM_NCHITTEST: return HTTRANSPARENT;
    case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
    case Written: written(w); return 0;
    case selected::Answered: aside::reader.answered(wp); return 0;
    case WM_RENDERFORMAT: aside::paster.render(UINT(wp)); return 0;
    case Planned:
        if (!loading || quitting) return 0;
        if (lp && !speechCpu) {
            // Speech is starting again on the CPU. Plan when it has loaded.
            if (writer.preparing()) writer.release();
            writingSession.prepared=planned=false;
            return 0;
        }
        writingBudget=wp;
        planned=true;
        prepareWriter();
        return 0;
    case Loaded:
        worker.join();
        if (loadError.empty()) {
            try { describeWorker(speechPlan); }
            catch (const std::exception& e) { loadError=wide(e.what()); engine.release(); }
        }
        busy=loading=false;
        lastUse=nowMs();
        if (quitting) {
            // Words spoken while the model loaded still reach History.
            if (loadError.empty() && !discarded) processNext();
            if (!busy) DestroyWindow(w);
            return 0;
        }
        resident=loadError.empty();
        planned=false;
        if (resident) {
            if (!speechCpu && loadedCpu) studio::notify(L"GPU unavailable. Using the CPU for speech this session.");
            metrics.cpu=speechCpu=loadedCpu;
            cleanupRamLimit=speechCpu?0:writing::systemCleanupBudget();
        }
        modelState();
        updateTray();
        if (!resident) {
            if (writer.preparing()) writer.release();
            if (mode) finish(true);
            hideIndicator();
            if (learning) endLearning();
            if (sampling) { sampling=false; studio::event(L"labCaptureError",L"Speech model unavailable."); }
            aside::end();
            jobs.clear();
            MessageBoxW(nullptr,(loadError+L"\n\nCheck the model and DLLs or try Start on CPU.cmd.").c_str(),appName,MB_ICONERROR);
        } else {
            metrics.load=unsigned(nowMs()-launched);
            if (!discarded) { processNext(); prepareWriter(); }
        }
        return 0;
    case Tray:
        if (lp==NIN_BALLOONUSERCLICK) PostMessageW(panel,OpenApp,0,0);
        else if (lp==WM_LBUTTONUP && hasDesktop && !mode) PostMessageW(panel,OpenApp,0,0);
        else if (lp==WM_RBUTTONUP || lp==WM_LBUTTONUP) menu();
        return 0;
    case Key:
        if (lp==1 && writer.running()) { writer.skip(); return 0; }
        if (lp==1 && !mode && aside::cardOpen) { aside::closeCard(); return 0; }
        if ((busy && !mode) || paused || quitting || locked || controls.choosing || sessionBusy()) return 0;
        if (lp==1) { if (mode) finish(true); return 0; }
        switch (static_cast<Action>(wp)) {
        case Action::Toggle:
            if (mode==Toggled) finish();
            else if (!mode) begin(Toggled,false,false,false,lp==2);
            break;
        case Action::ReleaseHold: if (mode==Held) finish(); break;
        case Action::CancelHold: if (mode==Held) finish(true); break;
        default: break;
        }
        return 0;
    case writing::ModelDownload::Done: {
        if (!installer.current) return 0;
        const auto* model=installer.current;
        installer.finish(w);
        studio::downloadFinished(*model);
        return 0;
    }
    case WM_TIMER:
        if (wp==writing::ModelDownload::Timer) { studio::downloadStatus(); return 0; }
        if (wp==WaitForKeys) {
            if (quitting || !modified() || nowMs()>=releaseDeadline) {
                KillTimer(w,WaitForKeys);
                releaseDeadline=0;
                PostMessageW(w,Complete,0,0);
            }
            return 0;
        }
        if (wp==selected::Timer) { aside::reader.tick(); aside::paster.tick(); return 0; }
        if (wp==remote::Deadline) { remote::tick(); return 0; }
        if (wp==studio::Meter) { studio::tick(); return 0; }
        if (wp==WriterTimer) {
            if (writer.running() && (writer.skipping() || nowMs()-writer.started>=writing::timeoutMs))
                writer.skip(true);
            return 0;
        }
        if (wp==IdleTimer) {
            history::save(recent);
            if (readback.take(suggestions,lexicon::library.book())) {
                studio::notify(L"Review a suggested spelling in Dictionary.");
                studio::sync();
            }
            // A dictation can still be finishing when a meeting starts decoding.
            if (sessionBusy() && !mode && !busy && (resident || writer.loaded())) unload();
            if (!mode && !busy && !menuOpen) {
                const auto now=nowMs();
                if (hasDesktop && !quitting && !locked && !inSession() && !installer.current && desktop::trayUpdate(now,settings))
                    studio::trayAlert(L"Zarez update ready",L"Open Settings > Advanced to install the verified update.");
                bool changed=false;
                if (resident && memory::expired(idleMinutes,lastUse,now)) { unloadSpeech(); changed=true; }
                if (writer.loaded() && memory::expired(idleMinutes,writer.lastUse,now)) { writer.release(); changed=true; }
                changed=idleMemory(now) || changed;
                if (changed) { studio::sync();studio::stream(); }
            }
        } else if (wp==Hold) {
            KillTimer(w,Hold);
            if (controls.leftAlt && !controls.choosing && !locked && !sessionBusy() &&
                !paused && !busy && !menuOpen && !quitting &&
                alt.timeout(activeGesture(),mode)==Action::StartHold) begin(Held);
        } else if (wp==SelectionHold) {
            KillTimer(w,SelectionHold);
            if (selectionKey && !controls.choosing && !locked && !sessionBusy() && !paused && !busy && !menuOpen && !quitting &&
                rightCtrl.timeout(Gesture::TapOrHold,mode)==Action::StartHold) begin(Held,false,false,false,true);
        } else if (wp==Hide) {
            KillTimer(w,Hide);
            if (!mode && !animationPeriod) hideIndicator();
        } else if (wp==Animate) {
            if (animationPeriod && mode) showTime();
            else if (animationPeriod && busy) processing();
        } else if (wp==Tick && mode) {
            const bool wasWaiting=recorder.waiting();
            const auto previousSamples=recorder.samples.size();
            const auto input=recorder.read(nowMs());
            if (wasWaiting!=recorder.waiting()) updateTray();
            if (input!=microphone::State::Live) waveform.clear();
            else {
                const auto added=recorder.samples.size()-previousSamples;
                waveform.push(added?recorder.samples.data()+previousSamples:nullptr,added,nowMs());
            }
            if (input==microphone::State::Switched) showInputUntil=nowMs()+2600;
            if (input==microphone::State::Lost) {
                micLost=true;
                finish();
            } else if (nowMs()-started >= (learning ? 12000u : maxSeconds*1000u)) finish();
            else {
                if (input==microphone::State::Live) prepareWriter();
                if (liveCapture) {
                    liveAudio.push(recorder.samples);
                    receiveLive();
                    if (!mode) return 0;
                }
                if (wasWaiting!=recorder.waiting() || !animationPeriod) showTime();
                studio::stream();
            }
        }
        return 0;
    case Complete: {
        // A short result may be ready while the user still holds the
        // modifiers of their finish shortcut. Capture has already stopped.
        // Delay delivery without blocking the hook or bypassing sameField.
        if (!mode && !quitting && !discarded && !inApp && !clipboardOnly &&
            releaseDeadline>nowMs() && modified() && SetTimer(w,WaitForKeys,25,nullptr)) return 0;
        worker.join();
        busy = false;
        if (quitting) {
            // Words that were already spoken stay in History.
            if (!sampling && !learning && !aside::asking() && !discarded && !editedPrevious) {
                historyOnly=true;
                if (liveCapture) receiveLive();
                else if (!failed && !result.empty())
                    voice::dictate(sessionText,result,L"",false,sessionRules.get(),&writingSession.literal);
                if (!sessionText.empty()) remember();
            }
            DestroyWindow(w);
            return 0;
        }
        lastUse=nowMs();
        if (!cpuWorker.empty()) {
            describeWorker(cpuWorker);
            cpuWorker.clear();
            metrics.cpu=speechCpu=loadedCpu=true;
            cleanupRamLimit=0;
            studio::notify(L"GPU unavailable. Using the CPU for speech this session.");
        }
        collectBudget();
        const bool wasLive=liveCapture;
        liveCapture=false;
        typedSoFar.clear();
        if (discarded) { if(failed) unload(); result.clear(); updateTray(); return 0; }
        if (wasLive) {
            metrics.parts=liveAudio.updates;
            metrics.audio=unsigned(liveAudio.samples*1000/rate);
            const bool handled=!failed && receiveLive();
            liveAudio.clear();
            liveWords.clear();
            if (handled) { updateTray(); return 0; }
            if (failed) studio::notify(L"Continuous stopped. "+streamingError);
        }
        if (sampling) {
            sampling=false;
            if (failed) unload();
            auto text=failed?std::wstring():sessionRules?sessionRules->apply(result):result;
            result.clear();
            if (text.empty()) studio::event(L"labCaptureError",failed?L"Transcription failed. Try again.":L"No speech detected. Try recording again.");
            else studio::event(L"labHeard",text);
            updateTray();
            hideIndicator();
            return 0;
        }
        if (aside::asking()) {
            if (failed) {
                unload();
                aside::end();
                updateTray();
                display(L"Transcription failed",3000,State::Warning);
                return 0;
            }
            const auto request=dictionary::trim(sessionRules?sessionRules->apply(result):result);
            result.clear();
            updateTray();
            aside::heard(request);
            return 0;
        }
        if (learning) {
            // Dedicated capture never enters the normal insertion, commands,
            // recent history, clipboard, or statistics path.
            learning=false;
            if (failed) unload();
            if (inApp) {
                auto phrase=dictionary::selection(result);
                if (phrase.empty() || phrase.size()>dictionary::maxHeard) studio::notify(L"Try recording a shorter, clearer phrase.");
                else studio::event(L"heard",phrase);
            } else dictionaryEditor.recorded(result);
            result.clear();
            updateTray();
            if (failed && !inApp) dictionaryEditor.error(L"Recognition failed. Try again.");
            hideIndicator();
            return 0;
        }
        metrics.processing+=elapsed;
        if (failed) {
            unload();
            sessionFailed=true;
            jobs.clear();
            if (mode) {
                KillTimer(panel,Tick);
                recorder.close(); recorder.samples.clear(); liveWords.clear();
                mode=Idle;
                stopped=nowMs();
            }
        } else if (!result.empty()) {
            auto complete=std::move(result);
            result.clear();
            if (acceptText({std::move(complete),true,false})==Delivery::Handled) return 0;
        }
        processNext();
        return 0;
    }
    case WM_CLOSE:
        if (recordingTask==RecordingTask::Tools && desktop::ready()) {
            desktop::open(panel,L"models");
            studio::notify(L"Finish the current task before quitting.");
            return 0;
        }
        if (inSession() && desktop::ready()) {
            bringFrom.clear();
            desktop::open(panel,L"recordings");
            studio::notify(L"Finish or discard the recording before quitting.");
            return 0;
        }
        if (pendingRecordingDraft && desktop::ready()) {
            bringFrom.clear();
            desktop::open(panel,L"recordings");
            studio::event(L"sessionControl",L"quit");
            return 0;
        }
        installer.cancel();
        if (writer.running()) writer.skip();
        if (mode) finish(true);
        if (busy) { quitting=true; display(L"Closing after the current operation..."); }
        else DestroyWindow(w);
        return 0;
    case WM_DESTROY:
        history::save(recent);
        WTSUnRegisterSessionNotification(w);
        remote::release();
        aside::reader.cancel(); aside::paster.close(); aside::closeCard();
        studio::stopMeter(); desktop::close();
        picker.hide();
        if (lexicon::window) DestroyWindow(lexicon::window);
        if (dashboard::window) DestroyWindow(dashboard::window);
        if (hook) UnhookWindowsHookEx(hook);
        if (icon.hWnd) Shell_NotifyIconW(NIM_DELETE,&icon);
        if (recordingIcon) DestroyIcon(recordingIcon);
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(w,msg,wp,lp);
}
} // namespace

int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int) {
    if (!wcsncmp(args,L"--writing-worker",16)) {
        for (const auto& profile:writing::models) {
            const auto cmd=L"--writing-worker "+writing::wideName(profile.key);
            if (cmd==args || cmd+L" --cpu"==args) return writingWorker(cmd!=args,profile);
            if (cmd+L" --prime"==args) return writingWorker(false,profile,true);
        }
        return 1;
    }
    if (!wcsncmp(args,L"--speech-worker",15)) {
        // Preserve the original worker command for older local clients.
        if (!lstrcmpW(args,L"--speech-worker") || !lstrcmpW(args,L"--speech-worker --cpu"))
            return speechWorker(wcsstr(args,L"--cpu")!=nullptr,speech::original);
        for (const auto& model:speech::models) {
            const auto cmd=L"--speech-worker "+writing::wideName(model.key);
            if (cmd==args || cmd+L" --cpu"==args) return speechWorker(cmd!=args,model);
        }
        return 1;
    }
    SetProcessDPIAware();
    auto stop = [](const wchar_t* message) {
        MessageBoxW(nullptr,message,appName,MB_ICONERROR); return 1;
    };
    speechCpu=cpu=wcsstr(args,L"--cpu")!=nullptr;
    bool startup=wcsstr(args,L"--startup")!=nullptr;
    const auto path=places::self();
    if (path.empty()) return stop(L"Could not locate the app.");
    // Keep the legacy mutex name so an older copy cannot also dictate.
    HANDLE single=nullptr;
    std::wstring earlierCopy;
    for (;;) {
        single=CreateMutexW(nullptr,FALSE,L"Local\\ParakeetReduxDesktopF9");
        if (single && GetLastError()!=ERROR_ALREADY_EXISTS) break;
        if (single) CloseHandle(single);
        if (startup) return 0;
        const auto active=FindWindowW(L"CohereDictationStatus",nullptr);
        if (!active) return stop(L"Quit the other dictation app from the system tray first.");
        DWORD pid=0;
        GetWindowThreadProcessId(active,&pid);
        HANDLE process=OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION|SYNCHRONIZE,FALSE,pid);
        std::wstring owner(32768,L'\0');
        DWORD count=DWORD(owner.size());
        if (!process || !QueryFullProcessImageNameW(process,0,owner.data(),&count)) count=0;
        owner.resize(count);
        if (owner.empty() || !_wcsicmp(owner.c_str(),path.c_str())) {
            if (process) CloseHandle(process);
            PostMessageW(active,OpenApp,0,0);
            return 0;
        }
        // An update that was extracted or installed elsewhere. Opening the
        // old copy instead would look as if the update did nothing.
        earlierCopy=places::folderOf(owner);
        const auto question=L"Another copy of the app is running from:\n"+earlierCopy+
            L"\n\nClose it and use this one? Your settings and data stay.";
        const bool replace=MessageBoxW(nullptr,question.c_str(),appName,MB_OKCANCEL|MB_ICONQUESTION)==IDOK;
        if (replace) PostMessageW(active,WM_CLOSE,0,0);
        const bool closed=replace && WaitForSingleObject(process,20000)==WAIT_OBJECT_0;
        CloseHandle(process);
        if (!replace) return 0;
        if (!closed) return stop(L"The other copy is still busy. Finish the recording there, quit it from the system tray, then open this one again.");
    }
    exePath=workerPath=path;
    places::program=places::folderOf(path);
    dataFolder=places::data();
    if (!dataFolder.empty()) CreateDirectoryW(dataFolder.c_str(),nullptr);
    if (dataFolder.empty() || !SetCurrentDirectoryW(dataFolder.c_str()))
        return stop(L"Could not open the data folder in your Windows profile.");
    auto imported=earlier::firstStart(dataFolder,earlierCopy);
    while (imported.blocked && !places::exists(dataFolder+earlier::settingsFile)) {
        const auto question=L"The settings of your earlier copy could not be read:\n"+imported.from+
            L"\n\nTry again? Choose No to start with new settings.";
        imported=earlier::firstStart(dataFolder,earlierCopy,MessageBoxW(nullptr,question.c_str(),appName,MB_YESNO|MB_ICONWARNING)==IDNO);
    }
    if (imported.skipped) greeting=L"Some files from your earlier copy could not be brought in. They are still in "+imported.from;
    else if (!imported.from.empty()) greeting=L"Your settings and data are here. From now on they stay with every update.";
    // Start with Windows and the Chrome connection follow the copy in use.
    constexpr auto previousRun=L"ZarezFresh";
    {
        const bool separate=!earlier::registered(runKey,previousRun).empty();
        const auto start=earlier::registered(runKey,separate?previousRun:runValue);
        const auto own=L"\""+path+L"\"";
        if (!start.empty() && _wcsnicmp(start.c_str(),own.c_str(),own.size()) &&
            setStartup(true,path,start.find(L" --cpu")!=start.npos) && separate)
            RegDeleteKeyValueW(HKEY_CURRENT_USER,runKey,previousRun);
        const auto bridge=places::program+L"Desktop\\com.zarez.meet.json";
        const auto meet=earlier::registered(earlier::meetHost,nullptr);
        if (!meet.empty() && _wcsicmp(meet.c_str(),bridge.c_str()) && GetFileAttributesW(bridge.c_str())!=INVALID_FILE_ATTRIBUTES)
            RegSetKeyValueW(HKEY_CURRENT_USER,earlier::meetHost,nullptr,REG_SZ,bridge.c_str(),DWORD((bridge.size()+1)*sizeof(wchar_t)));
    }
    ModelClient::weightsFolder=places::modelFolder(dataFolder);
    lexicon::library.load(dataFolder+L"PersonalDictionary.tsv");
    dashboard::stats.load();
    modelState();
    WNDCLASSW wc{};
    wc.lpfnWndProc = windowProc;
    wc.hInstance = instance;
    loadSettings();
    wc.lpszClassName = L"CohereDictationStatus";
    wc.hCursor = LoadCursorW(nullptr,IDC_ARROW);
    if (!RegisterClassW(&wc)) return stop(L"Cannot register the status window.");
    panel = CreateWindowExW(WS_EX_TOOLWINDOW|WS_EX_NOACTIVATE|WS_EX_TOPMOST|WS_EX_LAYERED|WS_EX_TRANSPARENT,
                           wc.lpszClassName,appName,WS_POPUP,0,0,1,1,nullptr,nullptr,instance,nullptr);
    if (!panel) return stop(L"Cannot create the status window.");
    if (auto dc=GetDC(nullptr)) {
        screenDpi=GetDeviceCaps(dc,LOGPIXELSY);
        ReleaseDC(nullptr,dc);
    }
    taskbarCreated = RegisterWindowMessageW(L"TaskbarCreated");
    googleMeetOpen = RegisterWindowMessageW(L"Zarez.GoogleMeet.Open.v1");
    icon.cbSize=sizeof(icon);
    icon.hWnd=panel;
    icon.uID=1;
    icon.uFlags=NIF_ICON|NIF_MESSAGE|NIF_TIP;
    icon.uCallbackMessage=Tray;
    icon.hIcon=idleIcon=LoadIconW(instance,MAKEINTRESOURCEW(1));
    lstrcpyW(icon.szTip,MODEL_NAME L"  |  Ready");
    if (!Shell_NotifyIconW(NIM_ADD,&icon)) return stop(L"Cannot add the microphone tray icon.");
    overlay.readMotion();
    recordingIcon=indicator::Canvas::recordingIcon();
    hook=SetWindowsHookExW(WH_KEYBOARD_LL,shortcut,GetModuleHandleW(nullptr),0);
    if (!hook) { DestroyWindow(panel); return stop(L"Could not enable keyboard shortcuts."); }
    WTSRegisterSessionNotification(panel,NOTIFY_FOR_THIS_SESSION);
    SetTimer(panel,IdleTimer,1000,nullptr);
    updateTray();
    HRESULT com=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
    hasDesktop=SUCCEEDED(com) && desktop::installed();
    if (!startup && hasDesktop) desktop::open(panel,speechModel?L"home":L"models");
    else if (!startup && !speechModel) PostMessageW(panel,desktop::unavailable,0,0);
    if (!lexicon::library.available()) display(L"Check PersonalDictionary.tsv. Dictionary unavailable.",5500,State::Warning);
    else if (!startup && !hasDesktop && speechModel) display(std::wstring(L"Ready   /   ")+hint(),3200);
    MSG msg;
    while (GetMessageW(&msg,nullptr,0,0)>0) {
        if (picker.window && (msg.hwnd==picker.window || IsChild(picker.window,msg.hwnd)) &&
            IsDialogMessageW(picker.window,&msg)) continue;
        if (lexicon::window && (msg.hwnd==lexicon::window || IsChild(lexicon::window,msg.hwnd)) &&
            dictionaryEditor.route(msg)) continue;
        TranslateMessage(&msg);
        DispatchMessageW(&msg);
    }
    if (worker.joinable()) worker.join();
    if (installer.current) { installer.cancel();installer.finish(panel); }
    recorder.close();
    overlay.reset();
    engine.release();
    writer.release();
    if (!bringFrom.empty()) {
        const auto brought=earlier::replace(dataFolder,bringFrom);
        if (brought.skipped)
            MessageBoxW(nullptr,((brought.blocked?L"That data could not be read. Your current data is unchanged. The other data is in:\n":
                L"Some files could not be brought over. They are still in:\n")+bringFrom).c_str(),appName,MB_ICONWARNING);
    }
    if (SUCCEEDED(com)) CoUninitialize();
    CloseHandle(single);
    if (!bringFrom.empty()) {
        auto command=L"\""+exePath+L"\""+(cpu?L" --cpu":L"");
        STARTUPINFOW si{};
        si.cb=sizeof(si);
        PROCESS_INFORMATION next{};
        if (CreateProcessW(exePath.c_str(),command.data(),nullptr,nullptr,FALSE,0,nullptr,nullptr,&si,&next)) {
            CloseHandle(next.hThread);
            CloseHandle(next.hProcess);
        }
    }
    return 0;
}
