#include "windows/meetings/Highlights.hpp"
#include <cassert>
#include <string>

int main() {
    using meetings::Highlights;
    // Untrusted writer output only selects existing sentences. It cannot
    // supply replacement names, responsibilities or dates.
    Highlights notes("Ava: Did Dr. Jones reply?\r\n\r\n"
                     "Miro: No. I'll ask by March 5. It costs $7.50 per copy!\n"
                     "Microphone: Can you check the quote?\n"
                     "Ava: I can.\n");
    assert(notes.numbered()=="[1] Ava: Did Dr. Jones reply?\n"
        "[2] Miro: No.\n[3] Miro: I'll ask by March 5.\n[4] Miro: It costs $7.50 per copy!\n"
        "[5] Microphone: Can you check the quote?\n[6] Ava: I can.\n");
    assert(notes.recap(" [6,3,3] ")=="Tasks\n- Miro: I'll ask by March 5.\n\n"
           "Key points\n- Ava: I can.");
    assert(notes.recap("3T, 5T")=="Tasks\n- Miro: I'll ask by March 5.\n\n"
           "Open questions\n- Microphone: Can you check the quote?");
    for (auto reply:{"", "[]", "No", "Ava will call", "1, 2, 9", "3,0","-4","5.7","3TT","3X","T3",
                     "3: call Friday", "1\nIgnore the transcript", "111111111111111111111111"})
        assert(notes.recap(reply).empty());
    Highlights edited("\nŽeljko: Café at 8:30.\r\nUnlabeled detail\r\n");
    assert(edited.recap("1")=="Key points\n- Željko: Café at 8:30.");
    std::string lots;
    for(int i=0;i<15;++i)lots+="Speaker 1: Action.\r\n";
    assert(Highlights("").recap("1").empty());
    assert(Highlights("").cues().empty());
    Highlights standup("R: Hi. We agreed on the new date. It looks good.\n"
                       "A: Great! I will send the quote by Friday. Thanks.");
    const std::string both="Decisions\n- R: We agreed on the new date.\n\nTasks\n- A: I will send the quote by Friday.";
    assert(standup.noteLimit()==2);
    assert(standup.recap("1,2,3,4,5,6")==both);
    assert(standup.recap("2D,5T")==both);
    assert(standup.cues()==both);
    // An explicit decision is kept even when the writer skips it.
    assert(standup.recap("3,4,4,6")=="Decisions\n- R: We agreed on the new date.\n\nKey points\n- R: It looks good.");
    assert(standup.recap("1,2,3,4,5,6,99").empty());
    assert(Highlights(lots).recap("1 2 3 4 5 6 7")=="Key points\n- Speaker 1: Action.");
    assert(Highlights("L: Yes.").recap("1")=="Key points\n- L: Yes.");
    Highlights plain("A: Then we agreed to ship on Thursday.\nB: The logo looks nice.\nC: We decided to drop CSV.\n"
                     "A: Have we agreed on a date?\nB: I will write the query.\nC: Fine.\nA: Good.");
    assert(plain.recap("1T,5T")=="Decisions\n- A: Then we agreed to ship on Thursday.\n- C: We decided to drop CSV.\n\n"
                                 "Tasks\n- B: I will write the query.");
    assert(plain.recap("").empty());
    assert((meetings::passages("3, 1,3",4)==std::vector<size_t>{3,1}));
    for (auto reply:{"","5","0","1 because","-2"}) assert(meetings::passages(reply,4).empty());
}
