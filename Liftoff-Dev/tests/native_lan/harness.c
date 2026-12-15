/* C | Orbitals SDK test process | UE5, minor version unverified
   Compiles the actual link and SDK callbacks with a bounded guest memory fixture. */
#include "lan_link.c"
#include "native_lan.c"
#include "lan_controls.h"
#include "nvn/vk/vk_load_watch.h"
#include <assert.h>
#include <time.h>

#ifdef _WIN32
void pm_init(PMutex *m) { InitializeSRWLock(&m->l); }
void pm_lock(PMutex *m) { AcquireSRWLockExclusive(&m->l); }
void pm_unlock(PMutex *m) { ReleaseSRWLockExclusive(&m->l); }
u64 plat_ns(void) { return GetTickCount64()*1000000; }
void plat_sleep_ns(i64 ns) { Sleep((DWORD)(ns/1000000)); }
#else
void pm_init(PMutex *m) { pthread_mutex_init(&m->l,NULL); }
void pm_lock(PMutex *m) { pthread_mutex_lock(&m->l); }
void pm_unlock(PMutex *m) { pthread_mutex_unlock(&m->l); }
u64 plat_ns(void) {
    struct timespec now;
    clock_gettime(CLOCK_MONOTONIC,&now);
    return (u64)now.tv_sec*1000000000+now.tv_nsec;
}
void plat_sleep_ns(i64 ns) {
    struct timespec wait={ns/1000000000,ns%1000000000};
    while (nanosleep(&wait,&wait) && errno==EINTR) {}
}
#endif

static u8 ram[0x10000];
u8 *g_mem=ram;
static GuestFn entries[256];
GuestFn *g_disp=entries;
u64 g_code_lo=0x1000,g_code_hi=0x1400;
static SwrModInfo sdk={.name="sdk",.base=0x1000,.text_size=0x400};
static SwrModule module={.nmods=1,.mods=&sdk};
const SwrModule *g_mod=&module;
static int missing;

void logf_(int level,const char *fmt,...) {
    (void)level;
    va_list ap;
    va_start(ap,fmt);
    vfprintf(stderr,fmt,ap);
    va_end(ap);
}
int guest_span_readable(u64 a,u64 n,u64 align) {
    return a>=0x100 && a<sizeof ram && n<=sizeof ram-a && !(a%align);
}
int guest_span_writable(u64 a,u64 n,u64 align) { return guest_span_readable(a,n,align); }
u64 kmem_alloc(u64 size,u32 state,u32 perm) {
    static u64 next=0x8000;
    (void)state;
    (void)perm;
    next+=size;
    return next-size;
}
u64 hle_symbol(const char *name) {
    for (size_t i=0;i<BINDINGS;i++) if (!strcmp(name,bindings[i].symbol))
        return missing && i==BINDINGS-1?0x1400:g_code_lo+i*4;
    return 0;
}

static void test_wire(void) {
    u8 b[HEADER+3+MAC]={'O','R','B',2,CONFIRM,2};
    LanLink *l=&link_state;
    u64 peer=l->local^1, seq=1;
    memcpy(b+8,&peer,8);
    memcpy(b+24,&seq,8);
    assert(sign_message(l,b,HEADER,b+HEADER));
    accept_packet(l,b,HEADER+MAC,1,enqueue);
    assert(!l->ready); /* right key, wrong challenge */
    memcpy(b+16,&l->local,8);
    assert(sign_message(l,b,HEADER,b+HEADER));
    accept_packet(l,b,HEADER+MAC,2,enqueue);
    assert(l->ready);
    u16 port=7777;
    memcpy(b+32,&port,2);
    memcpy(b+34,&port,2);
    b[4]=DATA;
    b[6]=3;
    b[24]=4;
    memcpy(b+HEADER,"abc",3);
    assert(sign_message(l,b,HEADER+3,b+HEADER+3));
    b[HEADER]^=1;
    accept_packet(l,b,sizeof b,3,enqueue);
    assert(!by_port(port)->count);
    b[HEADER]^=1;
    accept_packet(l,b,sizeof b-1,4,enqueue);
    assert(!by_port(port)->count);
    accept_packet(l,b,sizeof b,5,enqueue);
    accept_packet(l,b,sizeof b,6,enqueue);
    assert(by_port(port)->count==1);
    b[24]=3;
    assert(sign_message(l,b,HEADER+3,b+HEADER+3));
    accept_packet(l,b,sizeof b,7,enqueue);
    assert(by_port(port)->count==2); /* out of order but not a duplicate */
    assert(new_sequence(l,100) && !new_sequence(l,35));
    l->last_rx=plat_ns()/1000000;
    connected=1;
}

static void test_sdk(void) {
    assert(native_lan_install() && active);
    int wake=check_call(NEW_EVENT,0,4,0,0,0,0);
    assert(wake>=FIRST_FD);
    assert(check_call(READ_EVENT,wake,256,0,0,0,0)==-1 && last_error==11);
    assert(!check_call(WRITE_EVENT,wake,5,0,0,0,0));
    gw64(512,1ull<<wake);
    assert(check_call(SELECT_FDS,wake+1,512,0,0,1024,0)==1 && gr64(512)==(1ull<<wake));
    assert(!check_call(READ_EVENT,wake,256,0,0,0,0) && gr64(256)==5);
    assert(!check_call(CLOSE_SOCKET,wake,0,0,0,0,0));
    wake=check_call(NEW_EVENT,2,5,0,0,0,0);
    assert(check_call(READ_FD,wake,256,8,0,0,0)==8 && gr64(256)==1);
    assert(check_call(WRITE_FD,wake,256,8,0,0,0)==8 && sockets[wake].counter==2);
    assert(!check_call(CLOSE_SOCKET,wake,0,0,0,0,0));
    assert(check_call(ADDRESS,256,0,0,0,0,0)==0 && gr32(256)==local_ip);
    assert(check_call(OPEN_SOCKET,2,1,6,0,0,0)==-1);
    int fd=check_call(OPEN_SOCKET,2,2,17,0,0,0);
    assert(fd>=FIRST_FD);
    write_address(512,16,local_ip,7777);
    assert(!check_call(BIND_SOCKET,fd,512,16,0,0,0));
    assert(check_call(BIND_SOCKET,fd,512,16,0,0,0)==-1);
    assert(check_call(CONTROL,fd,3,0,0,0,0)==0x800);
    assert(!check_call(CONTROL,fd,4,0x800,0,0,0));
    assert(check_call(RECEIVE,fd,768,1,0,0,0)==-1);
    assert(check_call(ERROR_CODE,0,0,0,0,0,0)==11);
    write_address(512,16,htonl(0x08080808),7777);
    assert(check_call(SEND_TO,fd,768,3,0,512,16)==-1 && last_error==101);
    write_address(512,16,peer_ip,7777);
    assert(check_call(SEND_TO,fd,768,LAN_MAX_DATA+1,0,512,16)==-1 && last_error==90);
    assert(check_call(SEND_TO,fd,0xffff,4,0,512,16)==-1 && last_error==14);
    strcpy((char*)GP(768),"127.0.0.2");
    strcpy((char*)GP(800),"7777");
    assert(!check_call(LOOKUP,768,800,0,832,0,0));
    u64 info=gr64(832);
    assert(gr32(info+4)==2 && gr32(info+8)==2 && gr32(info+12)==17 &&
           gr32(info+16)==16 && gr32(gr64(info+32)+4)==peer_ip && !gr64(info+40));
    assert(!check_call(FREE_INFO,info,0,0,0,0,0) && !resolver_slots);
    strcpy((char*)GP(768),"example.com");
    assert(check_call(LOOKUP,768,800,0,832,0,0)==8 && !gr64(832));
    test_wire();
    assert(!check_call(IO_CONTROL,fd,0x4004667f,768,8,0,0) && gr32(768)==3);
    gw64(768,1ull<<fd);
    assert(check_call(SELECT_FDS,fd+1,768,0,0,1024,0)==1 && gr64(768)==(1ull<<fd));
    gw32(768,fd);
    gw32(772,1);
    assert(check_call(POLL_FDS,768,1,0,0,0,0)==1 && gr32(772)==0x10001);
    assert(check_call(RECEIVE,fd,0xffff,3,0,0,0)==-1 && last_error==14);
    gw32(832,16);
    assert(check_call(RECEIVE_FROM,fd,768,32,2,800,832)==3 && !memcmp(GP(768),"abc",3));
    assert(gr32(804)==peer_ip && gr32(832)==16 && sockets[fd].count==2);
    assert(check_call(RECEIVE,fd,768,2,0,0,0)==2 && sockets[fd].count==1);
    u8 msg=1;
    enqueue(1,9012,&msg,1);
    sockets[fd].destination=7777;
    enqueue(7776,7777,&msg,1);
    for (int i=0;i<QUEUE;i++) enqueue(7777,7777,&msg,1);
    assert(no_endpoint==1 && wrong_port==1 && queue_full==1 && queue_peak==QUEUE);
    link_state.last_rx=plat_ns()/1000000-11000;
    native_lan_tick();
    assert(!sockets[fd].count && !connected && discarded==QUEUE);
    assert(!check_call(CLOSE_SOCKET,fd,0,0,0,0,0));
    assert(check_call(CLOSE_SOCKET,fd,0,0,0,0,0)==-1);
    native_lan_stop();
}

static void test_transition(void) {
    LanTransition a={0}, b={0};
    tr_step(&a,1,100,1,0,0);
    assert(!tr_gate(&a));
    assert(tr_step(&a,1,400,-1,0,0) && a.local.phase==TR_CANCEL);
    assert(!tr_valid((LanStatus){1,0,TR_READY}));
    assert(!tr_valid((LanStatus){0,1,TR_IDLE}));
    assert(!tr_valid((LanStatus){2,1,99}));
    /* Skipped card leaves different counters. Join clears first this time. */
    tr_step(&a,1,500,1,0,0);
    tr_step(&b,0,550,1,0,0);
    tr_observe(&a,b.local,1,600);
    tr_observe(&b,a.local,1,600);
    tr_step(&a,1,600,0,0,0);
    tr_step(&b,0,600,0,0,0);
    assert(tr_gate(&a)==1 && tr_gate(&b)==1 && a.local.match==1 && b.local.match==2);
    tr_step(&b,0,650,-1,1,0);
    assert(tr_gate(&b)==2 && b.local.phase==TR_CLEAR);
    tr_step(&b,0,660,0,1,0);
    tr_observe(&a,b.local,3,670);
    tr_observe(&a,(LanStatus){1,2,TR_LOADING},2,680);
    tr_step(&a,1,700,-1,0,0);
    assert(tr_gate(&a)==2 && a.peer.phase==TR_READY);
    LanTransition saved=a;
    tr_step(&a,1,710,0,1,0);
    assert(a.local.phase==TR_RELEASE && !tr_gate(&a));
    /* Drop the first release. Wait for the next complete snapshot. */
    tr_step(&b,0,790,0,1,0);
    assert(tr_gate(&b)==2);
    tr_observe(&b,a.local,4,880);
    tr_step(&b,0,880,0,0,0);
    assert(b.local.phase==TR_RELEASE && !tr_gate(&b));
    tr_step(&a,1,900,1,0,0);
    assert(!tr_gate(&a)); /* stale ready from last load */
    a=saved;
    assert(tr_step(&a,1,5000,0,0,0) && !tr_gate(&a));
    a=saved;
    tr_observe(&a,(LanStatus){1,2,TR_LOADING},5,21000);
    assert(tr_step(&a,1,21000,0,1,0) && !tr_gate(&a));
    a=saved;
    tr_observe(&a,(LanStatus){1,2,TR_CANCEL},5,750);
    assert(tr_step(&a,1,750,0,0,0) && !tr_gate(&a));
    a=saved;
    assert(tr_step(&a,1,770,-2,0,0) && !tr_gate(&a));
    a=saved;
    tr_observe(&a,(LanStatus){2,0,TR_LOADING},5,820);
    assert(tr_step(&a,1,820,0,1,0) && !tr_gate(&a));
    /* Interruptions cannot generate a false end or strand a peer. */
    LoadWatch w={0};
    assert(!load_update(&w,100,1,1,0));
    assert(load_update(&w,125000100,2,1,0)==1);
    assert(!load_update(&w,9250000100ull,3,0,0) && w.active);
    assert(load_update(&w,9400000100ull,4,0,0)==-1);
    assert(!load_update(&w,9550000100ull,5,1,0));
    assert(load_update(&w,9700000100ull,6,1,0)==1);
    assert(load_update(&w,25700000100ull,7,0,0)==-2 && !w.active);
    /* Equivalent packed 10-bit rows, with two alpha bits. */
    u32 rgb[LOAD_ROWS][320]={0};
    assert(!load_visible((u8 *)rgb,320,LOAD_RGB10));
    for (int y=5;y<10;y++)
        for (int x=90;x<220;x++) rgb[y][x]=0xc0000000u|(160u<<22)|(160u<<12)|(160u<<2);
    assert(load_visible((u8 *)rgb,320,LOAD_RGB10));
    assert(!load_scene_visible((u8 *)rgb,320,LOAD_RGB10)); /* animation only */
    for (int x=0;x<320;x++) rgb[0][x]=0xc0000000u|(32u<<22);
    assert(!load_scene_visible((u8 *)rgb,320,LOAD_RGB10)); /* one row */
    for (int x=0;x<320;x++) rgb[1][x]=0xc0000000u|(32u<<12);
    assert(load_scene_visible((u8 *)rgb,320,LOAD_RGB10));
    memset(rgb,0,sizeof rgb);
    assert(!load_scene_visible((u8 *)rgb,320,LOAD_BGRA8));
    for (int y=0;y<2;y++) for (int x=0;x<320;x++) rgb[y][x]=0xff121212;
    assert(load_scene_visible((u8 *)rgb,320,LOAD_BGRA8));
    assert(load_scene_visible((u8 *)rgb,320,LOAD_RGBA8));
    assert(!load_scene_visible((u8 *)rgb,LOAD_WIDTH+1,LOAD_RGBA8));
    u64 held=0;
    PadState raw={.buttons=1027,.touch=1,.lx=31000,.ry=-20000};
    PadState copy=lan_filter_pad(raw,1,&held);
    assert(copy.buttons==1024 && !copy.touch && !copy.lx && !copy.ry);
    assert(lan_filter_pad(raw,0,&held).buttons==1024);
    assert(!lan_filter_pad((PadState){0},0,&held).buttons);
    assert(lan_filter_pad(raw,0,&held).buttons==1027);
}

static void test_scene_samples(void) {
    u32 pixels[LOAD_ROWS][320]={0};
    LoadWatch s={0};
    const u64 ms=1000000;
    for (int y=5;y<10;y++)
        for (int x=90;x<220;x++) pixels[y][x]=0xffa0a0a0;
    assert(!load_sample(&s,100*ms,1,(u8 *)pixels,320,LOAD_RGBA8,1));
    assert(load_sample(&s,230*ms,9,(u8 *)pixels,320,LOAD_RGBA8,1)==1);
    /* A two-second blank gap, then a brief flash, then the mascot again. */
    memset(pixels,0,sizeof pixels);
    for (int i=0;i<=107;i++)
        assert(!load_sample(&s,(250+i*20)*ms,10+i,(u8 *)pixels,320,LOAD_RGBA8,1) && s.active);
    for (int y=0;y<2;y++) for (int x=0;x<320;x++) pixels[y][x]=0xff403020;
    assert(!load_sample(&s,2410*ms,118,(u8 *)pixels,320,LOAD_RGBA8,1));
    assert(!load_sample(&s,2480*ms,122,(u8 *)pixels,320,LOAD_RGBA8,1));
    memset(pixels,0,sizeof pixels);
    for (int y=5;y<10;y++)
        for (int x=90;x<220;x++) pixels[y][x]=0xffa0a0a0;
    assert(!load_sample(&s,2510*ms,124,(u8 *)pixels,320,LOAD_RGBA8,1) && s.active);
    for (int y=0;y<2;y++) for (int x=0;x<320;x++) pixels[y][x]=0xff403020;
    assert(!load_sample(&s,2540*ms,126,(u8 *)pixels,320,LOAD_RGBA8,1));
    assert(load_sample(&s,2810*ms,142,(u8 *)pixels,320,LOAD_RGBA8,1)==-1);
}

static void test_transition_wire(void) {
    assert(native_lan_install() && active);
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    u8 b[HEADER+STATUS_SIZE+MAC]={'O','R','B',2,TRANSITION,2,STATUS_SIZE};
    memcpy(b+8,&l->remote,8);
    memcpy(b+16,&l->local,8);
    b[24]=1;
    b[HEADER]=1;
    b[HEADER+1]=TR_LOADING;
    b[HEADER+4]=1;
    assert(sign_message(l,b,HEADER+STATUS_SIZE,b+HEADER+STATUS_SIZE));
    b[HEADER+4]=2;
    accept_packet(l,b,sizeof b,250,enqueue);
    assert(!l->transition.last_seq);
    b[HEADER+4]=1;
    accept_packet(l,b,sizeof b-1,300,enqueue);
    assert(!l->transition.last_seq);
    accept_packet(l,b,sizeof b,350,enqueue);
    accept_packet(l,b,sizeof b,360,enqueue);
    assert(l->transition.last_status==350 && !l->last_rx && !received_count && !no_endpoint);
    lan_load_card(1);
    transition_tick(l,400);
    assert(lan_load_gate()==1);
    u32 queued=lan_rx_stamp();
    lan_load_card(-1);
    transition_tick(l,500);
    lan_consumed(queued);
    transition_tick(l,600);
    assert(lan_load_gate()==2 && l->transition.local.phase==TR_CLEAR);
    lan_consumed(lan_rx_stamp());
    transition_tick(l,700);
    assert(l->transition.local.phase==TR_READY && lan_load_gate()==2);
    /* A lost READY gets one early retry. No change to the guest queue,
       long-wait rate, or the requirement for a matching peer READY. */
    u64 sent=l->sent;
    transition_tick(l,739);
    assert(l->sent==sent && lan_load_gate()==2);
    transition_tick(l,740);
    assert(l->sent==sent+1 && lan_load_gate()==2);
    transition_tick(l,889);
    assert(l->sent==sent+1 && lan_load_gate()==2);
    transition_tick(l,890);
    assert(l->sent==sent+2 && lan_load_gate()==2);
    tr_observe(&l->transition,(LanStatus){1,1,TR_READY},2,900);
    transition_tick(l,900);
    assert(l->transition.local.phase==TR_RELEASE && !lan_load_gate() && l->sent==sent+3);
    transition_tick(l,939);
    assert(l->sent==sent+3);
    transition_tick(l,940);
    assert(l->sent==sent+4 && l->transition.next_send==1090);
    tr_observe(&l->transition,(LanStatus){1,1,TR_RELEASE},3,1000);
    transition_tick(l,1090);
    assert(l->sent==sent+5 && l->transition.next_send==2090 && !received_count && !no_endpoint);
    disconnect_peer(l);
    assert(!lan_load_gate() && !l->transition.last_seq && !l->game_tx && !l->game_rx);
    native_lan_stop();
}

/* Use a sparse fixture by default. The optional replay file has two
   320x26 RGBA samples per role, loading followed by post-load gameplay. */
enum { SAMPLE_WIDTH=320 };
static void test_card(LoadWatch *watch, int loading, u64 now) {
    static u8 pixels[LOAD_ROWS][SAMPLE_WIDTH][4];
    const char *path=getenv("ORBITALS_LAN_CARD_SAMPLES");
    memset(pixels,0,sizeof pixels);
    if (path) {
        FILE *f=fopen(path,"rb");
        assert(f && !fseek(f,loading ? 0 : (long)sizeof pixels,SEEK_SET));
        assert(fread(pixels,1,sizeof pixels,f)==sizeof pixels);
        fclose(f);
    } else if (loading) {
        for (int y=5;y<10;y++)
            for (int x=90;x<220;x++) memset(pixels[y][x],160,3);
    }
    int visible=load_visible((u8 *)pixels,SAMPLE_WIDTH,LOAD_RGBA8);
    assert(visible==loading);
    u64 span=!loading && lan_world_enabled() ? 270 : 125;
    assert(!load_update(watch,(now-span)*1000000,now-span,visible,lan_world_enabled()));
    int edge=load_update(watch,now*1000000,now,visible,lan_world_enabled());
    assert(edge==(loading ? 1 : -1));
    lan_load_card(edge);
}

/* Use the real detector, UDP and SDK send/receive callbacks. Exchange
   game bytes even while gated. Only the display samples and timings are fixtures. */
static int test_travel_pair(int mixed, int world) {
    assert(native_lan_install() && active);
    int host=link_state.role==1;
    LoadWatch watch={0};
    int fd=check_call(OPEN_SOCKET,2,2,17,0,0,0);
    u64 a=256;
    assert(fd>=FIRST_FD);
    write_address(a,16,local_ip,7777);
    assert(!check_call(BIND_SOCKET,fd,a,16,0,0,0));
    write_address(a,16,peer_ip,7777);
    u64 start=plat_ns()/1000000, base=0, released=0, next=0;
    int round=0, state=0, held=0, waited=0, read_held=0;
    u64 frozen=0;
    int movie_sent=0, movie_seen=0, game_seen=0;
    while (plat_ns()/1000000-start<9000) {
        u64 now=plat_ns()/1000000;
        native_lan_tick();
        if (world && lan_guest_held()) {
            if (!frozen) frozen=lan_play_clock();
            assert(frozen==lan_play_clock());
            if (link_state.held==WAIT_MOVIE) movie_seen=1;
            if (link_state.held==WAIT_WORLD || link_state.held==WAIT_FRAME) game_seen=1;
            plat_sleep_ns(5000000);
            continue; /* no guest read/write progress while parked */
        }
        frozen=0;
        if (now>=next) {
            gw32(a+32,123456);
            check_call(SEND_TO,fd,a+32,4,0,a,16);
            next=now+30;
        }
        if (check_call(RECEIVE,fd,a+64,16,0,0,0)>0) {
            assert(gr32(a+64)==123456);
            if (!base) base=now;
            if (lan_load_gate()) read_held=1;
        }
        if (!base) { plat_sleep_ns(5000000); continue; }
        if (mixed) assert(!lan_load_gate());
        if (lan_load_gate()==1) held=1;
        if (lan_load_gate()==2) waited=1;
        int fast=host==!round;
        if (world && state==1 && !movie_sent && now-base>=(fast ? 450 : 780)) {
            movie_sent=1;
            lan_begin_movie(1+round);
            continue;
        }
        if (!state && now-base>=200) {
            test_card(&watch,1,now);
            state=1;
        } else if (state==1 && now-base>=(world ? (fast?1000:1400) : (fast?700:1200))) {
            test_card(&watch,0,now);
            state=2;
        } else if (state==2 && world && !released && !link_state.drawn && now-base>=(fast?1090:1510)) {
            /* Both cards have different exit times. Neither side can declare
               ready until it reaches the renderer event for this load. */
            assert(link_state.transition.local.phase==TR_CLEAR);
            lan_story_drawn();
            u64 seen=((u64)link_state.transition.local.id<<2)|DRAW_SEEN;
            assert(__atomic_compare_exchange_n(&story_frame,&seen,seen+1,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED));
        } else if (state==2 && world && lan_scene_probe() && now-base>=(fast?1560:1690)) {
            assert(queue_scene(link_state.transition.local.id));
        } else if (state==2 && now-base>=(world?2120:1500)) {
            if (!mixed) {
                if (world && fast) assert(movie_seen && game_seen);
                assert(held && (world || waited) && read_held && !lan_load_gate());
                assert(released);
                if (fast) assert(released && released-base>=(world ? 1650 : 1050));
            }
            if (mixed || round) {
                native_lan_stop();
                return 0;
            }
            round=1; base=now; released=0;
            held=waited=read_held=state=0;
            movie_sent=movie_seen=game_seen=0;
        }
        if (state==2 && (world || waited) && link_state.transition.local.phase==TR_RELEASE && !released) released=now;
        plat_sleep_ns(5000000);
    }
    native_lan_stop();
    return 4;
}

/* Advance a synthetic wall clock through a slow peer's full budget. The
   control heartbeat keeps arriving even while neither game presents. */
static void test_long_load(void) {
    const u64 ms=1000000ull, start=1000;
    LanTransition t={0};
    LanStatus loading={7,1,TR_LOADING};
    tr_observe(&t,loading,1,start);
    assert(!tr_step(&t,1,start,1,0,1) && tr_gate(&t)==1);
    for (u64 age=1000;age<=50000;age+=1000) {
        tr_observe(&t,loading,age,start+age);
        assert(!tr_step(&t,1,start+age,0,0,1) && tr_gate(&t)==1);
    }
    u64 clear=start+50000;
    assert(!tr_step(&t,1,clear,-1,0,1));
    assert(!tr_step(&t,1,clear,0,1,1) && t.local.phase==TR_READY);
    LanTransition stale=t;
    assert(tr_step(&stale,1,clear+4000,0,0,1) && !tr_gate(&stale));
    for (u64 gap=1000;gap<120000;gap+=1000) {
        tr_observe(&t,loading,50000+gap,clear+gap);
        assert(!tr_step(&t,1,clear+gap,0,0,1) && tr_gate(&t)==2);
    }
    LanTransition success=t;
    tr_observe(&success,(LanStatus){7,1,TR_READY},170000,clear+119999);
    assert(!tr_step(&success,1,clear+119999,0,0,1));
    assert(success.local.phase==TR_RELEASE && !tr_gate(&success));
    const char *why=tr_step(&t,1,clear+120000,0,0,1);
    assert(why && !strcmp(why,"wait timeout") && !tr_gate(&t));

    /* Late movie reads cannot extend a load past the overall limit, even
       if the UI stops ticking. Only actual held time leaves the clock. */
    LanClock c={0};
    assert(lan_hold_until(start,clear*ms)==(clear+120000)*ms);
    u64 late=(start+165000)*ms, end=(start+180000)*ms;
    assert(lan_hold_until(start,late)==end);
    lan_clock_set(&c,end,late);
    assert(lan_clock_adjust(&c,end-1)==late);
    assert(lan_clock_adjust(&c,end+ms)==late+ms);
    assert(lan_clock_set(&c,0,end+ms)==15000*ms);
    assert(lan_clock_adjust(&c,end+2*ms)==late+2*ms);
    t=(LanTransition){0};
    tr_observe(&t,loading,1,start);
    assert(!tr_step(&t,1,start,1,0,1));
    tr_observe(&t,loading,2,start+179999);
    assert(!tr_step(&t,1,start+179999,0,0,1));
    why=tr_step(&t,1,start+180000,0,0,1);
    assert(why && !strcmp(why,"load timeout") && !tr_gate(&t));

    LoadWatch watch={0};
    assert(!load_update(&watch,100*ms,1,1,1));
    assert(load_update(&watch,250*ms,2,1,1)==1);
    assert(!load_update(&watch,120250*ms,3,0,1) && watch.active);
    assert(!load_update(&watch,120300*ms,4,0,1));
    assert(!load_update(&watch,120620*ms,10,0,1)); /* seven frames, slow disk */
    assert(!load_update(&watch,120650*ms,11,1,1) && watch.active);
    assert(!load_update(&watch,120700*ms,14,0,1));
    assert(!load_update(&watch,120880*ms,25,0,1)); /* short fade at 60 Hz */
    assert(load_update(&watch,120950*ms,29,0,1)==-1);
}

static void test_return_menu(void) {
    assert(native_lan_install() && active && lan_world_enabled());
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    l->transition.local=(LanStatus){3,4,TR_RELEASE};
    u64 now=plat_ns()/1000000;
    l->last_game_send=now-7000;
    l->last_rx=now;
    assert(!native_lan_finished(1) && !l->menu_since); /* title screen */
    assert(!native_lan_finished(2) && l->played);
    assert(!native_lan_finished(0) && !l->menu_since); /* no camera */
    assert(!native_lan_finished(1) && l->menu_since);
    l->last_game_send=now;
    assert(!native_lan_finished(1) && !l->menu_since); /* active game */
    l->last_game_send=now-7000;
    l->transition.local.phase=TR_LOADING;
    assert(!native_lan_finished(1) && !l->menu_since);
    l->transition.local.phase=TR_RELEASE;
    assert(!native_lan_finished(1) && l->menu_since);
    l->menu_since=now-MENU_CONFIRM_MS;
    assert(!native_lan_finished(1) && l->ending && l->next_end);
    /* Receiving the same command on a joining game is subject to normal
       authentication, nonce and sequence checks, even during a hold. */
    l->role=2; l->ending=0;
    u8 b[HEADER+MAC]={'O','R','B',2,SESSION_END,1};
    memcpy(b+8,&l->remote,8);
    memcpy(b+16,&l->local,8);
    b[24]=7;
    assert(sign_message(l,b,HEADER,b+HEADER));
    b[HEADER]^=1;
    accept_packet(l,b,sizeof b,now,enqueue);
    assert(!native_lan_finished(0));
    b[HEADER]^=1;
    l->transition.started=now;
    set_world_hold(l,WAIT_WORLD);
    assert(lan_guest_held());
    accept_packet(l,b,sizeof b,now,enqueue);
    assert(native_lan_finished(0) && !lan_guest_held());
    native_lan_stop();
}

static void test_movie_before_fade(void) {
    assert(native_lan_install() && active && lan_world_enabled());
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    u64 now=plat_ns()/1000000;
    tr_observe(&l->transition,(LanStatus){8,1,TR_LOADING},1,now);
    l->peer_movie_load=8; l->peer_movie=1;
    lan_load_card(1);
    transition_tick(l,now);
    lan_begin_movie(1);
    lan_story_drawn();
    u64 seen=((u64)1<<2)|DRAW_SEEN;
    assert(__atomic_compare_exchange_n(&story_frame,&seen,seen+1,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED));
    transition_tick(l,now+100);
    assert(l->held==WAIT_FRAME && lan_guest_held() && l->transition.local.phase==TR_LOADING);
    /* The host waits for a frame, even though both file reads have occurred. */
    transition_tick(l,now+1100);
    assert(l->held==WAIT_FRAME && story_frame && !lan_scene_probe());
    l->peer_drawn=1;
    transition_tick(l,now+1400);
    assert(!lan_guest_held() && !story_frame && l->transition.local.phase==TR_LOADING);
    assert(lan_scene_probe()==1 && !queue_scene(2));
    /* The presenter has the first visible frame. It cannot present more
       images for the normal delayed card readback until the peer releases. */
    assert(queue_scene(1) && !queue_scene(1));
    transition_tick(l,now+1800);
    assert(l->held==WAIT_WORLD && lan_guest_held());
    tr_observe(&l->transition,(LanStatus){8,1,TR_READY},2,now+2700);
    transition_tick(l,now+2700);
    assert(!lan_guest_held() && l->transition.local.phase==TR_RELEASE);
    assert(!scene_state && !queue_scene(1));
    native_lan_stop();
}

static void test_scene_cancel(void) {
    assert(native_lan_install() && active && lan_world_enabled());
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    u64 now=plat_ns()/1000000;
    tr_observe(&l->transition,(LanStatus){7,1,TR_LOADING},1,now);
    l->peer_movie_load=7; l->peer_movie=1; l->peer_drawn=1;
    lan_load_card(1);
    transition_tick(l,now);
    lan_begin_movie(1);
    assert(!lan_scene_probe());
    lan_story_drawn();
    u64 seen=((u64)1<<2)|DRAW_SEEN;
    assert(__atomic_compare_exchange_n(&story_frame,&seen,seen+1,0,__ATOMIC_ACQ_REL,__ATOMIC_RELAXED));
    transition_tick(l,now+10);
    assert(lan_scene_probe()==1 && queue_scene(1));
    transition_tick(l,now+20);
    assert(l->held==WAIT_WORLD && lan_guest_held() && scene_state);
    transition_tick(l,now+TR_STALE_MS);
    assert(l->transition.local.phase==TR_CANCEL);
    assert(!lan_guest_held() && !scene_state && !lan_wait_scene(1));
    native_lan_stop();
}

static void test_render_wait(void) {
    assert(native_lan_install() && active && lan_world_enabled());
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    u64 now=plat_ns()/1000000;
    tr_observe(&l->transition,(LanStatus){7,1,TR_LOADING},1,now);
    l->peer_movie_load=7; l->peer_movie=1;
    lan_load_card(1);
    transition_tick(l,now);
    lan_begin_movie(1);
    assert(!lan_guest_held());
    lan_load_card(-1);
    transition_tick(l,now);
    assert(!lan_guest_held() && l->transition.local.phase==TR_CLEAR);
    tr_observe(&l->transition,(LanStatus){7,1,TR_LOADING},2,now+DRAW_GRACE_MS);
    transition_tick(l,now+DRAW_GRACE_MS);
    assert(lan_guest_held() && !story_frame && l->transition.local.phase==TR_READY);
    lan_story_drawn();
    assert(!lan_before_present()); /* a late draw cannot rearm an expired wait */
    assert(!lan_scene_probe() && !queue_scene(1));
    disconnect_peer(l);
    assert(!lan_guest_held());
    native_lan_stop();
}

static void test_world(void) {
    const char *name="/Orbitals/Content/Movies/Cutscenes/bk2/BK2_Orbitals_S01_Animatics.bk2";
    assert(lan_story_id(name)==1);
    assert(!lan_story_id("/Orbitals/Content/Movies/UI/Star_Entrance_NoVig.bk2"));
    assert(!lan_story_id("/Orbitals/Content/Movies/Movie_Startup_Logos.bk2"));
    assert(!lan_story_id("/Orbitals/Content/Movies/Cutscenes/bk2/BK2_Orbitals_S99_Animatics.bk2.tmp"));
    LanClock c={0};
    lan_clock_set(&c,lan_hold_until(0,100),100);
    assert(lan_clock_adjust(&c,800)==100);
    lan_clock_set(&c,0,900);
    assert(lan_clock_adjust(&c,1000)==200);
    lan_clock_set(&c,lan_hold_until(0,1200),1200);
    assert(lan_clock_adjust(&c,1300+LAN_PARK_NS)==500);
    lan_clock_set(&c,0,1400+LAN_PARK_NS);
    assert(lan_clock_adjust(&c,1450+LAN_PARK_NS)==650);
    assert(native_lan_install() && active && lan_world_enabled());
    int fd=check_call(OPEN_SOCKET,2,2,17,0,0,0);
    write_address(256,16,local_ip,7777);
    assert(!check_call(BIND_SOCKET,fd,256,16,0,0,0));
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    u64 now=plat_ns()/1000000;
    lan_load_card(1);
    transition_tick(l,now);
    lan_begin_movie(1);
    assert(!lan_guest_held()); /* no remote match */
    tr_observe(&l->transition,(LanStatus){7,1,TR_LOADING},1,now);
    transition_tick(l,now);
    lan_begin_movie(1);
    assert(lan_guest_held() && l->held==WAIT_MOVIE);
    u64 frozen=lan_play_clock();
    plat_sleep_ns(25000000);
    assert(lan_play_clock()==frozen);
    /* Grow a wrapped socket FIFO while no game thread can dequeue. */
    Endpoint *s=sockets+fd;
    s->head=47;
    for (unsigned i=0;i<140;i++) {
        u8 value=(u8)i;
        enqueue(7777,7777,&value,1);
    }
    assert(s->capacity==256 && s->count==140 && !queue_full);
    for (int i=0;i<140;i++) assert(s->queue[(s->head+i)%s->capacity].bytes[0]==i);
    l->peer_movie=2;
    l->peer_movie_load=7;
    transition_tick(l,plat_ns()/1000000);
    assert(l->transition.local.phase==TR_CANCEL && !lan_guest_held());
    plat_sleep_ns(25000000);
    assert(lan_play_clock()>frozen);
    now=plat_ns()/1000000;
    tr_observe(&l->transition,(LanStatus){8,2,TR_LOADING},2,now);
    lan_load_card(1);
    transition_tick(l,now);
    lan_load_card(-1);
    transition_tick(l,now);
    assert(lan_guest_held() && l->held==WAIT_WORLD);
    disconnect_peer(l);
    assert(!lan_guest_held() && !lan_load_gate());
    native_lan_stop();
}

static void test_second_session(void) {
    assert(native_lan_install() && active && lan_world_enabled());
    LanLink *l=&link_state;
    l->remote=l->local^1;
    l->ready=l->game_tx=l->game_rx=1;
    l->transition.local=(LanStatus){3,4,TR_RELEASE};
    u64 now=plat_ns()/1000000;
    l->last_game_send=now-7000;
    l->last_rx=now;
    assert(!native_lan_finished(2) && l->played);
    assert(!native_lan_finished(1));
    l->menu_since=now-MENU_CONFIRM_MS;
    assert(!native_lan_finished(1) && l->ending);
    /* Client left; host stays open and the link times out, then a new peer joins. */
    disconnect_peer(l);
    assert(!l->ready);
    u8 c[HEADER+MAC]={'O','R','B',2,CONFIRM,2};
    u64 peer=l->local^1;
    memcpy(c+8,&peer,8);
    memcpy(c+16,&l->local,8);
    c[24]=9;
    assert(sign_message(l,c,HEADER,c+HEADER));
    now=plat_ns()/1000000;
    accept_packet(l,c,sizeof c,now,enqueue);
    assert(l->ready && !l->ending && !l->next_end); /* new session starts clean */
    l->game_tx=l->game_rx=1;
    l->transition.local=(LanStatus){3,4,TR_RELEASE};
    now=plat_ns()/1000000;
    l->last_game_send=now;
    l->last_rx=now;
    assert(!native_lan_finished(2) && l->played);
    assert(!l->ending && !l->next_end); /* host must not end the new session */
    native_lan_stop();
}

int main(int argc,char **argv) {
    assert(argc==2);
    if (!strcmp(argv[1],"transition")) { test_transition(); return 0; }
    if (!strcmp(argv[1],"status")) { test_transition_wire(); return 0; }
    if (!strcmp(argv[1],"travel")) return test_travel_pair(0,0);
    if (!strcmp(argv[1],"mixed")) return test_travel_pair(1,0);
    if (!strcmp(argv[1],"world")) return test_travel_pair(0,1);
    if (!strcmp(argv[1],"clock")) { test_world(); return 0; }
    if (!strcmp(argv[1],"second_session")) { test_second_session(); return 0; }
    if (!strcmp(argv[1],"return_menu")) { test_return_menu(); return 0; }
    if (!strcmp(argv[1],"render_wait")) { test_render_wait(); return 0; }
    if (!strcmp(argv[1],"before_fade")) { test_movie_before_fade(); return 0; }
    if (!strcmp(argv[1],"scene_samples")) { test_scene_samples(); return 0; }
    if (!strcmp(argv[1],"scene_cancel")) { test_scene_cancel(); return 0; }
    if (!strcmp(argv[1],"long_load")) { test_long_load(); return 0; }
    if (!strcmp(argv[1],"pair")) return native_lan_check();
    if (!strcmp(argv[1],"sdk")) { test_sdk(); return 0; }
    if (!strcmp(argv[1],"wrong")) {
        assert(native_lan_install());
        for (int i=0;i<150;i++) {
            native_lan_tick();
            assert(!connected);
            plat_sleep_ns(10000000);
        }
        native_lan_stop();
        return 0;
    }
    missing=!strcmp(argv[1],"missing");
    assert(native_lan_install()==!strcmp(argv[1],"off"));
    assert(!active && link_state.sock==INVALID_SOCKET);
    for (size_t i=0;i<BINDINGS;i++) assert(!entries[i]);
    return 0;
}
