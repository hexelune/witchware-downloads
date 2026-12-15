/* C | Orbitals | SwitchRecomp 0.4.1 Windows/Linux x64 | UE5 minor unknown */
#ifndef SWR_LAN_WORLD_H
#define SWR_LAN_WORLD_H
#include <stdint.h>
#include <string.h>
#include "lan_transition.h"

/* A parked guest must never have to advance its own clock or read a socket
   to get released. The front end polls the link on real time. Even if the
   front end stalls, the elapsed-time cap expires without a writer. */
#define LAN_PARK_NS (TR_WORLD_WAIT_MS * 1000000ull)
typedef struct {
    uint64_t began, until, removed;
    unsigned revision;
} LanClock;

static inline uint64_t lan_hold_until(uint64_t started_ms, uint64_t now) {
    uint64_t load_end=(started_ms+TR_WORLD_LIMIT_MS)*1000000ull;
    return now+LAN_PARK_NS<load_end ? now+LAN_PARK_NS : load_end;
}

static inline uint64_t lan_elapsed(uint64_t start, uint64_t until, uint64_t now) {
    if (!until || now<=start || until<=start) return 0;
    return (now<until ? now : until)-start;
}

/* Only the serialized link pump publishes state. Readers include the guest
   timer, audio and GPU workers. No host mutex is taken on the clock path. */
static inline uint64_t lan_clock_set(LanClock *c, uint64_t until, uint64_t now) {
    uint64_t prev=__atomic_load_n(&c->until,__ATOMIC_RELAXED);
    if (!!prev==!!until) return 0;
    uint64_t began=__atomic_load_n(&c->began,__ATOMIC_RELAXED);
    uint64_t elapsed=lan_elapsed(began,prev,now);
    __atomic_add_fetch(&c->revision,1,__ATOMIC_SEQ_CST);
    if (elapsed) __atomic_add_fetch(&c->removed,elapsed,__ATOMIC_RELAXED);
    __atomic_store_n(&c->began,until ? now : 0,__ATOMIC_RELAXED);
    __atomic_store_n(&c->until,until,__ATOMIC_RELEASE);
    __atomic_add_fetch(&c->revision,1,__ATOMIC_SEQ_CST);
    return elapsed;
}

static inline uint64_t lan_clock_adjust(const LanClock *c, uint64_t real) {
    for (;;) {
        unsigned v=__atomic_load_n(&c->revision,__ATOMIC_ACQUIRE);
        if (v&1) continue;
        uint64_t start=__atomic_load_n(&c->began,__ATOMIC_RELAXED);
        uint64_t until=__atomic_load_n(&c->until,__ATOMIC_RELAXED);
        uint64_t delta=__atomic_load_n(&c->removed,__ATOMIC_RELAXED)+lan_elapsed(start,until,real);
        __atomic_thread_fence(__ATOMIC_ACQUIRE);
        if (__atomic_load_n(&c->revision,__ATOMIC_RELAXED)==v)
            return real<delta ? 0 : real-delta;
    }
}

/* Match only story movies seen in the extracted 1.0.5 RomFS. Do not gate
   startup logos, menu movies, arbitrary .bk2 assets or any file by size. */
static inline unsigned lan_story_id(const char *name) {
    static const char prefix[]="/Orbitals/Content/Movies/Cutscenes/bk2/BK2_Orbitals_S";
    if (!name || strncmp(name,prefix,sizeof prefix-1)) return 0;
    const char *s=name+sizeof prefix-1;
    if (s[0]<'0' || s[0]>'9' || s[1]<'0' || s[1]>'9' || strcmp(s+2,"_Animatics.bk2")) return 0;
    return (unsigned)(s[0]-'0')*10u+(unsigned)(s[1]-'0');
}
#endif
