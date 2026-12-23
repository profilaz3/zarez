#pragma once

// The hook only schedules actions. A physical Alt used in a chord always
// passes through, and a chord that started slowly discards provisional audio.
enum class Gesture { TapOrHold, TapOnly, HoldOnly };
enum class Action { None, Toggle, StartHold, ReleaseHold, CancelHold };
enum Capture { Idle, Toggled, Held };

struct AltKey {
    bool down=false, alone=false, held=false;
    static constexpr unsigned delay=300;

    bool press(bool eligible) {
        if (down) return false; // autorepeat
        down=true;
        held=false;
        alone=eligible;
        return alone;
    }
    Action timeout(Gesture gesture, Capture capture) {
        if (!alone || held || capture!=Idle || gesture==Gesture::TapOnly)
            return Action::None;
        held=true;
        return Action::StartHold;
    }
    Action chord() {
        alone=false;
        bool cancel=held;
        held=false;
        return cancel ? Action::CancelHold : Action::None;
    }
    Action release(Gesture gesture) {
        down=false;
        if (!alone) return Action::None;
        alone=false;
        if (held) {
            held=false;
            return Action::ReleaseHold;
        }
        return gesture==Gesture::HoldOnly ? Action::None : Action::Toggle;
    }
};
