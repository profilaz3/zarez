#include "alt.hpp"
#include <initializer_list>
#include <cassert>

int main() {
    constexpr auto both = Gesture::TapOrHold;
    AltKey alt;
    assert(alt.press(true));
    assert(!alt.press(true)); // repeat
    assert(alt.release(both) == Action::Toggle);
    assert(alt.release(both) == Action::None);
    assert(alt.timeout(both, Idle) == Action::None);

    assert(alt.press(true));
    assert(alt.timeout(both, Toggled) == Action::None);
    assert(alt.release(both) == Action::Toggle);

    for (auto g : {both, Gesture::TapOnly, Gesture::HoldOnly}) {
        assert(!alt.press(false)); // already modified, paused, busy or in the menu
        assert(!alt.press(true));
        assert(alt.timeout(g, Idle) == Action::None);
        assert(alt.release(g) == Action::None);

        assert(alt.press(true));
        assert(alt.chord() == Action::None);
        assert(alt.timeout(g, Idle) == Action::None);
        assert(alt.release(g) == Action::None);
    }

    assert(alt.press(true));
    assert(alt.timeout(Gesture::TapOnly, Idle) == Action::None);
    assert(alt.release(Gesture::TapOnly) == Action::Toggle);
    assert(alt.press(true));
    assert(alt.release(Gesture::HoldOnly) == Action::None);

    for (auto g : {both, Gesture::HoldOnly}) {
        assert(alt.press(true));
        assert(alt.timeout(g, Idle) == Action::StartHold);
        assert(!alt.press(true));
        assert(alt.timeout(g, Idle) == Action::None);
        assert(alt.release(g) == Action::ReleaseHold);
        assert(alt.press(true));
        assert(alt.timeout(g, Idle) == Action::StartHold);
        assert(alt.chord() == Action::CancelHold);
        assert(alt.chord() == Action::None);
        assert(alt.release(g) == Action::None);
    }
}
