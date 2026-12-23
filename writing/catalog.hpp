#pragma once
#include <cstdint>
#include <string>
#include "../model_files.hpp"

namespace writing {
inline constexpr uint64_t diskReserve=64ull*1024*1024;
// Installed weights are data. Never accept a URL, DLL path or filename from
// a prompt, the settings file, the WebView or a worker argument.
enum class Format { Qwen, Gemma, Gemma12, Granite, Liquid, Ministral, Pocket, Aion, Nanbeige, MiniCPM, ScribeKey, Sotto, Spokenly, Whispy };
struct Profile : assets::Model {
    Format format;
    constexpr Profile(const char* id,const char* label,Format syntax,const char* filename,
        uint64_t size,const char* hash,const char* source,const char* commit,const char* terms)
        :Model{assets::Kind::Writer,id,label,filename,size,hash,source,commit,terms},format(syntax) {}
};
inline constexpr Profile models[]={
    {"qwen4","Qwen3.5 4B",Format::Qwen,"Qwen3.5-4B-Q4_K_M.gguf",2740937888ull,
     "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4",
     "unsloth/Qwen3.5-4B-GGUF","e87f176479d0855a907a41277aca2f8ee7a09523","Apache 2.0"},
    {"gemma4","Gemma 4 E4B",Format::Gemma,"gemma-4-E4B-it-Q4_K_M.gguf",4977171584ull,
     "85a896a047553e842f25297ee5b031d64ff30147d9c4af17b1e4b394cd1fab87",
     "unsloth/gemma-4-E4B-it-GGUF","bfc15c382204943c3a8fff0c750b94ae2364d7a3","Apache 2.0"},
    {"gemma12","Gemma 4 12B",Format::Gemma12,"gemma-4-12b-it-Q4_K_M.gguf",7121861440ull,
     "0a270ec9fe6b34f4a0d33992b6135117b484ebc4766ab76b51d4ae8c457e4c42",
     "unsloth/gemma-4-12b-it-GGUF","fc034cfff751157913579611efad8462ac1be606","Apache 2.0"},
    {"qwen9","Qwen3.5 9B",Format::Qwen,"Qwen3.5-9B-Q4_K_M.gguf",5680522464ull,
     "03b74727a860a56338e042c4420bb3f04b2fec5734175f4cb9fa853daf52b7e8",
     "unsloth/Qwen3.5-9B-GGUF","3885219b6810b007914f3a7950a8d1b469d598a5","Apache 2.0"},
    {"granite3","Granite 4.2 3B",Format::Granite,"granite-4.2-3b-Q4_K_M.gguf",2244011552ull,
     "e0406663965846ae22a403456eb826ccce5f450840491f71952f18a7cb78e7d5",
     "ibm-granite/granite-4.2-3b-GGUF","c40945d71cd90f249a56985e8155551a9188dc30","Apache 2.0"},
    {"liquid","LFM3 1.7B",Format::Liquid,"LFM3-1.7B-Q4_K_M.gguf",1099627808ull,
     "3793e1e6e2266919d6e015287221b41100175a98eddaba92e111aed3b05c93c4",
     "LiquidAI/LFM3-1.7B-GGUF","cd0c74c575b5c416f3011b5b4c298077f26ca8c2","LFM Open License 1.0"},
    {"ministral3","Ministral 3 3B",Format::Ministral,"Ministral-3-3B-Instruct-2512-Q4_K_M.gguf",2146497824ull,
     "fd46fc371ff0509bfa8657ac956b7de8534d7d9baaa4947975c0648c3aa397f4",
     "unsloth/Ministral-3-3B-Instruct-2512-GGUF","7564922f37fa5bbb62b87f09a55c12f1f91d7a6a","Apache 2.0"},
    {"bolt","Nemotron 3.5 Bolt E4B",Format::Gemma,"Nemotron-3.5-Bolt-E4B-Q4_K_M.gguf",6180446624ull,
     "813360d24b7a366bd376f6ad479d4064d33c00568a9ca69eee514832f31f6514",
     "nvidia/NVIDIA-Nemotron-3.5-Bolt-E4B-4GB","f42033d1f1cbbb6c01610ee05d33644e7a611f49","OpenMDW 1.1"},
    {"gemma2","Gemma 4 E2B",Format::Gemma,"gemma-4-E2B-it-Q4_K_M.gguf",3106738272ull,
     "740185b21d22ceb83a11c3aa62ad5842ef32c70f6096d756bbee85a1e4ec34b8",
     "unsloth/gemma-4-E2B-it-GGUF","0314792d7f1f7e229411f620751375812bb9faf2","Apache 2.0"},
    {"bolt2","Nemotron 3.5 Bolt E2B",Format::Gemma,"Nemotron-3.5-Bolt-E2B-Q4_K_M.gguf",4094252352ull,
     "ca72b685d193c997f7a118aa00d95bf82b6ca69de7b91e540b4b602ac570c014",
     "nvidia/NVIDIA-Nemotron-3.5-Bolt-E2B-2GB","2d9e14bfc11f514814d65fd3c1f7126ded6cc524","OpenMDW 1.1"},
    {"boltq2","Bolt E2B Q2_K",Format::Gemma,"Nemotron-3.5-Bolt-E2B-2.1GB-Q2_K.gguf",2140112000ull,
     "0ec72e03e0dcc2d8e625f325ed30e9d3bac0327a059d704fa1929d6718688bca",
     "Me-Daniel/Nemotron-3.5-Bolt-E2B-GGUF","35c483cc66dddc871d9e1725a8ab5ac60e60f2e3","OpenMDW 1.1"},
    {"boltq3","Bolt E2B Q3_K_M",Format::Gemma,"Nemotron-3.5-Bolt-E2B-2.5GB-Q3_K_M.gguf",2507269248ull,
     "857a6a5de8d63bcc0d8f9c05127f6600b0bc801cbc50e481997685e02e370c66",
     "Me-Daniel/Nemotron-3.5-Bolt-E2B-GGUF","35c483cc66dddc871d9e1725a8ab5ac60e60f2e3","OpenMDW 1.1"},
    {"boltq40","Bolt E2B Q4_0",Format::Gemma,"Nemotron-3.5-Bolt-E2B-Q4_0.gguf",2650803008ull,
     "d134dc21426cc1090f1416b9e27a3392473799e5f6f5f7f4a1ecbbe3fe8054ef",
     "zelusmeetai/Nemotron-3.5-Bolt-E2B-Q4_0-GGUF","5879e52d9e653491128a147d259e7c7452484337","OpenMDW 1.1"},
    {"bonsai4","Ternary Bonsai 2 4B",Format::Qwen,"Ternary-Bonsai-2-4B-Q2_0.gguf",1212103520ull,
     "64a5183b44921bdb5ac4a6f5f92007821d6ebe5c66997d3c147fd214ab9433d4",
     "prism-ml/Ternary-Bonsai-2-4B-gguf","50ebba61be85e5be07e8083db468ace0fc1bac43","Apache 2.0"},
    {"bonsai2","Ternary Bonsai 2 2B",Format::Qwen,"Ternary-Bonsai-2-2B-Q2_0.gguf",546689504ull,
     "c2893fa6f951daee8b7263d5f49b455e57989ef56417a22125b03566dc560650",
     "prism-ml/Ternary-Bonsai-2-2B-gguf","a6032a5089ac27e96be3a80c7b42d1ad0bd89887","Apache 2.0"},
    {"pocket","WePocket 1.0 2B",Format::Pocket,"language-Q4_K_M.gguf",1274395392ull,
     "3d6cdcdbc5141e70616867f62146203fb47dab6fe9394914aff9e1bc89094f1a",
     "tencent/WePocketModel1.0-2B-GGUF","dd02becf4693e72155bcf1a7274c3f08b3feedbe","Apache 2.0"},
    {"aion","Aion 1.0 Instruct 2.3B",Format::Aion,"Aion-1.0-Instruct-2.3B-Q4_K_M.gguf",1573133856ull,
     "34414342f4365990bc7c3b7e47300f8b5d2a9f4c011f053902c9d8bcca64b623",
     "Xylolabs/Aion-1.0-Instruct-2.3B-GGUF","1e42ce45cdbd4f3539bc873c92970b5315dde36d","MIT"},
    {"nanbeige","Nanbeige 4.3 3B",Format::Nanbeige,"Nanbeige4.3-3B-Q4_K_M.gguf",2793675360ull,
     "13e6af49c47760a4f05cb438ca6d0828ff351f937e9f3fd78ae87a54b23c67d8",
     "Nanbeige/Nanbeige4.3-3B-GGUF","fe50591c889c2beeb957f0bc39a9bec23783846f","Apache 2.0"},
    {"mini2","MiniCPM5 2B",Format::MiniCPM,"MiniCPM5-2B-Q4_K_M.gguf",1561318368ull,
     "ec2d5801640099e97d8d7e8003ad4d81f336e757811f03a26173dddf386602fd",
     "openbmb/MiniCPM5-2B-GGUF","8ad02b786ab81e33d465e1c80562640c55ab2877","Apache 2.0"},
    {"qwen2","Qwen3.5 2B",Format::Qwen,"Qwen3.5-2B-Q4_K_M.gguf",1280835840ull,
     "aaf42c8b7c3cab2bf3d69c355048d4a0ee9973d48f16c731c0520ee914699223",
     "unsloth/Qwen3.5-2B-GGUF","f6d5376be1edb4d416d56da11e5397a961aca8ae","Apache 2.0"},
    {"qwen08","Qwen3.5 0.8B",Format::Qwen,"Qwen3.5-0.8B-Q4_K_M.gguf",532517120ull,
     "bd258782e35f7f458f8aced1adc053e6e92e89bc735ba3be89d38a06121dc517",
     "unsloth/Qwen3.5-0.8B-GGUF","6ab461498e2023f6e3c1baea90a8f0fe38ab64d0","Apache 2.0"},
    {"fast","ScribeKey Fast 350M",Format::ScribeKey,"scribekey-cleanup-fast-350m-v1.1-Q8_0.gguf",379219904ull,
     "2dfd7463ae0a8ca7dd2e4abebeed9cc77a584569b9c99dc9e68ad85f1399b55a",
     "scribekey/scribekey-cleanup-fast-GGUF","735362ed519c41be30352d8b8ef902a661d017f8","LFM 1.0 + ScribeKey terms"},
    {"sotto","Sotto 350M",Format::Sotto,"sotto-cleanup-350m-Q4_K_M.gguf",229311232ull,
     "8dee488f3bd679b3f0224a70f41fab63ec6895b3b151fff63bce3be80fd30203",
     "scribekey/sotto-cleanup-350m-gguf","7c66975328fc550bb901cecd3efa62b4120659b9","LFM Open License 1.0"},
    {"spokenly","Spokenly Cleanup 1",Format::Spokenly,"cleanup-1-q8_0.gguf",639442784ull,
     "66509e0fe1578d2ac4b0773c79a6c83e8d6f218618dfe11e4532beacd999b6e8",
     "spokenly/cleanup-1-gguf","79936c95e5c0ea9162ae7a435e64cb3127020e36","Apache 2.0"},
    {"whispy","Whispy Cleanup v2",Format::Whispy,"whispy-cleanup-v2-qwen3-0.6b-q8_0.gguf",639447328ull,
     "751a7a6cd5ad58389818be3adaf4c7a9474ca3ab23bd3bdf2a6d1a745aed561a",
     "ai-launchpad/whispy-cleanup-v2-gguf","99092b79c62acd03e61c35e7714040eb645c9b28","Apache 2.0"},
};
inline constexpr const Profile* findModel(std::string_view key) {
    for (const auto& profile:models) if (key==profile.key) return &profile;
    return nullptr;
}
// Cleanup checkpoints have fixed input formats and cannot run general writing tasks.
inline constexpr bool cleanupOnly(Format fmt) {
    return fmt==Format::ScribeKey || fmt==Format::Sotto || fmt==Format::Spokenly || fmt==Format::Whispy;
}
inline constexpr bool cleanupOnly(std::string_view key) {
    const auto* profile=findModel(key);
    return profile && cleanupOnly(profile->format);
}
inline constexpr const Profile& defaultCleanup=*findModel("fast");
// Identity is independent of catalog display order.
// Keep older files and saved prompts readable. Limit new writer downloads
// independently of the speech catalog and the GPU's available memory.
inline constexpr uint64_t maxWriterDownload=1600000000ull;
inline constexpr bool offered(const assets::Model& model) {
    return model.speech() || model.bytes<=maxWriterDownload;
}
inline constexpr const Profile& defaultWriter=*findModel("bonsai4");
inline constexpr const Profile& legacyBolt=*findModel("boltq3");
inline constexpr const Profile& previousWriter=*findModel("qwen4");
} // namespace writing
