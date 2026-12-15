#pragma once
#include "rt.h"
#include "orbitals_input.h"

enum { WIN_GAMEPAD_SLOTS = 2 };

/* Local presentation only. The frontend publishes the assigned devices before
   the game starts and on every poll. Safe to read from guest and UI threads.
   Slots are zero based. LAN uses the local slot 0 on both machines. */
typedef enum {
  WIN_PAD_NONE, WIN_PAD_KEYBOARD, WIN_PAD_SCRIPT, WIN_PAD_GENERIC,
  WIN_PAD_XBOX, WIN_PAD_DUALSHOCK, WIN_PAD_DUALSENSE, WIN_PAD_NINTENDO
} WinPadKind;
WinPadKind win_gamepad_kind(int slot);

typedef struct {
  u32 id;
  u16 vendor, product;
  char name[128];
  PadState pad;
  u16 zl, zr;
  u32 sdl_buttons;   /* SDL_GamepadButton bits (SDL only), for buttons the Switch layout lacks (touchpad, paddles) */
  int has_gyro;      /* motion samples available (win_gamepads_motion) */
  WinPadKind kind;   /* physical controller family, or WIN_PAD_NONE */
} WinGamepad;

void win_gamepads_init(void);
void win_gamepads_ini(const char* key,const char* value);
int win_gamepads_rumble_enabled(void);
const char* win_gamepads_backend(void);
void win_gamepads_poll(WinGamepad pads[WIN_GAMEPAD_SLOTS]);
/* Buttons and axes only for the already assigned slots. Same thread as poll. */
void win_gamepads_refresh(WinGamepad pads[WIN_GAMEPAD_SLOTS]);
int win_gamepads_rumble(int player, u16 low, u16 high, u32 duration_ms);
void win_gamepads_inventory(void);
/* motion sensors (SDL): turned on while wanted; the samples a pad slot sent since the last call, oldest first */
void win_gamepads_motion_enable(int on);
int win_gamepads_motion(int slot, PadMotion* out, int max);
