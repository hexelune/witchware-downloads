#pragma once
#include <cstdint>

namespace witchware::prompts {
// 0 = automatic/unknown, 1 = keyboard and mouse, 2 = Xbox, 3 = PlayStation.
// Split-screen regions have a stable owner even if the other player is active.
struct Choice {
  unsigned primary;
  unsigned secondary;
  bool dual;
  constexpr unsigned packed() const { return primary | (secondary << 4); }
};
constexpr Choice Select(unsigned wanted, unsigned last, unsigned pad0, unsigned pad1,
                        bool split, bool hasKeyboard, uint32_t keyboardUser) {
  auto family=[wanted](unsigned device) {
    return wanted==2 || wanted==3 ? wanted : device==3 ? 3u : 2u;
  };
  if(!split) {
    const unsigned style=wanted ? wanted :
        (last==2 || (!last && pad0) ? family(pad0) : 1u);
    return {style, 2u, false};
  }
  const unsigned a=hasKeyboard?1u:family(pad0);
  const unsigned b=family(hasKeyboard && keyboardUser==1?pad0:pad1);
  return {a, b, a!=b};
}
}