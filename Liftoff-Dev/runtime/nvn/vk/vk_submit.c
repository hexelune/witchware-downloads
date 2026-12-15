// Submissions, batching and the completion thread (vk_submit.h; docs/m5-vulkan.md §3.4). Every queue submission that signals the GPU timeline goes
// through here, so timeline values reach the queue in increasing order: a value is assigned at commit, and committed submissions are handed to the
// queue in commit order. The ordering rule of the NVN layer (nvn_mtl.h, gfx_backend.h): every visible effect of GPU completion happens only after
// the GPU has actually completed the submission.
#include "vk_submit.h"
#include "vk_wb_core.h"
#include <process.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

enum { NSLOT = 32, AGE_FLUSH_NS = 2000000 };
enum { S_FREE, S_RECORDING, S_PENDING, S_SUBMITTED };
typedef struct { int kind; volatile uint32_t *val; uint32_t mode, v; uint64_t addr; uint32_t type; void (*fn)(void *); void *arg; } post_t;
typedef struct {
    int state;
    VkCommandPool pool; VkCommandBuffer up, main;
    int up_used;
    int deferred; _Atomic int recorded;   // vk_defer.c records its commands; recorded: the recorder has ended its buffers (only then may it go to the queue)
    uint64_t value, t_commit, t_submit;   // t_submit: handed to the queue (SWR_TRACE)
    unsigned long long trace_commit;     // trace clock at the end of recording
    uint64_t take_seq;   // when it was taken for recording (vks_take_seq): vk_retire waits for every slot taken before it to be committed
    postq_t posts;   // of post_t; room reserved before a dispatch for its landings (vks_post_reserve)
} slot_t;

static slot_t g_slot[NSLOT];
static int g_order[NSLOT], g_norder;        // committed slots (pending, then submitted), in value order
static int g_cur = -1;                      // the NVN submission being recorded
static DWORD g_cur_tid;                     // the thread recording it (M6 phase B: another thread's uploads go to a one-shot of its own, not into this slot)
static SRWLOCK g_lk = SRWLOCK_INIT;         // slots, order, value assignment
static CONDITION_VARIABLE g_cv = CONDITION_VARIABLE_INIT;   // a slot freed / a value completed
static CONDITION_VARIABLE g_submit_cv = CONDITION_VARIABLE_INIT;
// Wait for one completion value, not every intermediate submission. A collision
// only wakes an extra waiter; the predicate is always tl_done after CPU effects.
static CONDITION_VARIABLE g_fence_cv[NSLOT], g_enqueued_cv;
static unsigned g_fence_waiters[NSLOT], g_present_waiters;
static int g_target_wake, g_wait_trace, g_submit_wake;
static _Atomic int g_recorded_retry;
static _Atomic uint64_t g_handoff_flushes, g_handoff_slots;
static _Atomic uint64_t g_nr_retry, g_nr_free, g_nr_notify, g_nr_wait, g_nr_resume, g_nr_present, g_present_ns;
typedef struct { uint64_t value, submit, seen, effects; } wait_line;
static wait_line g_wait_line[NSLOT * 4];   // all access under g_lk
static wait_line *wait_history(uint64_t value) { return &g_wait_line[value % (NSLOT * 4)]; }
static HANDLE g_thread; static _Atomic int g_stop;
static int g_batch = 4;                     // NXRT_VK_BATCH: committed submissions held back before one queue submit
static int g_completion_wake;              // NXRT_VK_COMPLETION_WAKE=1: A/B the idle completion-thread wakeup
static _Atomic uint64_t g_subs, g_qsubs, g_empty, g_posted;

void vks_log_stall(void) {
    // The replay or driver may be stuck. Read published state without touching either.
    uint64_t done = atomic_load(&g_vk.tl_done);
    uint64_t submitted = atomic_load(&g_vk.tl_submitted);
    uint64_t assigned = atomic_load(&g_vk.tl_assigned);
    VKLOG("stall: replay queue submits=%llu, timeline assigned=%llu submitted=%llu completed=%llu, presents submitted=%llu, device lost=%d",
          (unsigned long long)atomic_load(&g_qsubs), (unsigned long long)assigned,
          (unsigned long long)submitted, (unsigned long long)done,
          (unsigned long long)atomic_load(&g_vk.presents), atomic_load(&g_vk.lost));
    if (g_vk.has.amd_marker && !g_vk.has.checkpoints && !atomic_load(&g_vk.lost)) vk_report_checkpoints();   // AMD: reads mapped memory only, safe while the queue is stuck
}

#include "game_profile.h"
#include "nvn_timestamp.h"   // gfx/: NVN counter records count 614.4 MHz ticks of the guest clock
uint64_t guest_ns(void);

void vkd_open(VkCommandBuffer up, VkCommandBuffer mn); void vkd_end(int slot, VkCommandBuffer up, VkCommandBuffer mn); int vkd_on(void);
static void slot_init(slot_t *s) {
    VkCommandPoolCreateInfo pci = {VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO, NULL, VK_COMMAND_POOL_CREATE_TRANSIENT_BIT, g_vk.qfam};
    vkCreateCommandPool(g_vk.dev, &pci, NULL, &s->pool);
    VkCommandBuffer cbs[2];
    VkCommandBufferAllocateInfo ai = {VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO, NULL, s->pool, VK_COMMAND_BUFFER_LEVEL_PRIMARY, 2};
    vkAllocateCommandBuffers(g_vk.dev, &ai, cbs);
    s->up = cbs[0]; s->main = cbs[1];
}

// A free slot, reset and begun; waits (flushing first) while every slot is in flight. Caller holds g_lk
static _Atomic uint64_t g_take_seq;   // slots taken for recording so far
static int slot_take(void) {
    for (;;) {
        for (int i = 0; i < NSLOT; i++) if (g_slot[i].state == S_FREE) {
            slot_t *s = &g_slot[i];
            s->state = S_RECORDING; s->up_used = 0; s->value = 0; s->t_submit = 0; s->take_seq = atomic_fetch_add(&g_take_seq, 1) + 1; postq_reset(&s->posts); s->posts.esz = sizeof(post_t); s->deferred = 0; atomic_store(&s->recorded, 0);
            { VTR0();
              vkResetCommandPool(g_vk.dev, s->pool, g_vk.cb_keep ? 0 : VK_COMMAND_POOL_RESET_RELEASE_RESOURCES_BIT);
              VTR1("vkResetCommandPool"); }   // kept, 32 pools held a frame's worth each in device memory: over 1 GB past our own count. g_vk.cb_keep (vk_dev.c) says where keeping wins
            VkCommandBufferBeginInfo bi = {VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO, NULL, VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT, NULL};
            vkBeginCommandBuffer(s->up, &bi); vkBeginCommandBuffer(s->main, &bi);
            // Submission order alone does not order the work: without this, uploads ran beside the previous slot's last commands, over memory those may still write
            { extern int vkc_int(const char *, int); if (vkc_int("up_barrier", 1)) vk_mem_barrier(s->up, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, VK_ACCESS_2_MEMORY_WRITE_BIT, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT); }
            return i;
        }
        ReleaseSRWLockExclusive(&g_lk); vks_flush(); AcquireSRWLockExclusive(&g_lk);
        // A terminal submit error stops the completion thread. With a full
        // pool no slot can ever become available. Report through the normal
        // runtime failure path, never recycle an incomplete slot or return -1
        // to callers that need a real command buffer.
        if (atomic_load(&g_vk.lost)) {
            extern void fatal(const char *, ...);
            ReleaseSRWLockExclusive(&g_lk);
            fatal("Vulkan stopped accepting commands. See Orbitals.log for the graphics error.");
            abort(); // fatal does not return
        }
        // The last completion can run while we drop the lock to flush.
        // Never block for 50 ms with a free slot and no more notifications.
        if (g_target_wake) {
            int free_slot = 0;
            for (int j = 0; j < NSLOT; j++) if (g_slot[j].state == S_FREE) { free_slot = 1; break; }
            if (free_slot) { atomic_fetch_add(&g_nr_free, 1); continue; }
        }
        SleepConditionVariableSRW(&g_cv, &g_lk, 50, 0);
    }
}

// Optional second queue in the SAME family: no ownership transfers, no change to the recorded barriers.
// Guest pools and render targets can alias between adjacent slots. Wait for the previous main, then
// upload, then the main that consumes it. Only the latter signals the public timeline. Holding qlock
// throughout also excludes present and sparse submissions from the middle of a hand-off.
static VkResult submit_uploads_locked(VkSubmitInfo2 *si, uint32_t n, uint32_t *calls) {
    uint64_t before = g_vk.upload_count;
    VkResult r;
    for (uint32_t i = 0, end; i < n; i = end) {
        // All the following slots with no uploads can travel with this main.
        end = i + 1;
        while (end < n && si[end].commandBufferInfoCount == 1) end++;
        VkSemaphoreSubmitInfo ready;
        if (si[i].commandBufferInfoCount == 2) {
            VkSemaphoreSubmitInfo prev;
            if (i) {
                prev = si[i - 1].pSignalSemaphoreInfos[0];
            } else {
                // The public timeline by itself misses presentations submitted since the last flush.
                prev = (VkSemaphoreSubmitInfo){VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, g_vk.upload_tl,
                                               ++g_vk.upload_seq, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, 0};
                VkSubmitInfo2 gate = {VK_STRUCTURE_TYPE_SUBMIT_INFO_2, NULL, 0, 0, NULL, 0, NULL, 1, &prev};
                r = vkQueueSubmit2(g_vk.q, 1, &gate, VK_NULL_HANDLE);
                if (r != VK_SUCCESS) goto failed;
                (*calls)++;
                g_vk.upload_gates++;
            }
            ready = (VkSemaphoreSubmitInfo){VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, g_vk.upload_tl,
                                            ++g_vk.upload_seq, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, 0};
            VkSubmitInfo2 up = {VK_STRUCTURE_TYPE_SUBMIT_INFO_2, NULL, 0, 1, &prev, 1, si[i].pCommandBufferInfos, 1, &ready};
            r = vkQueueSubmit2(g_vk.upload_q, 1, &up, VK_NULL_HANDLE);
            if (r != VK_SUCCESS) goto failed;
            (*calls)++;
            g_vk.upload_count++;
            si[i].waitSemaphoreInfoCount = 1;
            si[i].pWaitSemaphoreInfos = &ready;
            si[i].commandBufferInfoCount = 1;
            si[i].pCommandBufferInfos++;
        }
        r = vkQueueSubmit2(g_vk.q, end - i, si + i, VK_NULL_HANDLE);
        if (r != VK_SUCCESS) goto failed;
        (*calls)++;
        g_vk.upload_main_calls++;
    }
    if ((!before && g_vk.upload_count) || (before >> 12) != (g_vk.upload_count >> 12))
        VKLOG("upload queue: uploads=%llu gates=%llu main calls=%llu", (unsigned long long)g_vk.upload_count,
              (unsigned long long)g_vk.upload_gates, (unsigned long long)g_vk.upload_main_calls);
    return VK_SUCCESS;
failed:
    // A prefix (or just the upload of this slot) may already be executing. Never replay it,
    // recycle its command pool or publish an unearned fence. No wait was submitted ahead of
    // its signal, so draining both queues on a non-device-loss error cannot depend on a retry.
    if (r != VK_ERROR_DEVICE_LOST) {
        VkResult idle = vkDeviceWaitIdle(g_vk.dev);
        if (idle == VK_ERROR_DEVICE_LOST) return idle;  // normal loss reporting outside qlock
        atomic_store(&g_vk.lost, 1);
        VKRED("upload queue: fatal submit error %d after %u calls, drain result %d", r, *calls, idle);
    }
    return r;
}

// Hands all ready slots to the queue. Caller holds g_lk
static void flush_locked(void) {
    if (atomic_load(&g_vk.lost)) return;
    VkSubmitInfo2 si[NSLOT]; VkCommandBufferSubmitInfo cbi[NSLOT][2]; VkSemaphoreSubmitInfo sig[NSLOT]; int n = 0; uint64_t last = 0;
    slot_t *batch[NSLOT];
    for (int k = 0; k < g_norder; k++) {
        slot_t *s = &g_slot[g_order[k]];
        if (s->state != S_PENDING) continue;
        if (s->deferred && !atomic_load(&s->recorded)) break;   // still being recorded (vk_defer.c): it and everything after it wait, the queue takes values in order
        int nc = 0;
        if (s->up_used) cbi[n][nc++] = (VkCommandBufferSubmitInfo){VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, NULL, s->up, 0};
        cbi[n][nc++] = (VkCommandBufferSubmitInfo){VK_STRUCTURE_TYPE_COMMAND_BUFFER_SUBMIT_INFO, NULL, s->main, 0};
        sig[n] = (VkSemaphoreSubmitInfo){VK_STRUCTURE_TYPE_SEMAPHORE_SUBMIT_INFO, NULL, g_vk.tl, s->value, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT, 0};
        si[n] = (VkSubmitInfo2){VK_STRUCTURE_TYPE_SUBMIT_INFO_2, NULL, 0, 0, NULL, (uint32_t)nc, cbi[n], 1, &sig[n]};
        batch[n++] = s;
        last = s->value;
    }
    if (!n) return;
    VTR0();
    AcquireSRWLockExclusive(&g_vk.qlock);
    if (vtr0_) for (int k = 0; k < n; k++)
        swr_trace_span("Vulkan commit to queue submit", batch[k]->trace_commit);
    uint32_t calls = 0;
    VkResult r;
    if (g_vk.upload_q) r = submit_uploads_locked(si, (uint32_t)n, &calls);
    else { r = vkQueueSubmit2(g_vk.q, (uint32_t)n, si, VK_NULL_HANDLE); calls = 1; }
    ReleaseSRWLockExclusive(&g_vk.qlock);
    VTR1("vkQueueSubmit2");
    if (r != VK_SUCCESS) {
        VKRED("vkQueueSubmit2 failed (%d) for %d submissions up to %llu", r, n, (unsigned long long)last);
        vk_lost("a submit", r);
        return;
    }
    for (int k = 0; k < n; k++) {
        batch[k]->state = S_SUBMITTED;
        batch[k]->t_submit = vtr0_;
    }
    if (g_wait_trace) {
        uint64_t at = now_ns();
        for (int k = 0; k < n; k++) {
            uint64_t v = batch[k]->value;
            *wait_history(v) = (wait_line){v, at, 0, 0};
        }
    }
    atomic_store(&g_vk.tl_submitted, last);
    if (g_present_waiters) WakeAllConditionVariable(&g_enqueued_cv);
    atomic_fetch_add(&g_qsubs, calls);
    if (g_completion_wake) WakeConditionVariable(&g_submit_cv);
}
void vks_flush(void) { AcquireSRWLockExclusive(&g_lk); flush_locked(); ReleaseSRWLockExclusive(&g_lk); }

// vkd_end publishes D_END while commit_locked still holds g_lk. In particular,
// slot_take's first upload barrier can drain the recorder before vkd_open.
// The recorder must not block on this lock. The owner can instead service its
// request here, after the new slot is fully set up and before dropping g_lk.
// No worker to start or join. A request racing this check remains set for
// completion_main. Only flush_locked advances the ordered, recorded prefix.
static inline void release_submitter(void) {
    if (g_submit_wake && atomic_load(&g_recorded_retry) && atomic_exchange(&g_recorded_retry, 0) &&
        g_norder && g_slot[g_order[g_norder - 1]].state == S_PENDING &&
        !atomic_load(&g_stop) && !atomic_load(&g_vk.lost)) {
        uint64_t before = atomic_load(&g_vk.tl_submitted);
        flush_locked();
        uint64_t after = atomic_load(&g_vk.tl_submitted);
        atomic_fetch_add(&g_handoff_flushes, 1);
        if (after > before) atomic_fetch_add(&g_handoff_slots, after - before);
    }
    ReleaseSRWLockExclusive(&g_lk);
}

// This is an ordering condition, not a GPU completion. The present still
// waits on the original timeline semaphore in its Vulkan submission.
void vks_wait_submission(uint64_t value) {
    if (!value || atomic_load(&g_vk.tl_submitted) >= value) return;
    if (!g_target_wake) {
        while (atomic_load(&g_vk.tl_submitted) < value && !atomic_load(&g_vk.lost)) {
            vks_flush();
            if (atomic_load(&g_vk.tl_submitted) < value) Sleep(1);
        }
        return;
    }
    uint64_t start = now_ns();
    AcquireSRWLockExclusive(&g_lk);
    g_present_waiters++;
    while (atomic_load(&g_vk.tl_submitted) < value && !atomic_load(&g_vk.lost)) {
        flush_locked();
        if (atomic_load(&g_vk.tl_submitted) < value && !atomic_load(&g_vk.lost))
            SleepConditionVariableSRW(&g_enqueued_cv, &g_lk, 1, 0);
    }
    g_present_waiters--;
    ReleaseSRWLockExclusive(&g_lk);
    atomic_fetch_add(&g_nr_present, 1);
    atomic_fetch_add(&g_present_ns, now_ns() - start);
}

static void post_run(post_t *p) {
    if (p->kind == 1) { if (p->mode == 1) *p->val += p->v; else *p->val = p->v; }
    else if (p->kind == 2) {   // NVN's counter record: the counter (a timestamp's own value for the timestamp counters, 0 for the rest until the replay has queries), then the time
        extern int g_opt_drs; uint64_t t = nvn_timestamp_from_ns(g_opt_drs ? guest_ns() : guest_ns() / 256), rec[2] = {(p->type == 0 || p->type == 0x10) && !DM_GAME_RENDER_COND ? t : 0, t};   // a timestamp's counter field is 0: conditional clears compare it (vk_replay.c rc_note)
        void dm_guest_write_prepare(void *addr, size_t len);
        dm_guest_write_prepare((void *)(uintptr_t)p->addr, sizeof rec);
        memcpy((void *)(uintptr_t)p->addr, rec, sizeof rec);
    }
    else if (p->kind == 3) p->fn(p->arg);
}

// The completion thread: waits for the oldest submitted value, applies its effects in order, frees its slot; flushes submissions held back too long
static unsigned __stdcall completion_main(void *arg) {
    (void)arg;
    SetThreadDescription(GetCurrentThread(), L"vk completion");
#ifdef _WIN32   /* the sampling profiler (plat.c) is Windows only */
    { const char *e = getenv("SWR_PROF_FOCUS"); if (e && !strcmp(e, "completion")) { extern volatile DWORD g_host_focus_tid; g_host_focus_tid = GetCurrentThreadId(); extern void plat_prof_add_focus_thread(HANDLE h); plat_prof_add_focus_thread(GetCurrentThread()); } }
#endif
    SetThreadPriority(GetCurrentThread(), THREAD_PRIORITY_ABOVE_NORMAL);
    while (!atomic_load(&g_stop) && !atomic_load(&g_vk.lost)) {
        AcquireSRWLockExclusive(&g_lk);
        uint64_t want = 0, age_from = 0;
        for (int k = 0; k < g_norder; k++) {
            slot_t *s = &g_slot[g_order[k]];
            if (s->state == S_SUBMITTED && !want) want = s->value;
            if (s->state == S_PENDING && !age_from) age_from = s->t_commit;
        }
        // A recorder cannot block on this lock. Service its pending flush
        // now instead of waiting for the ordinary 2 ms batching deadline.
        int retry = (g_target_wake || g_submit_wake) && atomic_exchange(&g_recorded_retry, 0);
        if (age_from && (retry || now_ns() - age_from > AGE_FLUSH_NS)) {
            flush_locked();
            if (g_completion_wake && !want && g_norder && g_slot[g_order[0]].state == S_SUBMITTED)
                want = g_slot[g_order[0]].value;
        }
        if (g_completion_wake && !want && !atomic_load(&g_stop))
            SleepConditionVariableSRW(&g_submit_cv, &g_lk, 1, 0);
        ReleaseSRWLockExclusive(&g_lk);
        if (!want) {
            vk_retire_poll();
            if (!g_completion_wake) Sleep(1);
            continue;
        }
        if (!vk_tl_wait(want, 1000000)) continue;
        uint64_t done = vk_tl_value();
        uint64_t seen = g_wait_trace ? now_ns() : 0;
        while (!atomic_load(&g_vk.lost)) {   // effects run outside the lock (an event write can wake a guest thread that submits)
            AcquireSRWLockExclusive(&g_lk);
            int idx = g_norder && g_slot[g_order[0]].state == S_SUBMITTED && g_slot[g_order[0]].value <= done ? g_order[0] : -1;
            ReleaseSRWLockExclusive(&g_lk);
            if (idx < 0) break;
            slot_t *s = &g_slot[idx];
            if (s->t_submit) swr_trace_span("submission from queue submit to completion seen", s->t_submit);
            { VTR0();
              for (size_t i = 0; i < s->posts.n && !atomic_load(&g_vk.lost); i++) post_run(&((post_t *)s->posts.v)[i]);
              VTR1("completion effects (write-backs, events)"); }
            if (atomic_load(&g_vk.lost)) break;
            AcquireSRWLockExclusive(&g_lk);
            if (g_wait_trace) {
                wait_line *h = wait_history(s->value);
                h->seen = seen; h->effects = now_ns();
            }
            atomic_store(&g_vk.tl_done, s->value);
            unsigned bucket = (unsigned)(s->value % NSLOT);
            if (g_target_wake && g_fence_waiters[bucket]) {
                WakeAllConditionVariable(&g_fence_cv[bucket]);
                atomic_fetch_add(&g_nr_notify, 1);
            }
            s->state = S_FREE; memmove(g_order, g_order + 1, (size_t)(--g_norder) * sizeof *g_order);
            WakeAllConditionVariable(&g_cv);
            ReleaseSRWLockExclusive(&g_lk);
        }
        vk_retire_poll();
    }
    return 0;
}

int vks_init(void) {
    const char *e = getenv("NXRT_VK_BATCH"); if (e && atoi(e) > 0) g_batch = atoi(e) < NSLOT / 2 ? atoi(e) : NSLOT / 2;
    const char *target = getenv("NXRT_VK_TARGET_WAKE"), *trace = getenv("NXRT_VK_WAIT_TRACE");
    g_target_wake = target && !strcmp(target, "1");
    g_wait_trace = trace && !strcmp(trace, "1");
    const char *submit_wake = getenv("NXRT_VK_SUBMIT_WAKE");
    g_submit_wake = submit_wake && !strcmp(submit_wake, "1");
    if (g_submit_wake) VKLOG("submit_wake=1: submitter handles pending recorder flushes");
    atomic_store(&g_recorded_retry, 0);
    if (g_target_wake || g_wait_trace)
        VKLOG("target_wake=%d wait_trace=%d (all GPU and host effects retained)",g_target_wake,g_wait_trace);
    const char *wake = getenv("NXRT_VK_COMPLETION_WAKE");
    g_completion_wake = wake && !strcmp(wake, "1");
    if (g_completion_wake) VKLOG("completion thread woken as soon as GPU work is submitted (NXRT_VK_COMPLETION_WAKE)");
    for (int i = 0; i < NSLOT; i++) slot_init(&g_slot[i]);
    atomic_store(&g_stop, 0);
    g_thread = (HANDLE)_beginthreadex(NULL, 0, completion_main, NULL, 0, NULL);
    return g_thread ? 0 : -1;
}

void vks_shutdown(void) {
    if (!g_thread) return;
    vks_finish();
    atomic_store(&g_stop, 1); WaitForSingleObject(g_thread, 5000); CloseHandle(g_thread); g_thread = NULL;
    for (int i = 0; i < NSLOT; i++) { if (g_slot[i].pool) vkDestroyCommandPool(g_vk.dev, g_slot[i].pool, NULL); free(g_slot[i].posts.v); memset(&g_slot[i], 0, sizeof g_slot[i]); }
    g_norder = 0; g_cur = -1;
}

void vks_begin(void) {
    AcquireSRWLockExclusive(&g_lk);
    if (g_cur >= 0) VKRED("submission begun while another is being recorded");
    else { g_cur = slot_take(); g_cur_tid = GetCurrentThreadId(); if (vkd_on()) { g_slot[g_cur].deferred = 1; vkd_open(g_slot[g_cur].up, g_slot[g_cur].main); } }
    release_submitter();
}
// vk_defer.c's recorder has ended slot's buffers: it may go to the queue. Never waits for g_lk (the recording thread may hold it while waiting for room in
// the recorder's ring): when the lock is busy, the completion thread's flush of held-back submissions hands it over within a few milliseconds
void vks_slot_recorded(int slot) {
    atomic_store(&g_slot[slot].recorded, 1);
    if (TryAcquireSRWLockExclusive(&g_lk)) {
        flush_locked();
        if (!g_target_wake) WakeAllConditionVariable(&g_cv);
        ReleaseSRWLockExclusive(&g_lk);
    } else if (g_target_wake || g_submit_wake) {
        atomic_store(&g_recorded_retry, 1);
        atomic_fetch_add(&g_nr_retry, 1);
        WakeConditionVariable(&g_submit_cv);  // best effort; bounded timeout remains
    }
}
static int cur_here(void) { return g_cur >= 0 && GetCurrentThreadId() == g_cur_tid; }
uint64_t vks_recording_seq_here(void) { return cur_here() ? g_slot[g_cur].take_seq : 0; }
int vks_recording(void) { return g_cur >= 0; }
VkCommandBuffer vks_cb(void) { return g_cur >= 0 ? g_slot[g_cur].main : VK_NULL_HANDLE; }
VkCommandBuffer vks_upload_cb(void) { if (!cur_here()) return VK_NULL_HANDLE; g_slot[g_cur].up_used = 1; return g_slot[g_cur].up; }
uint64_t vks_recording_value(void) { return g_cur >= 0 ? atomic_load(&g_vk.tl_assigned) + 1 : 0; }
// Deferred destruction (vk_retire): the slots taken so far, and whether every slot taken up to a number has been committed. Values are assigned at commit,
// so a slot still recording (the NVN submission, or another thread's one-shot) gets a value above anything assigned now: "assigned + 1" was not enough when
// another slot committed first (the GPU freeze, docs/PLAN_NEXT.md step 5b). Returns the timeline value they all have once they are all committed, else 0
uint64_t vks_take_seq(void) { return atomic_load(&g_take_seq); }
uint64_t vks_oldest_recording(uint64_t *assigned) {
    AcquireSRWLockShared(&g_lk);
    uint64_t m = UINT64_MAX; for (int i = 0; i < NSLOT; i++) if (g_slot[i].state == S_RECORDING && g_slot[i].take_seq < m) m = g_slot[i].take_seq;
    *assigned = atomic_load(&g_vk.tl_assigned);   // under the lock: every slot taken before m is committed, with a value up to this
    ReleaseSRWLockShared(&g_lk);
    return m;
}

// No memory for a completion effect: the submission being recorded must not complete without it (a guest event, counter or write-back silently
// lost while its fence value reads done). Nothing of it was committed yet, so ending the run here publishes no completion. VKLOG: VKRED may be spent
static void post_fatal(const postq_t *q) {
    VKLOG("[RED] no memory for a completion effect (%llu queued, room for %llu): ending the run rather than completing the submission without it", (unsigned long long)q->n, (unsigned long long)q->cap);
    fflush(NULL); abort();
}
// reserved: the token of room set aside by vks_post_reserve (0: none; a token of another slot is not this slot's room: it posts as an ordinary
// effect). Always 1: with no memory the run ends (post_fatal)
static int post_add_(post_t p, uint64_t reserved) {
    if (g_cur < 0) { VKRED("completion effect posted outside a submission (kind %d): applied now", p.kind); post_run(&p); return 1; }
    slot_t *s = &g_slot[g_cur];
    post_t *d = postq_push_must(&s->posts, reserved && reserved == s->take_seq, post_fatal);
    *d = p; atomic_fetch_add(&g_posted, 1); return 1;
}
static void post_add(post_t p) { post_add_(p, 0); }
void vks_post_event(volatile uint32_t *val, uint32_t mode, uint32_t v) { post_add((post_t){1, val, mode, v, 0, 0, NULL, NULL}); }
void vks_post_counter(uint64_t addr, uint32_t type) { post_add((post_t){2, NULL, 0, 0, addr, type, NULL, NULL}); }
void vks_post_fn(void (*fn)(void *), void *arg) { post_add((post_t){3, NULL, 0, 0, 0, 0, fn, arg}); }
uint64_t vks_post_reserve(void) { return g_cur >= 0 && postq_reserve(&g_slot[g_cur].posts) ? g_slot[g_cur].take_seq : 0; }
void vks_post_unreserve(uint64_t token) { if (token && g_cur >= 0 && g_slot[g_cur].take_seq == token) postq_unreserve(&g_slot[g_cur].posts); }
int vks_post_fn_reserved(uint64_t token, void (*fn)(void *), void *arg) { return post_add_((post_t){3, NULL, 0, 0, 0, 0, fn, arg}, token); }

// Commits slot i: ends its command buffers (a barrier ends the uploads), assigns the next timeline value, queues it in order. Caller holds g_lk
static uint64_t commit_locked(int i) {
    slot_t *s = &g_slot[i];
    if (s->up_used) vk_mem_barrier(s->up, VK_PIPELINE_STAGE_2_ALL_TRANSFER_BIT, VK_ACCESS_2_TRANSFER_WRITE_BIT, VK_PIPELINE_STAGE_2_ALL_COMMANDS_BIT,
                                   VK_ACCESS_2_MEMORY_READ_BIT | VK_ACCESS_2_MEMORY_WRITE_BIT);
    if (s->deferred) vkd_end(i, s->up, s->main);   // the recorder ends them after the commands it still has
    else { vkEndCommandBuffer(s->up); vkEndCommandBuffer(s->main); }
    s->value = atomic_fetch_add(&g_vk.tl_assigned, 1) + 1;
    s->t_commit = now_ns(); s->state = S_PENDING;
    s->trace_commit = g_swr_trace_on ? swr_trace_ts() : 0;
    void vkm_committed(int owner, uint64_t value); vkm_committed(i, s->value);   // staging the slot used lives until this value
    g_order[g_norder++] = i;
    atomic_fetch_add(&g_subs, 1);
    return s->value;
}
// Hands what is recorded so far to the GPU and goes on in a new slot: the GPU starts on a submission while the rest of it is being recorded, instead of after. No pass may be open
uint64_t vks_split(void) {
    uint64_t value = 0;
    extern int g_vkm_same_epoch;
    AcquireSRWLockExclusive(&g_lk);
    if (g_cur >= 0) { g_vkm_same_epoch = 1; value = commit_locked(g_cur); g_vkm_same_epoch = 0; flush_locked(); g_cur = slot_take(); g_cur_tid = GetCurrentThreadId();
        if (vkd_on()) { g_slot[g_cur].deferred = 1; vkd_open(g_slot[g_cur].up, g_slot[g_cur].main); } }
    release_submitter();
    return value;
}
uint64_t vks_commit(void) {
    AcquireSRWLockExclusive(&g_lk);
    if (g_cur < 0) { ReleaseSRWLockExclusive(&g_lk); VKRED("commit without a submission"); return atomic_load(&g_vk.tl_assigned); }
    if (!g_slot[g_cur].up_used) atomic_fetch_add(&g_empty, 1);
    uint64_t v = commit_locked(g_cur); g_cur = -1;
    int pend = 0; for (int k = 0; k < g_norder; k++) pend += g_slot[g_order[k]].state == S_PENDING;
    if (pend >= g_batch) flush_locked();
    release_submitter();
    return v;
}

// Who waits for the GPU: time per call site, a line every 5 s (vk_tex.c vkt_log_stats)
_Atomic uint64_t g_t_gpuwait;
typedef struct { void *pc[3]; uint64_t ns, n; } wait_site;
static wait_site g_ws[16]; static SRWLOCK g_ws_lk = SRWLOCK_INIT;
static void wait_note(uint64_t ns) {
    void *bt[6] = {0}; USHORT nb = RtlCaptureStackBackTrace(1, 6, bt, NULL); if (nb < 2) return;
    AcquireSRWLockExclusive(&g_ws_lk);
    for (int i = 0; i < 16; i++) { wait_site *w = &g_ws[i]; if (!w->n || !memcmp(w->pc, bt + 1, sizeof w->pc)) { memcpy(w->pc, bt + 1, sizeof w->pc); w->ns += ns; w->n++; break; } }
    ReleaseSRWLockExclusive(&g_ws_lk);
}
void vks_wait_report(void) {
    if (g_submit_wake)
        VKLOG("submit_wake last 5 s: %llu handoffs, %llu slots submitted",
              (unsigned long long)atomic_exchange(&g_handoff_flushes,0),
              (unsigned long long)atomic_exchange(&g_handoff_slots,0));
    if (g_target_wake || g_wait_trace) {
        VKLOG("target_wake %d last 5 s: %llu waits, %llu resumes, %llu targeted signals, %llu deferred retries, %llu free slots rescued, %llu ordering waits %.3f ms",
          g_target_wake, (unsigned long long)atomic_exchange(&g_nr_wait,0), (unsigned long long)atomic_exchange(&g_nr_resume,0),
          (unsigned long long)atomic_exchange(&g_nr_notify,0), (unsigned long long)atomic_exchange(&g_nr_retry,0),
          (unsigned long long)atomic_exchange(&g_nr_free,0), (unsigned long long)atomic_exchange(&g_nr_present,0), atomic_exchange(&g_present_ns,0) / 1e6);
    }
    uintptr_t base = (uintptr_t)GetModuleHandleA(NULL); AcquireSRWLockExclusive(&g_ws_lk);
    for (int i = 0; i < 16; i++) { wait_site *w = &g_ws[i]; if (w->n && w->ns > 20000000) VKLOG("GPU waits, last 5 s: %.0f ms in %llu waits from exe+%llx exe+%llx exe+%llx", w->ns / 1e6, (unsigned long long)w->n, (unsigned long long)((uintptr_t)w->pc[0] - base), (unsigned long long)((uintptr_t)w->pc[1] - base), (unsigned long long)((uintptr_t)w->pc[2] - base)); }
    memset(g_ws, 0, sizeof g_ws); ReleaseSRWLockExclusive(&g_ws_lk);
}
int vks_wait(uint64_t fence, uint64_t timeout_ns) {
    if (!fence) return 1;
    if (atomic_load(&g_vk.lost)) return 0;
    if (atomic_load(&g_vk.tl_done) >= fence) return 1;
    if (atomic_load(&g_vk.tl_submitted) < fence) vks_flush();
    if (!timeout_ns) return !atomic_load(&g_vk.lost) && atomic_load(&g_vk.tl_done) >= fence;
    uint64_t t0 = now_ns();
    AcquireSRWLockExclusive(&g_lk);
    unsigned bucket = (unsigned)(fence % NSLOT);
    CONDITION_VARIABLE *cv = g_target_wake ? &g_fence_cv[bucket] : &g_cv;
    if (g_target_wake) g_fence_waiters[bucket]++;
    unsigned resumes = 0;
    while (atomic_load(&g_vk.tl_done) < fence && !atomic_load(&g_vk.lost)) {
        if (atomic_load(&g_vk.tl_submitted) < fence) flush_locked();   // committed by another thread after the look above: batched, nobody else would hand it over
        uint64_t el = now_ns() - t0;
        if (timeout_ns != UINT64_MAX && el >= timeout_ns) break;
        { static uint64_t said; if (el > 8000000000ull && now_ns() - said > 8000000000ull) { said = now_ns(); uint64_t gv = vk_tl_value();
            if (atomic_load(&g_vk.lost)) break;
            int pend = 0, st[8] = {0}; for (int k = 0; k < g_norder; k++) { pend += g_slot[g_order[k]].state == S_PENDING; if (k < 8) st[k] = g_slot[g_order[k]].state; }
            VKRED("a wait for fence %llu has lasted %.0f s: done %llu, submitted %llu, assigned %llu, the GPU's timeline %llu, recording slot %d, %d orders, %d pending, states %d %d %d %d", (unsigned long long)fence, el / 1e9, (unsigned long long)atomic_load(&g_vk.tl_done), (unsigned long long)atomic_load(&g_vk.tl_submitted), (unsigned long long)atomic_load(&g_vk.tl_assigned), (unsigned long long)gv, g_cur, g_norder, pend, st[0], st[1], st[2], st[3]);
            if (el > 15000000000ull) { static int snapshot; if (!snapshot) { snapshot = 1; vk_report_checkpoints(); } } } }
        DWORD ms = timeout_ns == UINT64_MAX ? 100 : (DWORD)((timeout_ns - el) / 1000000 + 1);
        SleepConditionVariableSRW(cv, &g_lk, ms < 100 ? ms : 100, 0);
        resumes++;
    }
    if (g_target_wake) g_fence_waiters[bucket]--;
    wait_line h = {0};
    if (g_wait_trace) h = *wait_history(fence);
    ReleaseSRWLockExclusive(&g_lk);
    uint64_t end = now_ns(), w = end - t0;
    atomic_fetch_add(&g_t_gpuwait, w);
    if (w > 200000) wait_note(w);
    if (g_target_wake || g_wait_trace) {
        atomic_fetch_add(&g_nr_wait,1); atomic_fetch_add(&g_nr_resume,resumes);
        if (w > 12000000 && h.value == fence && h.submit <= h.seen && h.seen <= h.effects && h.effects <= end) {
            uint64_t a = h.submit > t0 ? h.submit : t0, b = h.seen > a ? h.seen : a, c = h.effects > b ? h.effects : b;
            VKLOG("fence_time %llu wait %.3f ms, pre_submit %.3f, queue_to_seen %.3f, effects %.3f, resume %.3f, wakes %u",
              (unsigned long long)fence, w/1e6,(a-t0)/1e6,(b-a)/1e6,(c-b)/1e6,(end-c)/1e6,resumes);
        }
    }
    return !atomic_load(&g_vk.lost) && atomic_load(&g_vk.tl_done) >= fence;
}
void vks_finish(void) { vks_flush(); vks_wait(atomic_load(&g_vk.tl_assigned), UINT64_MAX); }

void vks_stats(uint64_t *subs, uint64_t *qsubs, uint64_t *empty, uint64_t *posted) {
    *subs = atomic_load(&g_subs); *qsubs = atomic_load(&g_qsubs); *empty = atomic_load(&g_empty); *posted = atomic_load(&g_posted);
}

// ---------- One-shot command buffers (bring-up, readbacks, tests) on a slot of their own, ordered with everything else ----------
static __thread int t_once = -1;
int vks_owner(void) { return t_once >= 0 ? t_once : cur_here() ? g_cur : -1; }   // the slot this thread records into (-1 = none): staging allocations belong to it
VkCommandBuffer vk_once_begin(void) {
    AcquireSRWLockExclusive(&g_lk); t_once = slot_take(); release_submitter();
    return g_slot[t_once].main;
}
int vk_once_end(VkCommandBuffer cb) {
    (void)cb;
    AcquireSRWLockExclusive(&g_lk); uint64_t v = commit_locked(t_once); t_once = -1; flush_locked(); ReleaseSRWLockExclusive(&g_lk);
    int ok = vks_wait(v, 20000000000ull);
    if (!ok) VKRED("one-shot submission %llu did not complete in 20 s", (unsigned long long)v);
    return ok ? 0 : -1;
}
