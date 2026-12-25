// Runs on the recorder UI thread. The desktop front end sends a fixed
// set of actions and receives snapshots and live recording state.
namespace studio {
using std::wstring;
using std::to_wstring;
using Args=std::vector<wstring>;
constexpr UINT Meter=7;
uint64_t until=0;
microphone::Device meter;
bool heardSound=false;
microphone::Inputs devices;
wstring q(const wstring& value) {
    wstring out=L"\"";
    for (auto c:value) {
        if (c==L'"' || c==L'\\') { out+=L'\\'; out+=c; }
        else if (c==L'\n') out+=L"\\n";
        else if (c==L'\r') out+=L"\\r";
        else if (c==L'\t') out+=L"\\t";
        else if (c>=32) out+=c;
    }
    return out+L"\"";
}
void event(const wstring& key,const wstring& text) {
    desktop::send(L"{"+q(key)+L":"+q(text)+L"}");
}
void notify(const wstring& text) { event(L"toast",text); }
void stream() {
    if (!desktop::ready()) return;
    const auto now=nowMs();
    auto ms=mode?now-started:metrics.recording;
    wstring what=mode?(recorder.waiting()?L"waiting":learning?L"learning":L"recording"):
        writer.running()?L"writing":busy?L"processing":until?L"testing":L"idle";
    auto peak=mode?recorder.peak:meter.peak;
    // Reuse the indicator's per-block RMS envelope for the desktop waveform.
    // Keep the peak sample separate for the microphone level meter.
    const auto envelope=mode?L",\"envelope\":"+to_wstring(std::lround(waveform.levels.back()*1000.f)):L"";
    const int lag=mode && liveCapture?(loading?-1:int(liveAudio.backlogSeconds())):0;
    desktop::send(L"{\"live\":"+q(what)+L",\"ms\":"+to_wstring(ms)+envelope+
        L",\"streamLag\":"+to_wstring(lag)+
        L",\"level\":"+to_wstring(peak)+L",\"input\":"+q(mode?recorder.active.name:meter.active.name)+
        L",\"remaining\":"+to_wstring(until>now?(until-now+999)/1000:0)+
        L",\"writing\":"+to_wstring(unsigned(writer.active))+L",\"writingId\":"+to_wstring(writer.itemId)+
        L",\"learning\":"+to_wstring(learning)+
        L",\"labTest\":"+to_wstring(writer.testing)+L",\"labRecording\":"+to_wstring(sampling)+
        L",\"sleep\":"+to_wstring(!resident && !loading && !writer.loaded() && !writer.running())+L"}");
}
#include "writing/bridge.hpp"

void sync(bool refreshInputs=false) {
    if (!desktop::ready()) return;
    if (refreshInputs) devices=microphone::enumerate();
    wstring json=L"{\"state\":{\"settings\":{";
    auto flag=[&](const wchar_t* name,unsigned value) {
        json+=q(name)+L":"+to_wstring(value)+L",";
    };
    flag(L"continuous",continuous); flag(L"gesture",unsigned(gesture));
    flag(L"clean",clean); flag(L"automatic",speechLanguage!="en"); flag(L"clipboard",clipboardOnly);
    json+=L"\"language\":"+q(writing::wideName(speechLanguage))+L",";
    flag(L"limit",recent.limit); flag(L"keepHistory",history::keep); flag(L"previews",preview); flag(L"sounds",sounds);
    flag(L"suggest",suggestions.enabled); flag(L"editors",suggestions.editors);
    flag(L"spacing",smartSpacing); flag(L"commands",commands); flag(L"dictionary",lexicon::library.enabled);
    flag(L"startup",startsWithWindows()); flag(L"idle",idleMinutes); flag(L"paused",paused);
    flag(L"size",indicatorSize); flag(L"top",indicatorTop);
    flag(L"theme",appearance);
    flag(L"leftAlt",controls.leftAlt); flag(L"selectionKey",selectionKey); flag(L"writing",unsigned(automaticWriting()));
    json+=L"\"mic\":"+q(picker.selection.id)+L",\"micName\":"+q(picker.selection.name)+L"},";
    flag(L"saved",dashboard::saved); flag(L"cpu",speechCpu); flag(L"ready",resident); flag(L"loading",loading);
    flag(L"writable",lexicon::library.available());
    flag(L"writingPack",writer.available);
    if (resident) json+=L"\"writerLimit\":"+to_wstring(writingBudget)+
        L",\"cleanupRamLimit\":"+to_wstring(cleanupRamLimit)+L",";
    json+=writingState();
    json+=L"\"writer\":"+q(writer.device)+L",";
    json+=L"\"buttons\":[";
    for (auto b:controls.assigned.list) {
        if (json.back()!=L'[') json+=L',';
        json+=L"["+to_wstring(b.code)+L","+q(buttons::label(b.code))+L","+to_wstring(b.finishOnly?1:b.selection?2:0)+L"]";
    }
    json+=L"],\"device\":"+q(resident?deviceName:L"")+L",\"inputs\":[";
    for (const auto& d:devices) {
        if (json.back()!=L'[') json+=L',';
        json+=L"["+q(d.id)+L","+q(d.name)+L","+to_wstring(d.standard)+L"]";
    }
    json+=L"],\"recent\":[";
    for (const auto& e:recent.entries) {
        if (json.back()!=L'[') json+=L',';
        const auto& d=e.drafts;
        json+=L"["+q(e.time)+L","+q(e.text)+L","+q(d.original)+L","+q(d.polish)+L","+q(d.summary)+
              L","+to_wstring(unsigned(d.delivered))+L","+to_wstring(d.polishMs)+L","+to_wstring(d.summaryMs)+
              L","+to_wstring(e.id)+L","+q(d.cleanup)+L","+to_wstring(d.cleanupMs)+L","+to_wstring(e.date)+L"]";
    }
    json+=L"],\"book\":[";
    for (const auto& e:lexicon::library.book().entries) {
        if (json.back()!=L'[') json+=L',';
        json+=L"["+q(e.heard)+L","+q(e.written)+L","+to_wstring(e.shortcut)+L"]";
    }
    json+=L"],\"suggestions\":[";
    if (suggestions.enabled) for (const auto& hint:suggestions.list()) {
        if (hint.dismissed || hint.examples.size()<2 ||
            lexicon::library.book().find(hint.change.from)!=dictionary::none) continue;
        if (json.back()!=L'[') json+=L',';
        json+=L"["+q(hint.change.from)+L","+q(hint.change.to)+L","+to_wstring(hint.examples.size())+L"]";
    }
    json+=L"],\"stats\":[";
    for (const auto& e:dashboard::stats.rows) {
        if (json.back()!=L'[') json+=L',';
        json+=L"[";
        for (auto v:{e.date,e.time,e.words,e.length,e.recording,e.audio,e.processing,e.delay,e.load,e.parts,e.live,e.cpu,e.writingMs,e.writtenAs,e.outputWords}) {
            if (json.back()!=L'[') json+=L',';
            json+=to_wstring(v);
        }
        json+=L"]";
    }
    desktop::send(json+L"]}}");
    stream();
}
void stopMeter() {
    if (!until) return;
    KillTimer(panel,Meter);
    meter.close(); meter.samples.clear(); until=0;
    PostMessageW(panel,remote::Refresh,0,0);
    stream();
}
void startMeter() {
    if (!desktop::ready() || GetForegroundWindow()!=desktop::window || locked || mode || busy || until) return;
    if (!meter.open(picker.selection.id,nowMs())) {
        notify(L"Check microphone access or select another input.");
        return;
    }
    heardSound=false; until=nowMs()+10000;
    if (!SetTimer(panel,Meter,50,nullptr)) {
        stopMeter(); notify(L"Microphone test unavailable."); return;
    }
    PostMessageW(panel,remote::Refresh,0,0);
    stream();
}
void tick() {
    auto now=nowMs();
    if (!until) return;
    if (!desktop::ready() || IsIconic(desktop::window) || GetForegroundWindow()!=desktop::window) {
        stopMeter(); return;
    }
    if (now>=until) {
        stopMeter();
        if (controls.choosing) event(L"buttonTest",L"No press detected with the microphone on. Try another button.");
        else notify(heardSound?L"Test complete. Signal detected.":L"No signal. Check mute or select another input.");
        return;
    }
    if (meter.read(now)==microphone::State::Lost) { stopMeter(); notify(L"Microphone disconnected."); return; }
    heardSound=heardSound || meter.peak>100;
    meter.samples.clear(); stream();
}
void setting(const wstring& key,const wstring& v) {
    auto n=unsigned(wcstoul(v.c_str(),nullptr,10));
    if (key==L"theme") {
        if (v.size()!=1 || v[0]<L'0' || v[0]>L'9' || n>indicator::maxAppearance)return;
        appearance=n;
        indicatorAppearance();
        saveSettings();
        return;
    }
    if (key==L"gesture" && n<=2) gesture=static_cast<Gesture>(n);
    else if (key==L"continuous") {
        if (v!=L"0" && v!=L"1") return;
        if (n && !speech::streams(speechModel)) {
            notify(L"Choose a streaming speech model for Continuous mode.");
            return;
        }
        setContinuous(n!=0);
    }
    else if (key==L"writing" && n<=3) {
        if (continuous) { notify(L"Automatic writing is available in Standard.");return; }
        writer.refresh();
        if (n && !writer.ready(writing::mode(n))) { notify(L"Choose an installed writer in Models first."); return; }
        writer.preference=writing::mode(n);
        if (!n) writer.release();
    }
    else if (key==L"language" || key==L"automatic") {
        const auto code=key==L"language"?writing::encode(v):std::string(n?"auto":"en");
        if (!speechModel || !speech::supportsLanguage(speechModel->key,code)) return;
        speechLanguage=code;
    }
    else if (key==L"limit") recent.resize(n);
    else if (key==L"keepHistory") {
        history::enable(n!=0,recent);
        if (!history::keep) { suggestions.clear();readback.cancel(); }
        if (history::failed) { history::keep=false; notify(L"Could not save history. Check that the data folder is writable."); }
    }
    else if (key==L"idle" && memory::valid(n) && v==to_wstring(n)) idleMinutes=n;
    else if (key==L"size" && n<=2) { indicatorSize=n; previewIndicator(); }
    else if (key==L"top") { indicatorTop=n!=0; previewIndicator(); }
    else if (key==L"startup") {
        if (!setStartup(n!=0,exePath,cpu)) notify(L"Windows could not change the sign-in setting.");
    } else if (key==L"mic") {
        auto inputs=microphone::enumerate();
        auto found=std::find_if(inputs.begin(),inputs.end(),[&](const auto& i){return i.id==v;});
        if (v.empty()) picker.selection={};
        else if (found!=inputs.end()) picker.selection=*found;
        else { notify(L"This input is no longer available."); return; }
    } else {
        const std::pair<const wchar_t*,bool*> options[]={
            {L"clean",&clean},{L"suggest",&suggestions.enabled},{L"editors",&suggestions.editors},
            {L"clipboard",&clipboardOnly},{L"spacing",&smartSpacing},{L"commands",&commands},
            {L"leftAlt",&controls.leftAlt},{L"selectionKey",&selectionKey},{L"dictionary",&lexicon::library.enabled},{L"previews",&preview},{L"sounds",&sounds},{L"paused",&paused}
        };
        for (auto& item:options) if (key==item.first) *item.second=n!=0;
        if (!suggestions.editors || !suggestions.enabled || !lexicon::library.enabled) readback.cancel();
        if (!suggestions.enabled || (key==L"editors" && !suggestions.editors)) suggestions.clear();
    }
    saveSettings();
}
size_t index(const wstring& id) {
    if (id.empty() || id.find_first_not_of(L"0123456789")!=wstring::npos) return dictionary::none;
    return std::wcstoul(id.c_str(),nullptr,10);
}
void bookAction(const Args& a) {
    auto& lib=lexicon::library;
    auto b=lib.book();
    size_t i=index(a[1]);
    if (i!=dictionary::none && i>=b.entries.size()) { notify(L"This entry is no longer available."); return; }
    bool test=a[0]==L"try";
    if (a[0]==L"deleteRule") {
        if (i==dictionary::none) return;
        b.entries.erase(b.entries.begin()+i);
    } else {
        if (a.size()<5) return;
        if (!test || (!a[2].empty() && !a[3].empty())) {
            auto error=b.set(i,{a[2],a[3],a[4]==L"1"});
            if (error.empty() && test && commands &&
                (voice::parse(a[2])!=voice::Command::Text || voice::edit::parse(a[2])))
                error=L"Voice commands take priority here.";
            if (!error.empty()) { event(test?L"ruleWarning":L"ruleError",error); return; }
        }
        if (test) {
            if (a.size()>=6) event(L"sample",dictionary::Matcher(b).apply(a[5].empty()?a[2]:a[5]));
            return;
        }
    }
    auto error=lib.save(std::move(b));
    if (error.empty() && a[0]==L"saveRule" && a.size()>=3) suggestions.ignore(a[2]);
    if (error.empty()) event(L"savedRule",a[0]==L"deleteRule"?L"Entry removed":L"Entry saved");
    else event(L"ruleError",error);
}
void setRecording(RecordingTask next) {
    const bool open=inSession(),blocked=sessionBusy();
    recordingTask=next;
    if (open!=inSession() || blocked!=sessionBusy()) remote::refresh();
    if (sessionBusy() && !mode && !busy && !writer.running()) unload();
    updateTray();
}
// A Windows notification for calls that need attention while the desktop is
// in the background. Clicking it opens Zarez.
void trayAlert(const wstring& title,const wstring& text) {
    if (!icon.hWnd) return;
    auto alert=icon;
    alert.uFlags=NIF_INFO;
    alert.dwInfoFlags=NIIF_INFO|NIIF_RESPECT_QUIET_TIME;
    lstrcpynW(alert.szInfoTitle,title.c_str(),64);
    lstrcpynW(alert.szInfo,text.c_str(),256);
    Shell_NotifyIconW(NIM_MODIFY,&alert);
}
// Manual sessions require the foreground desktop. A linked Google Meet
// session can start from Chrome while the user stays in the call.
bool meetAutoEnabled() {
    constexpr auto key=L"Software\\Google\\Chrome\\NativeMessagingHosts\\com.zarez.meet";
    DWORD mode=0,size=sizeof(mode);
    if(RegGetValueW(HKEY_CURRENT_USER,key,L"ZarezAutoRecord",RRF_RT_REG_DWORD,nullptr,&mode,&size)!=ERROR_SUCCESS ||
       (mode!=1 && mode!=2))return false;
    const auto expected=exePath.substr(0,exePath.rfind(L'\\')+1)+L"Desktop\\com.zarez.meet.json";
    wstring file(expected.size()+1,L'\0');
    size=DWORD(file.size()*sizeof(wchar_t));
    return RegGetValueW(HKEY_CURRENT_USER,key,nullptr,RRF_RT_REG_SZ,nullptr,file.data(),&size)==ERROR_SUCCESS &&
           _wcsicmp(file.c_str(),expected.c_str())==0;
}
void reserveRecording(const Args& a) {
    if (a.size()!=2 || (a[1]!=L"record" && a[1]!=L"notes" && a[1]!=L"meet")) return;
    bool allowed=a[1]==L"meet"?meetAutoEnabled():GetForegroundWindow()==desktop::window;
    if (quitting || locked || !desktop::ready() || !allowed) {
        event(L"sessionPermit",L"Bring Zarez to the front and try again.");
        return;
    }
    if (inSession() || controls.choosing || menuOpen || (installer.current && a[1]!=L"meet") || mode || busy || loading ||
        writer.running()) {
        event(L"sessionPermit",L"Finish the current task first.");
        return;
    }
    stopMeter();
    unload();
    setRecording(a[1]==L"notes"?RecordingTask::Notes:RecordingTask::Opening);
    event(L"sessionPermit",L"ok");
    stream();
}
void handle(const wstring& request) {
    Args a;
    size_t start=0;
    for (;;) {
        auto end=request.find(31,start);
        a.emplace_back(request.substr(start,end-start));
        if (end==wstring::npos) break;
        if (a.size()>=9) return;
        start=end+1;
    }
    const auto& cmd=a[0];
    if (cmd==L"sessionDraft" && a.size()==2) { pendingRecordingDraft=a[1]==L"1";return; }
    if (cmd==L"beginTool") {
        if (quitting || locked || !desktop::ready() || inSession() || menuOpen || controls.choosing ||
            installer.current || mode || busy || loading || writer.running() || GetForegroundWindow()!=desktop::window) {
            event(L"toolPermit",L"Finish the current task and bring Zarez to the front.");
            return;
        }
        stopMeter();unload();
        activeTool=a.size()==2 && a[1]==L"Translate"?ToolKind::Translate:
            a.size()==2 && a[1]==L"Compare"?ToolKind::VoiceTest:ToolKind::Other;
        setRecording(RecordingTask::Tools);
        event(L"toolPermit",L"ok");
        stream();
        return;
    }
    if (recordingTask==RecordingTask::Tools) {
        if (cmd==L"typeTranslation" && activeTool==ToolKind::Translate && a.size()==5) {
            // The desktop has already checked the focused UI Automation
            // element. Recheck both window handles before every input batch.
            const auto w=reinterpret_cast<HWND>(std::wcstoull(a[1].c_str(),nullptr,10));
            const auto f=reinterpret_cast<HWND>(std::wcstoull(a[2].c_str(),nullptr,10));
            DWORD process=0;
            bool ok=!locked && !quitting && w && f && GetWindowThreadProcessId(w,&process) &&
                process!=GetCurrentProcessId() && process==std::wcstoul(a[3].c_str(),nullptr,10) &&
                w!=desktop::window && IsWindowEnabled(f) && !selection::terminalWindow(selected::className(w)) &&
                (selected::className(f)!=L"Edit" || (correction::native(f) && !(GetWindowLongW(f,GWL_STYLE)&ES_READONLY))) &&
                !a[4].empty() && a[4].size()<=4096 &&
                std::none_of(a[4].begin(),a[4].end(),[](wchar_t ch){return ch<32 || ch==127;});
            if (!ok || insertText(a[4],w,f)!=Insertion::Done) event(L"toolNotice",L"Typing stopped. Copy the translation here.");
        } else if (cmd==L"endTool") {
            ModelClient::weightsFolder=places::modelFolder(dataFolder);
            findSpeechModel();writer.refresh();
            setRecording(RecordingTask::None);
            stream();sync();
        } else if (cmd==L"beginSession") event(L"sessionPermit",L"Finish the current task first.");
        else if (cmd==L"copy" && a.size()==2) notify(copyText(a[1])?L"Copied to clipboard":L"Clipboard unavailable. Try again.");
        return;
    }
    if (cmd==L"beginSession") { reserveRecording(a);return; }
    if (cmd==L"sessionAlert" && a.size()==3) { trayAlert(a[1],a[2]);return; }
    if (inSession()) {
        bool handled=true;
        if (cmd==L"endSession") {
            setRecording(RecordingTask::None);
            stream();
            sync();
        } else if (cmd==L"sessionState" && a.size()==2) {
            if (a[1]==L"recording") {
                setRecording(RecordingTask::Capturing);
                if (locked) event(L"sessionControl",L"lock");
            } else if (a[1]==L"paused") setRecording(RecordingTask::Paused);
            else if (a[1]==L"processing") setRecording(RecordingTask::Processing);
        } else handled=false;
        if (handled) return;
        // Pages, settings and the dictionary stay usable during a session.
        // Only work that needs a model waits for the transcription.
        static const std::set<wstring> light{L"init",L"refresh",L"stopMeter",L"setting",L"copy",L"try",L"saveRule",
            L"deleteRule",L"clearHistory",L"resetStats",L"cancelModel",L"notices",L"modelsFolder",L"cancel",L"stop",L"close",L"quit"};
        if (sessionBusy() && !light.count(cmd)) {
            if (cmd==L"setupModels") desktop::send(L"{\"setupResult\":"+q(L"Available when the current recording is ready.")+L"}");
            notify(L"Available when the current recording is ready.");
            return;
        }
    }
    if (cmd==L"setupModels" || cmd==L"installModel" || cmd==L"getAndUse" || cmd==L"useModel" || cmd==L"streamModel" || cmd==L"queueModel" ||
        cmd==L"unqueueModel" || cmd==L"cancelModel" || cmd==L"modelSource" || cmd==L"modelLink") { installCommand(a); return; }
    if (cmd==L"vcRuntime" || cmd==L"modelsFolder" || cmd==L"notices") {
        if (quitting || locked || !desktop::ready() || GetForegroundWindow()!=desktop::window) return;
        const auto folder=cmd==L"notices"?places::program+L"licenses":dataFolder;
        const wchar_t* target=cmd==L"vcRuntime"?L"https://aka.ms/vc14/vc_redist.x64.exe":folder.c_str();
        if (INT_PTR(ShellExecuteW(desktop::window,L"open",target,nullptr,nullptr,SW_SHOWNORMAL))<=32)
            notify(L"Couldn't open this location.");
        return;
    }
    if (cmd==L"bringData" && a.size()==2) {
        if (quitting || locked || !desktop::ready() || GetForegroundWindow()!=desktop::window) return;
        if (mode || busy || controls.choosing || installer.current || inSession() || pendingRecordingDraft || writer.running()) {
            notify(L"Finish the current task first.");
            return;
        }
        const auto from=earlier::locate(a[1],dataFolder);
        if (from.empty()) { notify(L"No Zarez data in that folder. Choose the one that contains Zarez.exe.");return; }
        // The files change after everything here has closed them.
        bringFrom=from;
        PostMessageW(panel,WM_CLOSE,0,0);
        return;
    }
    if (cmd==L"writingReport" || cmd==L"cleanupReport") {
        if (a.size()!=1 || quitting || locked || !desktop::ready() || GetForegroundWindow()!=desktop::window) return;
        const auto report=exePath.substr(0,exePath.rfind(L'\\')+1)+
            (cmd==L"cleanupReport"?L"verification\\cleanup\\results.html":L"verification\\prompts\\results.html");
        if (GetFileAttributesW(report.c_str())==INVALID_FILE_ATTRIBUTES ||
            INT_PTR(ShellExecuteW(desktop::window,L"open",report.c_str(),nullptr,nullptr,SW_SHOWNORMAL))<=32)
            notify(L"Open the report in the verification folder. Extract the complete update if missing.");
        return;
    }
    if (cmd==L"labRecord" || cmd==L"labTest" || cmd==L"labBench" || cmd==L"labSave") { promptCommand(a); return; }
    if (remote::handle(a)) return;
    if (cmd==L"init" || cmd==L"refresh") {
        if (!mode && !busy) { findSpeechModel(); collectBudget(); checkBudget(); }
        writer.refresh(); sync(true); downloadStatus();
        if (cmd==L"init" && !greeting.empty()) { notify(greeting);greeting.clear(); }
        return;
    }
    if (cmd==L"stopMeter") { stopMeter(); return; }
    if (cmd==L"cancelLearn") { if (mode && learning) finish(true); return; }
    if (cmd==L"endBench") {
        // Release only the worker used by this comparison. A new recording,
        // another model, or a normal manual edit may already have taken over.
        if (a.size()==2 && !busy && !mode && !writer.running() && !writer.preparing() &&
            writer.loaded() && writing::wideName(writer.loadedKey)==a[1]) {
            writer.release();
            stream();
        }
        return;
    }
    if (cmd==L"cancelTest") { if (writer.testing) writer.skip(); return; }
    if (cmd==L"skipWriting") { writer.skip(); return; }
    if (cmd==L"stop" || cmd==L"cancel") {
        if (mode) finish(cmd==L"cancel");
        stopMeter(); stream(); return;
    }
    if (cmd==L"close") { desktop::close(); return; }
    if (cmd==L"quit") { PostMessageW(panel,WM_CLOSE,0,0); return; }
    if (controls.choosing) return;
    if (cmd==L"copy" && a.size()==2) {
        notify(copyText(a[1])?L"Copied to clipboard":L"Clipboard unavailable. Try again."); return;
    }
    if (cmd==L"try" && a.size()>1) { bookAction(a); return; }
    if (mode || busy) { notify(L"Finish dictating first."); sync(); return; }
    if (cmd==L"test" && until) { stopMeter(); return; }
    stopMeter();
    if (cmd==L"record" || cmd==L"learn") {
        if (paused) { notify(L"Resume dictation first."); return; }
        if (GetForegroundWindow()!=desktop::window) return;
        if (!canDictate()) return;
        begin(Toggled,cmd==L"learn");
        if (!mode) notify(L"Check microphone access or select another input.");
        stream(); return;
    }
    if (cmd==L"test") { startMeter(); return; }
    if (cmd==L"write" && a.size()==3) {
        writeAgain(unsigned(index(a[1])),writing::mode(unsigned(index(a[2]))));
        sync(); return;
    }
    if (cmd==L"ignoreSpelling" && a.size()==2) { suggestions.ignore(a[1]);sync();return; }
    if (cmd==L"corrected" && a.size()==4 && suggestions.enabled && lexicon::library.enabled) {
        auto id=index(a[1]),version=index(a[2]);
        if (version>3) return;
        for (const auto& row:recent.entries) if (row.id==id) {
            const auto& drafts=row.drafts;
            const auto& before=version==0?drafts.source(row.text):version==1?drafts.polish:
                version==2?drafts.summary:drafts.cleanup;
            if (suggestions.add(spellingHints::edit(before,a[3]),row.id,lexicon::library.book())) {
                sync();notify(L"Review a suggested spelling in Dictionary.");
            }
            break;
        }
        return;
    }
    if (cmd==L"checkWriting") {
        writer.refresh();
        notify(writer.available?L"Writing pack found":L"Writing pack not found. Check the folder location.");
    }
    if (cmd==L"setting" && a.size()==3) setting(a[1],a[2]);
    else if (cmd==L"clearHistory") {
        suggestions.clear();readback.cancel();
        recent.entries.clear(); previousTarget=nullptr; previousUndo.clear(); sessionUndo.clear(); previousClipboard=0;
        dictionaryEditor.clearReview(); notify(L"History cleared");
    } else if (cmd==L"resetStats") {
        dashboard::stats.rows.clear(); dashboard::saved=dashboard::stats.save(); lastTime.clear();
        notify(dashboard::saved?L"Statistics reset":L"Could not write the statistics file.");
    } else if (cmd==L"sleep") { unload(); notify(L"Models released"); }
    else if (cmd==L"preview") previewIndicator();
    else if ((cmd==L"saveRule" || cmd==L"deleteRule") && a.size()>1) bookAction(a);
    sync(cmd==L"setting" && a.size()>1 && a[1]==L"mic");
}
} // namespace studio
