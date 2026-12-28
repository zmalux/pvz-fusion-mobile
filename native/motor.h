#pragma once
void escreve(const char *formato, ...) __attribute__((format(printf, 1, 2)));
// Liga o .NET. 0 = ligou. Pode ser em qualquer thread, uma vez so.
int motor_abre(const char *dlls, const char *nativas, const char *dados);
// Chama um metodo estatico "int Nome(IntPtr pastaUtf8)" da DLL. 0 = deu certo.
int motor_chama(const char *dll, const char *tipo, const char *metodo, const char *dados);
