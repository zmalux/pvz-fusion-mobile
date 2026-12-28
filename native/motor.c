// Liga o .NET (CoreCLR oficial para Android) dentro do jogo e chama o mod.
#include <dirent.h>
#include <dlfcn.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#include "motor.h"

typedef int (*InicializaFn)(const char *, const char *, int, const char **, const char **, void **, unsigned *);
typedef int (*DelegadoFn)(void *, unsigned, const char *, const char *, const char *, void **);

// Lista "a.dll:b.dll:..." de uma pasta, para o .NET saber o que pode carregar.
static char *lista_dlls(const char *pasta) {
    DIR *d = opendir(pasta);
    if (!d) return NULL;
    size_t usado = 0, tam = 1 << 16;
    char *s = malloc(tam);
    struct dirent *e;
    while (s && (e = readdir(d))) {
        size_t n = strlen(e->d_name);
        if (n < 5 || strcmp(e->d_name + n - 4, ".dll") != 0) continue;
        size_t precisa = strlen(pasta) + n + 3;
        if (usado + precisa > tam) {
            char *maior = realloc(s, tam = (tam + precisa) * 2);
            if (!maior) { free(s); s = NULL; break; }
            s = maior;
        }
        usado += (size_t)sprintf(s + usado, "%s%s/%s", usado ? ":" : "", pasta, e->d_name);
    }
    closedir(d);
    if (s && !usado) { free(s); s = NULL; }
    return s;
}

static void *g_host;
static unsigned g_dominio;
static DelegadoFn g_delegado;

int motor_abre(const char *dlls, const char *nativas, const char *dados) {
    // Ver online/LEIA.md: sem isto o .NET 11 fechou nos testes em ARM64 emulado.
    setenv("DOTNET_EnableArm64Rcpc2", "0", 1);
    setenv("DOTNET_EnableDiagnostics", "0", 1); // nada de porta de depuracao aberta no celular
    setenv("DOTNET_gcServer", "0", 1);
    setenv("DOTNET_gcConcurrent", "0", 1);
    setenv("DOTNET_GCRegionRange", "0x400000000", 1); // 16 GB de enderecos: o padrao, 256 GB, pode nao caber no celular
    setenv("DOTNET_TieredPGO", "0", 1);              // medir cada metodo dobrava o tempo de abrir
    setenv("DOTNET_EnableWriteXorExecute", "0", 0);  // memoria de JIT comum, que o Android libera para apps
    setenv("HOME", dados, 0);
    setenv("TMPDIR", dados, 0);

    // O .NET procura a System.Private.CoreLib.dll e a libclrjit.so na pasta de onde a libcoreclr.so foi aberta.
    // A pasta nativa do APK so aceita .so, entao as duas .so vao junto com as DLLs.
    char caminho[640];
    snprintf(caminho, sizeof caminho, "%s/libcoreclr.so", dlls);
    void *clr = dlopen(caminho, RTLD_NOW | RTLD_GLOBAL);
    if (!clr) { escreve("Nao abri o .NET: %s", dlerror()); return 1; }
    InicializaFn inicializa = (InicializaFn)dlsym(clr, "coreclr_initialize");
    g_delegado = (DelegadoFn)dlsym(clr, "coreclr_create_delegate");
    char *lista = lista_dlls(dlls);
    if (!inicializa || !g_delegado || !lista) { escreve("Faltam arquivos do .NET em %s", dlls); free(lista); return 2; }

    char pastas[1024];
    snprintf(pastas, sizeof pastas, "%s/:%s/", nativas, dlls);
    const char *chaves[] = { "TRUSTED_PLATFORM_ASSEMBLIES", "NATIVE_DLL_SEARCH_DIRECTORIES", "APP_PATHS", "APP_CONTEXT_BASE_DIRECTORY",
                             "RUNTIME_IDENTIFIER", "System.Globalization.Invariant", "System.GC.Concurrent" };
    const char *valores[] = { lista, pastas, dlls, dlls, "android-arm64", "true", "false" };
    int r = inicializa(dlls, "fusion", (int)(sizeof chaves / sizeof *chaves), chaves, valores, &g_host, &g_dominio);
    free(lista);
    if (r < 0) { escreve("O .NET nao ligou: 0x%x", (unsigned)r); return 3; }
    escreve(".NET ligado.");
    return 0;
}

int motor_chama(const char *dll, const char *tipo, const char *metodo, const char *dados) {
    int (*alvo)(const char *) = NULL;
    int r = g_delegado(g_host, g_dominio, dll, tipo, metodo, (void **)&alvo);
    if (r < 0 || !alvo) { escreve("Nao achei %s.%s em %s: 0x%x", tipo, metodo, dll, (unsigned)r); return 4; }
    return alvo(dados) == 0 ? 0 : 5;
}
