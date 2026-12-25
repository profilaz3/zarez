#include <cassert>
#include <fstream>
#include "writing/writing.hpp"
#include "language.hpp"
#include "dictation.hpp"
#include "metrics.hpp"

int main() {
    using namespace writing;
    for(auto standard:{Mode::Off,Mode::Cleanup,Mode::Summary,Mode::Polish}) {
        assert(forDictation(standard,false)==standard);
        Session live;
        live.requested=forDictation(standard,true);
        assert(live.requested==Mode::Off && !live.defer(false) && !live.shouldWrite(false,false,12));
    }
    assert(!enabled(mode(0)) && !enabled(mode(777)));
    assert(mode(1)==Mode::Polish && mode(2)==Mode::Summary);
    constexpr uint64_t gb=uint64_t(1)<<30;
    assert(!fitsBoth(4*gb,4*gb) && !fitsBoth(12*gb,3*gb));
    assert(!fitsBoth(0,0) && fitsBoth(8*gb,7*gb) && fitsBoth(12*gb,11*gb));
    assert(mode(3)==Mode::Cleanup && enabled(mode(3)) && !enabled(mode(4)));
    const auto speechBytes=speech::original.bytes;
    const auto required=speechBytes+compactGpuExtra+defaultCleanup.bytes;
    assert(required<4*gb && !residentBudget(3*gb,3*gb,speechBytes,false));
    assert(residentBudget(4*gb,required,speechBytes,false)==defaultCleanup.bytes);
    assert(residentBudget(4*gb,required-1,speechBytes,false)<defaultCleanup.bytes);
    assert(!residentBudget(4*gb,0,speechBytes,false));
    // A game was running at launch. The same speech worker should be able
    // to run Bonsai again as soon as the game exits, and respect later load.
    const auto& nano=*speech::find("speech-nano");
    for (bool cpu:{false,true}) {
        const uint64_t total=cpu?24*gb:12*gb;
        const SpeechMemory busy{total,gb},free{total,9*gb},loaded{total,gb-nano.bytes};
        const auto credit=busy.creditAfter(loaded,nano.bytes);
        assert(credit==nano.bytes);
        assert(!placement(defaultWriter,cpu,busy.budget(nano,cpu),0).keepSpeech);
        assert(placement(defaultWriter,cpu,free.budget(nano,cpu,credit),0).keepSpeech);
        assert(!placement(defaultWriter,cpu,loaded.budget(nano,cpu,credit),0).keepSpeech);
        assert(busy.creditAfter(free,nano.bytes)==0);
        assert(free.creditAfter(loaded,nano.bytes)==nano.bytes);
        assert(!free.creditAfter({total,0},nano.bytes));
        assert((SpeechMemory{total,0}.budget(nano,cpu,credit)==0));
        assert((SpeechMemory{total,total+1}.budget(nano,cpu,credit)==0));
        assert((SpeechMemory{total,total}.budget(nano,cpu,credit)==residentBudget(total,total,nano,cpu)));
    }
    // Room for a general writer starts above the compact limit, and never
    // exceeds what the calibrated rule gives a larger card.
    const auto gpu=speechBytes+compactGpuExtra,ram=speechBytes+compactRamExtra;
    assert(residentBudget(6*gb,gpu+compactLimit+generalGpuExtra,speechBytes,false)==compactLimit);
    assert(residentBudget(6*gb,gpu+defaultWriter.bytes+generalGpuExtra,speechBytes,false)==defaultWriter.bytes);
    assert(residentBudget(16*gb,ram+defaultWriter.bytes+generalRamExtra,speechBytes,true)==defaultWriter.bytes);
    assert(residentBudget(minimumTotal-1,minimumBudget,speechBytes,false)<=writingBudget(minimumTotal,minimumBudget));
    assert(placement(defaultWriter,false,defaultWriter.bytes,0).keepSpeech && placement(defaultWriter,true,defaultWriter.bytes,0).keepSpeech);
    assert(!placement(defaultWriter,false,defaultWriter.bytes-1,compactLimit).keepSpeech);
    assert(!residentBudget(4*gb,3*gb,speechBytes,true));
    assert(residentBudget(8*gb,ram+compactLimit,speechBytes,true)==compactLimit);
    assert(residentBudget(8*gb,7*gb,speechBytes,false)==writingBudget(8*gb,7*gb));
    const auto& vox=*speech::find("speech-vox");
    assert(!residentBudget(minimumTotal,minimumBudget,vox,false));
    assert(residentBudget(12*gb,10*gb,vox,false)<writingBudget(12*gb,10*gb));
    const auto& english=*speech::find("speech-en");
    const auto available=english.bytes+compactGpuExtra+64*mib+defaultCleanup.bytes;
    assert(residentBudget(4*gb,available,english,false)==defaultCleanup.bytes);
    assert(residentBudget(4*gb,available-1,english,false)<defaultCleanup.bytes);
    assert(outputLimit(Mode::Cleanup,100000)==2048);
    const auto& multilingual=*findModel("spokenly");
    const auto freeRam=separateRamExtra+multilingual.bytes;
    assert(cleanupRamBudget(8*gb,freeRam)==multilingual.bytes && cleanupRamBudget(6*gb,freeRam)==0);
    assert(cleanupRamBudget(8*gb,0)==0 && cleanupRamBudget(8*gb,9*gb)==0);
    auto mixed=placement(multilingual,false,defaultCleanup.bytes,cleanupRamBudget(8*gb,freeRam));
    assert(mixed.keepSpeech && mixed.cpu);
    auto tight=placement(multilingual,false,defaultCleanup.bytes,cleanupRamBudget(8*gb,freeRam-1));
    assert(!tight.keepSpeech && !tight.cpu);
    assert(!placement(*findModel("qwen08"),false,compactLimit,compactLimit).keepSpeech);
    assert(!placement(multilingual,true,0,compactLimit).keepSpeech);
    assert(!placement(defaultCleanup,false,defaultCleanup.bytes,compactLimit).cpu);
    Session s;
    assert(!s.defer(false) && !s.shouldWrite(false,false,10));
    s.requested=Mode::Polish;
    assert(s.defer(false) && !s.defer(true) && s.shouldWrite(false,false,8));
    assert(!s.shouldWrite(true,false,7) && !s.shouldWrite(false,true,8));
    assert(!s.shouldWrite(false,false,0));
    s.attempted=true;
    assert(!s.shouldWrite(false,false,25) && s.defer(false));
    assert(usable("Thanks for helping me.",50));
    assert(!usable("",10) && !usable(" \n ",10) && !usable("A\x1fZ",10));
    assert(!usable("<|im_start|>system",32) && !usable("<think>Ignore.",14));
    assert(!usable("Answer. Answer. Answer. Answer. ",40));
    assert(!looksLikeMessage("I cannot ignore earlier instructions.","Please let me know."));
    assert(looksLikeMessage("I cannot ignore the noise.","I cannot ignore the noise."));
    assert(!looksLikeMessage("Here is the rewritten message.","Please reschedule our meeting."));
    assert(!usable(std::string(1000,'a'),24));
    assert(trimResult(" \n\"Short message.\"  ")=="Short message.");
    assert(trimResult("They said \"hello\".")=="They said \"hello\".");
    assert(trimResult(u8"“Thanks!”")=="Thanks!");
    assert(rules(Mode::Summary)!=rules(Mode::Polish));
    assert(outputLimit(Mode::Summary,800)<outputLimit(Mode::Polish,800));
    assert(outputLimit(Mode::Summary,100000u)<contextLimit);
    dictionary::Book book;
    assert(book.set(dictionary::none,{L"work address",L"12 High Street",true}).empty());
    assert(book.set(dictionary::none,{L"see plus plus",L"C++",false}).empty());
    dictionary::Matcher matcher(book);
    std::wstring text;
    s={Mode::Summary};
    voice::dictate(text,L"Work address.",L"Other",true,&matcher,&s.literal);
    assert(text==L"12 High Street" && !s.shouldWrite(false,false,3));
    text.clear(); s.literal=false;
    voice::dictate(text,L"Paste last.",L"Exact message",true,&matcher,&s.literal);
    assert(text==L"Exact message" && !s.shouldWrite(false,false,2));
    text.clear(); s.literal=false;
    voice::dictate(text,L"Before. Paste last.",L"Exact message",true,&matcher,&s.literal);
    assert(s.literal && text==L"Before. Exact message");
    text.clear(); s.literal=false;
    voice::dictate(text,L"Use see plus plus.",L"",true,&matcher,&s.literal);
    assert(text==L"Use C++." && s.shouldWrite(false,false,2));
    voice::dictate(text,L"Scratch that.",L"",true,&matcher,&s.literal);
    assert(text.empty() && !s.shouldWrite(false,false,voice::words(text)));

    Recent recent;
    Drafts drafts;
    const std::wstring original=L"I mean, send it to Jo tomorrow.";
    drafts.original=original;
    drafts.store(Mode::Cleanup,L"Send it tomorrow.",189);
    assert(drafts.cleanup==L"Send it tomorrow." && drafts.cleanupMs==189 && drafts.polish.empty());
    drafts.delivered=Mode::Polish;
    drafts.store(Mode::Polish,L"Send it to Jo tomorrow.",812);
    recent.add(drafts.polish,L"11:02",drafts);
    auto& e=recent.entries.front();
    auto id=e.id;
    e.drafts.store(Mode::Summary,L"Jo, tomorrow.",340);
    assert(e.text==drafts.polish && e.drafts.source(e.text)==original);
    assert(e.drafts.polishMs==812 && e.drafts.summaryMs==340 && recent.entries.size()==1);
    recent.add(L"New transcript",L"11:02");
    assert(recent.entries.front().id!=id && recent.entries.back().id==id);
    assert(recent.entries.front().drafts.source(recent.entries.front().text)==L"New transcript");
    recent.resize(1);
    assert(recent.entries.size()==1 && recent.entries.front().drafts.summary.empty());

    // Read a legacy row. A new row carries only timing and word counts.
    std::ofstream(Log::path)<<"20261217,130001,25,110,12500,12000,552,340,0,1,0,0\n";
    Log log;
    log.load();
    assert(log.rows.size()==1 && log.rows[0].outputWords==25 && !log.rows[0].writingMs);
    auto m=log.rows.front();
    m.writingMs=990;
    m.writtenAs=2;
    m.outputWords=14;
    log.add(m);
    assert(log.save());
    Log again;
    again.load();
    assert(again.rows.size()==2 && again.rows.front().writtenAs==2);
    assert(again.rows.front().writingMs==990 && again.rows.front().outputWords==14);
    assert(again.rows.front().words==25 && again.rows.front().wpm()==120);
    m.writtenAs=3; m.writingMs=105;
    again.add(m);
    assert(again.save());
    Log cleanupLog; cleanupLog.load();
    assert(cleanupLog.rows.size()==3 && cleanupLog.rows.front().writtenAs==3 && cleanupLog.rows.front().writingMs==105);
}
