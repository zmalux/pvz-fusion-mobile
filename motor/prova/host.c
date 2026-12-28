#include <dlfcn.h>
#include <stdio.h>
#include <stdlib.h>
#include <stdarg.h>
#include <unistd.h>
#include "motor.h"
void escreve(const char*f,...){va_list a;va_start(a,f);vprintf(f,a);va_end(a);puts("");}
__attribute__((visibility("default"))) void oi_registra(const char*t){puts(t);}
__attribute__((visibility("default"))) int testa(void){void*h=dlopen("libil2cpp.so",2);if(!h){puts(dlerror());return 1;}
((void(*)(const char*))dlsym(h,"il2cpp_set_data_dir"))("/data/g/il2cpp");printf("il2cpp_init=%d\n",((int(*)(const char*))dlsym(h,"il2cpp_init"))("IL2CPP Root Domain"));
return motor_liga("/data/m","/data/clr","/data/dados",getenv("DLL"),getenv("TIPO"));}
