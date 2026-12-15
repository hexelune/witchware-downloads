/* Output queue latency rules: digital silence above twice the reserve is skipped, real samples never are, and the
   low latency reserve settles the queue near its own size. cc -O1 -Iruntime tests/test_audio_queue.c -lm */
#include <assert.h>
#include <stdio.h>
#include "audio_queue.h"

static float block[240*2];

static void push_block(SwrAudioQueue* q, float value){
  for(int i=0;i<240*2;i++) block[i]=value;
  assert(swr_aq_push(q,block,240)==240);
}

int main(void){
  float out[240*2];
  SwrAudioQueue q;

  /* 300 ms of silence ahead of a stream, then a steady 5 ms per 5 ms producer */
  assert(swr_aq_init(&q,48000));
  q.reserve=1440; q.prime=960;
  for(int i=0;i<60;i++) push_block(&q,0);
  for(int tick=0;tick<400;tick++){ push_block(&q,.25f); swr_aq_render(&q,out,240,1); }
  printf("silence backlog: %u frames queued, %llu skipped\n",q.count,(unsigned long long)q.skipped);
  assert(q.count<=2*1440+240);
  assert(q.skipped>=60*240-2*1440-240);
  assert(q.accepted-q.consumed==q.count);
  swr_aq_free(&q);

  /* real samples are never skipped, even far above the reserve */
  assert(swr_aq_init(&q,48000));
  q.reserve=1440; q.prime=960;
  for(int i=0;i<60;i++) push_block(&q,.5f);
  for(int tick=0;tick<10;tick++) swr_aq_render(&q,out,240,1);
  assert(q.skipped==0);
  printf("music backlog: %u frames queued, none skipped\n",q.count);
  swr_aq_free(&q);

  /* default reserve keeps the original 100 ms behaviour */
  assert(swr_aq_init(&q,48000));
  assert(q.reserve==4800 && q.prime==2400);
  for(int tick=0;tick<2000;tick++){ push_block(&q,.25f); swr_aq_render(&q,out,240,1); }
  printf("default reserve: %u frames queued\n",q.count);
  assert(q.count>=4000 && q.count<=5600);
  swr_aq_free(&q);

  /* a backlog of real samples (a device that stalled, then a producer that caught up) is worked off by running at
     most 5 % fast, instead of staying as latency; a steady queue is never sped up */
  assert(swr_aq_init(&q,48000));
  q.reserve=1440; q.prime=960;
  for(int i=0;i<190;i++) push_block(&q,.25f);                 /* 950 ms queued */
  double fastest=0;
  for(int tick=0;tick<8000;tick++){                           /* 40 s of 5 ms per 5 ms */
    push_block(&q,.25f); swr_aq_render(&q,out,240,1); if(q.rate>fastest) fastest=q.rate; }
  fprintf(stderr,"backlog: %u frames left, fastest rate %.4f, %llu underrun frames\n",q.count,fastest,(unsigned long long)q.underrun_frames);
  assert(q.count<=3*1440+240 && fastest<=1.0501 && fastest>1.02 && q.underrun_frames==0);
  double before=q.rate;
  for(int tick=0;tick<2000;tick++){ push_block(&q,.25f); swr_aq_render(&q,out,240,1); assert(q.rate<=1.0001); }
  assert(before>0.9);
  swr_aq_free(&q);

  /* Diagnostics distinguish an empty queue from backpressure without changing sample accounting. */
  assert(swr_aq_init(&q,240));
  q.prime=1;
  push_block(&q,.25f);
  assert(swr_aq_push(&q,block,240)==0 && q.producer_waits==1);
  swr_aq_render(&q,out,240,0);
  swr_aq_render(&q,out,240,0);
  assert(q.underrun_frames>=240 && q.accepted==q.consumed && q.skipped==0);
  swr_aq_free(&q);

  puts("audio queue: ok");
  return 0;
}
