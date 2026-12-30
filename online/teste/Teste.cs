// Prova da SalaOnline contra o servidor de verdade: node ../servidor/servidor.js precisa estar no ar.
// Uso: dotnet run -- ws://127.0.0.1:6768
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using FusionOnline;

public static class Teste
{
    static readonly List<SalaOnline> vivas = new();
    static int falhas;

    static void Confere(string nome, bool ok) { Console.WriteLine((ok ? "ok    " : "FALHA ") + nome); if (!ok) falhas++; }

    static bool Ate(Func<bool> f, int ms = 10_000)
    {
        var fim = Environment.TickCount64 + ms;
        while (Environment.TickCount64 < fim)
        {
            foreach (var v in vivas.ToArray()) v.Tick();
            if (f()) return true;
            Thread.Sleep(5);
        }
        return false;
    }
    static SalaOnline Nova() { var s = new SalaOnline(); s.Falha += e => { Console.WriteLine(e); falhas++; }; vivas.Add(s); return s; }

    public static int Main(string[] a) => Rodar(a.Length > 0 ? a[0] : "ws://127.0.0.1:6768");

    public static int Rodar(string servidor)
    {
        falhas = 0; vivas.Clear();
        int principal = Environment.CurrentManagedThreadId; bool sempreNaPrincipal = true;
        var alvo = SalaOnline.Endereco(servidor);
        using var fio = new Fio(alvo.Host, alvo.Port);

        Confere("endereços", SalaOnline.Endereco("abc.trycloudflare.com").ToString() == "wss://abc.trycloudflare.com/"
            && SalaOnline.Endereco("https://x.onrender.com/").Scheme == "wss" && SalaOnline.Endereco("1.2.3.4:6768").Scheme == "ws" && SalaOnline.Endereco("") == null);

        var host = Nova(); var ana = Nova(); var bia = Nova();
        host.Criar(servidor, "Host", "teste");
        Confere("criar sala: " + host.Codigo, Ate(() => host.Estado == EstadoSala.NaSala) && host.Codigo.Length == 4 && host.SouHost);

        string erro = null; ana.Erro += m => erro = m;
        ana.Entrar(servidor, "aaaa", "Ana", "teste");
        Confere("código errado avisa", Ate(() => erro != null) && ana.Estado == EstadoSala.Fora);
        ana.Entrar(fio.Endereco, host.Codigo.ToLower(), "Ana", "teste");
        bia.Entrar(servidor, host.Codigo, "Bia", "teste");
        Confere("dois entram", Ate(() => host.Jogadores.Count == 3 && ana.Jogadores.Count == 3 && bia.Jogadores.Count == 3) && !ana.SouHost && ana.Dono == host.Eu);

        var naAna = new List<int>(); var naBia = new List<int>(); var noHost = new List<(byte de, int n)>();
        ana.Recebido += (de, d) => { sempreNaPrincipal &= Environment.CurrentManagedThreadId == principal; naAna.Add(d.Length > 4 ? d.Length : BitConverter.ToInt32(d)); };
        bia.Recebido += (de, d) => naBia.Add(d.Length > 4 ? d.Length : BitConverter.ToInt32(d));
        host.Recebido += (de, d) => noHost.Add((de, BitConverter.ToInt32(d)));
        for (int i = 0; i < 2000; i++) host.EnviarATodos(BitConverter.GetBytes(i));
        Confere("2000 mensagens, todas e em ordem", Ate(() => naAna.Count >= 2000 && naBia.Count >= 2000) && naAna.SequenceEqual(Enumerable.Range(0, 2000)) && naBia.SequenceEqual(naAna));

        naAna.Clear(); naBia.Clear();
        host.Enviar(ana.Eu, BitConverter.GetBytes(1)); host.EnviarATodos(BitConverter.GetBytes(2)); host.Enviar(ana.Eu, BitConverter.GetBytes(3));
        Confere("para um só, sem trocar a ordem", Ate(() => naAna.Count == 3 && naBia.Count == 1) && naAna.SequenceEqual(new[] { 1, 2, 3 }) && naBia[0] == 2);
        ana.EnviarAoHost(BitConverter.GetBytes(42));
        Confere("host sabe quem mandou", Ate(() => noHost.Count == 1) && noHost[0] == (ana.Eu, 42));
        host.EnviarATodos(new byte[150_000]);
        Confere("estado completo de 150 KB", Ate(() => naAna.Contains(150_000)));
        Confere("ping medido", Ate(() => host.MeuPing > 0 && host.Jogadores[ana.Eu].Ping > 0));

        byte euAntes = ana.Eu; bool voltou = false, hostViu = false;
        ana.Entrei += v => voltou = v; host.JogadorVoltou += j => hostViu = j.Id == euAntes;
        fio.Cortar();
        Confere("queda vira 'reconectando'", Ate(() => ana.Estado == EstadoSala.Reconectando));
        Confere("não envia enquanto está fora", !ana.EnviarAoHost(new byte[4]));
        Confere("volta sozinha para o mesmo lugar", Ate(() => voltou && hostViu) && ana.Eu == euAntes && ana.Jogadores.Count == 3);
        noHost.Clear(); ana.EnviarAoHost(BitConverter.GetBytes(43));
        Confere("conversa continua depois da volta", Ate(() => noHost.Count == 1) && noHost[0].n == 43);

        vivas.Remove(ana); voltou = false; naAna.Clear(); // jogo minimizado: a rede segue, mas ninguém chama Tick
        for (int i = 0; i < 60; i++) { for (int j = 0; j < 150; j++) host.EnviarATodos(BitConverter.GetBytes(j)); Ate(() => false, 25); }
        Ate(() => false, 500); vivas.Add(ana);
        Confere("minimizado não acumula partida velha", Ate(() => voltou && ana.Estado == EstadoSala.NaSala) && naAna.Count < 9000);

        host.PassarDono(bia.Eu);
        Confere("passar a sala", Ate(() => bia.SouHost && !host.SouHost && ana.Dono == bia.Eu));
        bool? porEscolha = null; bia.JogadorSaiu += (j, e) => porEscolha = e;
        host.Sair();
        Confere("sair na hora", Ate(() => porEscolha == true, 2000) && host.Estado == EstadoSala.Fora);
        string expulsa = null; ana.Erro += m => expulsa = m; bia.Expulsar(ana.Eu);
        Confere("expulsar", Ate(() => expulsa != null) && ana.Estado == EstadoSala.Fora);
        bia.Sair();

        string semServidor = null; var perdido = Nova(); perdido.Erro += m => semServidor = m;
        perdido.Criar("ws://127.0.0.1:1", "x", "teste");
        Confere("servidor fora do ar avisa", Ate(() => semServidor != null));
        Confere("eventos só na thread principal", sempreNaPrincipal);
        Console.WriteLine(falhas == 0 ? "TUDO CERTO" : falhas + " falhas");
        return falhas;
    }

    /// <summary>Fica no meio do caminho para poder cortar a conexão.</summary>
    sealed class Fio : IDisposable
    {
        readonly TcpListener porta = new(IPAddress.Loopback, 0);
        readonly List<TcpClient> pontas = new();
        public string Endereco => "ws://127.0.0.1:" + ((IPEndPoint)porta.LocalEndpoint).Port;
        public Fio(string host, int p)
        {
            porta.Start();
            _ = Task.Run(async () =>
            {
                while (true)
                {
                    TcpClient a, b = new();
                    try { a = await porta.AcceptTcpClientAsync(); } catch { return; }
                    await b.ConnectAsync(host, p); a.NoDelay = b.NoDelay = true;
                    lock (pontas) { pontas.Add(a); pontas.Add(b); }
                    _ = Copiar(a, b); _ = Copiar(b, a);
                }
            });
        }
        static async Task Copiar(TcpClient a, TcpClient b)
        {
            try { await a.GetStream().CopyToAsync(b.GetStream()); } catch { }
            a.Close(); b.Close();
        }
        public void Cortar() { lock (pontas) { foreach (var c in pontas) c.Close(); pontas.Clear(); } }
        public void Dispose() => porta.Stop();
    }
}
