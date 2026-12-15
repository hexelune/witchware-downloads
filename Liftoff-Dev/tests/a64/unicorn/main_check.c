/* SwitchRecomp - Copyright 2026 MZ Labs. Licensed under the GNU Affero General Public License v3.0, see LICENSE.txt and NOTICE.txt. */
#include <stdio.h>
#include <string.h>
#include "gen.c"   /* the generated cases, found through -I <outdir> */
static void fpcr_changed(CPU* c){ (void)c; }
int main(void){ static CPU cpu; CPU* c=&cpu; static u8 mem[0x1000]; static RtAPI rt; rt.fpcr_changed=fpcr_changed; int bad=0, und=0;
  { unsigned mx=0x1F80; if(FPCR&(1u<<24)) mx|=0x8040; static const unsigned rm[4]={0,0x4000,0x2000,0x6000}; mx|=rm[(FPCR>>22)&3]; __asm__ volatile("ldmxcsr %0"::"m"(mx)); }
  for(int i=0;i<NK;i++){ const Case* k=&K[i]; memset(c,0,sizeof *c); c->rt=&rt; c->fpcr=FPCR;
    for(int r=0;r<32;r++) c->x[r]=k->x[r];
    for(int r=0;r<32;r++){ c->v[r].d[0]=k->v[r][0]; c->v[r].d[1]=k->v[r][1]; }
    c->n=k->nzcv>>31&1; c->z=k->nzcv>>30&1; c->cf=k->nzcv>>29&1; c->vf=k->nzcv>>28&1; undef_hit=0;
    
#if HAVE_MEM
    memset(mem,0,sizeof mem); memcpy(mem+WIN_LO,k->mi,WIN_N);
    GF[i](c,mem-DATA_BASE);
#else
    GF[i](c,mem-0x10000);
#endif
    if(undef_hit){ und++; continue; }
    int diff=0; char why[400]; why[0]=0;
    for(int r=0;r<32;r++) if(c->x[r]!=k->xo[r]){ diff=1; snprintf(why,sizeof why,"x%d got %llx want %llx",r,(unsigned long long)c->x[r],(unsigned long long)k->xo[r]); break; }
    if(!diff) for(int r=0;r<32;r++) if(c->v[r].d[0]!=k->vo[r][0] || c->v[r].d[1]!=k->vo[r][1]){ diff=1;
      snprintf(why,sizeof why,"v%d got %016llx%016llx want %016llx%016llx (in %016llx%016llx)",r,(unsigned long long)c->v[r].d[1],(unsigned long long)c->v[r].d[0],(unsigned long long)k->vo[r][1],(unsigned long long)k->vo[r][0],(unsigned long long)k->v[r][1],(unsigned long long)k->v[r][0]); break; }
#if HAVE_MEM
    if(!diff && memcmp(mem+WIN_LO,k->mo,WIN_N)){ diff=1; int b=0; while(mem[WIN_LO+b]==k->mo[b]) b++; snprintf(why,sizeof why,"memory differs at +%d: got %02x want %02x",b+WIN_LO-0x800,mem[WIN_LO+b],k->mo[b]); }
#endif
    u32 nz=(c->n<<31)|(c->z<<30)|(c->cf<<29)|(c->vf<<28);
    if(!diff && nz!=k->no){ diff=1; snprintf(why,sizeof why,"nzcv got %x want %x",nz,k->no); }
    if(!diff && ((c->fpsr>>27)&1)!=k->qc && k->qc){ diff=1; snprintf(why,sizeof why,"QC not set"); }
    if(diff){ bad++; printf("%08x %s\n",k->w,why); } }
  fprintf(stderr,"%d cases, %d mismatches, %d undef\n",NK,bad,und); return 0; }
