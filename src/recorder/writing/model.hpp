#pragma once
#include <algorithm>
#include <cstring>
#include <cstdio>
#include <memory>
#include <stdexcept>
#include <vector>
#include "prompts.hpp"
#include "vendor/llama.h"

namespace writing {
// Private to the optional writing worker. The speech engine has its own,
// incompatible ggml libraries next to the EXE. Resolve this set by full
// path and never load it into the desktop or speech process.
class Model {
#ifdef _WIN32
    static HMODULE library(const wchar_t* file) {
        wchar_t path[32768];
        const DWORD n=GetFullPathNameW(file,32768,path,nullptr);
        HMODULE h=n && n<32768?LoadLibraryExW(path,nullptr,
            LOAD_LIBRARY_SEARCH_DLL_LOAD_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32):nullptr;
        if (!h) throw std::runtime_error("pack");
        return h;
    }
    template<typename T> static T symbol(HMODULE mod,const char* name) {
        auto address=GetProcAddress(mod,name);
        if (!address) throw std::runtime_error("pack");
        T fn=nullptr;
        static_assert(sizeof(fn)==sizeof(address));
        std::memcpy(&fn,&address,sizeof(fn));
        return fn;
    }
    HMODULE llama=library(L"llama.dll"),ggml=library(L"ggml.dll");
#define WRITER_API(module,func) decltype(&::func) func=symbol<decltype(&::func)>(module,#func)
    WRITER_API(ggml,ggml_backend_load);
    WRITER_API(ggml,ggml_backend_load_all_from_path);
    WRITER_API(ggml,ggml_backend_dev_by_type);
    WRITER_API(llama,llama_log_set);
    WRITER_API(llama,llama_backend_init);
    WRITER_API(llama,llama_backend_free);
    WRITER_API(llama,llama_model_default_params);
    WRITER_API(llama,llama_context_default_params);
    WRITER_API(llama,llama_model_load_from_file);
    WRITER_API(llama,llama_model_free);
    WRITER_API(llama,llama_model_get_vocab);
    WRITER_API(llama,llama_init_from_model);
    WRITER_API(llama,llama_free);
    WRITER_API(llama,llama_tokenize);
    WRITER_API(llama,llama_vocab_is_eog);
    WRITER_API(llama,llama_token_to_piece);
    WRITER_API(llama,llama_sampler_init_greedy);
    WRITER_API(llama,llama_sampler_free);
    WRITER_API(llama,llama_sampler_sample);
    WRITER_API(llama,llama_batch_ext_init);
    WRITER_API(llama,llama_batch_ext_free);
    WRITER_API(llama,llama_batch_ext_clear);
    WRITER_API(llama,llama_batch_ext_add_token);
    WRITER_API(llama,llama_batch_ext_set_pos);
    WRITER_API(llama,llama_batch_ext_set_output_logits);
    WRITER_API(llama,llama_process);
#undef WRITER_API
#endif
    llama_model* model=nullptr;
    const llama_vocab* vocab=nullptr;
    void append(std::vector<llama_token>& tokens,const std::string& s,bool roles) {
        size_t before=tokens.size();
        tokens.resize(before+s.size()+16);
        int n=llama_tokenize(vocab,s.data(),int(s.size()),tokens.data()+before,
                             int(tokens.size()-before),false,roles);
        if (n<=0) throw std::runtime_error("input");
        tokens.resize(before+size_t(n));
    }
public:
    bool gpu=false;
#ifdef _WIN32
    void gpuMemory(uint64_t& total,uint64_t& available) const {
        if (!gpu) return;
        const auto dev=ggml_backend_dev_by_type(GGML_BACKEND_DEVICE_TYPE_GPU);
        auto base=GetModuleHandleW(L"ggml-base.dll");
        if (!dev || !base || !GetProcAddress(base,"ggml_backend_dev_memory")) return;
        auto read=symbol<decltype(&::ggml_backend_dev_memory)>(base,"ggml_backend_dev_memory");
        size_t free=0,size=0;
        read(dev,&free,&size);
        if (free<=size) { total=size;available=free; }
    }
#endif
    Model(const Model&)=delete;
    Model& operator=(const Model&)=delete;
    explicit Model(bool cpu,const Profile& profile=defaultWriter,const std::string& file={}) {
#ifdef _WIN32
        // The desktop redirects stderr to NUL. Drop the per-tensor debug
        // trace before it reaches the Windows CRT, keeping useful diagnostics.
        llama_log_set([](ggml_log_level level,const char* text,void*) {
            if (level==GGML_LOG_LEVEL_WARN || level==GGML_LOG_LEVEL_ERROR)
                std::fputs(text,stderr);
        },nullptr);
        if (!cpu) ggml_backend_load(".\\ggml-vulkan.dll");
        ggml_backend_load_all_from_path("CPU");
#else
        ggml_backend_load_all();
#endif
        llama_backend_init();
        gpu=!cpu && ggml_backend_dev_by_type(GGML_BACKEND_DEVICE_TYPE_GPU)!=nullptr;
        auto p=llama_model_default_params();
        p.n_gpu_layers=gpu?-1:0;
        model=llama_model_load_from_file(file.empty()?profile.file:file.c_str(),p);
        if (!model) throw std::runtime_error("load");
        vocab=llama_model_get_vocab(model);
        if (!vocab) throw std::runtime_error("pack");
    }
    ~Model() {
        if (model) llama_model_free(model);
        llama_backend_free();
    }
    std::string run(Mode m,const Prompt& settings,const std::string& transcript,size_t most=SIZE_MAX) {
        if (!validFor(m,settings) || transcript.empty() || transcript.size()>maxBytes)
            throw std::runtime_error("input");
        std::vector<llama_token> input;
        size_t sourceTokens=0;
        conversation(settings,transcript,[&](const std::string& s,Part kind) {
            const auto before=input.size();
            append(input,s,kind==Part::Control);
            if (kind==Part::Sample) sourceTokens=input.size()-before;
        },m);
        size_t limit=std::min(most,outputLimit(m,sourceTokens));
        const auto format=settings.profile()->format;
        if (input.size()+limit>(cleanupOnly(format)?cleanupContext:contextLimit)) throw std::runtime_error("length");

        // Share weights only. Each request gets its own context and sampler.
        auto c=llama_context_default_params();
        c.n_ctx=uint32_t(std::max<size_t>(1024,(input.size()+limit+255)&~size_t(255)));
        c.n_batch=512;
        c.n_ubatch=256;
        c.n_threads=4;
        c.n_threads_batch=6;
        auto freeContext=[this](llama_context* p){ llama_free(p); };
        std::unique_ptr<llama_context,decltype(freeContext)> ctx(llama_init_from_model(model,c),freeContext);
        if (!ctx) throw std::runtime_error("memory");
        auto freeBatch=[this](llama_batch_ext* p){ llama_batch_ext_free(p); };
        std::unique_ptr<llama_batch_ext,decltype(freeBatch)> batch(llama_batch_ext_init(ctx.get()),freeBatch);
        auto freeSampler=[this](llama_sampler* p){ llama_sampler_free(p); };
        std::unique_ptr<llama_sampler,decltype(freeSampler)> sampler(llama_sampler_init_greedy(),freeSampler);
        if (!sampler || !batch) throw std::runtime_error("memory");

        llama_pos pos=0;
        auto decode=[&](const llama_token* ids,size_t count,bool sample) {
            llama_batch_ext_clear(batch.get());
            for (size_t i=0;i<count;++i,++pos) {
                int idx=llama_batch_ext_add_token(batch.get(),0,ids[i]);
                if (idx<0 || !llama_batch_ext_set_pos(batch.get(),idx,&pos) ||
                    !llama_batch_ext_set_output_logits(batch.get(),idx,sample && i+1==count))
                    throw std::runtime_error("decode");
            }
            if (llama_process(ctx.get(),LLAMA_PROCESS_TYPE_DECODE,batch.get())!=0)
                throw std::runtime_error("decode");
        };
        for (size_t i=0;i<input.size();i+=c.n_batch) {
            size_t count=std::min<size_t>(input.size()-i,c.n_batch);
            decode(input.data()+i,count,i+count==input.size());
        }
        std::string result;
        for (size_t i=0;i<limit;++i) {
            llama_token next=llama_sampler_sample(sampler.get(),ctx.get(),-1);
            if (llama_vocab_is_eog(vocab,next)) {
                result=trimResult(std::move(result));
                if (!acceptable(m,settings,result,transcript)) throw std::runtime_error("output");
                return result;
            }
            char bytes[1024];
            int n=llama_token_to_piece(vocab,next,bytes,sizeof(bytes),0,false);
            if (n<=0 || result.size()+n>maxBytes) throw std::runtime_error("output");
            result.append(bytes,n);
            if (cleanupStop(format,result)) {
                result=trimResult(std::move(result));
                if (!acceptable(m,settings,result,transcript)) throw std::runtime_error("output");
                return result;
            }
            decode(&next,1,true);
        }
        throw std::runtime_error("incomplete");
    }
};
} // namespace writing
