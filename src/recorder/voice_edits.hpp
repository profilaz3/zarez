#pragma once
#include "dictionary.hpp"

namespace voice::edit {
using std::wstring;
enum class Kind { None, Replace, Capitalize, Upper, Lower, Delete, Undo };
struct Request {
    Kind kind=Kind::None;
    wstring from,to;
    explicit operator bool() const { return kind!=Kind::None; }
};

inline wstring unquote(wstring text) {
    text=dictionary::trim(text);
    if (text.size()>=2 && ((text.front()==L'"' && text.back()==L'"') ||
        (text.front()==L'\'' && text.back()==L'\'') ||
        (text.front()==0x201c && text.back()==0x201d) ||
        (text.front()==0x2018 && text.back()==0x2019)))
        return dictionary::trim(text.substr(1,text.size()-2));
    return text;
}

// Only a separate recognition result can request a voice edit. Never parse
// a replacement, a dictionary expansion, or a sentence within a longer text.
inline Request parse(const wstring& raw) {
    auto text=dictionary::selection(raw);
    std::vector<size_t> at;
    auto s=dictionary::key(text,&at);
    if (s==L"undo edit" || s==L"undo last edit" || s==L"undo the last edit")
        return {Kind::Undo,{},{}};
    for (const auto* end:{L" last word",L" the last word",L" that word"}) {
        if (s==wstring(L"delete")+end || s==wstring(L"remove")+end) return {Kind::Delete,{},{}};
        if (s==wstring(L"capitalize")+end || s==wstring(L"capitalise")+end) return {Kind::Capitalize,{},{}};
        if (s==wstring(L"uppercase")+end || s==wstring(L"upper case")+end ||
            s==wstring(L"make")+end+L" uppercase") return {Kind::Upper,{},{}};
        if (s==wstring(L"lowercase")+end || s==wstring(L"lower case")+end ||
            s==wstring(L"make")+end+L" lowercase") return {Kind::Lower,{},{}};
    }
    if (s.compare(0,8,L"replace ")!=0 || s.find_first_of(L"!?\r\n")!=wstring::npos ||
        s.find(L". ")!=wstring::npos) return {};
    size_t sep=s.find(L" with ",8);
    if (sep==wstring::npos || s.find(L" with ",sep+6)!=wstring::npos) return {};
    auto from=unquote(dictionary::selection(text.substr(at[8],at[sep]-at[8])));
    auto to=unquote(text.substr(at[sep+6]));
    if (from.empty() || to.empty() || from.size()>160 || to.size()>512) return {};
    return {Kind::Replace,std::move(from),std::move(to)};
}

inline void changeCase(wstring& text,bool upper) {
#ifdef _WIN32
    if (upper) CharUpperBuffW(text.data(),DWORD(text.size()));
    else CharLowerBuffW(text.data(),DWORD(text.size()));
#else
    for (auto& c:text) c=upper?std::towupper(c):std::towlower(c);
#endif
}

inline bool replace(wstring& text,const Request& request,const dictionary::Matcher* rules) {
    // Apply corrections to spoken names, never stand-alone shortcuts.
    auto from=rules?rules->apply(request.from,false):request.from;
    auto to=rules?rules->apply(request.to,false):request.to;
    std::vector<size_t> at;
    auto s=dictionary::key(text,&at);
    auto target=dictionary::key(from);
    if (target.empty() || to.empty()) return false;
    for (auto pos=s.rfind(target);pos!=wstring::npos;) {
        if (dictionary::boundary(s,pos) && dictionary::boundary(s,pos+target.size())) {
            // Preserve sentence capitalization unless a dictionary rule
            // explicitly supplies the replacement spelling.
            if (to==request.to && (!pos || s[pos-1]==L'\n' ||
                (pos>=2 && s[pos-1]==L' ' && wstring(L".!?").find(s[pos-2])!=wstring::npos))) {
                wstring first(1,to.front());
                changeCase(first,true);
                to.front()=first.front();
            }
            text.replace(at[pos],at[pos+target.size()]-at[pos],to);
            return true;
        }
        if (!pos) break;
        pos=s.rfind(target,pos-1);
    }
    return false;
}

inline bool lastWord(wstring& text,Kind kind) {
    size_t end=text.size();
    while (end && !dictionary::word(text[end-1])) --end;
    if (!end) return false;
    size_t start=end-1;
    while (start) {
        auto c=text[start-1];
        if (dictionary::word(c)) --start;
        else if ((c==L'\'' || c==0x2019 || c==L'-') && start>1 &&
                 dictionary::word(text[start-2])) start-=2;
        else break;
    }
    if (kind==Kind::Delete) {
        // Keep the final full stop when the sentence still has words.
        size_t after=end;
        if (start && end<text.size() &&
           ((text[start-1]==L'"' && text[end]==L'"') ||
            (text[start-1]==0x201c && text[end]==0x201d) ||
            (text[start-1]==L'(' && text[end]==L')'))) { --start; ++after; }
        while (start && dictionary::blank(text[start-1])) --start;
        if (start && text[start-1]==L',') --start;
        if (!start || text[start-1]==L'\n') {
            text.resize(start);
            while (!text.empty() && std::iswspace(text.back())) text.pop_back();
        } else text.erase(start,after-start);
        return true;
    }
    auto part=text.substr(start,kind==Kind::Capitalize?1:end-start);
    changeCase(part,kind!=Kind::Lower);
    text.replace(start,part.size(),part);
    return true;
}

enum class Outcome { Applied, Unchanged, Missing, NoUndo };
inline Outcome run(wstring& text,const Request& cmd,const wstring& undo,
                   const dictionary::Matcher* rules=nullptr) {
    if (!cmd || text.empty()) return Outcome::Missing;
    auto before=text;
    if (cmd.kind==Kind::Undo) {
        if (undo.empty()) return Outcome::NoUndo;
        text=undo;
    } else if (cmd.kind==Kind::Replace) {
        if (!replace(text,cmd,rules)) return Outcome::Missing;
    } else if (!lastWord(text,cmd.kind)) return Outcome::Missing;
    return before==text ? Outcome::Unchanged : Outcome::Applied;
}
} // namespace voice::edit
