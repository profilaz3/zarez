#include "language.hpp"
#include "correction_learning.hpp"
#include <cassert>
#include <clocale>
#ifdef _WIN32
#include "dictionary_file.hpp"
#include <cstdio>
#endif

int main() {
    {
        using namespace spellingHints;
        const auto single=edit(L"Please open Sarez tomorrow.",L"Please open Zarez tomorrow.");
        assert(single.from==L"Sarez"&&single.to==L"Zarez");
        auto pair=edit(L"We use Get Hub for this.",L"We use GitHub for this.");
        assert(pair.from==L"Get Hub"&&pair.to==L"GitHub");
        assert(!edit(L"Send to John today",L"Send to John today"));
        assert(!edit(L"150 units",L"500 units"));
        assert(!edit(L"Code A1",L"Code A2"));
        assert(!edit(L"Send the mail.",L"Send the mail. And then call."));
        assert(!edit(L"A new product in the catalog",L"Different text with a different meaning"));
        assert(!inField(L"Please open Sarez tomorrow.",L"Some other field."));
        assert(!inField(L"Please open Sarez tomorrow.",L"Please open Zarez today."));
        assert(inField(L"Please open Sarez tomorrow.",L"Prefix. Please open Zarez tomorrow.").to==L"Zarez");
        Suggestions bank;
        dictionary::Book book;
        assert(!bank.add(single,1,book) && !bank.add(single,1,book));
        assert(bank.add(single,2,book) && !bank.add(single,3,book));
        bank.undo(3);bank.undo(2);
        assert(bank.add(single,4,book));
        bank.ignore(L"sarez");
        assert(!bank.add(single,5,book));
        bank.clear();bank.enabled=false;
        assert(!bank.add(single,6,book) && bank.list().empty());
        bank.enabled=true;
        assert(book.set(dictionary::none,{L"Sarez",L"Known"}).empty());
        assert(!bank.add(single,7,book)&&bank.list().empty());
        assert(!bank.add(pair,8,book));
        assert(!bank.add(spelling(L"Get Hub",L"Different"),9,book));
    }
    using namespace dictionary;
    std::setlocale(LC_CTYPE,"");
    Book book;
    auto add=[&](wstring phrase,wstring result,bool single=false) {
        assert(book.set(none,{phrase,result,single}).empty());
    };
    add(L"get",L"GET");
    add(L"get hub",L"GitHub");
    add(L"get hub actions",L"GitHub Actions");
    add(L"GitHub",L"Code");
    add(L"can't",L"cannot");
    add(L"t",L"Tee");
    add(L"can",L"CAN");
    add(L"team",L"Team");
    add(L"say goodnight",L"Stop listening.");
    add(L"restart",L"Scratch that.");
    add(L"my signature",L"Kind regards,\r\nZo\u00eb \\ Dev",true);
    add(L"\u017deljko",L"\u017deljko");
    add(L"c plus plus",L"C++");
    assert(!book.set(none,{L"  GET  Hub  ",L"duplicate"}).empty());
    assert(!book.set(none,{L"",L"X"}).empty());
    assert(!book.set(none,{L"x",L"A\nB"}).empty());
    assert(!book.set(none,{L"x",L"\t\t"}).empty());
    assert(!book.set(none,{wstring(161,L'q'),L"long"}).empty());
    assert(!book.set(none,{L"q",wstring(2049,L'w')}).empty());
    Matcher rules(book);
    assert(rules.apply(L"Get  hub ACTIONS, GET hub. get!") == L"GitHub Actions, GitHub. GET!");
    assert(rules.apply(L"Get Hub... GitHub?") == L"GitHub... Code?");
    assert(rules.apply(L"getaway, steam team Team42 team_name, (team)") ==
        L"getaway, steam Team Team42 team_name, (Team)");
    assert(rules.apply(L"Can\u2019t won't can't can.")==L"cannot won't cannot CAN.");
    assert(rules.apply(L"\u017deljko \u017eeljko.")==L"\u017deljko \u017deljko.");
    assert(rules.apply(L"My SIGNATURE.")==L"Kind regards,\r\nZo\u00eb \\ Dev");
    assert(rules.apply(L"Use my signature.")==L"Use my signature.");
    assert(rules.apply(L"my signature",false)==L"my signature");
    assert(rules.apply(L"I like c plus plus!") == L"I like C++!");
    assert(rules.apply(L"get\r\nhub.")==L"GET\r\nhub.");
    assert(selection(L"  Get hub, ")==L"Get hub");
    Book loaded;
    auto encoded=encode(book);
    assert(decode(encoded,loaded) && encode(loaded)==encoded);
    assert(decode(L"\ufeff"+encoded,loaded));
    assert(!decode(L"malformed",loaded));
    assert(!decode(encoded+L"Correction\tGET\tbad\n",loaded));
    assert(!decode(encoded+L"Correction\tz\tbad\\nline\n",loaded));
    assert(!decode(encoded+L"Correction\tz\tbad\tmore\n",loaded));
    assert(encode(loaded)==encoded);
    assert(loaded.set(0,{L"take",L"TAKE"}).empty());
    assert(Matcher(loaded).apply(L"get take")==L"get TAKE");

    wstring out;
    auto speak=[&](const wstring& s,bool commands=true){
        return voice::dictate(out,s,L"Get hub",commands,&rules);
    };
    assert(!speak(L"Get hub. New paragraph. Team."));
    assert(out==L"GitHub.\r\n\r\nTeam.");
    out.clear();
    assert(!speak(L"Say goodnight.") && out==L"Stop listening.");
    assert(!speak(L"Restart.") && out==L"Stop listening. Scratch that.");
    assert(speak(L"Stop listening."));
    out.clear();
    speak(L"Paste last.");
    assert(out==L"Get hub");
    out.clear();
    speak(L"Get Hub",false); assert(out==L"GitHub");
    out.clear();
    speak(L"My signature."); assert(out==L"Kind regards,\r\nZo\u00eb \\ Dev");
    assert(voice::needsSpace(L"Yes.",L"Next"));
    assert(!voice::needsSpace(L"Yes.",L"\r\nNext"));
    assert(!voice::needsSpace(L"Yes.",L","));
    assert(!voice::needsSpace(L"path/",L"Next"));
    assert(voice::needsSpace(L"the team",L"the train"));
#ifdef _WIN32
    // Run in an empty temporary test directory, never beside a user's data.
    Library store;
    assert(store.load(L"test-dictionary.tsv"));
    assert(store.save(book).empty());
    Library again;
    assert(again.load(L"test-dictionary.tsv"));
    assert(again.snapshot()->apply(L"GET HUB")==L"GitHub");
    auto snap=again.snapshot();
    again.enabled=false; assert(!again.snapshot());
    assert(again.save(loaded).empty());
    assert(snap->apply(L"get")==L"GET");
    assert(!store.save(book).empty()); // don't overwrite another writer
    FILE* f=fopen("test-dictionary.tsv","wb"); assert(f); fputc(0xff,f); fclose(f);
    Library invalid; assert(!invalid.load(L"test-dictionary.tsv"));
    assert(!invalid.save(book).empty());
    DeleteFileW(L"test-dictionary.tsv");
#endif
}
