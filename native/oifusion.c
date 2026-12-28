// Carregador do Oi Fusion.
//
// Faz duas trocas de ponteiro em memoria de dados:
//   1. o "dlsym" que o libunity.so importa, para saber quando o il2cpp ficou pronto;
//   2. o ponteiro de GameAPP.Update, para rodar na thread do jogo.
// No primeiro quadro em que os arquivos do mod estao prontos, liga o motor (motor.c).
// Se qualquer passo falhar, o jogo continua como se o mod nao existisse.
#include <android/log.h>
#include <dlfcn.h>
#include <elf.h>
#include <jni.h>
#include <link.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>

#include "motor.h"

#define EXPORTA __attribute__((visibility("default")))

enum { ESPERANDO = 0, IL2CPP_PRONTO = 1, MOD_LIGADO = 2, FALHOU = -1, MOD_FALHOU = -2 };

static FILE *g_log;
static _Atomic int g_estado = ESPERANDO;
static _Atomic int g_quadros;

static void grava(const char *texto) {
    __android_log_write(ANDROID_LOG_INFO, "OiFusion", texto);
    if (!g_log) return;
    struct timespec agora;
    struct tm hora;
    clock_gettime(CLOCK_REALTIME, &agora);
    localtime_r(&agora.tv_sec, &hora);
    fprintf(g_log, "[%02d:%02d:%02d.%03ld] %s\n", hora.tm_hour, hora.tm_min, hora.tm_sec,
            agora.tv_nsec / 1000000, texto);
    fflush(g_log);
}

void escreve(const char *formato, ...) {
    char texto[512];
    va_list args;
    va_start(args, formato);
    vsnprintf(texto, sizeof texto, formato, args);
    va_end(args);
    grava(texto);
}

// O registro do mod em C#. Sem limite de tamanho, para um erro sair inteiro.
EXPORTA void oi_registra(const char *texto) { grava(texto); }

// ---------------------------------------------------------------- motor

static _Atomic int g_arquivos_prontos;
static char g_dlls[512], g_nativas[512], g_dados[512], g_marca[600];
static int g_tentativa;

static double agora_s(void) {
    struct timespec t;
    clock_gettime(CLOCK_MONOTONIC, &t);
    return (double)t.tv_sec + (double)t.tv_nsec / 1e9;
}

// A marca diz quantas vezes seguidas o jogo fechou enquanto o mod ligava.
static int le_marca(void) {
    int n = 0;
    FILE *f = fopen(g_marca, "re");
    if (f) { if (fscanf(f, "%d", &n) != 1) n = 0; fclose(f); }
    return n;
}

static void poe_marca(int n) {
    FILE *f = fopen(g_marca, "we");
    if (f) { fprintf(f, "%d", n); fflush(f); fsync(fileno(f)); fclose(f); }
}

// Depois destes quadros o mod e considerado estavel e a marca sai.
enum { QUADROS_ATE_ESTAVEL = 600 };
static int g_ligado_no_quadro;

static void liga_mod(int quadro) {
    g_tentativa = le_marca();
    if (g_tentativa >= 2) {
        escreve("O mod fechou o jogo nas duas ultimas vezes. Desta vez o jogo abre sem ele.");
        unlink(g_marca);
        atomic_store(&g_estado, MOD_FALHOU);
        return;
    }
    poe_marca(g_tentativa + 1);
    if (g_tentativa) {
        // Na segunda tentativa, o caminho mais conservador: nada pre-compilado e memoria de codigo dupla.
        escreve("Segunda tentativa, no modo seguro (demora mais para abrir).");
        setenv("DOTNET_ReadyToRun", "0", 1);
        setenv("DOTNET_EnableWriteXorExecute", "1", 1);
    }
    double inicio = agora_s();
    int r = motor_liga(g_dlls, g_nativas, g_dados, "Motor", "Fusion.Ligacao");
    escreve("Motor: resultado %d em %.1f s", r, agora_s() - inicio);
    if (r != 0) {
        unlink(g_marca); // falhou sem derrubar o jogo
        atomic_store(&g_estado, MOD_FALHOU);
        return;
    }
    g_ligado_no_quadro = quadro;
    atomic_store(&g_estado, MOD_LIGADO);
}

// ---------------------------------------------------------------- il2cpp

// So o comeco de MethodInfo, igual em toda versao 2022.3 (metadados 31).
typedef struct {
    void *methodPointer;
    void *virtualMethodPointer;
} MethodInfo;

typedef void (*UpdateFn)(void *self, const MethodInfo *metodo);
static UpdateFn g_update_original;

static void update_do_mod(void *self, const MethodInfo *metodo) {
    int quadro = atomic_fetch_add_explicit(&g_quadros, 1, memory_order_relaxed);
    if (quadro == 0) escreve("Primeiro quadro do jogo.");
    int estado = atomic_load_explicit(&g_estado, memory_order_relaxed);
    if (estado == IL2CPP_PRONTO && atomic_load(&g_arquivos_prontos)) {
        liga_mod(quadro);
    } else if (estado == MOD_LIGADO && g_ligado_no_quadro && quadro - g_ligado_no_quadro > QUADROS_ATE_ESTAVEL) {
        g_ligado_no_quadro = 0;
        unlink(g_marca);
        escreve("O mod esta estavel.");
    }
    g_update_original(self, metodo);
}

static void *(*real_dlsym)(void *, const char *);
static void *g_il2cpp;

static void prepara_jogo(void) {
#define PEGA(tipo, nome, ...) tipo (*nome)(__VA_ARGS__) = real_dlsym(g_il2cpp, #nome)
    PEGA(void *, il2cpp_domain_get, void);
    PEGA(void **, il2cpp_domain_get_assemblies, void *, size_t *);
    PEGA(void *, il2cpp_assembly_get_image, void *);
    PEGA(const char *, il2cpp_image_get_name, void *);
    PEGA(void *, il2cpp_class_from_name, void *, const char *, const char *);
    PEGA(MethodInfo *, il2cpp_class_get_method_from_name, void *, const char *, int);
#undef PEGA
    if (!il2cpp_domain_get || !il2cpp_domain_get_assemblies || !il2cpp_assembly_get_image ||
        !il2cpp_image_get_name || !il2cpp_class_from_name || !il2cpp_class_get_method_from_name) {
        escreve("Falta uma funcao do il2cpp; o jogo segue sem o mod.");
        atomic_store(&g_estado, FALHOU);
        return;
    }

    size_t total = 0;
    void **lista = il2cpp_domain_get_assemblies(il2cpp_domain_get(), &total);
    MethodInfo *update = NULL;
    for (size_t i = 0; i < total && !update; i++) {
        void *imagem = il2cpp_assembly_get_image(lista[i]);
        if (strcmp(il2cpp_image_get_name(imagem), "Assembly-CSharp.dll") != 0) continue;
        void *classe = il2cpp_class_from_name(imagem, "", "GameAPP");
        if (classe) update = il2cpp_class_get_method_from_name(classe, "Update", 0);
    }
    if (!update || !update->methodPointer) {
        escreve("Nao achei GameAPP.Update; o jogo segue sem o mod.");
        atomic_store(&g_estado, FALHOU);
        return;
    }

    g_update_original = (UpdateFn)update->methodPointer;
    if (update->virtualMethodPointer == update->methodPointer)
        update->virtualMethodPointer = (void *)update_do_mod;
    update->methodPointer = (void *)update_do_mod;
    escreve("il2cpp pronto: %zu bibliotecas do jogo, GameAPP.Update ligado.", total);
    atomic_store(&g_estado, IL2CPP_PRONTO);
}

static int (*real_init)(const char *);
static int (*real_init_utf16)(const uint16_t *);

static int nosso_init(const char *dominio) {
    int r = real_init(dominio);
    prepara_jogo();
    return r;
}

static int nosso_init_utf16(const uint16_t *dominio) {
    int r = real_init_utf16(dominio);
    prepara_jogo();
    return r;
}

static void *nosso_dlsym(void *biblioteca, const char *nome) {
    void *achado = real_dlsym(biblioteca, nome);
    if (!achado || !nome) return achado;
    if (strcmp(nome, "il2cpp_init") == 0) {
        g_il2cpp = biblioteca;
        real_init = (int (*)(const char *))achado;
        return (void *)nosso_init;
    }
    if (strcmp(nome, "il2cpp_init_utf16") == 0) {
        g_il2cpp = biblioteca;
        real_init_utf16 = (int (*)(const uint16_t *))achado;
        return (void *)nosso_init_utf16;
    }
    return achado;
}

// ------------------------------------------- troca do import em libunity

static int troca_import(struct dl_phdr_info *info, size_t tamanho, void *ok) {
    (void)tamanho;
    if (!info->dlpi_name) return 0;
    const char *barra = strrchr(info->dlpi_name, '/');
    if (strcmp(barra ? barra + 1 : info->dlpi_name, "libunity.so") != 0) return 0;

    const ElfW(Dyn) *dinamico = NULL;
    uintptr_t relro_inicio = 0, relro_fim = 0;
    for (int i = 0; i < info->dlpi_phnum; i++) {
        const ElfW(Phdr) *p = &info->dlpi_phdr[i];
        if (p->p_type == PT_DYNAMIC) dinamico = (const ElfW(Dyn) *)(info->dlpi_addr + p->p_vaddr);
        if (p->p_type == PT_GNU_RELRO) {
            relro_inicio = info->dlpi_addr + p->p_vaddr;
            relro_fim = relro_inicio + p->p_memsz;
        }
    }
    if (!dinamico) return 1;

    const ElfW(Sym) *simbolos = NULL;
    const char *nomes = NULL;
    const ElfW(Rela) *saltos = NULL;
    size_t bytes = 0;
    for (const ElfW(Dyn) *d = dinamico; d->d_tag != DT_NULL; d++) {
        if (d->d_tag == DT_SYMTAB) simbolos = (const void *)(info->dlpi_addr + d->d_un.d_ptr);
        if (d->d_tag == DT_STRTAB) nomes = (const void *)(info->dlpi_addr + d->d_un.d_ptr);
        if (d->d_tag == DT_JMPREL) saltos = (const void *)(info->dlpi_addr + d->d_un.d_ptr);
        if (d->d_tag == DT_PLTRELSZ) bytes = d->d_un.d_val;
    }
    if (!simbolos || !nomes || !saltos) return 1;

    for (size_t i = 0; i < bytes / sizeof *saltos; i++) {
        if (strcmp(nomes + simbolos[ELF64_R_SYM(saltos[i].r_info)].st_name, "dlsym") != 0) continue;
        void **vaga = (void **)(info->dlpi_addr + saltos[i].r_offset);
        uintptr_t pagina = (uintptr_t)sysconf(_SC_PAGESIZE);
        uintptr_t inicio = (uintptr_t)vaga & ~(pagina - 1);
        // O endereco cabe inteiro em uma pagina, porque a vaga e alinhada em 8.
        if (mprotect((void *)inicio, pagina, PROT_READ | PROT_WRITE) != 0) return 1;
        real_dlsym = (void *(*)(void *, const char *))*vaga;
        *vaga = (void *)nosso_dlsym;
        if ((uintptr_t)vaga >= relro_inicio && (uintptr_t)vaga < relro_fim)
            mprotect((void *)inicio, pagina, PROT_READ);
        *(int *)ok = 1;
        return 1;
    }
    return 1;
}

// ------------------------------------------------------- chamado pelo Java

EXPORTA jboolean Java_oifusion_Carregador_iniciar(JNIEnv *env, jclass classe, jstring arquivo) {
    (void)classe;
    const char *caminho = arquivo ? (*env)->GetStringUTFChars(env, arquivo, NULL) : NULL;
    if (caminho) {
        g_log = fopen(caminho, "we");
        (*env)->ReleaseStringUTFChars(env, arquivo, caminho);
    }
    escreve("Oi Fusion " VERSAO);

    // O Unity abre esta mesma biblioteca logo depois e recebe a copia ja preparada.
    if (!dlopen("libunity.so", RTLD_NOW)) {
        escreve("Nao abri o libunity.so: %s", dlerror());
        atomic_store(&g_estado, FALHOU);
        return JNI_FALSE;
    }
    int ok = 0;
    dl_iterate_phdr(troca_import, &ok);
    if (!ok) {
        escreve("Nao preparei o libunity.so; o jogo segue sem o mod.");
        atomic_store(&g_estado, FALHOU);
        return JNI_FALSE;
    }
    escreve("libunity preparado, esperando o jogo abrir.");
    return JNI_TRUE;
}

EXPORTA jint Java_oifusion_Carregador_estado(JNIEnv *env, jclass classe) {
    (void)env; (void)classe;
    return atomic_load(&g_estado);
}

EXPORTA jint Java_oifusion_Carregador_quadros(JNIEnv *env, jclass classe) {
    (void)env; (void)classe;
    return atomic_load(&g_quadros);
}

// Os arquivos do mod ja estao no lugar: o proximo quadro do jogo liga o motor.
EXPORTA void Java_oifusion_Carregador_arquivosProntos(JNIEnv *env, jclass classe, jstring dlls, jstring nativas, jstring dados) {
    (void)classe;
    const jstring de[] = { dlls, nativas, dados };
    char *para[] = { g_dlls, g_nativas, g_dados };
    for (int i = 0; i < 3; i++) {
        const char *c = (*env)->GetStringUTFChars(env, de[i], NULL);
        if (!c) return;
        snprintf(para[i], sizeof g_dlls, "%s", c);
        (*env)->ReleaseStringUTFChars(env, de[i], c);
    }
    snprintf(g_marca, sizeof g_marca, "%s/ligando", g_dados);
    atomic_store(&g_arquivos_prontos, 1);
}

EXPORTA void Java_oifusion_Carregador_registra(JNIEnv *env, jclass classe, jstring texto) {
    (void)classe;
    const char *c = (*env)->GetStringUTFChars(env, texto, NULL);
    if (c) { grava(c); (*env)->ReleaseStringUTFChars(env, texto, c); }
}
