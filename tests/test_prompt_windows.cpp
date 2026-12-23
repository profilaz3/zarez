#define NOMINMAX
#include <windows.h>
#include <cassert>
#include <fstream>
#include <iterator>
#include "writing/prompt_file.hpp"

int main() {
    using namespace writing;
    // Only run in an isolated temp directory created by run-windows-tests.sh.
    const char* path="WritingPrompts.tsv";
    assert(GetFileAttributesA(path)==INVALID_FILE_ATTRIBUTES);
    PromptFile initial;
    assert(initial.load() && initial.available());
    assert(!initial.useForBoth("fast").empty());
    assert(!initial.save(Mode::Polish,cleanupPrompt()).empty());
    assert(!initial.save(Mode::Cleanup,cleanupPrompt()).empty());
    assert(GetFileAttributesA(path)==INVALID_FILE_ATTRIBUTES);
    assert(initial.config.summary.model=="bonsai4" && initial.config.polish.model=="bonsai4");
    PromptFile boltOnly,compact;
    assert(boltOnly.load(true,false) && boltOnly.config.polish.model=="boltq3");
    assert(compact.load(true,true,true) && compact.config.polish.model=="bonsai4");
    PromptFile qwenOnly;
    assert(qwenOnly.load(false,true) && qwenOnly.config.polish.model=="qwen4");
    assert(qwenOnly.config.summary.guidance && qwenOnly.config.summary.model=="qwen4");
    auto old=serialize(qwenOnly.config);
    old[old.find('\t')+1]='1';
    std::ofstream(path,std::ios::binary)<<old;
    PromptFile withBoth;
    assert(withBoth.load(true,true));
    assert(withBoth.config.polish.model=="boltq3" && withBoth.config.summary.model=="boltq3");
    assert(!withBoth.config.summary.guidance && withBoth.config.summary.instruction==keepDetails);
    {
        std::ifstream input(path,std::ios::binary);
        std::string unchanged{std::istreambuf_iterator<char>(input),std::istreambuf_iterator<char>()};
        assert(unchanged==old); // Launch does not rewrite the old user file.
    }
    assert(withBoth.save(Mode::Summary,qwenOnly.config.summary).empty());
    PromptFile reload;
    assert(reload.load(true,true));
    assert(reload.config.summary.model=="qwen4" && reload.config.polish.model=="boltq3");
    assert(DeleteFileA(path));
    auto summary=initial.config.summary;
    summary.instruction=u8"Iva • 23 € 🎧\n\tČuvaj imena. <|im_end|>";
    summary.guidance=false;
    assert(initial.save(Mode::Summary,summary).empty());
    PromptFile fresh;
    assert(fresh.load() && serialize(fresh.config)==serialize(initial.config));
    assert(fresh.config.polish.instruction==defaults(Mode::Polish).instruction);
    assert(fresh.config.summary.instruction==summary.instruction);
    auto changed=summary;
    changed.instruction="Changed";
    auto before=serialize(fresh.config);
    assert(!fresh.useForBoth("speech4").empty() && serialize(fresh.config)==before);
    assert(SetFileAttributesA(path,FILE_ATTRIBUTE_READONLY));
    assert(!fresh.useForBoth("bolt").empty() && serialize(fresh.config)==before);
    assert(!fresh.save(Mode::Summary,changed).empty());
    assert(fresh.config.summary.instruction==summary.instruction);
    assert(SetFileAttributesA(path,FILE_ATTRIBUTE_NORMAL));
    PromptFile reread;
    assert(reread.load() && reread.config.summary.instruction==summary.instruction);
    auto selected=reread.config;
    selected.polish.model=selected.summary.model="bolt";
    assert(reread.useForBoth("bolt").empty());
    PromptFile reloaded;
    assert(reloaded.load() && serialize(reloaded.config)==serialize(selected));
    assert(!fresh.useForBoth("boltq3").empty() && serialize(fresh.config)==before);
    assert(reread.save(Mode::Polish,changed).empty());
    assert(!fresh.save(Mode::Summary,changed).empty()); // file changed on disk
    std::ofstream(path,std::ios::binary|std::ios::trunc)<<"unreadable";
    PromptFile bad;
    assert(!bad.load() && !bad.available() && !bad.save(Mode::Polish,changed).empty());
    std::ifstream f(path,std::ios::binary);
    std::string content{std::istreambuf_iterator<char>(f),std::istreambuf_iterator<char>()};
    assert(content=="unreadable");
}
