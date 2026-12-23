// Included by the desktop host. All transitions here run on the window
// thread. No transcript, generated text or microphone data goes into argv.
void processNext();
namespace studio { void labResult(const std::wstring& text,unsigned ms,const std::wstring& device); }

// Record the user's selection without reading the surrounding text. If
// they move the caret or type while we are working, keep the draft in
// History instead of replacing a different selection.
struct InsertionPoint {
    HWND field=nullptr;
    DWORD start=0,end=0;
    DWORD_PTR length=0;
    bool take(HWND w) {
        DWORD_PTR ignored{};
        if (!correction::native(w)) return true;
        field=w;
        return correction::message(w,EM_GETSEL,WPARAM(&start),LPARAM(&end),ignored) &&
               correction::message(w,WM_GETTEXTLENGTH,0,0,length);
    }
    bool unchanged() const {
        if (!field) return true;
        InsertionPoint current;
        return current.take(field) && current.field==field &&
            start==current.start && end==current.end && length==current.length;
    }
};
InsertionPoint draftTarget;
void startWriting(writing::Mode task,const std::wstring& source,unsigned itemId=0,const writing::Prompt* test=nullptr) {
    writer.prepare(task,itemId,nowMs(),test);
    busy=true;
    draftTarget={};
    if (!test && !itemId && !clipboardOnly && !inApp && (!sameField() || !draftTarget.take(focus)))
        historyOnly=true;
    if (resident && !speechCpu && !writer.loaded()) cleanupRamLimit=writing::systemCleanupBudget();
    const auto target=placementFor(*writer.job.profile());
    // Only a test or a rewrite in History gets here without room for both.
    // Dictation and requests about selected text never trade models.
    if (resident && !target.keepSpeech) unloadSpeech();
    updateTray();
    processing();
    studio::stream();
    if (SetTimer(panel,WriterTimer,150,nullptr)) {
        try {
            worker=std::thread([source,target] {
                try { writer.run(workerPath,target.cpu,source); }
                catch (...) { writer.reply={}; }
                PostMessageW(panel,Written,0,0);
            });
            return;
        } catch (...) { /* preserve the original on thread creation failure */ }
    }
    PostMessageW(panel,Written,0,0);
}

void writeAgain(unsigned id,writing::Mode task) {
    if (locked || busy || mode || !id || !writing::enabled(task)) return;
    writer.refresh();
    if (!writer.ready(task)) { studio::notify(L"Open Writing to install or choose a model for this mode."); return; }
    for (auto& entry:recent.entries) if (entry.id==id) {
        auto& source=entry.drafts.source(entry.text);
        if (!voice::words(source)) { studio::notify(L"There are no words to rewrite."); return; }
        startWriting(task,source,id);
        return;
    }
    studio::notify(L"That dictation is no longer in history.");
}

void written(HWND window) {
    KillTimer(panel,WriterTimer);
    if (worker.joinable()) worker.join();
    const auto task=writer.active;
    const bool testing=writer.testing;
    const auto id=writer.itemId;
    const auto now=nowMs();
    const auto ms=unsigned(now-writer.started);
    writer.settle(now);
    busy=false;
    if (quitting) {
        // The transcript was waiting for this edit. Keep it in History.
        if (!testing && !id && !writing::forSelection(task)) { historyOnly=true; remember(); }
        DestroyWindow(window);
        return;
    }
    auto answer=std::move(writer.reply.text);
    writer.reply.text.clear();
    bool ok=!answer.empty();
    if (writing::forSelection(task)) { aside::written(ok,answer); return; }
    if (testing) {
        if (ok) studio::labResult(answer,ms,writer.device);
        else studio::event(L"labError",writer.skipping() && !writer.expired?L"Test cancelled.":writer.issue());
        if (continuous) writer.release();
        hideIndicator();
        updateTray();
        studio::stream();
        return;
    }
    if (id) {
        // A history action is preview-only. Neither the external field nor
        // the paste/undo anchor changes until the user explicitly copies.
        if (ok) for (auto& entry:recent.entries) if (entry.id==id) {
            entry.drafts.store(task,answer,ms);
            studio::event(L"draft",std::to_wstring(id)+L"/"+std::to_wstring(unsigned(task)));
            break;
        }
        hideIndicator();
        if (!ok) studio::notify(std::wstring(writer.issue())+L". Original unchanged.");
        if (continuous) writer.release();
        updateTray();
        return;
    }
    metrics.writingMs=ms;
    if (ok) {
        drafts.original=std::move(sessionText);
        drafts.store(task,answer,ms);
        drafts.delivered=task;
        sessionText=std::move(answer);
        sessionUndo.clear();
        editNotice.clear();
    }
    processNext();
    if (!ok && !historyOnly && !suppressOutput) {
        auto msg=std::wstring(writer.issue())+L". Original kept.";
        studio::notify(msg);
        display(msg,3300,writer.skipping() && !writer.expired?State::Info:State::Warning);
    }
}

// Deliver one completed draft (or the unmodified original) exactly once.
// Never backspace through a partial transcript or paste into another app.
void deliverDraft() {
    if (inApp || clipboardOnly || historyOnly || suppressOutput || locked) return;
    if (!sameField() || (writingSession.attempted && !draftTarget.unchanged())) { historyOnly=true; return; }
    if (smartSpacing && target==previousTarget && focus==previousFocus && !recent.entries.empty()) {
        const auto& previous=recent.entries.front().text;
        if (voice::needsSpace(previous,sessionText))
            joined=correction::immediatelyAfter(focus,previous);
    }
    auto delivered=changeText(L"",joined?L" "+sessionText:sessionText);
    historyOnly=delivered!=Insertion::Done;
}
