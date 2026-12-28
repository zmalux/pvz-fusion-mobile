using System;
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

    public IDetour Create<TDelegate>(nint original, TDelegate alvo) where TDelegate : Delegate => new Gancho(original, alvo);

    sealed class Gancho : IDetour
    {
        readonly Delegate alvo; // segura o delegado vivo enquanto o desvio existir
        readonly uint antes;
        readonly nint casa, trampolim;
        bool ligado;

        public Gancho(nint funcao, Delegate novo)
        {
            Target = funcao;
            alvo = novo;
            Detour = Marshal.GetFunctionPointerForDelegate(novo);
            antes = (uint)Marshal.ReadInt32(funcao);
            casa = oi_gancho_prepara(funcao, Detour, out trampolim);
            if (casa == 0) throw new InvalidOperationException($"sem espaço para desviar 0x{funcao:x}");
        }

        public nint Target { get; }
        public nint Detour { get; }
        public nint OriginalTrampoline => trampolim;

        public void Apply()
        {
            if (ligado) return;
            int r = oi_gancho_liga(Target, casa);
            if (r != 0) throw new Win32Exception(r, $"o sistema recusou desviar 0x{Target:x} (erro {r})");
            ligado = true;
        }

        public T GenerateTrampoline<T>() where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(trampolim);

        public void Dispose()
        {
            if (!ligado) return;
            ligado = false;
            oi_gancho_desliga(Target, casa, antes);
            GC.KeepAlive(alvo);
        }
    }
}
