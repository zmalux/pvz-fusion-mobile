using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.Injection;

namespace Fusion;

/// <summary>Desvios de função do Il2CppInterop e do Harmony, feitos por native/gancho.c.</summary>
sealed class Ganchos : IDetourProvider
{
    [DllImport("liboifusion.so")] static extern nint oi_gancho_prepara(nint funcao, nint novo, out nint original);
    [DllImport("liboifusion.so")] static extern int oi_gancho_liga(nint funcao, nint casa);
    [DllImport("liboifusion.so")] static extern int oi_gancho_desliga(nint funcao, nint casa, uint antes);

    /// <summary>Com isto ligado, um desvio fica pronto mas só passa a valer em <see cref="LigarTodos"/>.</summary>
    public static bool Adiar;
    static readonly Dictionary<nint, nint> fila = new(); // função do jogo -> casa que vai receber o salto

    public static void LigarTodos()
    {
        Adiar = false;
        foreach (var (funcao, casa) in fila) Escrever(funcao, casa);
        fila.Clear();
    }

    static void Escrever(nint funcao, nint casa)
    {
        int r = oi_gancho_liga(funcao, casa);
        if (r != 0) throw new Win32Exception(r, $"o sistema recusou desviar 0x{funcao:x} (erro {r})");
    }

    public IDetour Create<TDelegate>(nint original, TDelegate alvo) where TDelegate : Delegate => new Gancho(original, alvo);

    sealed class Gancho : IDetour
    {
        readonly Delegate alvo; // segura o delegado vivo enquanto o desvio existir
        readonly uint antes;
        readonly nint casa, trampolim, debaixo; // debaixo: a casa que já estava na fila para a mesma função, ou 0
        bool ligado;

        public Gancho(nint funcao, Delegate novo)
        {
            Target = funcao;
            alvo = novo;
            Detour = Marshal.GetFunctionPointerForDelegate(novo);
            antes = (uint)Marshal.ReadInt32(funcao);
            casa = oi_gancho_prepara(funcao, Detour, out trampolim);
            if (casa == 0) throw new InvalidOperationException($"sem espaço para desviar 0x{funcao:x}");
            if (Adiar && fila.TryGetValue(funcao, out debaixo))
            {
                // Dois métodos do jogo podem ter o mesmo código. O segundo desvio chama o primeiro, como seria com ele já ligado.
                trampolim = debaixo;
                antes = 0x14000000u | (uint)((debaixo - funcao) >> 2 & 0x3FFFFFF);
            }
        }

        public nint Target { get; }
        public nint Detour { get; }
        public nint OriginalTrampoline => trampolim;

        public void Apply()
        {
            if (ligado) return;
            if (Adiar) fila[Target] = casa;
            else Escrever(Target, casa);
            ligado = true;
        }

        public T GenerateTrampoline<T>() where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(trampolim);

        public void Dispose()
        {
            if (!ligado) return;
            ligado = false;
            if (Adiar && fila.TryGetValue(Target, out var topo) && topo == casa)
            {
                if (debaixo != 0) fila[Target] = debaixo; else fila.Remove(Target);
                return;
            }
            oi_gancho_desliga(Target, casa, antes);
            GC.KeepAlive(alvo);
        }
    }
}
