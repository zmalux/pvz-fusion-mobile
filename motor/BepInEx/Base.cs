// O pedaço do BepInEx que o mod usa, refeito para rodar no Android. Mesmos nomes, sem o resto do BepInEx.
using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using Fusion;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using UnityEngine;

namespace BepInEx
{
    [AttributeUsage(AttributeTargets.Class)]
    public sealed class BepInPlugin(string guid, string name, string version) : Attribute
    {
        public string GUID { get; } = guid;
        public string Name { get; } = name;
        public string Version { get; } = version;
    }

    public static class Paths
    {
        public static string GameRootPath { get; private set; } = ".";
        public static string ConfigPath { get; private set; } = ".";
        public static string PluginPath => GameRootPath;
        internal static void Definir(string pasta)
        {
            GameRootPath = pasta;
            ConfigPath = Path.Combine(pasta, "config");
            Directory.CreateDirectory(ConfigPath);
        }
    }
}

namespace BepInEx.Logging
{
    public sealed class ManualLogSource(string nome)
    {
        public string SourceName { get; } = nome;
        public void LogInfo(object o) => Registro.Escrever("" + o);
        public void LogMessage(object o) => Registro.Escrever("" + o);
        public void LogWarning(object o) => Registro.Escrever("[aviso] " + o);
        public void LogError(object o) => Registro.Escrever("[erro] " + o);
        public void LogDebug(object o) { }
    }

    public abstract class TextoDeRegistro
    {
        readonly StringBuilder s = new();
        public void AppendLiteral(string t) => s.Append(t);
        public void AppendFormatted<T>(T v) => s.Append(v);
        public void AppendFormatted<T>(T v, string f) => s.Append(v is IFormattable x ? x.ToString(f, CultureInfo.InvariantCulture) : v?.ToString());
        public override string ToString() => s.ToString();
    }
    public sealed class BepInExInfoLogInterpolatedStringHandler : TextoDeRegistro { public BepInExInfoLogInterpolatedStringHandler(int a, int b, out bool ligado) => ligado = true; }
    public sealed class BepInExWarningLogInterpolatedStringHandler : TextoDeRegistro { public BepInExWarningLogInterpolatedStringHandler(int a, int b, out bool ligado) => ligado = true; }
    public sealed class BepInExErrorLogInterpolatedStringHandler : TextoDeRegistro { public BepInExErrorLogInterpolatedStringHandler(int a, int b, out bool ligado) => ligado = true; }
}

namespace BepInEx.Unity.IL2CPP
{
    public abstract class BasePlugin
    {
        static GameObject casa;

        protected BasePlugin()
        {
            var info = GetType().GetCustomAttribute<BepInPlugin>() ?? throw new InvalidOperationException("falta [BepInPlugin]");
            Log = new Logging.ManualLogSource(info.Name);
            Config = new Configuration.ConfigFile(Path.Combine(Paths.ConfigPath, info.GUID + ".cfg"));
        }

        public Logging.ManualLogSource Log { get; }
        public Configuration.ConfigFile Config { get; }
        /// <summary>A parte que não toca em objetos do jogo. Roda em outra thread, enquanto o jogo carrega.</summary>
        public virtual void Adiantar() { }
        /// <summary>O resto, na thread do jogo.</summary>
        public abstract void Load();

        public T AddComponent<T>() where T : Il2CppObjectBase
        {
            if (casa == null)
            {
                casa = new GameObject("Fusion_Mod") { hideFlags = HideFlags.HideAndDontSave };
                UnityEngine.Object.DontDestroyOnLoad(casa);
            }
            if (!ClassInjector.IsTypeRegisteredInIl2Cpp(typeof(T))) ClassInjector.RegisterTypeInIl2Cpp(typeof(T));
            return casa.AddComponent(Il2CppType.From(typeof(T))).Cast<T>();
        }
    }
}
