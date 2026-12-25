#pragma once
#include "dictionary.hpp"
#include <algorithm>
#include <cstdint>
#include <set>
#include <utility>
#include <vector>

namespace spellingHints {
using std::wstring;
struct Change {
    wstring from,to;
    explicit operator bool() const { return !from.empty() && !to.empty(); }
};
inline bool phrase(const wstring& s) {
    if (s.size()<2 || s.size()>42 || std::count(s.begin(),s.end(),L' ')>2) return false;
    bool letter=false;
    for (auto c:s) {
        if (c==L' ' || c==L'-' || c==L'\'' || c==0x2019) continue;
        if (!dictionary::word(c) || (c>=L'0' && c<=L'9')) return false;
        letter=true;
    }
    return letter;
}
inline Change spelling(wstring from,wstring to) {
    from=dictionary::trim(from);to=dictionary::trim(to);
    if (from==to || !phrase(from) || !phrase(to)) return {};
    return {std::move(from),std::move(to)};
}
// An explicit edit of a known history entry can replace a name with a
// different number of words. Ignore additions and disconnected changes.
inline Change edit(const wstring& before,const wstring& after) {
    if (before.empty() || after.empty() || before==after || before.size()>4096 || after.size()>4096) return {};
    size_t a=0,b=before.size(),c=after.size();
    while (a<b && a<c && before[a]==after[a]) ++a;
    if (a==b || a==c) return {};
    while (a && (dictionary::word(before[a-1]) || before[a-1]==L'\'' || before[a-1]==L'-')) --a;
    while (b>a && c>a && before[b-1]==after[c-1]) {--b;--c;}
    while (b<before.size() && c<after.size() && dictionary::word(before[b])) {++b;++c;}
    if (b==a || c==a) return {};
    return spelling(before.substr(a,b-a),after.substr(a,c-a));
}
// An external editor may contain unrelated text. Only consider a small
// substitution between two exact anchors in our own most recent insert.
inline Change inField(const wstring& before,const wstring& atCaret) {
    if (before.size()<12 || before.size()>500 || atCaret.empty() || atCaret.size()>550) return {};
    auto value=dictionary::trim(atCaret),expected=dictionary::trim(before);
    if (expected.size()<12 || value.size()<10) return {};
    const auto first=expected.find(L' '),last=expected.rfind(L' ');
    if (first==wstring::npos || first>=last) return {};
    const auto head=expected.substr(0,first+1),tail=expected.substr(last);
    auto pos=value.rfind(head);
    if (pos==wstring::npos || (pos && dictionary::word(value[pos-1]))) return {};
    value.erase(0,pos);
    if (value.size()<=head.size()+tail.size() || value.compare(value.size()-tail.size(),tail.size(),tail)) return {};
    return edit(expected,value);
}
// Bounded, session-only evidence. Never retain surrounding text or add a
// rule to the user's dictionary without an explicit save.
struct Hint { Change change; std::set<unsigned> examples; bool dismissed=false; };
class Suggestions {
    std::vector<Hint> rows;
public:
    bool enabled=true,editors=false;
    void clear() { rows.clear(); }
    const std::vector<Hint>& list() const { return rows; }
    void ignore(const wstring& from) {
        for (auto& row:rows) if (dictionary::key(row.change.from)==dictionary::key(from)) row.dismissed=true;
    }
    void undo(unsigned id) {
        for (auto& row:rows) row.examples.erase(id);
    }
    bool add(Change change,unsigned id,const dictionary::Book& book) {
        if (!enabled || !id || !change || book.find(change.from)!=dictionary::none) return false;
        for (auto& h:rows) {
            if (dictionary::key(h.change.from)!=dictionary::key(change.from)) continue;
            if (h.dismissed) return false;
            if (h.change.to!=change.to) { h.examples.clear();h.change=change; }
            return h.examples.size()<8 && h.examples.insert(id).second && h.examples.size()==2;
        }
        if (rows.size()>=40) rows.erase(rows.begin());
        rows.push_back({change,{id},false});
        return false;
    }
};
}
