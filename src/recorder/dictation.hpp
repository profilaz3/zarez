#pragma once
#include <algorithm>
#include <ctime>
#include <deque>
#include <string>
#include <vector>
#include <utility>

#include "writing/writing.hpp"
struct Recent {
    struct Entry {
        std::wstring text, time;
        writing::Drafts drafts{};
        unsigned id=0;
        unsigned date=0; // yyyymmdd, local
    };
    unsigned nextId=1;
    std::deque<Entry> entries;
    static constexpr unsigned sizes[]={1,5,10,20,50,200};
    unsigned limit=5;
    void resize(unsigned n) {
        limit=std::find(std::begin(sizes),std::end(sizes),n)==std::end(sizes) ? 5 : n;
        while (entries.size()>limit) entries.pop_back();
    }
    void add(std::wstring text, std::wstring time,writing::Drafts drafts={}) {
        if (text.empty()) return;
        entries.push_front({std::move(text),std::move(time),std::move(drafts),nextId++,today()});
        if (entries.size()>limit) entries.pop_back();
    }
    static unsigned today() {
        const std::time_t now=std::time(nullptr);
        const auto* t=std::localtime(&now);
        return t?unsigned((t->tm_year+1900)*10000+(t->tm_mon+1)*100+t->tm_mday):0;
    }
    // One entry per line, newest first. Tabs and line breaks are escaped, so
    // a damaged line loses that entry and never the rest of the file.
    std::wstring encode() const {
        std::wstring out;
        auto field=[&](const std::wstring& s) {
            for (wchar_t c:s) {
                if (c==L'\\') out+=L"\\\\";
                else if (c==L'\t') out+=L"\\t";
                else if (c==L'\n') out+=L"\\n";
                else if (c==L'\r') out+=L"\\r";
                else if (c) out+=c;
            }
            out+=L'\t';
        };
        for (const auto& e:entries) {
            const auto& d=e.drafts;
            field(std::to_wstring(e.date)); field(e.time); field(e.text);
            field(std::to_wstring(unsigned(d.delivered)));
            field(d.original); field(d.polish); field(d.summary); field(d.cleanup);
            field(std::to_wstring(d.polishMs)); field(std::to_wstring(d.summaryMs)); field(std::to_wstring(d.cleanupMs));
            out.back()=L'\n';
        }
        return out;
    }
    void decode(const std::wstring& text) {
        auto number=[](const std::wstring& s) {
            unsigned long long n=0;
            for (wchar_t c:s) {
                if (c<L'0' || c>L'9' || n>400000000) return 0u;
                n=n*10+unsigned(c-L'0');
            }
            return unsigned(n);
        };
        for (size_t at=0;at<text.size() && entries.size()<limit;) {
            auto end=std::min(text.find(L'\n',at),text.size());
            std::vector<std::wstring> row(1);
            for (size_t i=at;i<end;++i) {
                wchar_t c=text[i];
                if (c==L'\t') { row.emplace_back(); continue; }
                if (c==L'\\' && i+1<end) {
                    c=text[++i];
                    c=c==L't'?L'\t':c==L'n'?L'\n':c==L'r'?L'\r':c;
                }
                row.back()+=c;
            }
            at=end+1;
            if (row.size()!=11 || row[2].empty() || number(row[3])>3) continue;
            writing::Drafts d;
            d.delivered=writing::Mode(number(row[3]));
            d.original=row[4]; d.polish=row[5]; d.summary=row[6]; d.cleanup=row[7];
            d.polishMs=number(row[8]); d.summaryMs=number(row[9]); d.cleanupMs=number(row[10]);
            entries.push_back({row[2],row[1],std::move(d),nextId++,number(row[0])});
        }
    }
    std::wstring label(size_t i,bool preview) const {
        auto& e=entries.at(i);
        std::wstring line=std::to_wstring(i+1)+L".   "+e.time;
        if (!preview) return line+L"     "+std::to_wstring(e.text.size())+L" chars";
        line+=L"     ";
        if (e.text.find_first_not_of(L"\r\n")==std::wstring::npos)
            return line+(std::count(e.text.begin(),e.text.end(),L'\n')>1 ? L"New paragraph" : L"New line");
        size_t n=std::min<size_t>(56,e.text.size());
        if (n && e.text[n-1]>=0xd800 && e.text[n-1]<=0xdbff) --n;
        for(size_t j=0;j<n;++j) {
            wchar_t c=e.text[j];
            if (c==L'&') line+=L'&'; // menu accelerator
            line+=c<32 ? L' ' : c;
        }
        if (n<e.text.size()) line+=L"\u2026";
        return line;
    }
};
