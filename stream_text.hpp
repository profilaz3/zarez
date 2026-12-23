#pragma once
#include "language.hpp"
#include <string_view>

namespace live {
// The decoder emits append-only *tokens*, which can be fragments like
// "Sept" / "ember". Keep an unfinished word in the preview until we see
// its boundary. An isolated command must never run on a token fragment.
struct Piece {
    std::wstring text;
    bool whole=false;
    bool separated=false;
};
// Incomplete sentences are literal, apart from an inline line break.
// In particular "undo dictation" surrounded by speech cannot run just
// because the decoder happened to emit those words together.
inline void append(std::wstring& out,const Piece& piece,bool commands,const dictionary::Matcher* rules) {
    auto text=piece.text;
    std::vector<size_t> offsets;
    auto lower=dictionary::key(text,&offsets);
    size_t from=0;
    auto insert=[&](size_t end) {
        if (end<=from) return;
        auto words=dictionary::trim(text.substr(from,end-from));
        if (words.empty()) return;
        auto value=rules?rules->apply(words,false):words;
        if (piece.separated || from) voice::append(out,value);
        else out+=value;
    };
    if (commands) for (size_t i=0;i<lower.size();++i) {
        if (i && lower[i-1]!=L' ') continue;
        const size_t length=!lower.compare(i,8,L"new line")?8:!lower.compare(i,13,L"new paragraph")?13:0;
        if (!length || (i+length<lower.size() && dictionary::word(lower[i+length]))) continue;
        insert(offsets[i]);
        if (!out.empty() && out.back()==L',') out.pop_back();
        out+=length==8?L"\r\n":L"\r\n\r\n";
        from=text.find_first_not_of(L" .!?,:;",offsets[i+length]);
        if (from==std::wstring::npos) return;
        i=size_t(std::lower_bound(offsets.begin(),offsets.end(),from)-offsets.begin())-1;
    }
    insert(text.size());
}
class Transcript {
    using wstring=std::wstring;
    wstring pending,preview;
    bool initial=true,emitted=false;
    static bool commandPrefix(const wstring& value) {
        auto k=voice::key(dictionary::key(value));
        if (k==L"replace" || k.compare(0,8,L"replace ")==0) return k.size()<=720;
        // Release ordinary phrases like "new project" as soon as they
        // diverge from a command. No arbitrary word-count delay.
        auto matches=[&](std::wstring_view phrase) {
            return phrase.size()>=k.size() && phrase.substr(0,k.size())==k;
        };
        for (auto phrase:{L"delete last sentence",L"scratch that",L"undo dictation",L"stop listening",
                L"paste last dictation",L"paste previous dictation",L"repeat previous dictation",
                L"new paragraph",L"next paragraph",L"new line",L"newline",L"period",L"full stop",
                L"comma",L"question mark",L"exclamation mark",L"exclamation point",
                L"undo edit",L"undo last edit",L"undo the last edit"})
            if (matches(phrase)) return true;
        for (std::wstring_view first:{L"delete",L"remove",L"uppercase",L"upper case",L"lowercase",
                                     L"lower case",L"capitalize",L"capitalise",L"make"}) {
            if (matches(first)) return true;
            if (k.compare(0,first.size(),first)) continue;
            for (auto suffix:{L" last word",L" the last word",L" that word"}) {
                auto cmd=wstring(first)+suffix;
                if (first==L"make" ? (matches(cmd+L" uppercase") || matches(cmd+L" lowercase")) : matches(cmd))
                    return true;
            }
        }
        return false;
    }
    // Inline "new line" and "new paragraph" may straddle feed calls.
    static size_t beforeBreak(const wstring& text,size_t cut) {
        std::vector<size_t> offsets;
        const auto lower=dictionary::key(text,&offsets);
        for (size_t i=0;i<lower.size() && offsets[i]<cut;++i) {
            if ((i && lower[i-1]!=L' ') || lower[i]!=L'n') continue;
            for (std::wstring_view cmd:{L"new line",L"new paragraph"}) {
                auto count=std::min(cmd.size(),lower.size()-i);
                if (offsets[i+count]>cut && !lower.compare(i,count,cmd.substr(0,count))) return offsets[i];
            }
        }
        return cut;
    }
    static size_t sentenceEnd(const wstring& value) {
        for (size_t i=0;i+1<value.size();++i)
            if ((value[i]==L'.'||value[i]==L'?'||value[i]==L'!') && voice::space(value[i+1])) return i+1;
        return wstring::npos;
    }
    // Chinese and Japanese text can have no spaces until Stop. A stable
    // ideograph or kana is printable on its own. Keep adjacent unfinished
    // Latin words and UTF-16 surrogate pairs intact.
    static size_t printablePrefix(const wstring& text) {
        for (size_t i=text.size();i>0;--i) {
            auto c=text[i-1];
            if (c==L' ') return i-1;
            if ((c>=0x3040 && c<=0x30ff) || (c>=0x3400 && c<=0x9fff) ||
                c==L'。' || c==L'、' || c==L'，' || c==L'！' || c==L'？') return i;
        }
        return wstring::npos;
    }
public:
    void clear() { initial=true; emitted=false; pending.clear(); preview.clear(); }
    wstring tail() const { return pending+preview; }
    std::vector<Piece> add(const wstring& stable,const wstring& temporary,bool boundary,
                           bool commands,const dictionary::Matcher* rules) {
        pending+=stable;
        preview=temporary;
        std::vector<Piece> ready;
        while (!pending.empty()) {
            const auto start=pending.find_first_not_of(L" ");
            if (start==wstring::npos) break;
            const auto content=pending.substr(start);
            const auto stop=sentenceEnd(content);
            const bool complete=stop!=wstring::npos || boundary;
            size_t cut=complete?std::min(content.size(),stop):printablePrefix(content);
            if (cut==wstring::npos) break;
            if (!complete) {
                if (commands && initial && commandPrefix(content)) break;
                if (rules) cut=rules->streamCut(content,cut,initial);
                if (commands) cut=beforeBreak(content,cut);
            }
            while (cut && voice::space(content[cut-1])) --cut;
            if (!cut) break;
            // Even after a quiet interval punctuation or the rest of a
            // token can arrive without a word separator. Preserve it.
            const bool begins=initial && (!emitted || start!=0);
            ready.push_back({content.substr(0,cut),begins && complete,start!=0});
            emitted=true;
            pending.erase(0,start+cut);
            initial=complete;
        }
        if (boundary) initial=true;
        return ready;
    }
};
} // namespace live
