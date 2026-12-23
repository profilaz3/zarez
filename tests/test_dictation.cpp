#include "dictation.hpp"
#include <cassert>

int main() {
    Recent recent;
    recent.add(L"",L"");
    assert(recent.entries.empty());
    for (unsigned i=1;i<=6;++i) recent.add(std::to_wstring(i),L"11:01:02");
    assert(recent.entries.size()==5 && recent.entries.back().text==L"2");
    recent.resize(10);
    assert(recent.limit==10 && recent.entries.size()==5);
    recent.add(L"A&B\tC",L"12:00:00");
    assert(recent.label(0,true).find(L"A&&B C")!=std::wstring::npos);
    assert(recent.label(0,false).find(L"A&&B C")==std::wstring::npos);
    assert(recent.entries.front().text==L"A&B\tC");
    recent.resize(1);
    assert(recent.entries.size()==1 && recent.entries.front().text==L"A&B\tC");
    recent.resize(999);
    assert(recent.limit==5);
    std::wstring longText(55,L'z');
    longText+=wchar_t(0xd83d);
    longText+=wchar_t(0xde00);
    recent.add(longText,L"12:01:00");
    assert(recent.label(0,true).find(wchar_t(0xd83d))==std::wstring::npos);
    assert(recent.entries.front().text==longText);
    recent.add(L"\r\n",L"12:02:00");
    recent.add(L"\r\n\r\n",L"12:03:00");
    assert(recent.label(0,true).find(L"New paragraph")!=std::wstring::npos);
    assert(recent.label(1,true).find(L"New line")!=std::wstring::npos);
    assert(recent.label(0,false).find(L"paragraph")==std::wstring::npos);
    assert(recent.entries[0].text==L"\r\n\r\n");
    recent.resize(200);
    assert(recent.limit==200);
    writing::Drafts drafts;
    drafts.original=L"raw\ttext";
    drafts.store(writing::Mode::Polish,L"Raw \\ text.\n\\n",31);
    drafts.delivered=writing::Mode::Polish;
    recent.add(L"Raw \\ text.\n\\n",L"12:04:05",drafts);
    Recent restored;
    restored.resize(200);
    restored.decode(L"damaged line\n"+recent.encode());
    assert(restored.entries.size()==recent.entries.size());
    for (size_t i=0;i<recent.entries.size();++i) {
        const auto &a=recent.entries[i],&b=restored.entries[i];
        assert(a.text==b.text && a.time==b.time && a.date==b.date && a.date>20000000);
        assert(a.drafts.original==b.drafts.original && a.drafts.polish==b.drafts.polish);
        assert(a.drafts.delivered==b.drafts.delivered && a.drafts.polishMs==b.drafts.polishMs);
    }
    restored.entries.clear();
    restored.resize(1);
    restored.decode(recent.encode());
    assert(restored.entries.size()==1);
}
