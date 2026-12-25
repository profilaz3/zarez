// Included by the desktop host after writing/actions.hpp. Edit or ask about
// text selected in any app. The selection and the answer stay in memory, are
// not added to history and are dropped when the window or the job ends.
namespace aside {
selected::Reader reader;
selected::Paster paster;
struct Job {
    bool active=false,read=false,heard=false,card=false;
    HWND window=nullptr,field=nullptr;
    POINT at{};
    selected::Reading source;
    selection::Parts parts;
    std::wstring request;
    selection::Task task=selection::Task::Ask;
} job;
bool cardOpen=false;

void closeCard() {
    desktop::closeCard();
    cardOpen=false;
}
void end() {
    reader.cancel();
    if (job.card && !cardOpen) desktop::closeCard();
    job={};
}
// Stop without the sounds and messages of a cancelled dictation. A stray tap
// with nothing selected should cost no more than a short hint.
void refuse(const wchar_t* message) {
    end();
    if (mode) {
        KillTimer(panel,Tick);
        recorder.close();
        recorder.samples.clear();
        mode=Idle;
        lastUse=nowMs();
    }
    jobs.clear();
    discarded=true;
    updateTray();
    studio::stream();
    display(message,3200,State::Info);
}
void showCard(const std::wstring& answer) {
    if (!job.card && !desktop::openCard(panel)) {
        display(copyText(answer)?L"Answer copied to clipboard":L"Clipboard unavailable. Try again.",3200,State::Info);
        end();
        return;
    }
    desktop::sendCard(L"{\"answer\":"+studio::q(answer)+L",\"request\":"+studio::q(job.request)+
        L",\"x\":"+std::to_wstring(job.at.x)+L",\"y\":"+std::to_wstring(job.at.y)+L"}");
    cardOpen=true;
    job={};
    hideIndicator();
}
constexpr auto crowded=L"Not enough memory right now. Try again after closing other apps.";
void think() {
    const auto* model=writer.general();
    if (!model) { refuse(L"Get a writer in Models to edit or ask about text"); return; }
    if (!placementFor(*model).keepSpeech) { refuse(crowded); return; }
    job.task=selection::task(job.request);
    job.parts=selection::split(selection::lines(job.source.text));
    const auto mode=job.task==selection::Task::Edit?writing::Mode::Edit:writing::Mode::Ask;
    const auto prompt=writing::selectionPrompt(mode,*model,writing::encode(job.request));
    if (!writing::validFor(mode,prompt)) { refuse(L"Try a shorter request"); return; }
    // Load the window while the writer works, so an answer appears at once.
    if (job.task==selection::Task::Ask) job.card=desktop::openCard(panel);
    startWriting(mode,job.parts.text,0,&prompt);
}
void received(selected::Reading reading) {
    if (!job.active || job.read) return;
    if (reading.password) { refuse(L"Password fields are never read"); return; }
    if (reading.busy) { refuse(L"Clipboard busy. Try again."); return; }
    if (selection::blank(reading.text)) { refuse(L"Select some text first"); return; }
    if (reading.text.size()>selection::maxText) { refuse(L"Select a shorter text"); return; }
    const auto* model=writer.general();
    if (!model) { refuse(L"Get a writer in Models to edit or ask about text"); return; }
    // The fresh budget may still be in flight. think() checks it again
    // after speech recognition, before launching the writer.
    if (resident && !waitingForBudget && !placementFor(*model).keepSpeech) { refuse(crowded); return; }
    job.read=true;
    job.source=std::move(reading);
    if (job.heard) think();
    else prepareWriter();
}
void start() {
    closeCard();
    end();
    job.active=true;
    job.window=target;
    job.field=focus;
    GetCursorPos(&job.at);
    reader.start(panel,target,focus,received);
}
void heard(const std::wstring& request) {
    if (!job.active) return;
    job.request=request;
    if (request.empty()) { refuse(L"No speech detected"); return; }
    job.heard=true;
    if (job.read) think();
}
void replace(const std::wstring& text) {
    if (locked || !job.source.replaceable() || GetForegroundWindow()!=job.window) { showCard(text); return; }
    // The caret can move while the writer works. Read the selection again and
    // replace it only if it is still the same text.
    display(L"Replacing text");
    const auto before=job.source.text;
    reader.start(panel,job.window,job.field,[text,before](selected::Reading now) {
        if (!job.active) return;
        if (!now.replaceable() || !selection::same(now.text,before)) { showCard(text); return; }
        paster.start(panel,job.window,job.field,text,[text](bool ok) {
            if (!job.active) return;
            if (!ok) { showCard(text); return; }
            end();
            display(L"Text replaced. Ctrl+Z to undo.",2600,State::Success);
        });
    });
}
void written(bool ok,const std::wstring& answer) {
    if (continuous) writer.release();
    updateTray();
    studio::stream();
    if (!job.active) { hideIndicator(); return; }
    if (!ok) {
        const bool stopped=writer.skipping() && !writer.expired;
        const std::wstring reason=stopped?L"Stopped":writer.reply.problem=="length"?L"Select a shorter text":writer.issue();
        end();
        display(reason+L". Nothing changed.",3300,stopped?State::Info:State::Warning);
        return;
    }
    if (job.task==selection::Task::Ask) { showCard(answer); return; }
    if (selection::same(answer,job.parts.text)) { end(); display(L"No change needed",2400,State::Info); return; }
    const auto text=job.parts.before+selection::lines(answer)+job.parts.after;
    if (clipboardOnly) {
        end();
        const bool copied=copyText(selection::windowsLines(text));
        display(copied?L"Copied. Paste to replace the text.":L"Clipboard unavailable. Try again.",3200,copied?State::Success:State::Warning);
        return;
    }
    replace(text);
}
// Insert goes where the user is now, for example a reply they just opened.
void insert(const std::wstring& text) {
    const auto window=GetForegroundWindow();
    if (locked || mode || busy || paster.active() || !window || selection::terminalWindow(selected::className(window))) {
        display(L"Click where the text belongs, then choose Insert",3200,State::Warning);
        return;
    }
    paster.start(panel,window,focusedControl(window),text,[](bool ok) {
        if (ok) closeCard();
        else display(L"Could not insert the text here. Use Copy instead.",3600,State::Warning);
    });
}
void card(const std::wstring& request) {
    if (request==L"closed") cardOpen=false;
    else if (request.rfind(L"insert\x1f",0)==0) insert(request.substr(7));
}
bool pasting() { return paster.active(); }
// From the first word of the request until the writer starts.
bool asking() { return job.active && !job.heard; }
} // namespace aside
