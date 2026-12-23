#pragma once
#include <cstdint>
#include <string_view>

// Only compiled-in files may be downloaded or supplied to a worker. The
// UI sends a key, never a file name, directory, command or URL.
namespace assets {
enum class Kind { Speech, Writer };
struct Model {
    Kind kind;
    const char *key,*name,*file;
    uint64_t bytes;
    const char *sha256,*repo,*revision,*license;
    constexpr bool speech() const { return kind==Kind::Speech; }
};
} // namespace assets

namespace speech {
inline constexpr char repo[]="handy-computer/cohere-transcribe-2.0-gguf";
inline constexpr char revision[]="c5ee570b152bafdede71a08da15a10526d889209";
inline constexpr assets::Model models[]={
    {assets::Kind::Speech,"speech8","Cohere Transcribe 2 · Q8_0","cohere-transcribe-2.0-Q8_0.gguf",2352361856ull,
     "5541edf296d1c2eac72aa299d653ad750dc1161c8986e1a3df560c3f1507d9ca",repo,revision,"Apache 2.0"},
    {assets::Kind::Speech,"speech6","Cohere Transcribe 2 · Q6_K","cohere-transcribe-2.0-Q6_K.gguf",1838045568ull,
     "917dce43b6fa76512bb33d1beb80b67e626e578b0fb7791639bf3de2ffb08f09",repo,revision,"Apache 2.0"},
    {assets::Kind::Speech,"speech4","Cohere Transcribe 2 · Q4_K_M","cohere-transcribe-2.0-Q4_K_M.gguf",1404711296ull,
     "27ce7f9d9a69bf00353e8d69a17a4a79f070fad993a3e836ab76514589da8890",repo,revision,"Apache 2.0"},
    {assets::Kind::Speech,"speech-en","Parakeet Unified English 0.6B","parakeet-unified-en-0.6b-Q8_0.gguf",731357568ull,
     "4b50b6dd862bf6e346929aaf4f5eaacec003bfa3f56462d6c874b41ef2f38795","handy-computer/parakeet-unified-en-0.6b-gguf",
     "843b1b175ace04f5a89d379c79e2518c0d065b25","NVIDIA Open Model License"},
    {assets::Kind::Speech,"speech-110","Parakeet TDT-CTC 110M","parakeet-tdt_ctc-110m-Q8_0.gguf",135373280ull,
     "7dd44c74a331d788a4e5f8b16913b3feb29ced22cf5613aad0e0f6cd30516296","handy-computer/parakeet-tdt_ctc-110m-gguf",
     "1c3f0d5378fdd358905cc410a93ed9e64f52d170","CC BY 4.0"},
    {assets::Kind::Speech,"speech-nano","Cohere Transcribe 2 Nano","cohere-transcribe-2.0-nano-Q8_0.gguf",527797280ull,
     "2afb16bce03e75f2c25aefc3dbc0eaba8734a98a6ddb3bba50147d6b6fcbcd89","handy-computer/cohere-transcribe-2.0-nano-gguf",
     "e964315c3683c5c767418452ccce0819f455ac11","Apache 2.0"},
    {assets::Kind::Speech,"speech-ultra","Parakeet Ultra","parakeet-ultra-Q8_0.gguf",740363168ull,
     "007a59761e9258779f189df396b50d12b83bb5b79e66df4b955c230d2f2a0a59","handy-computer/parakeet-ultra-gguf",
     "a1539be1b849ea7463b88343e5277b373d0c4ea9","CC BY 4.0"},
    {assets::Kind::Speech,"speech-v3","Parakeet TDT 0.6B v3","parakeet-tdt-0.6b-v3-Q8_0.gguf",739508576ull,
     "5859f77944efcd8eafa23a6350731960b2b55b2203df51f319665c807d802cc7","handy-computer/parakeet-tdt-0.6b-v3-gguf",
     "d8d8c32cb2017c57e5307767343e97870f8a7f53","CC BY 4.0"},
    {assets::Kind::Speech,"speech-multi","Parakeet Multitalker English","multitalker-parakeet-streaming-0.6b-v1-Q8_0.gguf",873443456ull,
     "cf83cedc6777d2528a4d2a8a4bf476174ef7e5c65b86bc6c955f4cc9f5951ac5","handy-computer/multitalker-parakeet-streaming-0.6b-v1-gguf",
     "d9ed2931bc10058f79809bd88139a27c2ef09a53","NVIDIA Open Model License"},
    {assets::Kind::Speech,"speech-sense","SenseVoice Small","SenseVoiceSmall-Q8_0.gguf",252684608ull,
     "6c759ee4c9748c9b3f7a5a60ca74f0f7e685fb9d45d1378fce7cfd62f59adf29","handy-computer/SenseVoiceSmall-gguf",
     "ff8f085a8fa2e5ccae0e849ef19ebc6dc18e608b","FunASR Model License"},
    {assets::Kind::Speech,"speech-qwen06","Qwen3-ASR 0.6B","Qwen3-ASR-0.6B-Q8_0.gguf",850423456ull,
     "f081b2d5e23bd669d92cc331d722a8a0681943b8e6f34b48996fd5c319b5acd8","handy-computer/Qwen3-ASR-0.6B-gguf",
     "7e7c69a577fa2725dfedbe34b5e999336e30a19b","Apache 2.0"},
    {assets::Kind::Speech,"speech-qwen17","Qwen3-ASR 1.7B","Qwen3-ASR-1.7B-Q8_0.gguf",2185030624ull,
     "9a0d81792dfea2d5f278b8a63deb3ea6e02139ce42c2301f32ea19c4f77526b7","handy-computer/Qwen3-ASR-1.7B-gguf",
     "0e0a596e3959c3f3f2ab7d443a5b6f0f4a4bba6f","Apache 2.0"},
    {assets::Kind::Speech,"speech-tiny","Whisper Tiny","whisper-tiny-Q8_0.gguf",45981088ull,
     "325b9c7997cd1eff81ef709d55766565e71be696130cc3a3d444713798706834","handy-computer/whisper-tiny-gguf",
     "1bd61cda36bbd22c88fc5a33842498a6e1d30f45","Apache 2.0"},
    {assets::Kind::Speech,"speech-base","Whisper Base","whisper-base-Q8_0.gguf",84962880ull,
     "81c069428bc8a24551a8169cf31cf09bcfd9d4cf50389ae281323c9aa9648c81","handy-computer/whisper-base-gguf",
     "42fcd2077de47c36d779309e0e91b76ec620f56d","Apache 2.0"},
    {assets::Kind::Speech,"speech-small","Whisper Small","whisper-small-Q8_0.gguf",269751136ull,
     "9b9c8811bbcc82a7766f0fb0925614bdacb0923b2cc630daeac17108b655b860","handy-computer/whisper-small-gguf",
     "4afdc7942ecf1997f359deae48a63506b062eac4","Apache 2.0"},
    {assets::Kind::Speech,"speech-medium","Whisper Medium","whisper-medium-Q8_0.gguf",831538144ull,
     "09e6a65e7de377aa5b10bae24608bc6f8ca2ed04b3993ef10d4a02bcd9a82adf","handy-computer/whisper-medium-gguf",
     "60cfb00405a9a5bb85ee347ef93b68df7a311dc5","Apache 2.0"},
    {assets::Kind::Speech,"speech-turbo","Whisper Large v3 Turbo","whisper-large-v3-turbo-Q8_0.gguf",886381728ull,
     "257aa7ec9121c22c167d5e2c49e3e76b4ba0e6e27ebc13074eba0a80f8190220","handy-computer/whisper-large-v3-turbo-gguf",
     "18ada752005f5fddef499256f9a458d0b37a203a","MIT"},
    {assets::Kind::Speech,"speech-large","Whisper Large v3","whisper-large-v3-Q8_0.gguf",1668741440ull,
     "2fa1a5f179f8a511a53e2108db270aa4af3ce08cd976af4180e2854666bb4ba3","handy-computer/whisper-large-v3-gguf",
     "274ad1d1cf680b7ee53cc70f78461394cd3a344b","Apache 2.0"},
    {assets::Kind::Speech,"speech-realtime","Voxtral Mini Realtime 4B","Voxtral-Mini-4B-Realtime-2602-Q4_K_M.gguf",2830493984ull,
     "39dc1f65539373a406edea7490505822d77c12edff521744678717eef4da4723","handy-computer/Voxtral-Mini-4B-Realtime-2602-gguf",
     "7fd3d424fc558edca2c53808578b0541ef52a81a","Apache 2.0"},
    {assets::Kind::Speech,"speech-vox","Voxtral Mini 3B","Voxtral-Mini-3B-2507-Q8_0.gguf",5000084128ull,
     "06b4dd04e32953ccab0d417125bdd728ec031431596ed5e80123c3c66f29ddc2","handy-computer/Voxtral-Mini-3B-2507-gguf",
     "3d4e8e74a2ada47b400b2957575b2a9c058efe80","Apache 2.0"}
};
inline constexpr const assets::Model* find(std::string_view key) {
    for (const auto& model:models) if (key==model.key) return &model;
    return nullptr;
}
inline constexpr const assets::Model& original=*find("speech8");
// Suggested on a new PC when it fits and knows the spoken language.
inline constexpr const assets::Model& suggested=*find("speech-nano");
// Verified streaming variants of the exact GGUFs offered in this catalog.
// The worker also checks the loaded model's capabilities before stream_begin.
enum class Stream { None, Buffered, Cached, Realtime };
inline constexpr Stream streamKind(std::string_view key) {
    return key=="speech-en"?Stream::Buffered:key=="speech-multi"?Stream::Cached:
        key=="speech-realtime"?Stream::Realtime:Stream::None;
}
inline constexpr bool streams(const assets::Model* m) {
    return m && m->speech() && streamKind(m->key)!=Stream::None;
}
inline constexpr bool hasSpeakers(std::string_view key) { return key=="speech-multi"; }
inline constexpr bool hasStyle(std::string_view key) {
    return key=="speech8" || key=="speech6" || key=="speech4" || key=="speech-nano";
}
inline constexpr bool englishOnly(std::string_view key) {
    return key=="speech-en" || key=="speech-110" || key=="speech-multi";
}
inline constexpr bool autoOnly(std::string_view key) {
    return key=="speech-ultra" || key=="speech-v3" || key=="speech-realtime";
}

// The picker and the worker share the language codes of the pinned releases.
// The Parakeet multilingual encoders identify the language internally.
inline constexpr std::string_view languages(std::string_view key) {
    if (englishOnly(key)) return "en";
    if (hasStyle(key)) return "en fr de it es pt el nl pl zh ja ko vi ar";
    if (key=="speech-realtime") return "en fr es de ru zh ja it pt nl ar hi ko";
    if (autoOnly(key)) return "en de fr es it pt ru uk hr sl lv lt et fi sv da nl pl cs sk hu ro bg el mt";
    if (key=="speech-sense") return "zh yue en ja ko";
    if (key=="speech-vox") return "en fr de es it pt nl hi";
    if (key=="speech-qwen06" || key=="speech-qwen17")
        return "zh en yue ar de fr es pt id it ko ru th vi ja tr hi ms nl sv da fi pl cs fil fa el ro hu mk";
    constexpr std::string_view whisper="af am ar as az ba be bg bn bo br bs ca cs cy da de el en es et eu fa fi "
        "fo fr gl gu haw ha he hi hr ht hu hy id is it ja jw ka kk km kn ko la lb ln lo lt lv mg mi mk ml mn mr ms "
        "mt my ne nl nn no oc pa pl ps pt ro ru sa sd si sk sl sn so sq sr su sv sw ta te tg th tk tl tr tt uk ur "
        "uz vi yi yo zh yue";
    if (key=="speech-large" || key=="speech-turbo") return whisper;
    if (key=="speech-tiny" || key=="speech-base" || key=="speech-small" || key=="speech-medium")
        return whisper.substr(0,whisper.rfind(' '));
    return {};
}
inline constexpr bool supportsLanguage(std::string_view key,std::string_view code) {
    auto remaining=languages(key);
    if (code=="auto") return !remaining.empty() && !englishOnly(key);
    if (code.size()<2 || code.size()>3) return false;
    while (!remaining.empty()) {
        const auto split=remaining.find(' ');
        if (remaining.substr(0,split)==code) return true;
        if (split==remaining.npos) break;
        remaining.remove_prefix(split+1);
    }
    return false;
}

// Working space for a short recording. Keep the resident writer budget and
// the first-launch estimates on the same scale, even for larger encoders.
inline constexpr uint64_t scratchMiB(std::string_view key,bool cpu) {
    if (key=="speech-realtime") return 1536;
    if (key=="speech-vox") return 1024;
    if (key=="speech-qwen17" || key=="speech-qwen06" || key=="speech-large") return 640;
    if (key=="speech-110" || key=="speech-tiny" || key=="speech-base") return 192;
    if (key=="speech-multi") return 576;
    if (key=="speech-en" || key=="speech-v3" || key=="speech-ultra") return cpu?512:384;
    return cpu?448:320;
}

template<typename Present>
inline const assets::Model* choose(std::string_view preferred,Present present) {
    const auto* selected=find(preferred);
    if (selected && present(*selected)) return selected;
    for (const auto& model:models) if (&model!=selected && present(model)) return &model;
    return nullptr;
}
} // namespace speech
