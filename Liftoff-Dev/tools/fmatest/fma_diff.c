/* Differential test: the module's FMA paths (built without -mfma, as setup builds the module) against hardware FMA */
#include "cpu.h"
#include "cpu_helpers.c"
#include <stdio.h>
#include <stdlib.h>
__attribute__((target("fma"))) static float ref32(float a,float b,float c){ return __builtin_fmaf(a,b,c); }
__attribute__((target("fma"))) static double ref64(double a,double b,double c){ return __builtin_fma(a,b,c); }
static unsigned long long s=0x9E3779B97F4A7C15ull;
static unsigned long long rnd(void){ s^=s<<13; s^=s>>7; s^=s<<17; return s; }
static float rf(int mode){ unsigned u=(unsigned)rnd();
  if(mode==0){ u=(u&0x807FFFFFu)|((unsigned)(100+rnd()%55)<<23); }          /* normal values, exponents near 1 */
  else if(mode==1){ /* anything incl. subnormal/inf/nan */ }
  float f; memcpy(&f,&u,4); return f; }
static double rd(int mode){ unsigned long long u=rnd();
  if(mode==0) u=(u&0x800FFFFFFFFFFFFFull)|((unsigned long long)(1000+rnd()%47)<<52);
  double d; memcpy(&d,&u,8); return d; }
static int same32(float x,float y){ unsigned a,b; memcpy(&a,&x,4); memcpy(&b,&y,4); if(x!=x && y!=y) return 1; return a==b; }
static int same64(double x,double y){ unsigned long long a,b; memcpy(&a,&x,8); memcpy(&b,&y,8); if(x!=x && y!=y) return 1; return a==b; }
int main(int argc,char**argv){
  long n=argc>1? atol(argv[1]) : 20000000; if(argc>2) swr_fma_hw=atoi(argv[2]); printf("swr_fma_hw=%d: ",swr_fma_hw);
  long badswn=0,badsw=0,bad32=0,badm=0,badv=0,bad64=0,canc32=0,cancb32=0,canc64=0,cancb64=0; float ex[3]={0}; int shown=0;
  for(long i=0;i<n;i++){
    int mode= i%10==9? 1 : 0;
    float a=rf(mode), b=rf(mode), c=rf(mode);
    if(i%4==1){ c=-(float)((double)a*(double)b); unsigned u; memcpy(&u,&c,4); u+= (unsigned)(rnd()%5)-2; memcpy(&c,&u,4); canc32++; }  /* cancellation */
    float r=ref32(a,b,c), x=fp_fma32(a,b,c), m=FMLA32(c,a,b);
    if(!same32(r,x)){ bad32++; if(i%4==1) cancb32++; if(shown<3){ ex[0]=a; ex[1]=b; ex[2]=c; shown++; printf("f32 a=%a b=%a c=%a ref=%a got=%a\n",a,b,c,r,x); } }
    if(!same32(r,m) && !(r!=r)) badm++;
    { CPU cpu; memset(&cpu,0,sizeof cpu); cpu.v[0].f[0]=c; cpu.v[1].f[0]=a; cpu.v[2].f[0]=b; v_fmla32(&cpu,0,1,2,1,0); if(!same32(r,cpu.v[0].f[0]) && !(r!=r)) badv++; }
    double A=rd(mode), B=rd(mode), C=rd(mode);
    if(i%4==1){ C=-(A*B); unsigned long long u; memcpy(&u,&C,8); u+=(rnd()%5)-2; memcpy(&C,&u,8); canc64++; }
    double R=ref64(A,B,C), X=fp_fma64(A,B,C), W=fma_sw64_(A,B,C);
    if(!same64(R,X)){ bad64++; if(i%4==1) cancb64++; }
    if(!same64(R,W) && !(R!=R)){ if(mode==0) badswn++; badsw++; if(badsw<4) printf("sw64 a=%a b=%a c=%a ref=%a got=%a\n",A,B,C,R,W); }
  }
  /* edge cases: signed zeros, infinities, subnormals, huge/tiny exponents, exact cancellation */
  { float E[]={0.0f,-0.0f,1.0f,-1.0f,1e-45f,-1e-45f,1.17549435e-38f,3.4e38f,-3.4e38f,__builtin_inff(),-__builtin_inff(),1.5f,0x1p-149f,0x1.fffffep127f};
    int ne=sizeof E/sizeof *E; long edge=0;
    for(int x=0;x<ne;x++) for(int y=0;y<ne;y++) for(int z=0;z<ne;z++){ float r=ref32(E[x],E[y],E[z]);
      if(!same32(r,fp_fma32(E[x],E[y],E[z]))) { edge++; if(edge<4) printf("edge32 %a %a %a ref %a got %a\n",E[x],E[y],E[z],r,fp_fma32(E[x],E[y],E[z])); } }
    double D[]={0.0,-0.0,1.0,-1.0,4.9e-324,-4.9e-324,2.2250738585072014e-308,1.7e308,-1.7e308,__builtin_inf(),-__builtin_inf(),1.5,0x1p-1074,0x1p600,0x1p-600,0x1.fffffffffffffp1023};
    int nd=sizeof D/sizeof *D; long edge64=0;
    for(int x=0;x<nd;x++) for(int y=0;y<nd;y++) for(int z=0;z<nd;z++){ double r=ref64(D[x],D[y],D[z]);
      if(!same64(r,fma_sw64_(D[x],D[y],D[z])) && !(r!=r)) { edge64++; if(edge64<6) printf("edge64sw %a %a %a ref %a got %a\n",D[x],D[y],D[z],r,fma_sw64_(D[x],D[y],D[z])); } }
    printf("edge cases: f32 %ld of %d differ, f64 software %ld of %d differ\n",edge,ne*ne*ne,edge64,nd*nd*nd); }
  printf("%ld cases: fp_fma32 %ld differ (%ld of %ld cancellations), FMLA32 macro %ld, v_fmla32 %ld; fp_fma64 %ld differ (%ld of %ld cancellations); software fma64 %ld differ (%ld in the normal range)\n",
         n,bad32,cancb32,canc32,badm,badv,bad64,cancb64,canc64,badsw,badswn);
  return 0; }
