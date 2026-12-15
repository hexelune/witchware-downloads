/* C | Orbitals.exe | SwitchRecomp Win64 | UE5, minor version unverified
   LAN v2. Configuration and hex parser adapted from Orbitals_Native_LAN_Experimental.
   LAN address rules adapted from mkw-recomp ov_socket.c, Adrià (MIT, docs/LICENSE-mkw-recomp.txt).
   SwitchRecomp by MZ Labs. See LICENSE.txt and NOTICE.txt. */
#define _GNU_SOURCE
#ifdef _WIN32
#include <winsock2.h>
#include <ws2tcpip.h>
#include <bcrypt.h>
#else
#include <arpa/inet.h>
#include <dlfcn.h>
#include <errno.h>
#include <sys/socket.h>
#endif
#include "rt.h"
#include "lan_link.h"

#include "lan_transition.h"
#include "lan_world.h"
enum { HELLO=1, CONFIRM, DATA, BYE, TRANSITION, SESSION_END, HEADER=36, MAC=32, STATUS_SIZE=12 };
enum { DRAW_GRACE_MS=6000, DRAW_HOLD_MS=8000, MENU_CONFIRM_MS=3500 };
enum { PAD_TAG='P' | ('D'<<8), PEER_TIMEOUT_MS=10000 };
enum { READY_RETRY_MS=40, ACTIVE_STATUS_MS=150, IDLE_STATUS_MS=1000 };
#ifdef _WIN32
typedef SOCKET LanSocket;
#else
typedef int LanSocket;
typedef struct evp_md_st EVP_MD;
static struct {
    void *lib;
    int (*random_bytes)(unsigned char *, int);
    const EVP_MD *(*sha256)(void);
    unsigned char *(*hmac)(const EVP_MD *, const void *, int, const unsigned char *,
                           size_t, unsigned char *, unsigned int *);
} crypto;
#define INVALID_SOCKET (-1)
#endif
typedef struct {
    LanSocket sock;
#ifdef _WIN32
    BCRYPT_ALG_HANDLE alg;
    int winsock_ready;
#endif
    u8 key[16], role;
    u64 local, remote, sent, high, window, last_rx, next_ping;
    u64 pad_seq, pad_rx;
    int ready, sync_enabled, game_tx, game_rx, rx_pending;
    LanTransition transition;
    int world, held;
    u8 movie, peer_movie;
    u32 peer_movie_load;
    int drawn, peer_drawn, played, ending;
    u64 drawn_at, last_game_send, menu_since, next_end;
} LanLink;
static LanLink link_state = {.sock=INVALID_SOCKET};
typedef int (*LanPadSource)(int);
static LanPadSource pad_source;
static int peer_pad=-1;

void lan_pad_source(int (*layout)(int)) {
    __atomic_store_n(&pad_source,layout,__ATOMIC_RELEASE);
}

int lan_peer_pad(void) {
    return __atomic_load_n(&peer_pad,__ATOMIC_ACQUIRE);
}

static void clear_peer_pad(LanLink *l) {
    l->pad_seq=l->pad_rx=0;
    __atomic_store_n(&peer_pad,-1,__ATOMIC_RELEASE);
}

static int card_edge, input_gate;
static LanClock play_clock;
static int world_enabled;
/* Low bits identify the render milestone, high bits the local load. A late
   callback cannot advance a newer load with a stale compare/exchange. */
enum { DRAW_ARMED=1, DRAW_SEEN=2, DRAW_QUEUED=3 };
static u64 story_frame;
/* The low bit is set by the presenter when a *visible* image is ready.
   The link pump owns the lifetime. A delayed GPU completion must not
   satisfy a later load. No network lock on the presentation thread. */
static u64 scene_state;

static void clear_scene(void) {
    __atomic_store_n(&scene_state,0,__ATOMIC_RELEASE);
}

u32 lan_scene_probe(void) {
    u64 state=__atomic_load_n(&scene_state,__ATOMIC_ACQUIRE);
    if ((state&1) || __atomic_load_n(&story_frame,__ATOMIC_ACQUIRE)) return 0;
    return (u32)(state>>1);
}

static int queue_scene(u32 load) {
    u64 armed=(u64)load<<1;
    return load && lan_scene_probe()==load &&
        __atomic_compare_exchange_n(&scene_state,&armed,armed+1,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED);
}

int lan_wait_scene(u32 load) {
    if (!queue_scene(load)) return 0;
    u64 queued=((u64)load<<1)|1, start=plat_ns();
    LOG("LAN: scene %u visible before present\n",load);
    while (__atomic_load_n(&scene_state,__ATOMIC_ACQUIRE)==queued) {
        u64 elapsed=plat_ns()-start;
        if (elapsed>=LAN_PARK_NS || (elapsed>=2000000000ull && !lan_guest_held())) {
            if (__atomic_compare_exchange_n(&scene_state,&queued,0,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED))
                LOG("LAN: scene %u presentation timeout\n",load);
            break;
        }
        plat_sleep_ns(1000000);
    }
    LOG("LAN: scene %u presenter waited %llu ms\n",load,(unsigned long long)((plat_ns()-start)/1000000));
    return 1;
}

void lan_scene_submitted(u32 load) {
    LOG("LAN: scene %u visible present submitted\n",load);
}

static void clear_frame(void) {
    __atomic_store_n(&story_frame,0,__ATOMIC_RELEASE);
}

void lan_story_drawn(void) {
    u64 state=__atomic_load_n(&story_frame,__ATOMIC_ACQUIRE);
    if ((state&3)==DRAW_ARMED)
        __atomic_compare_exchange_n(&story_frame,&state,state+1,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED);
}

u32 lan_before_present(void) {
    u64 state=__atomic_load_n(&story_frame,__ATOMIC_ACQUIRE);
    if ((state&3)!=DRAW_SEEN) return 0;
    u64 queued=state+1;
    if (!__atomic_compare_exchange_n(&story_frame,&state,queued,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED)) return 0;
    u64 start=plat_ns();
    LOG("LAN: playback %u first draw queued\n",(u32)(queued>>2));
    while (__atomic_load_n(&story_frame,__ATOMIC_ACQUIRE)==queued) {
        if (plat_ns()-start>=DRAW_HOLD_MS*1000000ull) {
            LOG("LAN: playback %u presentation timeout\n",(u32)(queued>>2));
            break;
        }
        plat_sleep_ns(1000000);
    }
    return (u32)(queued>>2);
}

void lan_after_present(u32 load) {
    LOG("LAN: playback %u first present submitted\n",load);
}

int lan_world_enabled(void) {
    return __atomic_load_n(&world_enabled,__ATOMIC_ACQUIRE);
}

uint64_t lan_play_clock(void) {
    return lan_clock_adjust(&play_clock,plat_ns());
}

int lan_guest_held(void) {
    uint64_t until=__atomic_load_n(&play_clock.until,__ATOMIC_ACQUIRE);
    return until && plat_ns()<until;
}

void lan_guest_checkpoint(void) {
    while (lan_guest_held()) plat_sleep_ns(2000000);
}

enum { RUN_GAME, WAIT_MOVIE, WAIT_WORLD, WAIT_FRAME };
static const char *hold_name(int reason) {
    return reason==WAIT_MOVIE ? "movie" : reason==WAIT_FRAME ? "frame" : "game";
}

static void set_world_hold(LanLink *l, int reason) {
    if (l->held==reason) return;
    u64 now=plat_ns();
    if (l->held) {
        u64 elapsed=lan_clock_set(&play_clock,0,now);
        LOG("LAN: world %u resume %s after %llu ms\n",l->transition.local.id,
            hold_name(l->held),
            (unsigned long long)(elapsed/1000000));
    }
    l->held=reason;
    if (reason) {
        lan_clock_set(&play_clock,lan_hold_until(l->transition.started,now),now);
        LOG("LAN: world %u holding %s story %u\n",l->transition.local.id,
            hold_name(reason),l->movie);
    }
}

uint32_t lan_rx_stamp(void) {
    LanStatus a=link_state.transition.local;
    return a.phase==TR_CLEAR ? a.id : 0;
}

void lan_consumed(uint32_t stamp) {
    link_state.game_rx=1;
    if (stamp && stamp==lan_rx_stamp()) link_state.rx_pending=1;
}

void lan_load_card(int change) {
    __atomic_store_n(&card_edge,change,__ATOMIC_RELEASE);
}

int lan_load_gate(void) {
    return __atomic_load_n(&input_gate,__ATOMIC_ACQUIRE);
}

static void reset_transition(LanLink *l) {
    set_world_hold(l,RUN_GAME);
    clear_frame();
    clear_scene();
    l->drawn=l->peer_drawn=l->played=0;
    l->drawn_at=l->menu_since=l->last_game_send=0;
    l->movie=l->peer_movie=0;
    l->peer_movie_load=0;
    l->transition=(LanTransition){0};
    l->game_tx=l->game_rx=l->rx_pending=0;
    lan_load_card(0);
    __atomic_store_n(&input_gate,0,__ATOMIC_RELEASE);
}

static void wipe(void *data, size_t size) {
#ifdef _WIN32
    SecureZeroMemory(data,size);
#else
    explicit_bzero(data,size);
#endif
}

static int open_socket(LanLink *l, struct sockaddr_in *from, struct sockaddr_in *to) {
#ifdef _WIN32
    WSADATA ws;
    int status=WSAStartup(MAKEWORD(2,2),&ws);
    if (status) return status;
    l->winsock_ready=1;
    l->sock=socket(AF_INET,SOCK_DGRAM,IPPROTO_UDP);
    int exclusive=1;
    if (l->sock==INVALID_SOCKET ||
        setsockopt(l->sock,SOL_SOCKET,SO_EXCLUSIVEADDRUSE,(const char*)&exclusive,sizeof exclusive))
        return WSAGetLastError();
#else
    l->sock=socket(AF_INET,SOCK_DGRAM|SOCK_NONBLOCK|SOCK_CLOEXEC,IPPROTO_UDP);
    if (l->sock==INVALID_SOCKET) return errno;
#endif
    if (bind(l->sock,(struct sockaddr*)from,sizeof *from) ||
        connect(l->sock,(struct sockaddr*)to,sizeof *to)) {
#ifdef _WIN32
        return WSAGetLastError();
#else
        return errno;
#endif
    }
#ifdef _WIN32
    u_long nonblock=1;
    if (ioctlsocket(l->sock,FIONBIO,&nonblock)) return WSAGetLastError();
#endif
    return 0;
}

static int crypto_init(LanLink *l) {
#ifdef _WIN32
    return !BCryptOpenAlgorithmProvider(&l->alg,BCRYPT_SHA256_ALGORITHM,NULL,BCRYPT_ALG_HANDLE_HMAC_FLAG);
#else
    (void)l;
    /* Load OpenSSL only for LAN. Offline starts don't require libcrypto. */
    crypto.lib=dlopen("libcrypto.so.3",RTLD_NOW|RTLD_LOCAL);
    if (!crypto.lib) return 0;
    crypto.random_bytes=dlsym(crypto.lib,"RAND_bytes");
    crypto.sha256=dlsym(crypto.lib,"EVP_sha256");
    crypto.hmac=dlsym(crypto.lib,"HMAC");
    return crypto.random_bytes && crypto.sha256 && crypto.hmac;
#endif
}

static int hex_digit(int c) {
    if (c >= '0' && c <= '9') return c-'0';
    if (c >= 'A' && c <= 'F') return c-'A'+10;
    if (c >= 'a' && c <= 'f') return c-'a'+10;
    return -1;
}

static int decode_key(const char *s, u8 *key) {
    if (!s || strlen(s)!=32) return 0;
    unsigned nz=0;
    for (int i=0;i<16;i++) {
        int a=hex_digit(s[i*2]), b=hex_digit(s[i*2+1]);
        if (a<0 || b<0) return 0;
        key[i]=(u8)((a<<4)|b);
        nz|=key[i];
    }
    return nz!=0;
}

static int address_class(u32 h) {
    if ((h>>24)==127) return 1;
    if ((h>>24)==10 || (h>>20)==0xac1 || (h>>16)==0xc0a8) return 2;
    if ((h>>22)==(100u<<2|1)) return 3;
    if ((h>>24)==26) return 4;
    return 0;
}

static int fresh_nonce(LanLink *l) {
#ifdef _WIN32
    return BCryptGenRandom(NULL,(PUCHAR)&l->local,8,BCRYPT_USE_SYSTEM_PREFERRED_RNG)==0 && l->local;
#else
    return crypto.random_bytes((u8*)&l->local,sizeof l->local)==1 && l->local;
#endif
}

int lan_open(int host, u32 *local, u32 *remote) {
    LanLink *l=&link_state;
    const char *ip=getenv("SWR_LAN_BIND"), *peer=getenv("SWR_LAN_PEER"), *p=getenv("SWR_LAN_PORT");
    if (l->sock!=INVALID_SOCKET) return 0;
    char *end;
    unsigned long port=p ? strtoul(p,&end,10) : 47015;
    struct sockaddr_in from={.sin_family=AF_INET}, to={.sin_family=AF_INET};
    int cls;
    if ((p && *end) || port<1024 || port>65535 || !ip || !peer ||
        inet_pton(AF_INET,ip,&from.sin_addr)!=1 || inet_pton(AF_INET,peer,&to.sin_addr)!=1 ||
        from.sin_addr.s_addr==to.sin_addr.s_addr ||
        !(cls=address_class(ntohl(from.sin_addr.s_addr))) ||
        cls!=address_class(ntohl(to.sin_addr.s_addr)) || !decode_key(getenv("SWR_LAN_KEY"),l->key)) {
        WARN("LAN: invalid bind/peer pair, port or session key\n");
        wipe(l->key,sizeof l->key);
        return 0;
    }
    l->role=host?1:2;
    const char *sync=getenv("SWR_LAN_SYNC");
    l->sync_enabled=sync && !strcmp(sync,"1");
    const char *world=getenv("SWR_LAN_WAIT_WORLD");
    l->world=l->sync_enabled && world && !strcmp(world,"1");
    reset_transition(l);
    from.sin_port=to.sin_port=htons((u16)port);
    int error=open_socket(l,&from,&to);
    if (error) {
        WARN("LAN: UDP setup failed (socket error %d)\n",error);
        lan_close();
        return 0;
    }
    if (!crypto_init(l) || !fresh_nonce(l)) {
#ifdef _WIN32
        WARN("LAN: BCrypt initialization failed\n");
#else
        WARN("LAN: OpenSSL 3 initialization failed (libcrypto.so.3 required)\n");
#endif
        lan_close();
        return 0;
    }
    __atomic_store_n(&world_enabled,l->world,__ATOMIC_RELEASE);
    if (l->world) LOG("LAN: cooperative world wait enabled\n");
    *local=from.sin_addr.s_addr;
    *remote=to.sin_addr.s_addr;
    LOG("LAN: v2 %s on UDP %lu, waiting for authenticated peer\n",host?"host":"join",port);
    return 1;
}

/* Fixed little-endian fields for the x86-64 pair, independent of compiler padding.
   The authenticated header carries both session nonces and virtual UDP ports. */
static int sign_message(LanLink *l, u8 *bytes, int n, u8 *out) {
#ifdef _WIN32
    BCRYPT_HASH_HANDLE hash;
    if (BCryptCreateHash(l->alg,&hash,NULL,0,l->key,sizeof l->key,0)) return 0;
    int ok=!BCryptHashData(hash,bytes,n,0) && !BCryptFinishHash(hash,out,MAC,0);
    BCryptDestroyHash(hash);
    return ok;
#else
    unsigned int length=0;
    return crypto.hmac(crypto.sha256(),l->key,sizeof l->key,bytes,n,out,&length) &&
           length==MAC;
#endif
}

static int transmit(int type, u16 src, u16 dst, const u8 *data, int n) {
    LanLink *l=&link_state;
    u8 b[HEADER+LAN_MAX_DATA+MAC]={'O','R','B',2,(u8)type,l->role};
    u16 size=(u16)n;
    if (!l->local || n<0 || n>LAN_MAX_DATA || ++l->sent==0) return 0;
    /* v2 ignores port fields on empty CONFIRMs. Authenticate only a layout
       number there, leaving legacy 0/0 intact when no source is installed. */
    if (type==CONFIRM) {
        LanPadSource source=__atomic_load_n(&pad_source,__ATOMIC_ACQUIRE);
        int layout=source ? source(0) : -1;
        if ((unsigned)layout<=2) {
            src=PAD_TAG;
            dst=(u16)(layout+1);
        }
    }
    memcpy(b+6,&size,2);
    memcpy(b+8,&l->local,8);
    if (type!=HELLO) memcpy(b+16,&l->remote,8);
    memcpy(b+24,&l->sent,8);
    memcpy(b+32,&src,2);
    memcpy(b+34,&dst,2);
    if (n) memcpy(b+HEADER,data,n);
    if (!sign_message(l,b,HEADER+n,b+HEADER+n)) return 0;
    return send(l->sock,(const char*)b,HEADER+n+MAC,0)==HEADER+n+MAC;
}

int lan_send(u16 src, u16 dst, const u8 *data, int n) {
    if (!link_state.ready || !src || !dst || !transmit(DATA,src,dst,data,n)) return 0;
    link_state.game_tx=1;
    if (src==7777 && link_state.world) link_state.last_game_send=plat_ns()/1000000;
    return 1;
}

/* Optional v2 extension. Old builds ignore type 5. Keep the regular CONFIRM
   heartbeat, and never inject control messages into a guest socket. */
static void transition_tick(LanLink *l, u64 now) {
    LanTransition *t=&l->transition;
    int edge=__atomic_exchange_n(&card_edge,0,__ATOMIC_ACQ_REL);
    if (!l->game_tx || !l->game_rx) return;
    LanStatus old=t->local;
    if (edge==1) {
        set_world_hold(l,RUN_GAME);
        l->movie=l->drawn=0;
        l->drawn_at=0;
        clear_frame();
        clear_scene();
    }
    if (l->world && l->movie && !l->drawn && tr_gate(t) &&
        __atomic_load_n(&story_frame,__ATOMIC_ACQUIRE)==(((u64)old.id<<2)|DRAW_QUEUED)) {
        l->drawn=1;
        l->drawn_at=now;
        /* Bink can draw underneath the loading screen. Exchange this marker
           independently, then let the renderer reach the real card exit. */
        t->next_send=0;
    }
    // A pre-present wait cannot rely on a future card readback to
    // advance the transition. Consume the matching visible signal here.
    int visible=l->world && l->movie && l->drawn &&
        __atomic_load_n(&scene_state,__ATOMIC_ACQUIRE)==(((u64)old.id<<1)|1);
    if (visible && !edge && old.phase==TR_LOADING) edge=-1;
    const char *reason=tr_step(t,l->role==1,now,edge,l->world ? 0 : l->rx_pending,l->world);
    if (l->world) {
        /* A black fade can outlast the card. Keep decoding until there is
           a scene, with a bounded fallback for skipped or unsupported video. */
        int pending=l->movie && !visible;
        if (t->local.phase==TR_CLEAR && (!pending || now-t->cleared>=DRAW_GRACE_MS)) {
            if (pending) {
                if (!l->drawn) LOG("LAN: playback %u draw unavailable\n",t->local.id);
                LOG("LAN: scene %u using card fallback\n",t->local.id);
                clear_scene();
                clear_frame();
            }
            reason=tr_step(t,l->role==1,now,0,1,l->world);
        }
        int paired=tr_gate(t)!=0;
        int same=t->peer.id==t->local.match && t->peer.match==t->local.id;
        unsigned other=same && l->peer_movie_load==t->peer.id ? l->peer_movie : 0;
        if (!reason && paired && l->held && !lan_guest_held()) reason="world timeout";
        if (paired && l->movie && other && other!=l->movie) reason="story mismatch";
        int frame_pending=l->drawn && __atomic_load_n(&story_frame,__ATOMIC_ACQUIRE)!=0;
        if (frame_pending && ((other==l->movie && l->peer_drawn) ||
                              (same && (t->peer.phase==TR_READY || t->peer.phase==TR_RELEASE)))) {
            clear_frame();
            frame_pending=0;
        }
        if (paired && frame_pending && now-l->drawn_at>=DRAW_HOLD_MS) reason="frame timeout";
        if (reason) t->local.phase=TR_CANCEL;
        int hold=RUN_GAME;
        if (tr_gate(t) && frame_pending) hold=WAIT_FRAME;
        else if (t->local.phase==TR_READY) hold=WAIT_WORLD;
        else if (tr_gate(t)==1 && l->movie && !other &&
                 !(same && t->peer.phase>=TR_CLEAR)) hold=WAIT_MOVIE;
        set_world_hold(l,hold);
        if (old.phase!=t->local.phase && !tr_active(t->local.phase)) {
            clear_frame();
            clear_scene();
        }
    }
    l->rx_pending=0;
    LanStatus a=t->local;
    if (old.id!=a.id || old.match!=a.match || old.phase!=a.phase) {
        static const char *names[]={"idle","loading","cleared","traffic","release","cancel"};
        const char *phase=l->world && a.phase==TR_READY ? "ready" : names[a.phase];
        LOG("LAN: load %u peer %u %s elapsed %llu ms wait %llu ms%s%s\n",a.id,a.match,phase,
            (unsigned long long)(now-t->started),(unsigned long long)(t->cleared ? now-t->cleared : 0),
            reason ? " - " : "",reason ? reason : "");
        __atomic_store_n(&input_gate,tr_gate(t),__ATOMIC_RELEASE);
        t->next_send=0;
    }
    if (now>=t->next_send) {
        u8 body[STATUS_SIZE]={l->world ? 4 : 1,a.phase,l->movie,(u8)l->drawn};
        memcpy(body+4,&a.id,4);
        memcpy(body+8,&a.match,4);
        transmit(TRANSITION,0,0,body,sizeof body);
        /* Repeat complete snapshots, including a lost release, without
           imposing delivery or ordering rules on the game's UDP stream. */
        /* A lost READY or host RELEASE leaves the other side parked. Bring
           just the first repeat forward while the handshake is unfinished.
           Subsequent snapshots keep the normal cadence, even on a long wait. */
        int first_retry=old.phase!=a.phase && (a.phase==TR_READY ||
            (a.phase==TR_RELEASE && l->role==1 && t->peer.phase==TR_READY));
        int active=tr_active(a.phase) || tr_active(t->peer.phase);
        t->next_send=now+(first_retry ? READY_RETRY_MS : active ? ACTIVE_STATUS_MS : IDLE_STATUS_MS);
    }
}

/* Called under the LAN lock, outside the RomFS lock. The reader waits
   only after returning to the caller and releasing the LAN lock. */
void lan_begin_movie(unsigned movie) {
    LanLink *l=&link_state;
    if (!l->world || !l->ready || !movie || movie>99 || l->movie ||
        tr_gate(&l->transition)!=1) return;
    l->movie=(u8)movie;
    __atomic_store_n(&story_frame,((u64)l->transition.local.id<<2)|DRAW_ARMED,__ATOMIC_RELEASE);
    __atomic_store_n(&scene_state,(u64)l->transition.local.id<<1,__ATOMIC_RELEASE);
    LOG("LAN: playback %u story %u requested\n",l->transition.local.id,movie);
    l->transition.next_send=0;
    transition_tick(l,plat_ns()/1000000);
}

static void disconnect_peer(LanLink *l) {
    clear_peer_pad(l);
    reset_transition(l);
    LOG("LAN: peer disconnected, resetting session\n");
    l->ready=0;
    l->remote=l->sent=l->high=l->window=l->last_rx=l->next_ping=0;
    if (!fresh_nonce(l)) {
        WARN("LAN: cannot refresh nonce, stopping transport\n");
        lan_close();
    }
}

static int new_sequence(LanLink *l, u64 seq) {
    if (!seq) return 0;
    if (seq>l->high) {
        u64 gap=seq-l->high;
        l->window=gap>=64?1:(l->window<<gap)|1;
        l->high=seq;
        return 1;
    }
    u64 back=l->high-seq;
    if (back>=64 || ((l->window>>back)&1)) return 0;
    l->window|=1ull<<back;
    return 1;
}

static void accept_packet(LanLink *l, u8 *b, int len, u64 now, LanReceive receive) {
    u8 tag[MAC];
    u16 n,src,dst;
    u64 sender,echo,seq;
    if (len<HEADER+MAC || len>HEADER+MAC+LAN_MAX_DATA || memcmp(b,"ORB\2",4) ||
        b[5]!=3-l->role || b[4]<HELLO || b[4]>SESSION_END) return;
    memcpy(&n,b+6,2);
    if (len!=HEADER+n+MAC || (b[4]==TRANSITION ? (!l->sync_enabled || n!=STATUS_SIZE) : (b[4]!=DATA && n)) ||
        !sign_message(l,b,HEADER+n,tag)) return;
    volatile unsigned diff=0;
    for (int i=0;i<MAC;i++) diff|=tag[i]^b[HEADER+n+i];
    if (diff) return;
    memcpy(&sender,b+8,8);
    memcpy(&echo,b+16,8);
    memcpy(&seq,b+24,8);
    memcpy(&src,b+32,2);
    memcpy(&dst,b+34,2);
    if (!sender || sender==l->local || (l->ready && sender!=l->remote)) return;
    if (b[4]==HELLO) {
        if (!echo) {
            l->remote=sender;
            transmit(CONFIRM,0,0,NULL,0);
        }
        return; /* A replayed hello cannot prolong a connection. */
    }
    if (b[4]==TRANSITION) {
        const u8 *body=b+HEADER;
        if (!l->ready || echo!=l->local || src || dst || body[3]>1 ||
            (body[3] && (!l->world || !body[2]))) return;
        /* Never park against a controls-only peer or a different extension. */
        if (body[0]!=(l->world ? 4 : 1) || body[2]>(l->world ? 99 : 0)) return;
        LanStatus p={.phase=body[1]};
        memcpy(&p.id,body+4,4);
        memcpy(&p.match,body+8,4);
        if (!tr_valid(p) || (body[2] && !p.match) || !new_sequence(l,seq)) return;
        if (seq<=l->transition.last_seq) return;
        l->peer_movie=body[2];
        l->peer_drawn=body[3];
        l->peer_movie_load=p.id;
        if (!l->transition.last_seq) LOG("LAN: peer supports loading coordination\n");
        tr_observe(&l->transition,p,seq,now);
        return; /* Loading status alone cannot keep an expired connection alive. */
    }
    if (echo!=l->local || (!l->ready && b[4]!=CONFIRM) || !new_sequence(l,seq)) return;
    if (!l->ready) {
        l->remote=sender;
        l->ready=1;
        l->ending=0; /* a stale end from a previous session must not end this one */
        l->next_end=0;
        transmit(CONFIRM,0,0,NULL,0);
        LOG("LAN: peer authenticated (gameplay connection pending)\n");
    }
    l->last_rx=now;
    /* The replay window permits reordered datagrams. Only a newer, fully
       authenticated CONFIRM can replace the last layout in this session. */
    if (b[4]==CONFIRM && seq>l->pad_seq) {
        l->pad_seq=seq;
        l->pad_rx=now;
        int layout=src==PAD_TAG && dst>=1 && dst<=3 ? (int)dst-1 : -1;
        __atomic_store_n(&peer_pad,layout,__ATOMIC_RELEASE);
    }
    if ((b[4]==SESSION_END || b[4]==BYE) && l->world && l->role==2 && !src && !dst &&
        l->game_tx && l->game_rx && !l->ending) {
        l->ending=1;
        LOG("LAN: session ended by host %s\n",b[4]==BYE ? "exit" : "menu");
        reset_transition(l);
    }
    if (b[4]==BYE) disconnect_peer(l);
    else if (b[4]==DATA && src && dst) receive(src,dst,b+HEADER,n);
}

/* Called only from the game frontend, under the link lock. A live menu is
   a separate event from BYE. Do not equate a quiet connection with a quit. */
int lan_session_update(int menu, int playing) {
    LanLink *l=&link_state;
    if (!l->world) return 0;
    if (l->role==2) return l->ending;
    if (!l->ready || !l->game_tx || !l->game_rx || (!l->played && !l->transition.local.match)) return 0;
    u64 now=plat_ns()/1000000;
    if (playing && l->transition.local.phase==TR_RELEASE) l->played=1;
    if (!l->ending) {
        if (!l->played || !menu || playing || tr_active(l->transition.local.phase) ||
            !l->last_game_send || now-l->last_game_send<1000 || now-l->last_rx>3000) {
            l->menu_since=0;
            return 0;
        }
        if (!l->menu_since) l->menu_since=now;
        if (now-l->menu_since<MENU_CONFIRM_MS) return 0;
        l->ending=1;
        LOG("LAN: host returned to menu\n");
    }
    if (now>=l->next_end) {
        transmit(SESSION_END,0,0,NULL,0);
        l->next_end=now+250;
    }
    return 0;
}

int lan_poll(LanReceive receive) {
    LanLink *l=&link_state;
    if (l->sock==INVALID_SOCKET) return 0;
    u64 now=plat_ns()/1000000;
    if (l->ready && now-l->last_rx>PEER_TIMEOUT_MS) {
        disconnect_peer(l);
        return 0; /* Flush the SDK queues before accepting a new session. */
    }
    /* DATA can outlive a lost heartbeat. Retain the sequence floor so late
       packets cannot restore an expired layout. */
    if (l->pad_seq && now-l->pad_rx>PEER_TIMEOUT_MS && lan_peer_pad()!=-1)
        __atomic_store_n(&peer_pad,-1,__ATOMIC_RELEASE);
    if (now>=l->next_ping) {
        transmit(l->ready?CONFIRM:HELLO,0,0,NULL,0);
        l->next_ping=now+(l->ready?1000:300);
    }
    for (int i=0;i<64 && l->sock!=INVALID_SOCKET;i++) {
        u8 b[HEADER+LAN_MAX_DATA+MAC];
#ifdef _WIN32
        int n=recv(l->sock,(char*)b,sizeof b,0);
#else
        int n=recv(l->sock,b,sizeof b,MSG_TRUNC);
#endif
        if (n<0) break;
        int was_ready=l->ready;
        accept_packet(l,b,n,now,receive);
        if (was_ready && !l->ready) break;
    }
    if (l->ready && l->sync_enabled) transition_tick(l,now);
    return l->ready;
}

void lan_close(void) {
    LanLink *l=&link_state;
    clear_peer_pad(l);
    __atomic_store_n(&world_enabled,0,__ATOMIC_RELEASE);
    if (l->ready) {
        int repeats=l->world && l->role==1 ? 3 : 1;
        for (int i=0;i<repeats;i++) transmit(BYE,0,0,NULL,0);
    }
    reset_transition(l);
#ifdef _WIN32
    if (l->alg) BCryptCloseAlgorithmProvider(l->alg,0);
    if (l->sock!=INVALID_SOCKET) closesocket(l->sock);
    if (l->winsock_ready) WSACleanup();
#else
    if (l->sock!=INVALID_SOCKET) close(l->sock);
    if (crypto.lib) dlclose(crypto.lib);
    memset(&crypto,0,sizeof crypto);
#endif
    wipe(l,sizeof *l);
    l->sock=INVALID_SOCKET;
}
