#pragma once
void escreve(const char *formato, ...) __attribute__((format(printf, 1, 2)));
// 0 = ligou. Chame na thread do Unity, com o il2cpp pronto.
int motor_liga(const char *dlls, const char *nativas, const char *dados, const char *dll, const char *tipo);
