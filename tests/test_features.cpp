#include "metrics.hpp"
#include "language.hpp"
#include <cassert>

int main() {
    using namespace voice;
    wstring text;
    auto speak=[&](const wchar_t* s){return dictate(text,s,L"Older text.",true);};
    speak(L"First sentence. Second sentence!");
    speak(L"Scratch that.");
    assert(text==L"First sentence.");
    speak(L"New paragraph!");
    speak(L"A simple test.");
    assert(text==L"First sentence.\r\n\r\nA simple test.");
    speak(L"Scratch that");
    assert(text==L"First sentence.");
    speak(L"Undo dictation.");
    assert(text.empty());
    speak(L"Paste last");
    speak(L"Comma");
    assert(text==L"Older text,");
    assert(parse(L"Repeat previous dictation.")==Command::Paste);
    speak(L"Period");
    assert(text==L"Older text.");
    assert(parse(L"Repeat previous dictation.")==Command::Paste);
    assert(speak(L"Stop listening."));
    assert(text==L"Older text.");
    assert(parse(L"Repeat previous dictation.")==Command::Paste);
    text.clear();
    speak(L"Hello, new paragraph, Welcome back.");
    assert(text==L"Hello\r\n\r\nWelcome back.");
    speak(L"We should go now. Scratch that.");
    assert(text==L"Hello\r\n\r\nWelcome back.");
    assert(!speak(L"Please stop listening to him."));
    assert(text.find(L"Please stop listening")!=wstring::npos);
    dictate(text,L"Scratch that.",L"",false);
    assert(text.find(L"Scratch that.")!=wstring::npos);
    assert(words(L"One two,\r\nthree four.  ")==4);
    text=L"One number is 1.25. I owe you 3.50 dollars.";
    scratch(text);
    assert(text==L"One number is 1.25.");
    Log log;
    Measure m;
    m.recording=12000;m.audio=10000;m.words=20;m.processing=500;
    assert(m.wpm()==100 && m.speed()==20);
    for (unsigned i=1;i<=100;++i) {m.delay=i*10;log.add(m);}
    assert(log.percentile(50)==505 && log.percentile(95)==950);
    log.add(m);
    assert(log.rows.size()==100);
    assert(log.save());
    Log loaded; loaded.load();
    assert(loaded.rows.size()==100 && loaded.rows.front().delay==1000);
}
