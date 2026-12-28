using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Common;
using Il2CppInterop.HarmonySupport;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Startup;
using Microsoft.Extensions.Logging;

namespace Fusion;

/// <summary>
/// Porta de entrada, chamada pelo carregador em C. <see cref="Adiantar"/> roda em outra thread enquanto o jogo carrega;
/// <see cref="Ligar"/>, na thread do Unity, no primeiro quadro. Sem o adianto, Ligar faz tudo.
/// </summary>
public static class Ligacao
{
    static BasePlugin mod;

    public static int Adiantar(IntPtr pastaUtf8)
    {
        // Nesta thread o jogo não pode ver efeito nenhum: os desvios e os construtores estáticos das classes dele ficam na fila.
        Ganchos.Adiar = true;
        IL2CPP.AdiarClasses = true;
        try { Carregar(pastaUtf8); return 0; }
        catch (Exception e) { Registro.Escrever("O mod não adiantou: " + e); return 1; }
        finally { IL2CPP.AdiarClasses = false; }
    }

    public static int Ligar(IntPtr pastaUtf8)
    {
        try
        {
            if (mod == null) Carregar(pastaUtf8);
            else
            {
                IL2CPP.IniciarClassesAdiadas();
                Ganchos.LigarTodos();
            }
            mod.Load();
            Registro.Escrever("Mod ligado.");
            return 0;
        }
        catch (Exception e)
        {
            Registro.Escrever("O mod não ligou: " + e);
            return 1;
        }
    }

    static void Carregar(IntPtr pastaUtf8)
    {
        Preparar(Marshal.PtrToStringUTF8(pastaUtf8));
        // O mod fica em outra DLL para o motor poder registrar um erro dela.
        var dll = AssemblyLoadContext.Default.LoadFromAssemblyName(new AssemblyName("PvZFuzionMultiplayer"));
        Type tipo = null;
        foreach (var t in dll.GetTypes())
            if (!t.IsAbstract && typeof(BasePlugin).IsAssignableFrom(t)) { tipo = t; break; }
        if (tipo == null) throw new TypeLoadException("o mod não tem um plugin");
        var novo = (BasePlugin)Activator.CreateInstance(tipo);
        novo.Adiantar();
        mod = novo;
    }

    /// <summary>Tudo que vem antes do mod: registro, pontes com o il2cpp e Harmony.</summary>
    public static void Preparar(string pasta)
    {
        Paths.Definir(pasta);
        Directory.SetCurrentDirectory(pasta); // o mod usa alguns caminhos relativos
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Registro.Escrever("ERRO SEM TRATAMENTO: " + e.ExceptionObject);
        System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { Registro.Escrever("Tarefa: " + e.Exception); e.SetObserved(); };
        TirarOutrosDesvios();
        Il2CppInteropRuntime.Create(new RuntimeConfiguration { UnityVersion = new Version(2022, 3, 62), DetourProvider = new Ganchos() })
            .AddLogger(new RegistroDoInterop())
            .AddHarmonySupport()
            .Start();
    }

    /// <summary>
    /// O Harmony tenta primeiro os desvios do MonoMod, que não existem para ARM64 no Android e dão erro só de serem consultados.
    /// Aqui todo alvo é método do jogo, então fica só o caminho do il2cpp.
    /// </summary>
    static void TirarOutrosDesvios()
    {
        var evento = typeof(HarmonyLib.Public.Patching.PatchManager).GetField("ResolvePatcher", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new MissingFieldException("PatchManager.ResolvePatcher");
        evento.SetValue(null, null);
    }
}

public static unsafe class Registro
{
    [DllImport("liboifusion.so")] static extern void oi_registra(byte* texto);

    public static void Escrever(string texto)
    {
        try
        {
            var b = System.Text.Encoding.UTF8.GetBytes(texto + "\0");
            fixed (byte* p = b) oi_registra(p);
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { Console.WriteLine(texto); }
    }
}

sealed class RegistroDoInterop : ILogger
{
    static readonly bool tudo = Environment.GetEnvironmentVariable("OI_REGISTRO") == "tudo";
    public IDisposable BeginScope<TState>(TState state) => null;
    public bool IsEnabled(LogLevel l) => l >= (tudo ? LogLevel.Trace : LogLevel.Warning);
    public void Log<TState>(LogLevel l, EventId id, TState estado, Exception e, Func<TState, Exception, string> formato)
    {
        if (IsEnabled(l)) Registro.Escrever($"[interop {l}] {formato(estado, e)}{(e == null ? "" : "\n" + e)}");
    }
}
