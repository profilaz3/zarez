#pragma once
#include <algorithm>
#include <cwctype>
#include <map>
#include <set>
#include <string>
#include <vector>
#ifdef _WIN32
#include <windows.h>
#endif

namespace dictionary {
using std::wstring;

struct Entry {
    wstring heard;
    wstring written;
    bool shortcut=false;
};
constexpr size_t maxEntries=2000, maxHeard=160, maxWritten=2048;
constexpr size_t none=static_cast<size_t>(-1);

inline bool blank(wchar_t ch) {
    return ch==L' ' || ch==L'\t' || ch==0xa0 || ch==0x202f || ch==0x3000;
}
inline wstring trim(const wstring& s) {
    constexpr auto whitespace=L" \r\n\t\u00a0\u202f\u3000";
    auto pos=s.find_first_not_of(whitespace);
    return pos==wstring::npos ? L"" : s.substr(pos,s.find_last_not_of(whitespace)-pos+1);
}
inline bool word(wchar_t c) {
    if (c==L'_' || (c>=0x0300 && c<=0x036f)) return true;
#ifdef _WIN32
    WORD kind=0;
    return GetStringTypeW(CT_CTYPE1,&c,1,&kind) && (kind&(C1_ALPHA|C1_DIGIT));
#else
    return std::iswalnum(c)!=0;
#endif
}
// Keep offsets in the original text, including repeated spaces. Never
// lowercase or rewrite the spelling outside a matched span.
inline wstring key(const wstring& source,std::vector<size_t>* offsets=nullptr) {
    wstring s;
    s.reserve(source.size());
    if (offsets) { offsets->clear(); offsets->reserve(source.size()+1); }
    for (size_t i=0;i<source.size();++i) {
        auto c=source[i];
        if (blank(c)) {
            if (!s.empty() && s.back()==L' ') continue;
            c=L' ';
        }
        if (c==0x2019) c=L'\'';
        if (c==0x2010 || c==0x2011) c=L'-';
        if (offsets) offsets->push_back(i);
        s+=c;
    }
    if (offsets) offsets->push_back(source.size());
#ifdef _WIN32
    if (!s.empty()) CharLowerBuffW(s.data(),DWORD(s.size()));
#else
    for (auto& c:s) c=std::towlower(c);
#endif
    return s;
}
inline bool valid(const Entry& e) {
    if (e.heard.empty() || e.written.empty() || e.heard.size()>maxHeard ||
        e.written.size()>maxWritten || trim(e.heard)!=e.heard || trim(e.written)!=e.written) return false;
    for (auto c:e.heard) if (c<32 || c==127) return false;
    for (size_t i=0;i<e.written.size();++i) {
        wchar_t c=e.written[i];
        if (e.shortcut && c==L'\r' && i+1<e.written.size() && e.written[i+1]==L'\n') { ++i; continue; }
        if (c<32 || c==127) return false;
    }
    return true;
}
inline wstring selection(const wstring& text) {
    auto s=trim(text);
    while (!s.empty() && wstring(L".,;:?!").find(s.back())!=wstring::npos) s.pop_back();
    return trim(s);
}
struct Book {
    std::vector<Entry> entries;
    size_t find(const wstring& phrase) const {
        auto match=key(phrase);
        for (size_t i=0;i<entries.size();++i) if (key(entries[i].heard)==match) return i;
        return none;
    }
    // A draft replaces one rule. No implicit overwrite of another rule.
    wstring set(size_t i,Entry e) {
        e.heard=trim(e.heard);
        e.written=trim(e.written);
        if (e.heard.empty() || e.written.empty()) return L"Fill in both fields.";
        if (!e.shortcut && e.written.find_first_of(L"\r\n")!=wstring::npos)
            return L"Choose Shortcut for multiple lines.";
        if (!valid(e)) return L"Check for control characters or an entry that is too long.";
        auto existing=find(e.heard);
        if (existing!=none && existing!=i) return L"That phrase exists. Select it on the left to edit it.";
        if (i==none) {
            if (entries.size()>=maxEntries) return L"Dictionary full. Remove an entry before adding another.";
            entries.push_back(std::move(e));
        } else entries.at(i)=std::move(e);
        return {};
    }
};

inline bool boundary(const wstring& s,size_t pos) {
    if (!pos || pos==s.size()) return true;
    if (word(s[pos-1]) && word(s[pos])) return false;
    // Don't expand "can" in "can't" or the "t" on its own.
    if (s[pos]==L'\'' && pos+1<s.size() && word(s[pos-1]) && word(s[pos+1])) return false;
    if (s[pos-1]==L'\'' && pos>1 && word(s[pos-2]) && word(s[pos])) return false;
    return true;
}

class Matcher {
    struct Rule { wstring phrase, written; };
    std::map<wchar_t,std::vector<Rule>> groups;
    std::map<wstring,wstring> shortcuts;
public:
    Matcher()=default;
    explicit Matcher(const Book& b) {
        for (const auto& e:b.entries) {
            auto k=key(e.heard);
            if (k.empty()) continue;
            if (e.shortcut) shortcuts.emplace(k,e.written);
            else groups[k[0]].push_back({k,e.written});
        }
        for (auto& pair:groups)
            std::sort(pair.second.begin(),pair.second.end(),[](auto& a,auto& b){
                return a.phrase.size()>b.phrase.size();
            });
    }
    // Shortcuts require a separate utterance. Cohere may add punctuation.
    const wstring* expansion(const wstring& text) const {
        if (shortcuts.empty()) return nullptr;
        auto k=key(trim(text));
        auto hit=shortcuts.find(k);
        if (hit==shortcuts.end()) hit=shortcuts.find(selection(k));
        return hit==shortcuts.end()?nullptr:&hit->second;
    }
    // A streaming commit may end inside a corrected name or a shortcut.
    // Hold only the part that can still become a longer match.
    size_t streamCut(const wstring& input,size_t cut,bool initial) const {
        if (groups.empty() && (!initial || shortcuts.empty())) return cut;
        std::vector<size_t> offsets;
        const auto value=key(input,&offsets);
        if (initial) {
            auto prefix=selection(value);
            const auto hit=shortcuts.lower_bound(prefix);
            if (hit!=shortcuts.end() && !hit->first.compare(0,prefix.size(),prefix)) return 0;
        }
        for (size_t pos=0;pos<value.size() && offsets[pos]<cut;++pos) {
            if (!boundary(value,pos)) continue;
            auto group=groups.find(value[pos]);
            if (group==groups.end()) continue;
            for (const auto& rule:group->second) {
                const auto count=std::min(value.size()-pos,rule.phrase.size());
                if (value.compare(pos,count,rule.phrase,0,count)) continue;
                if (offsets[pos+count]>cut) {
                    while (pos && value[pos-1]!=L' ') --pos;
                    return offsets[pos];
                }
            }
        }
        return cut;
    }
    wstring apply(const wstring& text,bool whole=true) const {
        if (whole) if (auto hit=expansion(text)) return *hit;
        if (groups.empty()) return text;
        std::vector<size_t> at;
        const auto s=key(text,&at);
        size_t last=0;
        wstring out;
        for (size_t i=0;i<s.size();) {
            const auto group=groups.find(s[i]);
            if (group==groups.end() || !boundary(s,i)) { ++i; continue; }
            const Rule* match=nullptr;
            for (const auto& r:group->second) {
                if (s.compare(i,r.phrase.size(),r.phrase)==0 && boundary(s,i+r.phrase.size())) {
                    match=&r;
                    break;
                }
            }
            if (!match) { ++i; continue; }
            out.append(text,last,at[i]-last);
            out+=match->written;
            // Never match the replacement again, even for reciprocal entries.
            i+=match->phrase.size();
            // A sentence-final abbreviation or literal phrase may already
            // include the punctuation supplied by the recognizer.
            if (i<s.size() && !out.empty() && s[i]==out.back() &&
                wstring(L".,?!:;").find(s[i])!=wstring::npos &&
                (i+1==s.size() || s[i+1]!=s[i])) ++i;
            last=at[i];
        }
        out.append(text,last,wstring::npos);
        return out;
    }
};

// UTF-8 TSV on disk. Escape literal backslashes and paragraph breaks.
inline wstring encode(const Book& book) {
    wstring result=L"Type\tHeard\tWritten\r\n";
    for (const auto& e:book.entries) {
        result+=e.shortcut?L"Shortcut\t":L"Correction\t";
        result+=e.heard+L"\t";
        for (auto c:e.written) {
            if (c==L'\\') result+=L"\\\\";
            else if (c==L'\n') result+=L"\\n";
            else if (c!=L'\r') result+=c;
        }
        result+=L"\r\n";
    }
    return result;
}
inline bool decode(const wstring& file, Book& out) {
    Book result;
    std::set<wstring> keys;
    size_t offset=!file.empty() && file.front()==0xfeff ? 1 : 0;
    bool header=true;
    while (offset<file.size()) {
        auto end=file.find(L'\n',offset);
        auto line=file.substr(offset,end-offset);
        offset=end==wstring::npos?file.size():end+1;
        if (!line.empty() && line.back()==L'\r') line.pop_back();
        if (line.empty()) continue;
        if (header) {
            if (line!=L"Type\tHeard\tWritten") return false;
            header=false;
            continue;
        }
        auto a=line.find(L'\t'), b=line.find(L'\t',a+1);
        if (a==wstring::npos || b==wstring::npos) return false;
        auto mode=line.substr(0,a);
        if (mode!=L"Correction" && mode!=L"Shortcut") return false;
        Entry e{line.substr(a+1,b-a-1),{},mode==L"Shortcut"};
        for (size_t i=b+1;i<line.size();++i) {
            if (line[i]!=L'\\') e.written+=line[i];
            else {
                if (++i>=line.size()) return false;
                if (line[i]==L'n') e.written+=L"\r\n";
                else if (line[i]==L'\\') e.written+=L'\\';
                else return false;
            }
        }
        if (!valid(e) || !keys.insert(key(e.heard)).second || result.entries.size()>=maxEntries)
            return false;
        result.entries.push_back(std::move(e));
    }
    if (header && !file.empty()) return false;
    out=std::move(result);
    return true;
}
} // namespace dictionary
