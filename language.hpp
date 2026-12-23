#pragma once
#include "dictionary.hpp"
#include <algorithm>
#include <cwctype>
#include <string>
#include <vector>

namespace voice {
using std::wstring;
inline bool space(wchar_t c) { return iswspace(c) || c==0x3000 || c==0xa0; }
inline unsigned words(const wstring& text) {
    unsigned n=0;
    bool in=false;
    for (auto c:text) {
        if (space(c)) in=false;
        else if (!in && (iswalnum(c) || c>=128)) { in=true; ++n; }
    }
    return n;
}
inline bool needsSpace(const wstring& previous,const wstring& next) {
    if (previous.empty() || next.empty() || space(next.front())) return false;
    return (dictionary::word(previous.back()) || wstring(L".?!,;:)]").find(previous.back())!=wstring::npos) &&
        (dictionary::word(next.front()) || wstring(L"([\"").find(next.front())!=wstring::npos);
}
inline void trim(wstring& s) { while (!s.empty() && space(s.back())) s.pop_back(); }
inline void scratch(wstring& s) {
    trim(s);
    const wstring stops=L".!?\u3002\uff1f\uff01";
    for (size_t i=s.size();i>1;--i) {
        if (!space(s[i-1])) continue;
        size_t end=i-1;
        while (end && space(s[end-1])) --end;
        auto p=end;
        while (p && wstring(L"\"')\u201d\u2019").find(s[p-1])!=wstring::npos) --p;
        if ((p && stops.find(s[p-1])!=wstring::npos) || s.find(L'\n',end)<i) {
            s.resize(end);
            return;
        }
        i=end+1;
    }
    s.clear();
}
enum class Command { Text, Scratch, Undo, Stop, Paste, Period, Comma, Question, Exclamation, Line, Paragraph };
inline wstring key(wstring s) {
    for (auto& c:s) if (c>=L'A' && c<=L'Z') c+=32;
    auto first=s.find_first_not_of(L" .!?,:;\r\n");
    if (first==wstring::npos) return s;
    return s.substr(first,s.find_last_not_of(L" .!?,:;\r\n")-first+1);
}
inline Command parse(const wstring& line) {
    auto k=key(line);
    if (k==L"scratch that" || k==L"delete last sentence") return Command::Scratch;
    if (k==L"undo dictation") return Command::Undo;
    if (k==L"stop listening") return Command::Stop;
    if (k==L"paste last" || k==L"paste last dictation" || k==L"paste previous dictation" || k==L"repeat previous dictation") return Command::Paste;
    if (k==L"new paragraph" || k==L"next paragraph") return Command::Paragraph;
    if (k==L"new line" || k==L"newline") return Command::Line;
    if (k==L"period" || k==L"full stop" || k==L".") return Command::Period;
    if (k==L"comma" || k==L",") return Command::Comma;
    if (k==L"question mark" || k==L"?") return Command::Question;
    if (k==L"exclamation mark" || k==L"exclamation point" || k==L"!") return Command::Exclamation;
    return Command::Text;
}
inline void append(wstring& out,const wstring& text) {
    if (text.empty()) return;
    if (!out.empty() && !space(out.back()) && !space(text.front())) out+=L' ';
    out+=text;
}
inline void apply(wstring& out,Command cmd,const wstring& previous) {
    switch (cmd) {
        case Command::Scratch: scratch(out); break;
        case Command::Undo: out.clear(); break;
        case Command::Paste: append(out,previous); break;
        case Command::Line: out+=L"\r\n"; break;
        case Command::Paragraph: out+=L"\r\n\r\n"; break;
        case Command::Period: case Command::Comma: case Command::Question: case Command::Exclamation:
            if (!out.empty() && wstring(L",.?!").find(out.back())!=wstring::npos) out.pop_back();
            out+=cmd==Command::Period?L'.':cmd==Command::Comma?L',':cmd==Command::Question?L'?':L'!';
            break;
        default: break;
    }
}
// Recognize commands as complete utterances or complete sentences. Line
// breaks can also be spoken inline, e.g. "Hello new paragraph Welcome".
inline bool dictate(wstring& out,const wstring& input,const wstring& previous,bool enabled,
                    const dictionary::Matcher* rules=nullptr,bool* exact=nullptr) {
    // Parse commands from original speech only. Dictionary output is literal,
    // even if its text says "stop listening" or "scratch that".
    auto literal=[&](const wstring& text,bool whole) {
        if (exact && rules && whole && rules->expansion(text)) *exact=true;
        if (rules) append(out,rules->apply(text,whole));
        else append(out,text);
    };
    auto command=[&](Command cmd) {
        if (exact && cmd==Command::Paste) *exact=true;
        apply(out,cmd,previous);
    };
    if (!enabled) { literal(input,true); return false; }
    auto cmd=parse(input);
    if (cmd!=Command::Text) { command(cmd); return cmd==Command::Stop; }
    wstring lower=input;
    for (auto& c:lower) if (c>=L'A' && c<=L'Z') c+=32;
    size_t start=0;
    auto emit=[&](size_t end) {
        if (end<=start) return;
        auto part=input.substr(start,end-start);
        trim(part);
        auto cmd=parse(part);
        if (cmd==Command::Text) literal(part,start==0 && end==input.size());
        else command(cmd);
        return;
    };
    for (size_t i=0;i<input.size();++i) {
        if (i && !space(input[i-1])) continue;
        const size_t len=lower.compare(i,13,L"new paragraph")==0 ? 13 :
                         lower.compare(i,8,L"new line")==0 ? 8 : 0;
        if (len && (i+len==input.size() || space(input[i+len]) || iswpunct(input[i+len]))) {
            emit(i);
            if (!out.empty() && out.back()==L',') out.pop_back();
            apply(out,len==13?Command::Paragraph:Command::Line,previous);
            start=input.find_first_not_of(L" .!?,:;",i+len);
            if (start==wstring::npos) return false;
            i=start-1;
        } else if (i>start && i>=2 && wstring(L".?!").find(input[i-2])!=wstring::npos) {
            auto end=input.find_first_of(L".?!",i);
            auto cmd=parse(input.substr(i,end-i));
            if (cmd==Command::Text) continue;
            emit(i);
            command(cmd);
            if (cmd==Command::Stop) return true;
            if (end==wstring::npos) return false;
            start=input.find_first_not_of(L" .!?,:;",end);
            if (start==wstring::npos) return false;
            i=start-1;
        }
    }
    emit(input.size());
    return false;
}
}
