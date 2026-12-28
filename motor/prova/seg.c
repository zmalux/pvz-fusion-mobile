#define _GNU_SOURCE
#include <signal.h>
#include <stdio.h>
#include <dlfcn.h>
#include <ucontext.h>
#include <unistd.h>
static void um(const char*n,unsigned long p){Dl_info d={0};dladdr((void*)p,&d);const char*f=d.dli_fname;if(f)for(const char*c=f;*c;c++)if(*c=='/')f=c+1;printf("%s %s+%lx (%s)\n",n,f?f:"jit",p-(unsigned long)d.dli_fbase,d.dli_sname?d.dli_sname:"");}
static void h(int s,siginfo_t*i,void*c){ucontext_t*u=c;printf("sinal %d em %p\n",s,i->si_addr);um("pc",u->uc_mcontext.pc);um("lr",u->uc_mcontext.regs[30]);for(int k=0;k<9;k++)printf("x%d=%llx ",k,u->uc_mcontext.regs[k]);puts("");
unsigned long*f=(void*)u->uc_mcontext.regs[29];for(int k=0;k<20&&(unsigned long)f>65536;k++){um(" #",f[1]);unsigned long*g=(void*)f[0];if(g<=f)break;f=g;}_exit(9);}
__attribute__((visibility("default"))) void oi_arma(void){struct sigaction a={0};a.sa_sigaction=h;a.sa_flags=SA_SIGINFO|SA_ONSTACK;sigaction(11,&a,0);sigaction(7,&a,0);sigaction(4,&a,0);}
