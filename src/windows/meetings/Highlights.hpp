#pragma once
#include <algorithm>
#include <cctype>
#include <cstring>
#include <string>
#include <utility>
#include <vector>

namespace meetings {
// The writer only ranks sentences. Displaying its free-form text could
// convert a question into a commitment or put it under the wrong name.
class Highlights {
    std::vector<std::string> rows;
    // The notes are a short selection, even when a writer echoes every
    // ID it saw. English cues only break ties among its own selections.
    struct Cues {
        bool decision,date,commitment,request;
        int score() const { return decision*9+date*4+commitment*6+request*2; }
    };
    // Lower-case words without the speaker name, padded for whole-word search.
    static std::string lower(std::string text) {
        const auto colon=text.find(": ");
        if (colon!=text.npos) text.erase(0,colon+2);
        for(char& c:text)c=char(std::tolower(static_cast<unsigned char>(c)));
        return " "+text+" ";
    }
    static Cues cuesOf(const std::string& row) {
        const auto text=lower(row);
        auto mentions=[&](std::initializer_list<const char*> choices) {
            return std::any_of(choices.begin(),choices.end(),[&](auto word){return text.find(word)!=text.npos;});
        };
        return {mentions({" decided "," decision "," agreed "," approved "," confirmed "," rejected "," postponed "," cancelled "}),
            mentions({" deadline"," due "," by "," today"," tomorrow"," monday"," tuesday"," wednesday"," thursday"," friday"," saturday"," sunday"}),
            mentions({" will "," i'll "," we'll "," i’ll "," we’ll "," must "," going to "," i can "," assigned to "}),
            mentions({" please "," can you "," could you "," need to "," who "," when "," how soon ","?"})};
    }
    static int priority(const std::string& text) { return cuesOf(text).score(); }
    // Small writers sometimes skip these or file them under tasks. The words
    // leave no doubt, so they count whatever the writer answers.
    static bool settled(const std::string& row) {
        if (row.empty() || row.back()=='?') return false;
        const auto text=lower(row);
        for (auto words:{" we decided "," we agreed "," we've decided "," we've agreed "," we’ve decided "," we’ve agreed ",
                         " we have decided "," we have agreed "," the decision is "})
            if (text.find(words)!=text.npos) return true;
        return false;
    }
    enum class Group { None,Decision,Task,Question,Point };
    static Group classify(const std::string& row) {
        const auto cues=cuesOf(row);
        return row.back()=='?'?Group::Question:cues.decision?Group::Decision:
            cues.commitment||cues.request?Group::Task:Group::Point;
    }
    bool parse(const std::string& answer,std::vector<size_t>& order,std::vector<Group>& groups) const {
        for(size_t i=0;i<answer.size();) {
            if(!std::isdigit(static_cast<unsigned char>(answer[i]))) {
                if(!std::strchr(" \n\t\r,[]",answer[i]))return false;
                ++i;
                continue;
            }
            size_t id=0;
            while(i<answer.size() && std::isdigit(static_cast<unsigned char>(answer[i])) && id<=rows.size())
                id=id*10+size_t(answer[i++]-'0');
            if(!id || id>rows.size())return false;
            auto group=Group::None;
            if(i<answer.size() && std::isalpha(static_cast<unsigned char>(answer[i]))) {
                group=answer[i]=='D'?Group::Decision:answer[i]=='T'?Group::Task:answer[i]=='Q'?Group::Question:Group::None;
                if(group==Group::None)return false;
                if(++i<answer.size() && !std::strchr(" \n\t\r,]",answer[i]))return false;
            }
            if(std::find(order.begin(),order.end(),id-1)!=order.end())continue;
            order.push_back(id-1);
            groups[id-1]=group;
        }
        return true;
    }
    std::string compose(std::vector<size_t> order,std::vector<Group> groups) const {
        for(size_t i=0;i<rows.size();++i) {
            if(!settled(rows[i]))continue;
            groups[i]=Group::Decision;
            if(!order.empty() && std::find(order.begin(),order.end(),i)==order.end())order.push_back(i);
        }
        if(order.size()>noteLimit())
            std::stable_sort(order.begin(),order.end(),[&](auto a,auto b){return priority(rows[a])>priority(rows[b]);});
        std::vector<size_t> chosen;
        for(auto id:order) {
            if(std::any_of(chosen.begin(),chosen.end(),[&](auto other){return rows[other]==rows[id];}))continue;
            // A sentence that ends in a question mark never becomes a promise.
            if(groups[id]==Group::None || rows[id].back()=='?')groups[id]=classify(rows[id]);
            chosen.push_back(id);
            if(chosen.size()>=noteLimit())break;
        }
        std::sort(chosen.begin(),chosen.end());
        std::string result;
        const std::pair<Group,const char*> titles[]={{Group::Decision,"Decisions"},{Group::Task,"Tasks"},
            {Group::Question,"Open questions"},{Group::Point,"Key points"}};
        for(const auto& title:titles) {
            bool first=true;
            for(auto id:chosen)if(groups[id]==title.first) {
                if(first)result+=(result.empty()?"":"\n\n")+std::string(title.second);
                first=false;
                result+="\n- "+rows[id];
            }
        }
        return result;
    }
    static std::string trim(const std::string& s) {
        auto first=s.find_first_not_of(" \t\r");
        return first==s.npos?"":s.substr(first,s.find_last_not_of(" \t\r")-first+1);
    }
    static bool abbreviation(const std::string& s,size_t pos) {
        auto start=s.rfind(' ',pos);
        start=start==s.npos?0:start+1;
        auto word=s.substr(start,pos-start);
        if((word.size()==1 && std::isalpha(static_cast<unsigned char>(word.front()))) ||
            word.find('.')!=word.npos)return true;
        for(char& c:word)c=char(std::tolower(static_cast<unsigned char>(c)));
        return word=="mr" || word=="mrs" || word=="ms" || word=="dr" ||
               word=="prof" || word=="st" || word=="vs" ||
               (word=="no" && pos+2<s.size() && std::isdigit(static_cast<unsigned char>(s[pos+2])));
    }
    void line(std::string text) {
        if(text.empty())return;
        std::string speaker;
        auto end=text.find(": ");
        if(end!=text.npos && end>0 && end<=128 && text.find_first_of("?!")>end) {
            speaker=text.substr(0,end+2);
            text=text.substr(end+2);
        }
        size_t start=0;
        for(size_t i=0;i<=text.size();++i) {
            if(i<text.size()) {
                if(text[i]!='?' && text[i]!='!' && text[i]!='.')continue;
                if(i+1<text.size() && (text[i+1]!=' ' || (text[i]=='.' && abbreviation(text,i))))continue;
            }
            auto sentence=trim(text.substr(start,i-start+(i<text.size()?1:0)));
            if(!sentence.empty())rows.push_back(speaker+sentence);
            start=i+1;
            if(start>=text.size())break;
        }
    }
public:
    explicit Highlights(const std::string& text) {
        for(size_t at=0;at<text.size();) {
            auto end=text.find('\n',at);
            line(trim(text.substr(at,end-at)));
            if(end==text.npos)break;
            at=end+1;
        }
    }
    std::string numbered() const {
        std::string result;
        for(size_t i=0;i<rows.size();++i)
            result+="["+std::to_string(i+1)+"] "+rows[i]+"\n";
        return result;
    }
    size_t noteLimit() const { return std::min<size_t>(8,(rows.size()+2)/3); }
    // The writer answers with sentence IDs and an optional letter for the
    // group: "2D, 4T, 7Q". Anything else makes the whole answer invalid.
    // Without a writer the English cues choose the sentences.
    std::string recap(const std::string& answer) const {
        std::vector<size_t> order;
        std::vector<Group> groups(rows.size(),Group::None);
        return parse(answer,order,groups)?compose(std::move(order),groups):std::string{};
    }
    std::string cues() const {
        std::vector<size_t> order;
        for(size_t i=0;i<rows.size();++i)if(priority(rows[i])>=6)order.push_back(i);
        return compose(std::move(order),std::vector<Group>(rows.size(),Group::None));
    }
};
// Choose passages by ID only, for questions about past recordings.
inline std::vector<size_t> passages(const std::string& answer,size_t count) {
    std::vector<size_t> result;
    for(size_t i=0;i<answer.size();) {
        if(!std::isdigit(static_cast<unsigned char>(answer[i]))) {
            if(!std::strchr(" \n\t\r,[]",answer[i]))return {};
            ++i;
            continue;
        }
        size_t id=0;
        while(i<answer.size() && std::isdigit(static_cast<unsigned char>(answer[i])) && id<=count)id=id*10+size_t(answer[i++]-'0');
        if(!id || id>count)return {};
        if(std::find(result.begin(),result.end(),id)==result.end())result.push_back(id);
    }
    return result;
}
}
