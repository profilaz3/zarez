// Included inside studio. Keep editable fields separate all the way through
// the WebView, host and worker. The sample is never part of a saved prompt.
void labResult(const wstring& text,unsigned ms,const wstring& device) {
    desktop::send(L"{\"labResult\":"+q(text)+L",\"ms\":"+to_wstring(ms)+L",\"device\":"+q(device)+
        L",\"loadMs\":"+to_wstring(writer.reply.loadMs)+L",\"rewriteMs\":"+to_wstring(writer.reply.rewriteMs)+L"}");
}
wstring promptJson(const writing::Prompt& p) {
    auto field=[](const std::string& s) { return q(writing::decode(s,false)); };
    return L"{\"model\":"+field(p.model)+L",\"instruction\":"+field(p.instruction)+
        L",\"example\":"+field(p.example)+L",\"answer\":"+field(p.answer)+
        L",\"reminder\":"+field(p.reminder)+L",\"guidance\":"+(p.guidance?L"true":L"false")+L"}";
}
void sync(bool);
bool hasRuntimeLibraries() {
    wchar_t system[MAX_PATH]{};
    auto length=GetSystemDirectoryW(system,MAX_PATH);
    if (!length || length>=MAX_PATH) return true;
    for (auto file:{L"MSVCP140.dll",L"VCRUNTIME140.dll",L"VCRUNTIME140_1.dll"})
        if (!writing::fileAt(wstring(system)+L"\\"+file) && !writing::fileAt(places::program+file)) return false;
    return true;
}
template<typename Catalog>
wstring modelList(const Catalog& models) {
    auto field=[](const std::string& s) { return q(writing::decode(s,false)); };
    wstring json=L"[";
    for (const auto& model:models) {
        if (json.size()>1) json+=L',';
        json+=L"{\"key\":"+field(model.key)+L",\"name\":"+field(model.name)+
              L",\"repo\":"+field(model.repo)+L",\"file\":"+field(model.file)+
              L",\"streaming\":"+to_wstring(speech::streams(&model))+
              L",\"bytes\":"+to_wstring(model.bytes)+L",\"license\":"+field(model.license)+
              L",\"sha\":"+field(model.sha256)+L",\"installed\":"+to_wstring(writing::localWeights(model))+L"}";
    }
    return json+L"]";
}
// A single explicit request owns the two transfers. Closing a window,
// minimizing it, or moving focus must not restart a download.
struct SetupSelection {
    const assets::Model* speech=nullptr;
    const assets::Model* extra=nullptr;
    std::string language;
    bool pair=false,original=false;
} setup;
// At most one speech file can be active or queued in Models.
std::string downloadLanguage;
std::string streamDownload;
wstring writingState() {
    using namespace writing;
    const auto& config=writer.prompts.config;
    auto field=[](const std::string& s) { return q(decode(s,false)); };
    ULARGE_INTEGER space{};
    const bool known=GetDiskFreeSpaceExW(ModelClient::weightsFolder.c_str(),&space,nullptr,nullptr)!=FALSE;
    const auto written=installer.current?installer.progress():0;
    return L"\"speech\":{\"folder\":"+q(ModelClient::weightsFolder)+L",\"selected\":"+field(speechModel?speechModel->key:"")+
        L",\"preparing\":"+field(setup.speech?setup.speech->key:"")+
        L",\"pair\":"+to_wstring(setup.pair?1:0)+
        L",\"extra\":"+field(setup.extra?setup.extra->key:"none")+
        L",\"language\":"+field(setup.language)+
        L",\"models\":"+modelList(speech::models)+L",\"runtime\":"+to_wstring(speechRuntime())+
        L",\"vc\":"+to_wstring(hasRuntimeLibraries())+L",\"reserve\":"+to_wstring(diskReserve)+
        L",\"written\":"+to_wstring(written)+L",\"free\":"+(known?to_wstring(space.QuadPart):L"null")+L"},"
        L"\"lab\":{\"saved\":[null,"+promptJson(config.polish)+L","+promptJson(config.summary)+L","+promptJson(writer.cleanup)+
        L"],\"original\":[null,"+promptJson(originalPrompt(Mode::Polish))+L","+promptJson(originalPrompt(Mode::Summary))+L","+promptJson(cleanupPrompt())+
        L"],\"keepDetails\":"+field(keepDetails)+
        L",\"runtime\":"+to_wstring(runtimePresent())+L",\"readable\":"+to_wstring(writer.prompts.available())+
        L",\"loaded\":"+field(writer.loadedKey)+L",\"models\":"+modelList(models)+L"},";
}
void downloadStatus() {
    const auto* profile=installer.current;
    desktop::send(L"{\"labDownload\":"+q(profile?writing::wideName(profile->key):L"")+
        L",\"queued\":"+q(installer.queued?writing::wideName(installer.queued->key):L"")+
        L",\"bytes\":"+to_wstring(installer.progress())+L",\"stopping\":"+to_wstring(installer.cancelling())+L"}");
}
void selectVoice(const assets::Model& model,const std::string& language,bool startContinuous) {
    if (speechModel!=&model) {
        speechModel=&model;
        // Changing models retries the user's original GPU/CPU preference.
        speechCpu=cpu;
        if (continuous && !speech::streams(speechModel)) {
            continuous=false;
            notify(L"Switched to Standard. This model does not stream.");
        }
        unloadSpeech();
    }
    if (!language.empty() && speech::supportsLanguage(model.key,language)) speechLanguage=language;
    if (!speech::supportsLanguage(model.key,speechLanguage))
        speechLanguage=speech::englishOnly(model.key)?"en":"auto";
    if (startContinuous) setContinuous(true);
}
wstring useModel(const assets::Model& model,const std::string& language={},bool startContinuous=false) {
    if (mode || busy || controls.choosing || locked || quitting)
        return L"Finish the current task, then select the installed model.";
    if (!writing::localWeights(model)) return L"Model file missing or incomplete. Refresh the model list.";
    if (model.speech()) {
        if (!writing::speechRuntime()) return L"Speech runtime missing. Reinstall the app.";
        if (startContinuous && !speech::streams(&model)) return L"Choose a model that supports streaming.";
        selectVoice(model,language,startContinuous);
        if (!WritePrivateProfileStringW(L"Dictation",L"SpeechModel",writing::wideName(model.key).c_str(),settings))
            return L"Using this speech model until you quit. Check folder permissions to save your choice.";
        saveSettings();
    } else {
        if (!writing::runtimePresent()) return L"Writing runtime missing. Reinstall the app.";
        if (writing::cleanupOnly(model.key)) {
            // This choice is independent of the user's two editable prompts.
            if (!WritePrivateProfileStringW(L"Dictation",L"CleanupModel",writing::wideName(model.key).c_str(),settings))
                return L"Could not save your cleanup model. Check folder permissions.";
            writer.cleanup=writing::cleanupPrompt(*writing::findModel(model.key));
            if (writer.loaded() && writer.loadedKey!=model.key) writer.release();
            return {};
        }
        const auto& c=writer.prompts.config;
        if (c.polish.model!=model.key || c.summary.model!=model.key) {
            auto error=writer.prompts.useForBoth(model.key);
            if (!error.empty()) return error;
        }
        if (writer.loaded() && writer.loadedKey!=model.key) writer.release();
    }
    return {};
}
void modelResult(const assets::Model& model,const wstring& error,bool activate) {
    writer.refresh();
    updateTray();
    sync(false);
    const auto key=q(writing::wideName(model.key));
    if (!error.empty()) {
        desktop::send(L"{\"labInstallError\":"+q(error)+L",\"modelKey\":"+key+L"}");
    } else {
        desktop::send(L"{\"labInstalled\":"+key+L",\"selected\":"+to_wstring(activate)+L"}");
    }
    downloadStatus();
}
void finishSetup(const wstring& problem) {
    setup={};
    installer.queued=nullptr;
    writer.refresh();
    updateTray();
    sync(false);
    downloadStatus();
    desktop::send(L"{\"setupResult\":"+q(problem)+L"}");
}

// A completed speech model is usable even if the optional download
// is skipped or fails. Change After recording only once the pair is ready.
void advanceSetup() {
    if (continuous) {
        finishSetup(L"Switch to Standard before choosing a pair.");
        return;
    }
    using writing::localWeights;
    const auto* voice=setup.speech;
    const auto* extra=setup.extra;
    installer.queued=nullptr;
    if (!localWeights(*voice)) {
        if (!installer.start(voice,panel)) {
            finishSetup(L"Couldn’t start speech download. Check the app files and try again.");
            return;
        }
        if (extra && !localWeights(*extra)) installer.enqueue(*extra);
        sync(false);
        downloadStatus();
        return;
    }
    if (!setup.pair && (speechModel!=voice || speechLanguage!=setup.language)) {
        // Persist the language even if the optional download is cancelled.
        const auto error=useModel(*voice,setup.language);
        if (!error.empty()) { finishSetup(error); return; }
    }
    if (extra && !localWeights(*extra)) {
        if (!installer.start(extra,panel)) {
            finishSetup(L"Couldn’t start the writing download.");
            return;
        }
        sync(false);
        downloadStatus();
        return;
    }
    // A switch from an existing configuration must survive a cancelled
    // download. Only activate the pair once both files are on disk.
    if (setup.pair) {
        if (mode || busy || controls.choosing || locked || quitting) {
            finishSetup(L"Models downloaded. Finish the current task before switching.");
            return;
        }
        // Check the preference file before changing the in-memory model.
        // A custom prompt may have changed on disk during the transfer.
        // In that case retain the earlier speech choice as well.
        wchar_t prior[64]{};
        GetPrivateProfileStringW(L"Dictation",L"SpeechModel",L"",prior,64,settings);
        if (!WritePrivateProfileStringW(L"Dictation",L"SpeechModel",writing::wideName(voice->key).c_str(),settings)) {
            finishSetup(L"Could not save the pair. Check folder permissions.");
            return;
        }
        const auto error=extra?useModel(*extra):wstring{};
        if (!error.empty()) {
            WritePrivateProfileStringW(L"Dictation",L"SpeechModel",*prior?prior:nullptr,settings);
            finishSetup(error);
            return;
        }
        selectVoice(*voice,setup.language,false);
    }
    else if (extra) {
        const auto error=useModel(*extra);
        if (!error.empty()) { finishSetup(error); return; }
    }
    writer.preference=!extra||setup.original?writing::mode(0):writing::cleanupOnly(extra->key)?
        writing::Mode::Cleanup:writing::Mode::Polish;
    if (!extra) writer.release();
    saveSettings();
    finishSetup(L"");
}

void startSetup(const Args& a) {
    if ((a.size()!=4 && a.size()!=5) || !desktop::ready() || quitting || setup.speech) return;
    auto fail=[](const wstring& message){desktop::send(L"{\"setupResult\":"+q(message)+L"}");};
    if (GetForegroundWindow()!=desktop::window || mode || busy || controls.choosing || locked || installer.current) {
        fail(L"Bring Zarez to the front and finish any active task first.");
        return;
    }
    const auto* voice=speech::find(writing::encode(a[1]));
    const auto* extra=writing::findModel(writing::encode(a[2]));
    const auto code=writing::encode(a[3]);
    const bool original=a.size()==5 && a[4]==L"original",pair=a.size()==5 && !original;
    if (continuous || (pair && a[4]!=L"standard")) {
        fail(L"Model pairs are available in Standard.");
        return;
    }
    if (!voice || (!extra && a[2]!=L"none") || !speech::supportsLanguage(voice->key,code) ||
        (extra && !writing::offered(*extra) && !writing::localWeights(*extra))) {
        fail(L"Choose an available model and try again.");
        return;
    }
    if (!writing::speechRuntime() || (extra && !writing::runtimePresent()) || !hasRuntimeLibraries()) {
        fail(L"Check the installed app files and the Visual C++ runtime.");
        return;
    }
    if (extra && !writing::cleanupOnly(extra->key) && !writer.prompts.available()) {
        fail(L"Check WritingPrompts.tsv before changing the writer.");
        return;
    }
    auto missing=[](const assets::Model* m){return m && !writing::localWeights(*m)?m->bytes:0;};
    ULARGE_INTEGER free{};
    const auto bytes=missing(voice)+missing(extra);
    if (bytes && GetDiskFreeSpaceExW(ModelClient::weightsFolder.c_str(),&free,nullptr,nullptr) && free.QuadPart<bytes+writing::diskReserve) {
        fail(L"Free disk space or choose smaller models.");
        return;
    }
    setup={voice,extra,code,pair,original};
    advanceSetup();
}

void downloadFinished(const assets::Model& model) {
    if (setup.speech) {
        if (quitting) return;
        if (!installer.error.empty()) { finishSetup(installer.error);return; }
        if (installer.cancelling()) { finishSetup(L"Download cancelled.");return; }
        if (!writing::localWeights(model)) { finishSetup(L"Check the downloaded file and try again.");return; }
        advanceSetup();
        return;
    }
    const bool select=installer.activate;
    auto error=installer.error;
    if (error.empty() && installer.cancelling()) error=L"Download cancelled.";
    if (error.empty() && select)
        error=useModel(model,model.speech()?downloadLanguage:std::string{},streamDownload==model.key);
    streamDownload.clear();
    if (model.speech()) downloadLanguage.clear();
    const auto* next=installer.queued;
    installer.queued=nullptr;
    if (quitting) return;
    const bool started=next && error.empty() && !installer.cancelling() && installer.start(next,panel,true);
    modelResult(model,error,select);
    if (next && !started && error.empty() && !installer.cancelling())
        modelResult(*next,L"Could not start the next download. Check the app files.",false);
}
void installCommand(const Args& a) {
    if (a[0]==L"setupModels") { startSetup(a); return; }
    if (a[0]==L"cancelModel") { installer.cancel(); downloadStatus(); return; }
    if (setup.speech) return;
    if (a[0]==L"unqueueModel") { installer.queued=nullptr; downloadStatus(); return; }
    if ((a.size()!=2 && a.size()!=3) || locked || quitting) return;
    const auto key=writing::encode(a[1]);
    const assets::Model* p=writing::findModel(key);
    if (!p) p=speech::find(key);
    if (!p) return;
    const auto code=a.size()==3?writing::encode(a[2]):std::string{};
    const bool stream=a[0]==L"streamModel";
    if (stream && !speech::streams(p)) {
        modelResult(*p,L"Choose a model that supports streaming.",false);
        return;
    }
    if (a.size()==3 && (!p->speech() || !speech::supportsLanguage(p->key,code))) {
        modelResult(*p,L"Choose a supported speech language.",false);
        return;
    }
    if (!writing::offered(*p) && !writing::localWeights(*p)) {
        notify(L"Choose a compact writer or restore your existing file.");
        downloadStatus();
        return;
    }
    if (a[0]==L"modelSource") {
        if (!desktop::ready() || GetForegroundWindow()!=desktop::window) return;
        const auto url=L"https://huggingface.co/"+writing::wideName(p->repo)+L"/tree/"+writing::wideName(p->revision);
        if (INT_PTR(ShellExecuteW(desktop::window,L"open",url.c_str(),nullptr,nullptr,SW_SHOWNORMAL))<=32)
            notify(L"Could not open the model source.");
        return;
    }
    if (a[0]==L"modelLink") {
        notify(copyText(L"https://huggingface.co"+writing::downloadPath(*p))?
            L"Model link copied":L"Could not copy the model link.");
        return;
    }
    if (a[0]==L"queueModel" && installer.current && desktop::ready() && GetForegroundWindow()==desktop::window) {
        if (!installer.enqueue(*p)) notify(L"Finish the current download first.");
        else if (p->speech()) downloadLanguage=code;
        downloadStatus();
        return;
    }
    if (!desktop::ready() || GetForegroundWindow()!=desktop::window || installer.current) {
        notify(installer.current?L"A model is already downloading.":L"Bring Dictation to the front and try again.");
        downloadStatus();
        return;
    }
    if (a[0]==L"useModel" || (stream && writing::localWeights(*p))) {
        modelResult(*p,useModel(*p,code,stream),true);
        return;
    }
    // The editor and recording page can download a model independently.
    // Standard and Continuous choices change only on explicit activation.
    const bool select=stream || a[0]==L"getAndUse" || a[0]==L"queueModel";
    if (!select && a[0]!=L"installModel") return;
    if (!installer.start(p,panel,select)) {
        modelResult(*p,L"Could not start the download. Check the app files and try again.",false);
        return;
    }
    if (p->speech()) downloadLanguage=code;
    streamDownload=stream?key:std::string{};
    downloadStatus();
}
void promptCommand(const Args& a) {
    bool recording=a[0]==L"labRecord",test=a[0]==L"labTest" || a[0]==L"labBench";
    auto error=[&](const wstring& reason) {
        event(recording?L"labCaptureError":test?L"labError":L"labSaveError",reason);
    };
    if (locked || controls.choosing || mode || busy || quitting) {
        error(L"Finish the current task first."); return;
    }
    stopMeter();
    if (recording) {
        if (!canDictate()) { error(L"Download a speech model to record a sample."); return; }
        if (paused) { error(L"Resume dictation to record a sample."); return; }
        if (GetForegroundWindow()!=desktop::window) { error(L"Bring Dictation to the front and try again."); return; }
        begin(Toggled,false,false,true);
        if (!mode) error(L"Check microphone access or choose another input.");
        stream();
        return;
    }
    if (a.size()!=(test?9u:8u) || (a[1]!=L"1" && a[1]!=L"2" && a[1]!=L"3") || (a[3]!=L"1" && a[3]!=L"0")) {
        error(L"Check the writing mode and prompt."); return;
    }
    auto task=writing::mode(unsigned(a[1][0]-L'0'));
    auto utf8=[&](size_t i) {
        auto text=writing::encode(a[i]);
        if (text.empty() && !a[i].empty()) return std::string(1,'\0');
        return text;
    };
    writing::Prompt p{utf8(2),utf8(4),utf8(5),utf8(6),utf8(7),a[3]==L"1"};
    if (!writing::validFor(task,p)) { error(L"Check the model, task and prompt."); return; }
    const auto& saved=writer.prompt(task);
    if ((test || saved.model!=p.model) && !writing::installed(p)) {
        error(L"Install this model or choose one already on this PC."); return;
    }
    if (test) {
        auto source=writing::encode(a[8]);
        if (writing::blank(source) || !writing::plain(source,writing::maxBytes)) {
            error(L"Enter some text, or shorten the sample and try again."); return;
        }
        if (a[0]==L"labBench") writer.release(); // First sample includes a fresh process and model load.
        startWriting(task,a[8],0,&p);
        return;
    }
    auto message=task==writing::Mode::Cleanup?useModel(*p.profile()):writer.prompts.save(task,p);
    if (!message.empty()) { error(message); return; }
    writer.refresh();
    event(L"labSaved",a[1]);
    updateTray();
}
