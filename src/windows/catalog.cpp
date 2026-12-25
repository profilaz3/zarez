// Share the workers' model sizes, workspace estimates and memory thresholds.
#include "../recorder/writing/writing.hpp"
#include <iomanip>
#include <iostream>

int main(int argc,char** argv) {
    using namespace writing;
    if (argc==2 && std::string_view(argv[1])=="--speech") {
        std::cout<<"Speech models for @APP@ on Windows x64\n\n"
            "Choose a model on first launch or in Models. The app checks each\n"
            "download's size and SHA-256. For a manual install, verify the file\n"
            "and put it in the model folder shown in Models > This PC. The\n"
            "default is %LOCALAPPDATA%\\Zarez. Keep the exact filename below.\n"
            "Refresh Models to see the file. Review the source and terms for\n"
            "each model before use. GGUF conversions by handy-computer.\n";
        for (const auto& m:speech::models) {
            std::cout<<"\n"<<m.name<<"\n"
                <<"Source       https://huggingface.co/"<<m.repo<<"/tree/"<<m.revision<<"\n"
                <<"License      "<<m.license<<"\n"
                <<"Languages    "<<speech::languages(m.key)<<"\n"
                <<"Modes        "<<(speech::streams(&m)?"Standard, Continuous":"Standard")
                <<(speech::hasSpeakers(m.key)?" · Speaker labels in Standard":"")<<"\n"
                <<"File         "<<m.file<<"\n"
                <<"Bytes        "<<m.bytes<<"\n"
                <<"SHA-256      "<<m.sha256<<"\n"
                <<"Download     https://huggingface.co/"<<m.repo<<"/resolve/"<<m.revision<<"/"<<m.file<<"?download=true\n";
        }
        return 0;
    }
    if (argc==2 && std::string_view(argv[1])=="--writers") {
        for (const auto& m:writing::models)
            if (offered(m)) std::cout<<m.key<<'\t'<<m.bytes<<'\t'<<m.file<<'\t'<<m.sha256<<'\t'<<m.revision<<'\n';
        return 0;
    }
    if (argc!=1) return 1;
    std::cout<<"namespace VoiceDesktop { internal static class Catalog {\n"
        <<"internal const long MinimumTotal="<<minimumTotal<<"L, MinimumBudget="<<minimumBudget
        <<"L, ReferenceWriter="<<previousWriter.bytes<<"L, Reserve="<<diskReserve<<"L;\n"
        <<"internal const long CompactLimit="<<compactLimit<<"L, CompactGpuFloor="<<compactGpuFloor
        <<"L, CompactRamFloor="<<compactRamFloor<<"L, CompactGpuExtra="<<compactGpuExtra
        <<"L, CompactRamExtra="<<compactRamExtra<<"L, SeparateRamExtra="<<separateRamExtra
        <<"L, GeneralGpuExtra="<<generalGpuExtra<<"L, GeneralRamExtra="<<generalRamExtra<<"L;\n"
        <<"internal const long MaxWriterDownload="<<maxWriterDownload<<"L;\n"
        <<"internal const string DefaultCleanup="<<std::quoted(defaultCleanup.key)<<";\n"
        <<"internal static bool IsCleanup(string k) { switch(k) {\n";
    for (auto& m:writing::models) if (cleanupOnly(m.format))
        std::cout<<"case "<<std::quoted(m.key)<<": return true;\n";
    std::cout<<"default: return false; } }\n"
        <<"internal static bool Streams(string key){switch(key){\n";
    for (const auto& m:speech::models) if (speech::streams(&m))
        std::cout<<"case "<<std::quoted(m.key)<<": return true;\n";
    std::cout<<"default: return false; } }\n"
        <<"internal static long ScratchMiB(string key,bool cpu){switch(key){\n";
    for (auto& m:speech::models)
        std::cout<<"case "<<std::quoted(m.key)<<": return cpu?"<<speech::scratchMiB(m.key,true)
            <<":"<<speech::scratchMiB(m.key,false)<<";\n";
    std::cout<<"default: throw new System.ArgumentException(key);}}\n"
        <<"internal static string Languages(string key){switch(key){\n";
    for (auto& m:speech::models)
        std::cout<<"case "<<std::quoted(m.key)<<": return "<<std::quoted(speech::languages(m.key))<<";\n";
    std::cout<<"default: throw new System.ArgumentException(key);}}\n"
        <<"internal const string DefaultSpeech="<<std::quoted(speech::suggested.key)<<";\n"
        <<"internal const string DefaultWriter="<<std::quoted(defaultWriter.key)<<";\n"
        <<"internal static readonly Model[] All={\n";
    auto print=[](const assets::Model& m) {
        std::cout<<"new Model { key="<<std::quoted(m.key)<<",name="<<std::quoted(m.name)
            <<",file="<<std::quoted(m.file)<<",bytes="<<m.bytes<<"L,repo="<<std::quoted(m.repo)
            <<",license="<<std::quoted(m.license)<<" },\n";
    };
    for (auto& model:speech::models) print(model);
    for (auto& model:writing::models) print(model);
    std::cout<<"}; } }\n";
}
