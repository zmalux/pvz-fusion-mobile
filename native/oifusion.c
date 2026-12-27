// Carregador leve do Oi Fusion (Etapa 1).
//
// Nao altera codigo executavel do jogo nem traz outra maquina virtual. Faz so duas
// trocas de ponteiro em memoria de dados:
//   1. o "dlsym" que o libunity.so importa, para saber quando o il2cpp ficou pronto;
//   2. o ponteiro de GameAPP.Update, para contar os quadros do jogo.
// Se qualquer passo falhar, o jogo continua como se o mod nao existisse.
#include <android/log.h>
#include <dlfcn.h>
#include <elf.h>
#include <jni.h>
#include <link.h>
#include <stdarg.h>
#include <stdatomic.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <time.h>
#include <unistd.h>

#define EXPORTA __attribute__((visibility("default")))

enum { ESPERANDO = 0, IL2CPP_PRONTO = 1, FALHOU = -1 };

static FILE *g_log;
static _Atomic int g_estado = ESPERANDO;
static _Atomic int g_quadros;

static void escreve(const char *formato, ...) __attribute__((format(printf, 1, 2)));
static void escreve(const char *formato, ...) {
    char texto[512];
    va_list args;
    va_start(args, formato);
    vsnprintf(texto, sizeof texto, formato, args);
    va_end(args);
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

// ---------------------------------------------------------------- il2cpp

// So o comeco de MethodInfo, igual em toda versao 2022.3 (metadados 31).
typedef struct {
    void *methodPointer;
    void *virtualMethodPointer;
} MethodInfo;

typedef void (*UpdateFn)(void *self, const MethodInfo *metodo);
static UpdateFn g_update_original;

static void update_do_mod(void *self, const MethodInfo *metodo) {
    if (atomic_fetch_add_explicit(&g_quadros, 1, memory_order_relaxed) == 0)
        escreve("Primeiro quadro: o jogo esta rodando com o mod. Etapa 1 OK!");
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
    escreve("Oi Fusion " VERSAO " - Etapa 1");
    escreve("oi! O mod carregou.");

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
