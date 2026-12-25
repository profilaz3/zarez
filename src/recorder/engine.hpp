#pragma once
#include "transcribe/transcribe.h"
#include "transcribe/parakeet.h"
#include "transcribe/voxtral_realtime.h"
#include <algorithm>
#include <cmath>
#include <cstring>
#include <memory>
#include <stdexcept>
#include <string>
#include <vector>

#include "speech_text.hpp"
#include "speaker_timeline.hpp"
#include "adapter.hpp"
#include "model_files.hpp"

// Resolve the existing runtime only in the speech worker. The main
// window and microphone meter never load the inference DLLs.
class Engine {
    HMODULE runtime;
    template<class T> T symbol(const char* name) {
        auto address=GetProcAddress(runtime,name);
        if (!address) throw std::runtime_error("Incompatible transcribe.dll");
        T fn=nullptr;
        static_assert(sizeof(fn)==sizeof(address));
        std::memcpy(&fn,&address,sizeof(fn));
        return fn;
    }
    decltype(&::transcribe_backend_init_params_init) transcribe_backend_init_params_init=nullptr;
    decltype(&::transcribe_model_free) transcribe_model_free=nullptr;
    decltype(&::transcribe_session_free) transcribe_session_free=nullptr;
    decltype(&::transcribe_device_count) transcribe_device_count=nullptr;
    decltype(&::transcribe_device_get) transcribe_device_get=nullptr;
    decltype(&::transcribe_device_get_info) transcribe_device_get_info=nullptr;
    transcribe_device_t selectedDevice=nullptr;
    decltype(&::transcribe_device_info_init) transcribe_device_info_init=nullptr;
    decltype(&::transcribe_full_text) transcribe_full_text=nullptr;
    decltype(&::transcribe_init_backends_ex) transcribe_init_backends_ex=nullptr;
    decltype(&::transcribe_model_load_file) transcribe_model_load_file=nullptr;
    decltype(&::transcribe_model_load_params_init) transcribe_model_load_params_init=nullptr;
    decltype(&::transcribe_run) transcribe_run=nullptr;
    decltype(&::transcribe_run_params_init) transcribe_run_params_init=nullptr;
    decltype(&::transcribe_session_init) transcribe_session_init=nullptr;
    decltype(&::transcribe_session_params_init) transcribe_session_params_init=nullptr;
    decltype(&::transcribe_status_string) transcribe_status_string=nullptr;
    decltype(&::transcribe_segment_init) segmentInit=nullptr;
    decltype(&::transcribe_get_segment) getSegment=nullptr;
    bool styled=false, speakers=false, streamActive=false, onCpu=false;
    decltype(&::transcribe_stream_feed) streamFeed=nullptr;
    decltype(&::transcribe_stream_finalize) streamFinalize=nullptr;
    decltype(&::transcribe_stream_update_init) updateInit=nullptr;
    decltype(&::transcribe_stream_text_init) textInit=nullptr;
    decltype(&::transcribe_stream_get_text) streamText=nullptr;
    decltype(&::transcribe_stream_reset) streamReset=nullptr;
    decltype(&::transcribe_was_truncated) truncated=nullptr;
    size_t delivered=0;
    std::string profile;
    size_t windowSamples=0;

    std::unique_ptr<transcribe_model, decltype(&::transcribe_model_free)> model{nullptr,nullptr};
    std::unique_ptr<transcribe_session, decltype(&::transcribe_session_free)> session{nullptr,nullptr};
    void check(transcribe_status s, const char* action) {
        if (s != TRANSCRIBE_OK)
            throw std::runtime_error(std::string(action) + ": " + transcribe_status_string(s));
    }
public:
    std::string device;
    uint64_t gpuTotal=0,gpuFree=0;
    bool shared=false; // the graphics adapter uses system memory
    uint64_t freeOnDevice(uint64_t* capacity=nullptr) const {
        transcribe_device_info info;
        transcribe_device_info_init(&info);
        if (!selectedDevice || transcribe_device_get_info(selectedDevice,&info)!=TRANSCRIBE_OK ||
            info.memory_total!=gpuTotal || info.memory_free>gpuTotal) return 0;
        if (capacity) *capacity=info.memory_total;
        return info.memory_free;
    }
    // `found` runs once the device is known and before the weights load.
    template<typename Found> void load(bool cpu,const assets::Model& weights,Found found) {
        runtime=LoadLibraryExW(L"transcribe.dll",nullptr,LOAD_LIBRARY_SEARCH_APPLICATION_DIR|LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!runtime) throw std::runtime_error("Check transcribe.dll and its dependencies.");
        transcribe_backend_init_params_init=symbol<decltype(transcribe_backend_init_params_init)>("transcribe_backend_init_params_init");
        transcribe_device_count=symbol<decltype(transcribe_device_count)>("transcribe_device_count");
        transcribe_device_get=symbol<decltype(transcribe_device_get)>("transcribe_device_get");
        transcribe_device_get_info=symbol<decltype(transcribe_device_get_info)>("transcribe_device_get_info");
        transcribe_device_info_init=symbol<decltype(transcribe_device_info_init)>("transcribe_device_info_init");
        transcribe_full_text=symbol<decltype(transcribe_full_text)>("transcribe_full_text");
        transcribe_init_backends_ex=symbol<decltype(transcribe_init_backends_ex)>("transcribe_init_backends_ex");
        transcribe_model_load_file=symbol<decltype(transcribe_model_load_file)>("transcribe_model_load_file");
        transcribe_model_load_params_init=symbol<decltype(transcribe_model_load_params_init)>("transcribe_model_load_params_init");
        transcribe_run=symbol<decltype(transcribe_run)>("transcribe_run");
        transcribe_run_params_init=symbol<decltype(transcribe_run_params_init)>("transcribe_run_params_init");
        transcribe_session_init=symbol<decltype(transcribe_session_init)>("transcribe_session_init");
        transcribe_session_params_init=symbol<decltype(transcribe_session_params_init)>("transcribe_session_params_init");
        transcribe_status_string=symbol<decltype(transcribe_status_string)>("transcribe_status_string");
        transcribe_model_free=symbol<decltype(transcribe_model_free)>("transcribe_model_free");
        transcribe_session_free=symbol<decltype(transcribe_session_free)>("transcribe_session_free");
        model.get_deleter()=transcribe_model_free;
        session.get_deleter()=transcribe_session_free;
        transcribe_backend_init_params init;
        transcribe_backend_init_params_init(&init);
        init.allowed_backends = TRANSCRIBE_BACKEND_MASK_CPU;
        if (!cpu) init.allowed_backends |= TRANSCRIBE_BACKEND_MASK_VULKAN;
        check(transcribe_init_backends_ex(&init),"Device discovery");
        transcribe_model_load_params options;
        transcribe_model_load_params_init(&options);
        options.backend = cpu ? TRANSCRIBE_BACKEND_CPU : TRANSCRIBE_BACKEND_VULKAN;
        adapter::Rank best{};
        for(int i=0; i<transcribe_device_count(); ++i) {
            auto handle = transcribe_device_get(i);
            transcribe_device_info info;
            transcribe_device_info_init(&info);
            if (transcribe_device_get_info(handle,&info)!=TRANSCRIBE_OK) continue;
            if (!info.kind || strcmp(info.kind,cpu ? "cpu" : "vulkan")) continue;
            std::string label = info.description ? info.description : info.name;
            if (!cpu && info.device_type!=TRANSCRIBE_DEVICE_TYPE_GPU &&
                info.device_type!=TRANSCRIBE_DEVICE_TYPE_IGPU) continue;
            auto score=adapter::rank(info.device_type==TRANSCRIBE_DEVICE_TYPE_GPU,info.memory_total,label);
            if (!options.device || score.betterThan(best)) {
                best=score; options.device=handle; device=label;
                if (!cpu) { gpuTotal=info.memory_total; gpuFree=info.memory_free; shared=info.device_type==TRANSCRIBE_DEVICE_TYPE_IGPU; }
            }
        }
        if (!options.device) throw std::runtime_error(cpu ? "CPU runtime unavailable." : "No Vulkan GPU available. Check your graphics driver.");
        selectedDevice=options.device;
        if (!cpu && speech::streamKind(weights.key)==speech::Stream::Realtime) {
            // The decoder allocates both KV rings at stream_begin, after
            // launch has reported success. Avoid a late first-feed OOM on
            // low-memory GPUs by using the normal CPU fallback at load.
            const auto required=weights.bytes+speech::scratchMiB(weights.key,false)*1024*1024;
            if ((gpuTotal && gpuTotal<required) || (gpuFree && gpuFree<required))
                throw std::runtime_error("Insufficient graphics memory for Voxtral Realtime.");
        }
        found();
        transcribe_model* m = nullptr;
        check(transcribe_model_load_file(weights.file,&options,&m),weights.name);
        model.reset(m);
        const auto supports=symbol<decltype(&::transcribe_model_supports)>("transcribe_model_supports");
        styled=supports(m,TRANSCRIBE_FEATURE_TRANSCRIPT_STYLE);
        profile=weights.key;
        onCpu=cpu;
        speakers=speech::hasSpeakers(profile);
        if (speakers) {
            if (!supports(m,TRANSCRIBE_FEATURE_DIARIZATION))
                throw std::runtime_error("This Parakeet file does not include speaker detection.");
            segmentInit=symbol<decltype(segmentInit)>("transcribe_segment_init");
            getSegment=symbol<decltype(getSegment)>("transcribe_get_segment");
        }
        transcribe_session_params params;
        transcribe_session_params_init(&params);
        params.n_threads = cpu ? 6 : 4;
        transcribe_session* s = nullptr;
        check(transcribe_session_init(m,&params,&s),"Create session");
        session.reset(s);
        transcribe_session_limits limits;
        symbol<decltype(&::transcribe_session_limits_init)>("transcribe_session_limits_init")(&limits);
        check(symbol<decltype(&::transcribe_session_get_limits)>("transcribe_session_get_limits")(s,&limits),
              "Read audio limits");
        // Cohere and the Multitalker diarizer chunk internally. Keep one
        // speaker timeline and bound the separate word pass in timedSpeech.
        windowSamples=styled||speakers||profile=="speech-realtime"?0:28*rate;
        if (limits.effective_max_audio_ms>0) {
            auto bound=static_cast<size_t>(limits.effective_max_audio_ms)*rate/1000;
            if (!windowSamples || bound<windowSamples) windowSamples=bound;
        }
    }

private:
    timeline::Words alignedSpeech(const std::vector<float>& pcm,int speaker) {
        // Offline single-speaker attention grows quadratically with
        // duration. One cache-aware stream keeps timestamps absolute
        // and doesn't cut words at block boundaries.
        startStream(true);
        struct Reset { Engine& engine; ~Reset(){engine.resetStream();} } reset{*this};
        auto* s=session.get();
        constexpr size_t block=4*rate;
        transcribe_stream_update update;
        for (size_t pos=0;pos<pcm.size();pos+=block) {
            updateInit(&update);
            const auto n=std::min(block,pcm.size()-pos);
            check(streamFeed(s,pcm.data()+pos,int(n),&update),"Align conversation");
        }
        updateInit(&update);
        check(streamFinalize(s,&update),"Finish conversation");
        if (truncated(s)) throw std::runtime_error("Conversation exceeded the word limit.");
        const auto count=symbol<decltype(&::transcribe_n_tokens)>("transcribe_n_tokens");
        const auto init=symbol<decltype(&::transcribe_token_init)>("transcribe_token_init");
        const auto get=symbol<decltype(&::transcribe_get_token)>("transcribe_get_token");
        timeline::TokenWords result;
        for (int i=0,n=count(s);i<n;++i) {
            transcribe_token token;
            init(&token);
            check(get(s,i,&token),"Read timed token");
            if (token.text) result.append(token.t0_ms,token.t1_ms,speaker,token.text);
        }
        return std::move(result.words);
    }
    timeline::Words timedSpeech(const std::vector<float>& pcm,bool microphoneOnly) {
        const auto wordCount=symbol<decltype(&::transcribe_n_words)>("transcribe_n_words");
        const auto wordInit=symbol<decltype(&::transcribe_word_init)>("transcribe_word_init");
        const auto getWord=symbol<decltype(&::transcribe_get_word)>("transcribe_get_word");
        auto* s=session.get();
        auto recognize=[&](bool separate) {
            const int source=microphoneOnly?timeline::local:timeline::unknown;
            if (!separate && pcm.size()>28*rate) return alignedSpeech(pcm,source);
            transcribe_run_params params;
            transcribe_run_params_init(&params);
            params.timestamps=TRANSCRIBE_TIMESTAMPS_WORD;
            params.diarize=separate?TRANSCRIBE_DIARIZE_MODE_ON:TRANSCRIBE_DIARIZE_MODE_OFF;
            check(transcribe_run(s,pcm.data(),int(pcm.size()),&params),"Transcribe conversation");
            timeline::Words result;
            for (int i=0,count=wordCount(s);i<count;++i) {
                transcribe_word w;
                wordInit(&w);
                check(getWord(s,i,&w),"Read timed words");
                auto text=speech::plainText(w.text);
                if (text.empty()) continue;
                int id=source;
                if (separate) {
                    transcribe_segment row;
                    segmentInit(&row);
                    check(getSegment(s,w.seg_index,&row),"Read speaker label");
                    id=row.speaker_id;
                }
                result.push_back({w.t0_ms,w.t1_ms,id,std::move(text)});
            }
            if (result.empty()) {
                auto text=speech::plainText(transcribe_full_text(s));
                if (!text.empty()) result.push_back({0,0,source,std::move(text)});
            }
            return result;
        };
        if (microphoneOnly) return recognize(false);
        auto labeled=recognize(true);
        // Copy all activity before reusing the session. Its result pointers
        // are invalidated by the next transcribe_run.
        const auto count=symbol<decltype(&::transcribe_n_speaker_segments)>("transcribe_n_speaker_segments");
        const auto init=symbol<decltype(&::transcribe_speaker_segment_init)>("transcribe_speaker_segment_init");
        const auto get=symbol<decltype(&::transcribe_get_speaker_segment)>("transcribe_get_speaker_segment");
        timeline::Activity spans;
        for (int i=0,n=count(s);i<n;++i) {
            transcribe_speaker_segment row;
            init(&row);
            check(get(s,i,&row),"Read speaker activity");
            if (row.speaker_id>0 && row.t1_ms>row.t0_ms)
                spans.push_back({row.t0_ms,row.t1_ms,row.speaker_id});
        }
        return timeline::attribute(recognize(false),std::move(spans),std::move(labeled));
    }
    std::string decode(const short* audio,size_t length,bool clean,const char* language,bool warm) {
        if (!warm && std::none_of(audio,audio+length,[](int s){return std::abs(s)>30;})) return {};
        std::vector<float> pcm(std::max<size_t>(rate/2,length));
        for(size_t i=0;i<length;++i) pcm[i]=audio[i]/32768.f;
        if (speakers && !warm) return timeline::render(timedSpeech(pcm,false));
        transcribe_run_params p;
        transcribe_run_params_init(&p);
        p.language = language;
        p.timestamps = TRANSCRIBE_TIMESTAMPS_NONE;
        if (styled) p.transcript_style = clean ? TRANSCRIBE_TRANSCRIPT_STYLE_CLEAN : TRANSCRIBE_TRANSCRIPT_STYLE_VERBATIM;
        if (speakers) p.diarize=TRANSCRIBE_DIARIZE_MODE_ON;
        check(transcribe_run(session.get(),pcm.data(),int(pcm.size()),&p),"Speech recognition");
        return speech::plainText(transcribe_full_text(session.get()));
    }
public:
    std::string meeting(const Audio& audio,bool microphoneOnly) {
        if (streamActive || !speakers) throw std::runtime_error("Choose Parakeet Multitalker for meeting notes.");
        if (windowSamples && audio.size()>windowSamples)
            throw std::runtime_error("Recording exceeds the speaker model's duration limit.");
        if (std::none_of(audio.begin(),audio.end(),[](short s){return std::abs(int(s))>30;})) return {};
        std::vector<float> pcm(std::max<size_t>(rate/2,audio.size()));
        std::transform(audio.begin(),audio.end(),pcm.begin(),[](short s){return s/32768.f;});
        return timeline::rows(timedSpeech(pcm,microphoneOnly));
    }
private:
    void startStream(bool timed) {
        const auto kind=speech::streamKind(profile);
        if (streamActive || kind==speech::Stream::None)
            throw std::runtime_error("This model cannot start Continuous mode.");
        transcribe_capabilities caps;
        symbol<decltype(&::transcribe_capabilities_init)>("transcribe_capabilities_init")(&caps);
        check(symbol<decltype(&::transcribe_model_get_capabilities)>("transcribe_model_get_capabilities")(
            model.get(),&caps),"Read streaming capabilities");
        const auto accepts=symbol<decltype(&::transcribe_model_accepts_ext_kind)>("transcribe_model_accepts_ext_kind");
        const bool buffered=kind==speech::Stream::Buffered;
        const bool realtime=kind==speech::Stream::Realtime;
        const auto extension=realtime?TRANSCRIBE_EXT_KIND_VOXTRAL_REALTIME_STREAM:
            buffered?TRANSCRIBE_EXT_KIND_PARAKEET_BUFFERED_STREAM:TRANSCRIBE_EXT_KIND_PARAKEET_STREAM;
        if (!caps.supports_streaming || !accepts(model.get(),TRANSCRIBE_EXT_SLOT_STREAM,extension))
            throw std::runtime_error("This speech file does not support the requested stream.");
        streamFeed=symbol<decltype(streamFeed)>("transcribe_stream_feed");
        streamFinalize=symbol<decltype(streamFinalize)>("transcribe_stream_finalize");
        updateInit=symbol<decltype(updateInit)>("transcribe_stream_update_init");
        textInit=symbol<decltype(textInit)>("transcribe_stream_text_init");
        streamText=symbol<decltype(streamText)>("transcribe_stream_get_text");
        streamReset=symbol<decltype(streamReset)>("transcribe_stream_reset");
        truncated=symbol<decltype(truncated)>("transcribe_was_truncated");
        transcribe_run_params p;
        transcribe_run_params_init(&p);
        p.timestamps=timed?TRANSCRIBE_TIMESTAMPS_TOKEN:TRANSCRIBE_TIMESTAMPS_NONE;
        // Multitalker 0.6.0 only emits speaker IDs in its offline pass.
        if (speakers) p.diarize=TRANSCRIBE_DIARIZE_MODE_OFF;
        transcribe_stream_params options;
        symbol<decltype(&::transcribe_stream_params_init)>("transcribe_stream_params_init")(&options);
        options.commit_policy=timed?TRANSCRIBE_STREAM_COMMIT_ON_FINALIZE:TRANSCRIBE_STREAM_COMMIT_STABLE_PREFIX;
        transcribe_parakeet_buffered_stream_ext unified;
        transcribe_parakeet_stream_ext cached;
        transcribe_voxtral_realtime_stream_ext voxtral;
        if (realtime) {
            symbol<decltype(&::transcribe_voxtral_realtime_stream_ext_init)>(
                "transcribe_voxtral_realtime_stream_ext_init")(&voxtral);
            voxtral.min_decode_interval_ms=160;
            options.family=&voxtral.ext;
        } else if (buffered) {
            symbol<decltype(&::transcribe_parakeet_buffered_stream_ext_init)>(
                "transcribe_parakeet_buffered_stream_ext_init")(&unified);
            // Unified re-encodes its rolling left context. Give CPU builds
            // a longer step so they can keep up on laptop hardware.
            if (onCpu) unified.left_ms=2800;
            unified.chunk_ms=onCpu?560:160;
            unified.right_ms=320;
            options.family=&unified.ext;
        } else {
            symbol<decltype(&::transcribe_parakeet_stream_ext_init)>("transcribe_parakeet_stream_ext_init")(&cached);
            cached.att_context_right=timed?13:6;
            options.family=&cached.ext;
        }
        check(symbol<decltype(&::transcribe_stream_begin)>("transcribe_stream_begin")(session.get(),&p,&options),
              "Start speech stream");
        delivered=0;
        streamActive=true;
    }
public:
    void beginStream() { startStream(false); }
    void resetStream() {
        if (streamActive) streamReset(session.get());
        streamActive=false;
        delivered=0;
    }
    speech::Delta stream(const Audio& block,bool finish) {
        if (!streamActive || (block.empty()&&!finish))
            throw std::runtime_error("No active speech stream.");
        transcribe_stream_update update;
        updateInit(&update);
        if (!block.empty()) {
            std::vector<float> pcm(block.size());
            std::transform(block.begin(),block.end(),pcm.begin(),[](short s){return s/32768.f;});
            check(streamFeed(session.get(),pcm.data(),int(pcm.size()),&update),"Stream speech");
        }
        if (finish) {
            updateInit(&update);
            check(streamFinalize(session.get(),&update),"Finish speech stream");
        }
        transcribe_stream_text snapshot;
        textInit(&snapshot);
        check(streamText(session.get(),&snapshot),"Read live text");
        if (truncated(session.get()))
            throw std::runtime_error("Speech stream reached its limit. Start a new dictation.");
        if (snapshot.committed_text_bytes<delivered || (finish && snapshot.tentative_text_bytes))
            throw std::runtime_error("Inconsistent speech stream.");
        speech::Delta delta;
        if (snapshot.committed_text_bytes>delivered)
            delta.stable.assign(snapshot.committed_text+delivered,snapshot.committed_text_bytes-delivered);
        delivered=snapshot.committed_text_bytes;
        if (snapshot.tentative_text_bytes)
            delta.preview.assign(snapshot.tentative_text,snapshot.tentative_text_bytes);
        if (finish) resetStream();
        return delta;
    }
    std::string infer(const Audio& audio,bool clean,const std::string& language="en",bool warm=false) {
        if (streamActive) throw std::runtime_error("Finish the speech stream first.");
        const char* hint=nullptr;
        if (!speakers && !speech::autoOnly(profile)) {
            if (speech::englishOnly(profile)) hint="en";
            else if (language!="auto" && speech::supportsLanguage(profile,language)) hint=language.c_str();
        }
        std::string text;
        size_t offset=0;
        while (offset<audio.size()) {
            const auto take=speech::windowLength(audio.data()+offset,audio.size()-offset,windowSamples);
            const auto part=decode(audio.data()+offset,take,clean,hint,warm);
            if (!part.empty()) {
                if (!text.empty())text+=' ';
                text+=part;
            }
            offset+=take;
        }
        return text;
    }
};
