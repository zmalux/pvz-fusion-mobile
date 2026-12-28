using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace FusionOnline;

/// <summary>
/// O caminho de um evento com o host mandando: cliente pede, host confere e aplica, todos repetem o resultado.
/// É um exemplo do padrão. O mod do PC já faz isso para plantas, zumbis, sol, itens e versus (GameSync, NetWorld, Authority).
/// </summary>
public sealed class ExemploPlantio
{
    enum Tipo : byte { Pedido = 1, Aplicar, Recusado, Sol }

    readonly SalaOnline sala;
    readonly HashSet<(byte de, int seq)> feitos = new();
    int seq, ultimoSol = -1;
    float proximoSol;

    public ExemploPlantio(SalaOnline s)
    {
        sala = s;
        s.Recebido += Chegou;
        s.Entrei += voltou => { feitos.Clear(); ultimoSol = -1; };
    }

    /// <summary>Quem não é host nunca planta direto: pede.</summary>
    public void Pedir(PlantType planta, int coluna, int linha)
    {
        if (sala.SouHost) { TentarNoHost(sala.Eu, ++seq, planta, coluna, linha); return; }
        sala.EnviarAoHost(Montar(Tipo.Pedido, w => { w.Write(++seq); w.Write((int)planta); w.Write((byte)coluna); w.Write((byte)linha); }));
    }

    /// <summary>Chame no Update. Só o host manda o sol, no máximo 10 vezes por segundo e só quando muda.</summary>
    public void Tick()
    {
        var b = Board.Instance;
        if (!sala.SouHost || b == null || Time.unscaledTime < proximoSol || b.theSun == ultimoSol) return;
        proximoSol = Time.unscaledTime + 0.1f;
        ultimoSol = b.theSun;
        sala.EnviarATodos(Montar(Tipo.Sol, w => w.Write(b.theSun)));
    }

    void Chegou(byte de, byte[] dados)
    {
        using var r = new BinaryReader(new MemoryStream(dados));
        var tipo = (Tipo)r.ReadByte();
        // Pedido só vale no host; resultado só vale vindo do host.
        if (tipo == Tipo.Pedido ? !sala.SouHost : de != sala.Dono) return;
        switch (tipo)
        {
            case Tipo.Pedido: TentarNoHost(de, r.ReadInt32(), (PlantType)r.ReadInt32(), r.ReadByte(), r.ReadByte()); break;
            case Tipo.Aplicar: Plantar((PlantType)r.ReadInt32(), r.ReadByte(), r.ReadByte()); break;
            case Tipo.Sol: if (Board.Instance != null) Board.Instance.theSun = r.ReadInt32(); break;
            case Tipo.Recusado: break; // devolva a carta para a mão e avise o jogador
        }
    }

    void TentarNoHost(byte de, int numero, PlantType planta, int coluna, int linha)
    {
        if (!feitos.Add((de, numero))) return; // toque repetido ou reenvio
        bool ok = Board.Instance != null && Plantar(planta, coluna, linha); // aqui também entram custo, recarga e dono da carta
        if (ok) sala.EnviarATodos(Montar(Tipo.Aplicar, w => { w.Write((int)planta); w.Write((byte)coluna); w.Write((byte)linha); }));
        else if (de != sala.Eu) sala.Enviar(de, Montar(Tipo.Recusado, w => w.Write(numero)));
    }

    static bool Plantar(PlantType planta, int coluna, int linha) =>
        CreatePlant.Instance != null && CreatePlant.Instance.SetPlant(coluna, linha, planta, null, default(Vector2), false, true) != null;

    static byte[] Montar(Tipo t, Action<BinaryWriter> corpo)
    {
        var m = new MemoryStream();
        using (var w = new BinaryWriter(m)) { w.Write((byte)t); corpo(w); }
        return m.ToArray();
    }
}
