/* C | Orbitals.exe | SwitchRecomp Win64 | UE5, minor version unverified */
#ifndef SWR_LAN_LINK_H
#define SWR_LAN_LINK_H
#include <stdint.h>
enum { LAN_MAX_DATA = 4096 };
typedef void (*LanReceive)(uint16_t source, uint16_t destination,
                           const uint8_t *payload, int size);
/* Install before lan_open. The callback reads local slot 0 without blocking.
   The renderer may query the peer without the link lock. -1 means unknown,
   0 Nintendo, 1 Xbox, 2 PlayStation. */
void lan_pad_source(int (*layout)(int));
int lan_peer_pad(void);
/* All calls are serialized by native_lan.c. Addresses are network order. */
int lan_open(int host, uint32_t *local, uint32_t *remote);
void lan_close(void);
int lan_poll(LanReceive receive);
int lan_send(uint16_t source, uint16_t destination, const uint8_t *data, int size);
/* Stamp enqueued packets so pre-exit backlog cannot signal fresh traffic. */
uint32_t lan_rx_stamp(void);
void lan_consumed(uint32_t stamp);
/* Vulkan publishes observations without taking the network lock. HID and the
   overlay read 0 (pass), 1 (paired load), or 2 (waiting after card exit). */
void lan_load_card(int change);
int lan_load_gate(void);
/* Real time drives UDP and the escape timer. Guest clocks omit held time. */
uint64_t lan_play_clock(void);
int lan_guest_held(void);
void lan_guest_checkpoint(void);
void lan_begin_movie(unsigned movie);
int lan_world_enabled(void);
/* Render workers publish the first Bink draw, without taking the LAN mutex. */
void lan_story_drawn(void);
uint32_t lan_before_present(void);
void lan_after_present(uint32_t load);
/* Only the matched movie's first visible image may hold the presenter. */
uint32_t lan_scene_probe(void);
int lan_wait_scene(uint32_t load);
void lan_scene_submitted(uint32_t load);
int lan_session_update(int menu, int playing);
#endif
