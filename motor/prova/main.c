#include <dlfcn.h>
#include <stdio.h>
#include <unistd.h>
int main(){setvbuf(stdout,0,_IONBF,0);void*h=dlopen("liboifusion.so",2);if(!h){puts(dlerror());return 1;}int r=((int(*)(void))dlsym(h,"testa"))();printf("resultado=%d\n",r);_exit(r);}
