#pragma once
#include <atomic>
#include <cstdint>
#include <algorithm>
#include <chrono>

namespace ao2::loading
{
  // Main thread -> presentation only. The renderer never touches a UE object.
  // Lower bytes: world type, requested, visible and still missing. A travel
  // counter avoids using guest addresses on the render thread.
  inline std::atomic<uint64_t> sample{};
  inline std::atomic<uint32_t> shown{};

  struct Opening
  {
    uint32_t ticket = 0, stable = 0;
    bool armed = false, cardEligible = false, holdCard = false, movieStarted = false;
    bool menuWasDrawn=false, keepCard=false;
    int64_t first = -1, fadeStart = -1, readyAt = -1, menuCardAt = -1;
    float brightness = 1.f;

    // Run after the whole UE frame, including asynchronous pipeline decisions.
    // 2D movies/loading cards never count toward the time limit. A post-release
    // stream-in (new enemies, a turn of the camera) cannot rearm the transition.
    float update(uint64_t state, uint32_t draws, uint32_t pending, uint32_t depth, int64_t ms)
    {
      const auto generation = uint32_t(state >> 32);
      if (ticket != generation)
      {
        ticket = generation;
        first = fadeStart = readyAt = -1;
        armed = (state & 255) == 2;
        movieStarted = menuWasDrawn = false;
        menuCardAt = -1;
        stable = 0;
      }
      keepCard = holdCard = cardEligible = false;
      // Continue starts the hints card in Shell, then clears and renders
      // 15 empty prepass draws on Checkpoint. New Game usually starts
      // drawing that same card in Checkpoint itself.
      if ((state & 255) == 1) {
        if (draws >= 64 && depth >= 2) menuWasDrawn = true;
        if (menuWasDrawn && draws==5 && depth==1 && !pending) {
          cardEligible=true;
          menuCardAt=ms;
        } else if (menuCardAt>=0 && ms-menuCardAt<500 && !pending) {
          holdCard=draws<=1 && depth<=1;
          keepCard=draws==7 && depth<=2;
          if (!holdCard && !keepCard) menuCardAt=-1;
        }
        return brightness = 1.f;
      }
      if (!armed || (state & 255) != 2) return brightness = 1.f;
      const uint32_t requested = uint32_t(state >> 8) & 255;
      const bool training = (state & (1ull<<31)) != 0;
      // Original intro loading card, before level geometry. A movie draws
      // 2 or 3 quads, one of which also writes depth on the EU build.
      cardEligible = first<0 && !requested && draws==5 && depth<=1 && !pending && !movieStarted;

      const bool scene = draws + pending >= 48 && (depth >= 2 || pending >= 16);
      if (!scene)
      {
        // The game's own movie, its animation and any confirmation stay visible.
        if (pending == 0 && (depth == 0 || (depth <= 1 && draws < 48))) {
          // UE clears once between the last hints card and the 3D load.
          // Keep the captured card alive during that frame, never over a movie.
          holdCard = first < 0 && !requested && !movieStarted && draws <= 1;
          if (first >= 0 && draws >= 2 && draws <= 3) movieStarted=true;
          first = fadeStart = readyAt = -1;
          stable = 0;
          // The slot will draw over this clear if it exists. In the absence
          // of a saved card we still present the game's own cleared frame.
          return brightness = 1.f;
        }
        if (first < 0) {
          holdCard = !requested && !movieStarted && draws==15 && !pending && depth==4;
          keepCard = !requested && !movieStarted && draws==7 && !pending && depth<=2;
          return brightness = 1.f;
        }
      }
      if (first < 0) first = ms;
      holdCard = training && !movieStarted;
      const uint32_t visible = uint32_t(state >> 16) & 255;
      // The first mission draws an unfinished pawn before its briefing.
      // Let the game start the movie naturally. Do not spend the timeout
      // while the requested opening sublevels are still coming in.
      const uint32_t missing = uint32_t(state >> 24) & 127u;
      const bool waiting = training && missing && (ms-first < 9000);
      const bool world = (!requested || (visible && visible*2 >= requested)) && !waiting;
      const bool complete = world && depth >= 2 && draws >= 64 && pending <= draws / 128;
      if (complete && !stable) readyAt=ms;
      stable = complete ? stable + 1 : 0;
      if (waiting) { fadeStart = -1; return brightness = 0.f; }
      if (fadeStart < 0)
      {
        if (stable >= 3 && ms-first >= 190 && (!training || ms-readyAt >= 150)) fadeStart = ms;
        // An unknown camera / nonstandard map must never strand a player.
        if (ms-first >= (training ? 9450 : 1500)) fadeStart = ms;
        if (fadeStart < 0) return brightness = 0.f;
      }
      holdCard = false;
      const float t = std::clamp(float(ms-fadeStart) / 425.f, 0.f, 1.f);
      if (t >= 1.f)
      {
        armed = false;
        shown.store(ticket, std::memory_order_relaxed);
      }
      return brightness = t*t*(3.f-2.f*t);
    }
    float present(uint32_t draws, uint32_t pending, uint32_t depth)
    {
      const auto s = sample.load(std::memory_order_relaxed);
      if (!armed && (s&255)!=1 && uint32_t(s>>32) == ticket) {
        cardEligible=holdCard=keepCard=false;
        return brightness = 1.f;
      }
      const auto now = std::chrono::steady_clock::now().time_since_epoch();
      return update(s, draws, pending, depth, std::chrono::duration_cast<std::chrono::milliseconds>(now).count());
    }
  };
}
