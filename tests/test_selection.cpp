#undef NDEBUG
#include <cassert>
#include <cstdio>
#include "selection.hpp"
using namespace selection;

int main() {
    for (auto text:{L"Make this shorter.",L"make it more formal",L"Can you make this shorter?",L"Please turn this into a list",
                    L"Turn it into bullet points",L"Fix the grammar",L"Could you please fix the spelling and punctuation?",
                    L"Rewrite this in a friendlier tone",L"Translate this to German",L"shorter",L"More formal, please.",L"less formal",
                    L"Replace Monday with Tuesday",L"Remove the second sentence",L"Clean this up",L"Write this as a polite email",
                    L"Use simpler words",L"Add a thank you at the end",L"I want you to capitalize the title",L"Okay, so make the first sentence punchier",
                    L"make shorter",L"put this in a table",L"Bullet points",L"Change the date to Friday",L"Make my tone nicer"})
        if (task(text)!=Task::Edit) { std::printf("Expected an edit: %ls\n",text); return 1; }
    for (auto text:{L"Explain this",L"What does this mean?",L"Draft a reply",L"Write a reply saying yes",L"Draft a reply that says I can't make it",
                    L"Can you explain this in simple terms?",L"Summarize this",L"Who is responsible?",L"Is this correct?",L"Make me a list of questions about this",
                    L"make a reply",L"Reply that Friday works",L"More about this",L"Give me three subject lines",L"What should I change?",L"",L"please",
                    L"Erkl\u00e4r mir das",L"Tell me more",L"Write the reply",L"Turn a profit"})
        if (task(text)!=Task::Ask) { std::printf("Expected a question: %ls\n",text); return 1; }

    assert(lines(L"a\r\nb\rc\nd\x0b" L"e")==L"a\nb\nc\nd\ne" && windowsLines(L"a\nb\r\nc")==L"a\r\nb\r\nc");
    assert(same(L"One two\r\nthree",L"One  two three ") && same(L"",L" \n") && !same(L"One two",L"One two three") && !same(L"abc",L"abd"));
    auto p=split(L"  Hello there. \r\n");
    assert(p.before==L"  " && p.text==L"Hello there." && p.after==L" \r\n");
    p=split(L" \n");
    assert(p.text.empty() && p.before+p.after==L" \n");
    assert(blank(L" \t\r\n") && !blank(L" x") && !plain(L"See \xfffc here") && plain(L"See here"));

    std::string web;
    for (char c:std::string("{\"version\":1,\"isFromEmptySelection\":true}")) { web+=c; web+='\0'; }
    assert(emptyWebCopy(web.data(),web.size()));
    web.clear();
    for (char c:std::string("{\"version\":1,\"isFromEmptySelection\":false}")) { web+=c; web+='\0'; }
    assert(!emptyWebCopy(web.data(),web.size()) && !emptyWebCopy(web.data(),0));
    assert(lineCopy(L"MSDEVLineSelect") && !lineCopy(L"HTML Format"));
    assert(terminalWindow(L"ConsoleWindowClass") && !terminalWindow(L"Chrome_WidgetWin_1"));
    assert(terminalElement(L"xterm-helper-textarea") && !terminalElement(L"editor"));
}
