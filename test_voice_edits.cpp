#include "voice_edits.hpp"
#include <cassert>
#include <clocale>

int main() {
    using namespace voice::edit;
    std::setlocale(LC_CTYPE,"");
    assert(!parse(L"Please replace Monday with Tuesday in the draft."));
    assert(!parse(L"Replace Monday with Tuesday. I'll be there."));
    assert(!parse(L"Replace this with."));
    assert(!parse(L"Replace a with b with c."));
    assert(!parse(L"Let's capitalize the last word."));
    assert(!parse(L"Scratch that."));
    auto test=[](wstring text,const wstring& command,const wstring& expected) {
        auto req=parse(command);
        assert(req);
        assert(run(text,req,{})==Outcome::Applied);
        assert(text==expected);
    };
    test(L"On Monday or Monday?",L"Replace Monday with Tuesday.",L"On Monday or Tuesday?");
    test(L"The red   car was parked.",L"Replace 'red car' with 'new van'.",L"The new van was parked.");
    test(L"Hello there.",L"Replace hello with good morning!",L"Good morning there.");
    test(L"Look for it in Lyon.",L"REPLACE LYON WITH PARIS.",L"Look for it in PARIS.");
    test(L"One day.\r\nNew York!",L"Replace New York with Boston.",L"One day.\r\nBoston!");
    test(L"One day at home.",L"Replace home with stop listening.",L"One day at stop listening.");
    test(L"Check the calendar.",L"Capitalize the last word.",L"Check the Calendar.");
    test(L"Meet on monday.",L"Capitalize that word.",L"Meet on Monday.");
    test(L"Hello \u017deljko.",L"Lower case last word.",L"Hello \u017eeljko.");
    test(L"Open nasa?",L"Uppercase last word.",L"Open NASA?");
    test(L"I can't.",L"Upper case the last word!",L"I CAN'T.");
    test(L"Red and blue.",L"Delete last word.",L"Red and.");
    test(L"Hello, world!",L"Delete the last word.",L"Hello!");
    test(L"Hello there.\r\n\r\nGoodbye.",L"Delete last word.",L"Hello there.");
    test(L"Try a short-term.",L"Remove last word.",L"Try a.");
    test(L"Word.",L"Delete last word.",L"");

    wstring s=L"Cannot touch cancer or can't.";
    auto original=s;
    assert(run(s,parse(L"Replace can with may."),{})==Outcome::Missing && s==original);
    assert(run(s,parse(L"Lowercase last word."),{})==Outcome::Unchanged && s==original);
    assert(run(s,parse(L"Undo edit."),{})==Outcome::NoUndo && s==original);
    assert(run(s,parse(L"Undo the last edit."),L"Before.")==Outcome::Applied && s==L"Before.");
    dictionary::Book book;
    assert(book.set(dictionary::none,{L"get hub",L"GitHub"}).empty());
    assert(book.set(dictionary::none,{L"get lab",L"GitLab"}).empty());
    assert(book.set(dictionary::none,{L"my signature",L"Never expand this",true}).empty());
    dictionary::Matcher rules(book);
    s=L"I use GitHub.";
    assert(run(s,parse(L"Replace get hub with get lab."),{},&rules)==Outcome::Applied && s==L"I use GitLab.");
    assert(run(s,parse(L"Replace get lab with my signature."),{},&rules)==Outcome::Applied && s==L"I use my signature.");
}
