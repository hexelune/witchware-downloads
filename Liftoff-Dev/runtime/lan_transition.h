/* C | Orbitals | SwitchRecomp Windows/Linux x64 | UE5, minor version unverified */
#ifndef SWR_LAN_TRANSITION_H
#define SWR_LAN_TRANSITION_H
#include <stddef.h>
#include <stdint.h>

/* Both sides number their own cards. Matching a pair rather than counting in
   lockstep lets a one-sided card (e.g. startup) precede a real transition. */
enum { TR_IDLE, TR_LOADING, TR_CLEAR, TR_READY, TR_RELEASE, TR_CANCEL };
enum { TR_STALE_MS=4000, TR_LIMIT_MS=45000, TR_WAIT_MS=20000,
       TR_WORLD_LIMIT_MS=180000, TR_WORLD_WAIT_MS=120000 };
typedef struct {
    uint32_t id, match;
    uint8_t phase;
} LanStatus;
typedef struct {
    LanStatus local, peer;
    uint32_t last_match;
    uint64_t started, cleared, last_status, last_seq, next_send;
} LanTransition;

static inline int tr_active(uint8_t phase) {
    return phase>=TR_LOADING && phase<=TR_READY;
}

static inline int tr_valid(LanStatus p) {
    if (p.phase==TR_IDLE) return !p.id && !p.match;
    if (!p.id || p.phase>TR_CANCEL) return 0;
    return p.phase==TR_LOADING || p.phase==TR_CANCEL || p.match;
}

static inline void tr_observe(LanTransition *t, LanStatus p, uint64_t seq, uint64_t now) {
    /* The transport accepts reordered guest traffic. Control snapshots, in
       contrast, must only advance. Sequence numbers restart with the nonce. */
    if (!tr_valid(p) || seq<=t->last_seq) return;
    t->last_seq=seq;
    t->last_status=now;
    t->peer=p;
}

static inline int tr_gate(const LanTransition *t) {
    return t->local.match && tr_active(t->local.phase) ?
        (t->local.phase==TR_LOADING ? 1 : 2) : 0;
}

/* Returns a reason only on cancellation. No packet received from a peer
   can start a local load. A fresh inbound game packet after card exit is a
   traffic check, not proof of an Unreal map or checkpoint identity. */
static inline const char *tr_step(LanTransition *t, int host, uint64_t now,
                                  int edge, int game_rx, int world) {
    const uint64_t load_limit=world ? TR_WORLD_LIMIT_MS : TR_LIMIT_MS;
    const uint64_t wait_limit=world ? TR_WORLD_WAIT_MS : TR_WAIT_MS;
    LanStatus *a=&t->local, b=t->peer;
    if (edge==1) {
        if (a->id==UINT32_MAX) {
            a->phase=TR_CANCEL;
            return "id exhausted";
        }
        *a=(LanStatus){a->id+1,0,TR_LOADING};
        t->started=now;
        t->cleared=0;
    }
    if (!tr_active(a->phase)) return NULL;
    const char *reason=NULL;
    int fresh=t->last_seq && now-t->last_status<TR_STALE_MS;
    if (edge==-2) reason="lost observation";
    else if (now-t->started>=load_limit) reason="load timeout";
    else if (a->phase!=TR_LOADING && now-t->cleared>=wait_limit) reason="wait timeout";
    else if (a->match && !fresh) reason="peer status expired";
    else if (a->match && (b.id!=a->match || b.phase==TR_CANCEL ||
                          (b.match && b.match!=a->id))) reason="peer moved on";
    if (!reason && !a->match && fresh && tr_active(b.phase) &&
        b.id>t->last_match && (!b.match || b.match==a->id)) {
        a->match=t->last_match=b.id;
    }
    if (!reason && edge==-1 && a->phase==TR_LOADING) {
        if (!a->match) reason="unpaired card";
        else {
            a->phase=TR_CLEAR;
            t->cleared=now;
        }
    } else if (!reason && a->phase==TR_CLEAR && game_rx) a->phase=TR_READY;
    if (reason) a->phase=TR_CANCEL;
    else if (a->phase==TR_READY && b.match==a->id &&
             (host ? b.phase==TR_READY : b.phase==TR_RELEASE)) a->phase=TR_RELEASE;
    return reason;
}
#endif
