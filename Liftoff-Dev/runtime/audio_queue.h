/* SwitchRecomp by MZ Labs, Copyright 2026 MZ Labs. AGPL-3.0, see LICENSE.txt and NOTICE.txt. */
#ifndef SWR_AUDIO_QUEUE_H
#define SWR_AUDIO_QUEUE_H
#include <stdlib.h>
#include <stdint.h>
#include <math.h>
#include <string.h>

/* one continuous source timeline, interpolation across IPC packets included. frames that don't fit yet stay with
   the producer */
/* the most playback may speed up while it works off a backlog (pitch +0.85 semitone at most) */
#define SWR_AQ_CATCH_UP 0.05

typedef struct {
  float* pcm;
  unsigned capacity,head,count,waiting;
  uint64_t accepted,consumed;
  double phase,rate;
  float previous[2],envelope;
  int primed;
  unsigned reserve,prime;   /* adaptive reserve and start threshold, frames (4800/2400 by default) */
  uint64_t skipped;         /* digital silence dropped above twice the reserve */
  uint64_t underrun_frames, producer_waits;
} SwrAudioQueue;

static int swr_aq_init(SwrAudioQueue* q,unsigned capacity){
  memset(q,0,sizeof *q); q->pcm=calloc((size_t)capacity*2,sizeof(float));
  q->capacity=q->pcm?capacity:0; q->rate=1; q->reserve=4800; q->prime=2400; return q->pcm!=NULL;
}
static void swr_aq_free(SwrAudioQueue* q){ free(q->pcm); memset(q,0,sizeof *q); }
static unsigned swr_aq_push(SwrAudioQueue* q,const float* pcm,unsigned frames){
  unsigned take=q->capacity-q->count; if(take>frames) take=frames;
  if(take<frames) q->producer_waits++;
  for(unsigned i=0;i<take;i++){
    unsigned at=(q->head+q->count+i)%q->capacity;
    for(unsigned ch=0;ch<2;ch++){ float x=pcm[i*2+ch]; q->pcm[at*2+ch]=isfinite(x)?x:0; }
  }
  q->count+=take; q->accepted+=take; return take;
}
/* Only the suffix beyond the longest stream read is known padding.
   Use buffered audio before inserting that gap into live playback.
   Keep the last half-prime as jitter protection. Never inspect samples
   to decide whether there is padding: intentional silence is content. */
static unsigned swr_aq_live_frames(const SwrAudioQueue* q,unsigned frames,unsigned valid,int smooth){
  if(valid>=frames || !smooth || !q->primed || !q->prime) return frames;
  unsigned floor=q->prime/2;
  if(q->count<=floor) return frames;
  unsigned available=q->count-floor;
  return frames-valid<=available ? valid : frames-available;
}
static void swr_aq_pop(SwrAudioQueue* q){
  q->previous[0]=q->pcm[q->head*2]; q->previous[1]=q->pcm[q->head*2+1];
  q->head=(q->head+1)%q->capacity; q->count--; q->consumed++;
}
static void swr_aq_render(SwrAudioQueue* q,float* out,unsigned frames,int smooth){
  /* 100ms is the adaptive reserve. a producer giving half real time ends up around half speed. A backlog of real
     samples (the device stalled for a while, then the producer caught up) used to stay for the whole session as
     latency, up to the queue's second; above three reserves playback now runs up to 5 % faster until it is gone */
  /* digital silence queued beyond twice the reserve is only delay (a renderer that ran ahead before a stream
     opened): it goes without being heard, real samples are never dropped */
  while(q->count>2*q->reserve && q->pcm[q->head*2]==0 && q->pcm[q->head*2+1]==0){ swr_aq_pop(q); q->skipped++; }
  double target=smooth?(double)q->count/(double)q->reserve:1.0;
  if(target>1) target=1; if(target<.02) target=.02;
  if(smooth && q->count>3*q->reserve){
    double excess=(double)(q->count-3*q->reserve)/(6.0*q->reserve); if(excess>1) excess=1;
    target=1+SWR_AQ_CATCH_UP*excess;
  }
  if(!smooth) q->rate=1;
  for(unsigned i=0;i<frames;i++){
    if(!q->primed){
      q->waiting++;
      if(q->count && (q->count>=q->prime || q->waiting>=q->prime)){
        swr_aq_pop(q); q->primed=1; q->envelope=1; q->rate=target;
      } else { out[i*2]=out[i*2+1]=0; continue; }
    }
    if(!q->count){
      q->underrun_frames++;
      /* a real stall can't give future samples, so fade the held end to silence without moving the source cursor
         and pick that cursor back up after */
      out[i*2]=q->previous[0]*q->envelope;
      out[i*2+1]=q->previous[1]*q->envelope;
      q->envelope-=1.f/240.f; if(q->envelope<0) q->envelope=0; continue;
    }
    if(q->envelope<1){
      q->envelope+=1.f/240.f; if(q->envelope>1) q->envelope=1;
      out[i*2]=q->previous[0]*q->envelope; out[i*2+1]=q->previous[1]*q->envelope;
      continue;
    }
    for(unsigned ch=0;ch<2;ch++) out[i*2+ch]=q->previous[ch]+(q->pcm[q->head*2+ch]-q->previous[ch])*(float)q->phase;
    q->rate+=(target-q->rate)*.0005;
    q->phase+=q->rate;
    while(q->phase>=1 && q->count){ q->phase-=1; swr_aq_pop(q); }   /* above rate 1 a frame can use up two source frames */
  }
}
#endif
