using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Fusion;

namespace BepInEx.Configuration;

public abstract class ConfigEntryBase
{
    internal string Secao, Chave, Descricao;
    internal abstract string Texto { get; }
    internal abstract string TextoPadrao { get; }
}

public sealed class ConfigEntry<T> : ConfigEntryBase
{
    readonly ConfigFile arquivo;
    T valor;
    internal ConfigEntry(ConfigFile a, T v, T padrao) { arquivo = a; valor = v; DefaultValue = padrao; }

    public T DefaultValue { get; }
    public T Value
    {
        get => valor;
        set { if (!EqualityComparer<T>.Default.Equals(valor, value)) { valor = value; arquivo.Save(); SettingChanged?.Invoke(this, EventArgs.Empty); } }
    }
    public event EventHandler SettingChanged;
    internal override string Texto => Escrever(valor);
    internal override string TextoPadrao => Escrever(DefaultValue);

    static string Escrever(T v) => (Convert.ToString(v, CultureInfo.InvariantCulture) ?? "").Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "");
    internal static bool Ler(string t, out T v)
    {
        try
        {
            if (typeof(T) == typeof(string)) v = (T)(object)t.Replace("\\n", "\n").Replace("\\\\", "\\");
            else if (typeof(T).IsEnum) v = (T)Enum.Parse(typeof(T), t, true);
            else v = (T)Convert.ChangeType(t, typeof(T), CultureInfo.InvariantCulture);
            return true;
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException or InvalidCastException) { v = default; return false; }
    }
}

/// <summary>Arquivo no mesmo formato do BepInEx: [Seção], # comentário, Chave = valor.</summary>
public sealed class ConfigFile
{
    readonly string caminho;
    readonly Dictionary<(string, string), string> lidos = new();
    readonly SortedDictionary<string, ConfigEntryBase> ligados = new(StringComparer.Ordinal);

    public ConfigFile(string caminho)
    {
        this.caminho = caminho;
        if (!File.Exists(caminho)) return;
        string secao = "";
        foreach (var crua in File.ReadAllLines(caminho))
        {
            var l = crua.Trim();
            int i;
            if (l.StartsWith('#')) continue;
            if (l.StartsWith('[') && l.EndsWith(']')) secao = l[1..^1];
            else if ((i = l.IndexOf('=')) > 0) lidos[(secao, l[..i].Trim())] = l[(i + 1)..].Trim();
        }
    }

    public ConfigEntry<T> Bind<T>(string section, string key, T defaultValue, string description = "")
    {
        if (ligados.TryGetValue(section + "\0" + key, out var ja)) return (ConfigEntry<T>)ja;
        var e = new ConfigEntry<T>(this, lidos.TryGetValue((section, key), out var t) && ConfigEntry<T>.Ler(t, out var v) ? v : defaultValue, defaultValue)
        { Secao = section, Chave = key, Descricao = description };
        ligados[section + "\0" + key] = e;
        return e;
    }

    public void Save()
    {
        var s = new StringBuilder();
        string secao = null;
        foreach (var e in ligados.Values)
        {
            if (e.Secao != secao) s.Append(secao == null ? "" : "\n").Append('[').Append(secao = e.Secao).Append("]\n");
            s.Append("\n# ").Append(e.Descricao?.Replace("\n", "\n# ")).Append("\n# Padrão: ").Append(e.TextoPadrao).Append('\n');
            s.Append(e.Chave).Append(" = ").Append(e.Texto).Append('\n');
        }
        try { File.WriteAllText(caminho + ".novo", s.ToString()); File.Move(caminho + ".novo", caminho, true); }
        catch (IOException x) { Registro.Escrever("[aviso] não salvei a configuração: " + x.Message); }
    }
}
