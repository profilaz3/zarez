#pragma once
// Short-lived, microphone-only tools. There is no recording folder and we
// never create a spool file. The parent owns and can cancel the whole job.
struct VoiceRequest {
    string language,keys,target,writer;
    bool clean=false,cpu=false;
    wstring microphoneId;
    VoiceRequest(const string& config) {
        if (config.size()>32768) throw runtime_error("Invalid input settings.");
        std::istringstream stream(config);
        string style,device,endpoint;
        auto field=[&](string& value) {
            if (!std::getline(stream,value,'\t')) throw runtime_error("Check the voice settings.");
        };
        field(language);field(style);field(device);field(endpoint);field(keys);
        clean=style=="1";
        cpu=device=="1";
        if (!stream.eof()) { field(target);field(writer); }
        if (!endpoint.empty()) microphoneId=microphone::decode(writing::decode(endpoint,false));
        else {
            const auto inputs=microphone::enumerate();
            for (const auto& m:inputs) if (m.standard) { microphoneId=m.id;break; }
            if (microphoneId.empty() && !inputs.empty()) microphoneId=inputs.front().id;
        }
        if (microphoneId.empty()) throw runtime_error("Choose an available microphone in Dictate.");
    }
};

// GPU failures can occur during decoding, after a successful load. Retry
// that one result on the CPU and keep the device label honest.
struct VoiceDecoder {
    ModelClient client;
    const assets::Model& model;
    const VoiceRequest& request;
    bool cpu,loaded=false;
    uint64_t loadMs=0,decodeMs=0,budget=0;
    string device;
    VoiceDecoder(const assets::Model& m,const VoiceRequest& r):model(m),request(r),cpu(r.cpu) {}
    void release() { client.release(true);loaded=false; }
    string transcribe(const Audio& sample) {
        for (;;) {
            try {
                if (!loaded) {
                    Selection{&model,false,request.clean,cpu,request.language}.check();
                    auto start=GetTickCount64();
                    auto plan=client.launchSpeech(app,model,cpu);
                    budget=std::strtoull(plan.c_str(),nullptr,10);
                    device=cpu?"CPU":"GPU";
                    loadMs=GetTickCount64()-start;
                    loaded=true;
                }
                auto start=GetTickCount64();
                auto text=speech::hasSpeakers(model.key)?soloText(client.meeting(sample,true)):
                    client.infer(sample,request.clean,request.language);
                decodeMs=GetTickCount64()-start;
                return text;
            } catch (const std::exception&) {
                release();
                if (cpu) throw;
                cpu=true;
            }
        }
    }
};

void compareVoice(const VoiceRequest& request) {
    std::vector<const assets::Model*> models;
    std::istringstream keys(request.keys);
    string key;
    while (std::getline(keys,key,',')) {
        auto m=speech::find(key);
        if (m && speech::supportsLanguage(key,request.language) && writing::localWeights(*m) &&
            std::find(models.begin(),models.end(),m)==models.end()) models.push_back(m);
    }
    if (models.empty()) throw runtime_error("Install a compatible speech model in Models first.");
    Track mic;
    mic.open(request.microphoneId,false);
    Clock clock(timestamp());
    mic.start();
    uint64_t last=0;
    for (;;) {
        const auto now=timestamp();
        const auto action=command();
        if (action=='X') return;
        if (!mic.receive(clock,now)) throw runtime_error("The microphone disconnected. Reconnect and try again.");
        auto elapsed=clock.elapsed(now)/10000;
        if (action=='S' || elapsed>=20000) break;
        if (!last || now>=last+1000000) {
            send("Live\t"+to_string(elapsed)+"\t0\t"+to_string(mic.level())+"\tR");
            last=now;
        }
        Sleep(12);
    }
    mic.close();
    const auto pcm=mic.samples.read(0,std::min(mic.samples.size(),size_t(20*rate)));
    if (pcm.size()<rate/3 || !audible(pcm))
        throw runtime_error("No speech detected. Check your microphone and try again.");
    send("Processing\n"+to_string(millis(pcm.size())));
    for (const auto* model:models) {
        if (command()=='X') return;
        const string label=model->key;
        send("Voice\tTesting\t"+label);
        VoiceDecoder decoder(*model,request);
        string text;
        try { text=decoder.transcribe(pcm); }
        catch (const std::exception&) { /* One failed model need not spoil the others. */ }
        decoder.release();
        send("Voice\tResult\t"+label+"\t"+decoder.device+"\t"+
            to_string(decoder.loadMs)+"\t"+to_string(decoder.decodeMs)+"\n"+text);
    }
    send("Complete\n");
}
