#pragma once
#include <string>
#include <vector>
constexpr int rate = 16000;
using Audio = std::vector<short>;
namespace speech {
// Only new stable bytes cross the pipe. The preview is replaced at every
// update and is never typed, sent to writing, or committed to history.
struct Delta { std::string stable,preview; };
}
