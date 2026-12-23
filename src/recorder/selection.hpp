#pragma once
#include <algorithm>
#include <cwctype>
#include <initializer_list>
#include <string>
#include <vector>
#include "dictionary.hpp"

// Text the user selected in another app, and what they asked for. This file
// has no Windows calls, so every rule here is covered by test_selection.cpp.
namespace selection {
using std::wstring;
constexpr size_t maxText=30000; // characters; the writer checks tokens itself

enum class Task { Edit, Ask };

inline bool space(wchar_t c) { return c==L' ' || c==L'\t' || c==L'\n' || c==L'\r' || c==0xa0; }
// Apps report line breaks as CR, LF or both. Objects such as images show up
// as U+FFFC in accessibility text, which no writer can put back.
inline bool plain(const wstring& text) { return text.find(wchar_t(0xfffc))==wstring::npos; }
inline wstring lines(const wstring& text) {
    wstring out;
    for (size_t i=0;i<text.size();++i) {
        if (text[i]==L'\r') { out+=L'\n'; if (i+1<text.size() && text[i+1]==L'\n') ++i; }
        else if (text[i]==0x0b) out+=L'\n'; // Word's manual line break
        else if (text[i]) out+=text[i];
    }
    return out;
}
inline bool blank(const wstring& text) { return std::all_of(text.begin(),text.end(),space); }
// Two ways of reading the same selection can differ in spacing only.
inline bool same(const wstring& a,const wstring& b) {
    size_t i=0,j=0;
    for (;;) {
        while (i<a.size() && space(a[i])) ++i;
        while (j<b.size() && space(b[j])) ++j;
        if (i==a.size() || j==b.size()) return i==a.size() && j==b.size();
        if (a[i++]!=b[j++]) return false;
    }
}
// The spaces around a selection belong to the document. A double click in
// Word includes the space after a word, and a triple click the paragraph end.
struct Parts { wstring before,text,after; };
inline Parts split(const wstring& raw) {
    size_t from=0,to=raw.size();
    while (from<to && space(raw[from])) ++from;
    while (to>from && space(raw[to-1])) --to;
    return {raw.substr(0,from),raw.substr(from,to-from),raw.substr(to)};
}
inline wstring windowsLines(const wstring& text) {
    wstring out;
    for (wchar_t c:lines(text)) { if (c==L'\n') out+=L'\r'; out+=c; }
    return out;
}

// Spoken requests either change the text or ask something about it. Only a
// clear request to change it may replace a selection. Everything else opens
// an answer, which has a button to insert it.
inline std::vector<wstring> words(const wstring& text) {
    std::vector<wstring> out(1);
    for (wchar_t c:text) {
        if (c==0x2019) c=L'\'';
        if (std::iswalnum(wint_t(c)) || c==L'\'') out.back()+=wchar_t(std::towlower(wint_t(c)));
        else if (!out.back().empty()) out.emplace_back();
    }
    if (out.back().empty()) out.pop_back();
    return out;
}
inline Task task(const wstring& request) {
    auto w=words(request);
    size_t at=0;
    auto any=[&](size_t i,std::initializer_list<const wchar_t*> list) {
        if (i>=w.size()) return false;
        for (auto item:list) if (w[i]==item) return true;
        return false;
    };
    auto skip=[&](std::initializer_list<const wchar_t*> phrase) {
        size_t i=at;
        for (auto item:phrase) { if (i>=w.size() || w[i]!=item) return false; ++i; }
        at=i;
        return true;
    };
    for (bool again=true;again;) {
        again=any(at,{L"please",L"ok",L"okay",L"hey",L"so",L"now",L"just",L"um",L"uh",L"and",L"then",L"zarez"});
        if (again) { ++at; continue; }
        again=skip({L"can",L"you"}) || skip({L"could",L"you"}) || skip({L"would",L"you"}) || skip({L"will",L"you"}) ||
            skip({L"i",L"want",L"you",L"to"}) || skip({L"i'd",L"like",L"you",L"to"}) || skip({L"i",L"need",L"you",L"to"}) ||
            skip({L"help",L"me"}) || skip({L"let's"});
    }
    if (at==w.size()) return Task::Ask;
    // Words that name the selection itself: "make this shorter".
    auto it=[&](size_t i) {
        return any(i,{L"this",L"it",L"that",L"these",L"those",L"them",L"the",L"my",L"all",L"everything",L"each",L"every"});
    };
    if (any(at,{L"shorten",L"lengthen",L"simplify",L"rewrite",L"rephrase",L"reword",L"paraphrase",L"fix",L"correct",L"proofread",
                L"polish",L"improve",L"format",L"reformat",L"capitalize",L"capitalise",L"uppercase",L"lowercase",L"condense",
                L"expand",L"trim",L"tighten",L"translate",L"replace",L"remove",L"delete",L"insert",L"bold",L"sort",L"reorder",
                L"number",L"soften",L"formalize",L"formalise"})) return Task::Edit;
    if (any(at,{L"clean",L"tidy",L"turn",L"convert",L"change",L"split",L"break",L"merge",L"join",L"combine",L"cut",L"organize",L"organise"}))
        return any(at+1,{L"a",L"an",L"any"})?Task::Ask:Task::Edit;
    if (any(at,{L"make",L"put",L"write",L"use",L"keep",L"add",L"set",L"spell"})) {
        // "Make it formal" changes the text. "Write a reply" and "make me a
        // list of questions" produce something new.
        if (any(at,{L"add",L"use"})) return Task::Edit;
        if (it(at+1)) return any(at,{L"write"}) && any(at+1,{L"the",L"my"})?Task::Ask:Task::Edit;
        return any(at,{L"make"}) && any(at+1,{L"shorter",L"longer",L"simpler",L"more",L"less",L"bullet",L"bullets"})?Task::Edit:Task::Ask;
    }
    if (any(at,{L"shorter",L"longer",L"simpler",L"friendlier",L"clearer",L"nicer",L"politer",L"uppercase"})) return Task::Edit;
    if (any(at,{L"more",L"less"})) return any(at+1,{L"about",L"on",L"info",L"information",L"detail",L"details"})?Task::Ask:Task::Edit;
    if (any(at,{L"bullet",L"bullets"})) return Task::Edit;
    return Task::Ask;
}

// Code editors copy the whole line when nothing is selected, and say so in a
// format of their own.
inline bool lineCopy(const wstring& format) {
    return format==L"VisualStudioEditorOperationsLineCutCopyClipboardTag" || format==L"MSDEVLineSelect";
}
inline bool emptyWebCopy(const char* data,size_t bytes) {
    // Chromium stores the custom formats of a page as UTF-16 text.
    const wchar_t* mark=L"\"isFromEmptySelection\":true";
    std::string find;
    for (auto p=mark;*p;++p) { find+=char(*p); find+='\0'; }
    return std::search(data,data+bytes,find.begin(),find.end())!=data+bytes;
}
// Pasting into a shell can run what was pasted.
inline bool terminalWindow(const wstring& cls) {
    for (auto name:{L"ConsoleWindowClass",L"CASCADIA_HOSTING_WINDOW_CLASS",L"PseudoConsoleWindow",L"mintty",L"PuTTY",L"KiTTY",
                    L"VirtualConsoleClass",L"Alacritty",L"org.wezfurlong.wezterm",L"TMobaXtermForm",L"VanDyke Software - SecureCRT"})
        if (cls==name) return true;
    return false;
}
inline bool terminalElement(const wstring& cls) { return cls.find(L"xterm")!=wstring::npos; }
} // namespace selection
