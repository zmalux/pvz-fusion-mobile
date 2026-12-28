// Desvio de funcao para arm64.
//
// Troca uma unica instrucao (4 bytes, escrita atomica) no comeco da funcao por um salto
// para uma "ilha" de codigo a menos de 128 MB dela. Por isso serve ate para funcoes de
// 4 bytes e nunca deixa outra thread ver um desvio pela metade.
//
//   ilha:  [entrada] ldr x17, =novo ; br x17        <- a funcao passa a cair aqui
//          [original] instrucao trocada, corrigida ; ldr x17, =funcao+4 ; br x17
#define _GNU_SOURCE
#include <errno.h>
#include <pthread.h>
#include <stdint.h>
#include <stdio.h>
#include <string.h>
#include <sys/mman.h>
#include <unistd.h>

#define EXPORTA __attribute__((visibility("default")))
#define ALCANCE (120LL * 1024 * 1024) // o salto alcanca 128 MB; sobra margem
#define TAM_BLOCO 65536
#define TAM_ILHA 64
#ifndef MAP_FIXED_NOREPLACE
#define MAP_FIXED_NOREPLACE 0x100000
#endif

typedef struct { uint8_t *inicio; size_t usado; } Bloco;
static Bloco g_blocos[64];
static int g_total;
static pthread_mutex_t g_trava = PTHREAD_MUTEX_INITIALIZER;

static int perto(const uint8_t *bloco, const uint8_t *alvo) {
    int64_t d = bloco - alvo;
    return d > -ALCANCE && d < ALCANCE - TAM_BLOCO;
}

static uint8_t *tenta(uintptr_t onde, const uint8_t *alvo) {
    if (!perto((uint8_t *)onde, alvo)) return NULL;
    void *p = mmap((void *)onde, TAM_BLOCO, PROT_READ | PROT_WRITE | PROT_EXEC,
                   MAP_PRIVATE | MAP_ANONYMOUS | MAP_FIXED_NOREPLACE, -1, 0);
    if (p == MAP_FAILED) return NULL;
    if (p != (void *)onde) { munmap(p, TAM_BLOCO); return NULL; }
    return p;
}

// Procura espaco livre ao alcance da funcao, do mais perto para o mais longe. O mapa pode
// nao mostrar tudo que o sistema reservou, entao uma tentativa recusada so passa para a proxima.
static uint8_t *bloco_novo(const uint8_t *alvo) {
    static uintptr_t livre[4096][2];
    int n = 0;
    FILE *f = fopen("/proc/self/maps", "re");
    if (!f) return NULL;
    char linha[512];
    uintptr_t fim_antes = 1 << 20, a, b;
    uintptr_t minimo = (uintptr_t)alvo > (uintptr_t)ALCANCE ? (uintptr_t)alvo - (uintptr_t)ALCANCE : 0;
    uintptr_t maximo = (uintptr_t)alvo + (uintptr_t)ALCANCE;
    int fim = 0;
    while (!fim) {
        if (!fgets(linha, sizeof linha, f)) { fim = 1; a = maximo; b = maximo; }
        else if (sscanf(linha, "%lx-%lx", &a, &b) != 2) continue;
        uintptr_t de = fim_antes > minimo ? fim_antes : minimo, ate = a < maximo ? a : maximo;
        if (ate > de && ate - de >= 4 * TAM_BLOCO && n < 4096) { livre[n][0] = de; livre[n][1] = ate; n++; }
        if (b > fim_antes) fim_antes = b;
    }
    fclose(f);
    // Passos de 1 MB para longe da funcao, dos dois lados.
    for (uintptr_t passo = 0; passo < (uintptr_t)ALCANCE; passo += 1 << 20)
        for (int lado = 0; lado < 2; lado++) {
            uintptr_t onde = (lado ? (uintptr_t)alvo + passo : (uintptr_t)alvo - passo) & ~(uintptr_t)(TAM_BLOCO - 1);
            for (int k = 0; k < n; k++) {
                if (onde < livre[k][0] + TAM_BLOCO || onde + 2 * TAM_BLOCO > livre[k][1]) continue;
                uint8_t *p = tenta(onde, alvo);
                if (p) return p;
            }
        }
    // Vaos menores que 1 MB escapam dos passos: tenta o meio de cada um.
    for (int k = 0; k < n; k++) {
        uint8_t *p = tenta((livre[k][0] + (livre[k][1] - livre[k][0]) / 2) & ~(uintptr_t)(TAM_BLOCO - 1), alvo);
        if (p) return p;
    }
    return NULL;
}

static uint8_t *ilha(const uint8_t *alvo) {
    for (int i = 0; i < g_total; i++)
        if (perto(g_blocos[i].inicio, alvo) && g_blocos[i].usado + TAM_ILHA <= TAM_BLOCO) {
            uint8_t *p = g_blocos[i].inicio + g_blocos[i].usado;
            g_blocos[i].usado += TAM_ILHA;
            return p;
        }
    if (g_total == (int)(sizeof g_blocos / sizeof *g_blocos)) return NULL;
    uint8_t *b = bloco_novo(alvo);
    if (!b) return NULL;
    g_blocos[g_total++] = (Bloco){ b, TAM_ILHA };
    return b;
}

static int64_t sinal(uint64_t v, int bits) { return (int64_t)(v << (64 - bits)) >> (64 - bits); }

// Salto absoluto. x17 e livre na entrada de qualquer funcao (convencao AAPCS64).
static uint32_t *salto(uint32_t *p, uint64_t para) {
    *p++ = 0x58000051; // ldr x17, #8
    *p++ = 0xD61F0220; // br x17
    memcpy(p, &para, 8);
    return p + 2;
}

// Copia uma instrucao para outro endereco, refazendo as que dependem de onde estao.
static uint32_t *copia(uint32_t *p, uint32_t i, uint64_t pc) {
    if ((i & 0x7C000000) == 0x14000000) {                    // b / bl
        uint64_t para = pc + (uint64_t)(sinal(i & 0x3FFFFFF, 26) * 4);
        if (i >> 31) { *p++ = 0x100000BE; }                // bl: adr x30, #20 (volta depois do salto)
        return salto(p, para);
    }
    int condicional = (i & 0xFF000010) == 0x54000000;        // b.cond
    int compara = (i & 0x7E000000) == 0x34000000;            // cbz / cbnz
    int testa = (i & 0x7E000000) == 0x36000000;              // tbz / tbnz
    if (condicional || compara || testa) {
        int64_t d = testa ? sinal(i >> 5 & 0x3FFF, 14) : sinal(i >> 5 & 0x7FFFF, 19);
        uint32_t mascara = testa ? 0x3FFFu << 5 : 0x7FFFFu << 5;
        *p++ = (i & ~mascara) | (2u << 5);                   // se vale, pula para +8
        *p++ = 0x14000005;                                   // se nao vale, passa por cima do salto
        return salto(p, pc + (uint64_t)(d * 4));
    }
    if ((i & 0x1F000000) == 0x10000000) {                    // adr / adrp
        int64_t d = sinal((uint64_t)(i >> 5 & 0x7FFFF) << 2 | (i >> 29 & 3), 21);
        uint64_t valor = i >> 31 ? (pc & ~0xFFFULL) + (uint64_t)(d * 4096) : pc + (uint64_t)d;
        *p++ = 0x58000040 | (i & 31);                        // ldr xN, #8
        *p++ = 0x14000003;                                   // b #12
        memcpy(p, &valor, 8);
        return p + 2;
    }
    if ((i & 0x3B000000) == 0x18000000) {                    // ldr literal
        uint64_t onde = pc + (uint64_t)(sinal(i >> 5 & 0x7FFFF, 19) * 4);
        uint32_t rt = i & 31, tipo = i >> 30, carga;
        if (i >> 26 & 1) carga = (tipo == 0 ? 0xBD400000 : tipo == 1 ? 0xFD400000 : 0x3DC00000) | 17 << 5 | rt;
        else if (tipo == 3) { *p++ = 0xD503201F; return p; } // prfm: so uma dica
        else carga = (tipo == 0 ? 0xB9400000 : tipo == 1 ? 0xF9400000 : 0xB9800000) | 17 << 5 | rt;
        *p++ = 0x58000071;                                   // ldr x17, #12
        *p++ = carga;
        *p++ = 0x14000003;                                   // b #12
        memcpy(p, &onde, 8);
        return p + 2;
    }
    *p++ = i;
    return p;
}

static int escreve_codigo(uint8_t *alvo, uint32_t instrucao) {
    uintptr_t pagina = (uintptr_t)sysconf(_SC_PAGESIZE);
    void *inicio = (void *)((uintptr_t)alvo & ~(pagina - 1));
    // Nunca tirar o "executavel": outra thread pode estar nesta pagina, e o SELinux
    // recusa devolver a execucao a uma pagina de arquivo ja modificada.
    if (mprotect(inicio, pagina, PROT_READ | PROT_WRITE | PROT_EXEC) != 0) return errno ? errno : -1;
    __atomic_store_n((uint32_t *)alvo, instrucao, __ATOMIC_RELEASE);
    __builtin___clear_cache((char *)alvo, (char *)alvo + 4);
    mprotect(inicio, pagina, PROT_READ | PROT_EXEC);
    return 0;
}

static uint32_t salto_curto(const uint8_t *de, const uint8_t *para) {
    return 0x14000000u | ((uint32_t)((para - de) >> 2) & 0x3FFFFFF);
}

// Prepara o desvio sem ligar. Devolve a ilha; *original chama a funcao de antes.
EXPORTA void *oi_gancho_prepara(void *funcao, void *novo, void **original) {
    uint8_t *alvo = funcao;
    if (!alvo || !novo || ((uintptr_t)alvo & 3)) return NULL;
    pthread_mutex_lock(&g_trava);
    uint8_t *casa = ilha(alvo);
    if (casa) {
        uint32_t *p = salto((uint32_t *)casa, (uint64_t)novo);
        *original = p;
        // Se ja houver um desvio nosso aqui, a instrucao lida e o salto dele: os dois se encadeiam.
        p = copia(p, *(uint32_t *)alvo, (uint64_t)alvo);
        salto(p, (uint64_t)alvo + 4);
        __builtin___clear_cache((char *)casa, (char *)casa + TAM_ILHA);
    }
    pthread_mutex_unlock(&g_trava);
    return casa;
}

EXPORTA int oi_gancho_liga(void *funcao, void *casa) {
    return casa ? escreve_codigo(funcao, salto_curto(funcao, casa)) : -1;
}

// Desliga. Se outro desvio entrou por cima, este so passa a repassar para o original.
EXPORTA int oi_gancho_desliga(void *funcao, void *casa, uint32_t antes) {
    if (*(uint32_t *)funcao == salto_curto(funcao, casa)) return escreve_codigo(funcao, antes);
    uint64_t original = (uint64_t)casa + 16;
    __atomic_store_n((uint64_t *)((uint8_t *)casa + 8), original, __ATOMIC_RELEASE);
    return 0;
}
