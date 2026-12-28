using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace FusionOnline;

public enum EstadoSala { Fora, Conectando, NaSala, Reconectando }

public sealed class Jogador
{
    public byte Id { get; internal set; }
    public string Nome { get; internal set; } = "";
    /// <summary>Falso enquanto o servidor guarda o lugar de quem caiu.</summary>
    public bool Ligado { get; internal set; } = true;
    /// <summary>Ida e volta até o servidor, em ms. -1 = desconhecido.</summary>
    public int Ping { get; internal set; } = -1;
}

/// <summary>
/// Cliente das salas por código. Não depende do Unity.
/// A rede roda fora da thread principal. Nada do que é público muda e nenhum evento
/// dispara fora de <see cref="Tick"/>, então os eventos podem mexer no jogo à vontade.
/// Chame tudo pela thread principal.
/// </summary>
public sealed class SalaOnline
{
    const byte Descartavel = 0x80;
    const int MaxQuadro = 200 * 1024;          // o servidor aceita até 256 KB
    const int FilaDescartavel = 48 * 1024;     // rede lenta: posições novas nem entram na fila
    const int MaxParadas = 5000;               // mensagens esperando o Tick; passa disso com o jogo minimizado
    const int EsperaEntreEnvios = 20;          // ms; junta as mensagens do mesmo quadro
    static readonly TimeSpan DesisteDeVoltar = TimeSpan.FromSeconds(28); // o servidor guarda por 30 s
    static readonly TimeSpan Silencio = TimeSpan.FromSeconds(8);

    readonly Dictionary<byte, Jogador> jogadores = new();
    Sessao sessao;

    public EstadoSala Estado { get; private set; }
    public string Codigo { get; private set; } = "";
    public byte Eu { get; private set; }
    public byte Dono { get; private set; }
    public bool SouHost => Estado != EstadoSala.Fora && Eu != 0 && Eu == Dono;
    public IReadOnlyDictionary<byte, Jogador> Jogadores => jogadores;
    public int MeuPing => jogadores.TryGetValue(Eu, out var j) ? j.Ping : -1;

    public event Action EstadoMudou;
    /// <summary>true = voltou depois de uma queda: peça o estado completo ao host.</summary>
    public event Action<bool> Entrei;
    public event Action<Jogador> JogadorEntrou;
    /// <summary>O jogador voltou de uma queda: se você é o host, mande o estado completo para ele.</summary>
    public event Action<Jogador> JogadorVoltou;
    /// <summary>true = saiu porque quis; false = caiu e não voltou.</summary>
    public event Action<Jogador, bool> JogadorSaiu;
    public event Action<byte> DonoMudou;
    public event Action<byte, byte[]> Recebido;
    public event Action<string> Erro;
    /// <summary>Exceção em quem ouve os eventos. Uma mensagem ruim não derruba as próximas.</summary>
    public event Action<Exception> Falha;

    /// <param name="servidor">Vazio: acha o endereço sozinho (AchaServidor).</param>
    public void Criar(string servidor, string nome, string versao, int max = 12) =>
        Abrir(servidor, new { t = "criar", nome, versao, max });

    public void Entrar(string servidor, string codigo, string nome, string versao) =>
        Abrir(servidor, new { t = "entrar", codigo = (codigo ?? "").Trim().ToUpperInvariant(), nome, versao });

    public void Sair()
    {
        var s = sessao;
        if (s == null) return;
        sessao = null;
        s.Despedir();
        Zerar();
    }

    /// <summary>Só o host: passa a sala para outra pessoa.</summary>
    public void PassarDono(byte id) => sessao?.Controle(new { t = "dono", id });
    /// <summary>Só o host.</summary>
    public void Expulsar(byte id) => sessao?.Controle(new { t = "expulsar", id });

    /// <param name="para">Id do jogador, ou 0 para todos os outros.</param>
    /// <param name="descartavel">Use em posições e cursores: se a rede atrasar, a velha é jogada fora.</param>
    /// <returns>Falso se não entrou na fila.</returns>
    public bool Enviar(byte para, byte[] dados, bool descartavel = false)
    {
        if (dados == null || dados.Length == 0 || dados.Length > MaxQuadro)
            throw new ArgumentException("mensagem vazia ou grande demais", nameof(dados));
        if (Estado != EstadoSala.NaSala) return false;
        return sessao.Enfileirar((byte)(para | (descartavel ? Descartavel : 0)), dados);
    }
    public bool EnviarATodos(byte[] dados, bool descartavel = false) => Enviar(0, dados, descartavel);
    public bool EnviarAoHost(byte[] dados, bool descartavel = false) => !SouHost && Dono != 0 && Enviar(Dono, dados, descartavel);

    /// <summary>Chame uma vez por quadro, no Update.</summary>
    public void Tick(double maxMs = 4)
    {
        var s = sessao;
        if (s == null) return;
        long ate = Stopwatch.GetTimestamp() + (long)(maxMs * Stopwatch.Frequency / 1000);
        // "s == sessao": um evento pode ter chamado Sair().
        while (s == sessao && s.Chegou.TryDequeue(out var acao))
        {
            try { acao(); }
            catch (Exception e) { Falha?.Invoke(e); }
            if (Stopwatch.GetTimestamp() > ate) break;
        }
    }

    public static Uri Endereco(string texto)
    {
        texto = (texto ?? "").Trim().TrimEnd('/');
        if (texto.StartsWith("http", StringComparison.OrdinalIgnoreCase)) texto = "ws" + texto.Substring(4);
        if (!texto.Contains("://"))
        {
            // "1.2.3.4:8080" e "nome:porta" são o servidor direto; um nome sozinho é túnel, com TLS.
            bool direto = texto.Contains(':') || IPAddress.TryParse(texto, out _);
            texto = (direto ? "ws://" : "wss://") + texto;
        }
        return Uri.TryCreate(texto, UriKind.Absolute, out var u) && (u.Scheme == "ws" || u.Scheme == "wss") && u.Host != "" ? u : null;
    }

    void Abrir(string servidor, object pedido)
    {
        Sair();
        bool sozinho = string.IsNullOrWhiteSpace(servidor);
        var uri = sozinho ? null : Endereco(servidor);
        if (uri == null && !sozinho) { Erro?.Invoke("Endereço do servidor inválido"); return; }
        Mudar(EstadoSala.Conectando);
        sessao = new Sessao(this, uri, JsonSerializer.Serialize(pedido));
        sessao.Comecar();
    }

    void Mudar(EstadoSala e) { if (Estado != e) { Estado = e; EstadoMudou?.Invoke(); } }

    void Zerar()
    {
        jogadores.Clear(); Codigo = ""; Eu = Dono = 0;
        Mudar(EstadoSala.Fora);
    }

    void Acabou(string motivo)
    {
        sessao = null;
        Zerar();
        if (motivo != null) Erro?.Invoke(motivo);
    }

    void AplicarControle(JsonElement d)
    {
        switch (d.GetProperty("t").GetString())
        {
            case "sala":
            {
                Codigo = d.GetProperty("codigo").GetString();
                Eu = d.GetProperty("eu").GetByte();
                byte donoAntes = Dono;
                Dono = d.GetProperty("dono").GetByte();
                bool voltou = d.GetProperty("voltou").GetBoolean();
                var antes = new Dictionary<byte, Jogador>(jogadores);
                jogadores.Clear();
                var novos = new List<Jogador>();
                foreach (var m in d.GetProperty("membros").EnumerateArray())
                {
                    byte id = m.GetProperty("id").GetByte();
                    if (!antes.Remove(id, out var j)) { j = new Jogador { Id = id }; novos.Add(j); }
                    j.Nome = m.GetProperty("nome").GetString();
                    j.Ligado = m.GetProperty("ligado").GetBoolean();
                    jogadores[id] = j;
                }
                Mudar(EstadoSala.NaSala);
                if (voltou)
                {
                    foreach (var j in antes.Values) JogadorSaiu?.Invoke(j, false);
                    foreach (var j in novos) JogadorEntrou?.Invoke(j);
                    if (donoAntes != Dono) DonoMudou?.Invoke(Dono);
                }
                Entrei?.Invoke(voltou);
                break;
            }
            case "entrou":
            {
                var j = new Jogador { Id = d.GetProperty("id").GetByte(), Nome = d.GetProperty("nome").GetString() };
                jogadores[j.Id] = j;
                JogadorEntrou?.Invoke(j);
                break;
            }
            case "saiu":
                if (jogadores.Remove(d.GetProperty("id").GetByte(), out var saiu))
                    JogadorSaiu?.Invoke(saiu, d.GetProperty("escolha").GetBoolean());
                break;
            case "caiu":
                if (jogadores.TryGetValue(d.GetProperty("id").GetByte(), out var caiu)) { caiu.Ligado = false; caiu.Ping = -1; }
                break;
            case "voltou":
                if (jogadores.TryGetValue(d.GetProperty("id").GetByte(), out var volta)) { volta.Ligado = true; JogadorVoltou?.Invoke(volta); }
                break;
            case "dono":
                Dono = d.GetProperty("id").GetByte();
                DonoMudou?.Invoke(Dono);
                break;
            case "pong":
                foreach (var p in d.GetProperty("pings").EnumerateObject())
                    if (byte.TryParse(p.Name, out var id) && jogadores.TryGetValue(id, out var j)) j.Ping = p.Value.GetInt32();
                break;
        }
    }

    /// <summary>Uma tentativa de estar em uma sala, incluindo as reconexões. Vive fora da thread principal.</summary>
    sealed class Sessao
    {
        readonly SalaOnline dono;
        readonly bool sozinho; // sem endereço fixo: procura antes de cada conexão, porque o túnel pode ter mudado
        Uri uri;
        readonly string primeiro;
        readonly CancellationTokenSource fim = new();
        readonly ConcurrentQueue<(byte cab, byte[] dados, string texto)> saida = new();
        readonly SemaphoreSlim temSaida = new(0);
        public readonly ConcurrentQueue<Action> Chegou = new();

        int bytesNaFila;
        volatile bool despedindo;
        string volta;          // pedido de volta, depois que o servidor deu uma ficha
        string recusa;         // motivo final dado pelo servidor
        long ultimaChegada;
        int meuPing;

        public Sessao(SalaOnline d, Uri u, string p) { dono = d; uri = u; sozinho = u == null; primeiro = p; }

        public void Comecar() => Task.Run(Rodar);
        public void Controle(object o) { saida.Enqueue((0, null, JsonSerializer.Serialize(o))); temSaida.Release(); }

        public bool Enfileirar(byte cab, byte[] dados)
        {
            if ((cab & Descartavel) != 0 && Volatile.Read(ref bytesNaFila) > FilaDescartavel) return false;
            Interlocked.Add(ref bytesNaFila, dados.Length);
            saida.Enqueue((cab, dados, null));
            temSaida.Release();
            return true;
        }

        public void Despedir()
        {
            despedindo = true;
            Controle(new { t = "sair" });
            fim.CancelAfter(1500);
        }

        async Task Rodar()
        {
            var foraDesde = Stopwatch.StartNew();
            int espera = 300;
            try
            {
                while (!fim.IsCancellationRequested)
                {
                    bool primeiraVez = volta == null;
                    using var ws = new MiniWebSocket();
                    bool entrou = false;
                    try
                    {
                        using (var prazo = CancellationTokenSource.CreateLinkedTokenSource(fim.Token))
                        {
                            // Hospedagem gratuita que dorme pode levar cerca de 1 minuto para acordar.
                            prazo.CancelAfter(primeiraVez ? (sozinho ? 20_000 : 75_000) : 10_000);
                            if (sozinho) uri = await AchaServidor.Achar(prazo.Token).ConfigureAwait(false) ?? uri;
                            if (uri == null) throw new IOException("sem servidor");
                            await ws.Conectar(uri, prazo.Token).ConfigureAwait(false);
                        }
                        entrou = await Conversar(ws, volta ?? primeiro).ConfigureAwait(false);
                    }
                    catch (Exception e) when (QuedaDeRede(e)) { }

                    if (despedindo) return;
                    if (recusa != null) { Fim(recusa); return; }
                    if (volta == null) { Fim(sozinho ? "O servidor está desligado, ou o celular está sem internet" : "Não consegui falar com o servidor"); return; }
                    if (entrou) { foraDesde.Restart(); espera = 300; Chegou.Enqueue(() => dono.Mudar(EstadoSala.Reconectando)); }
                    else if (foraDesde.Elapsed > DesisteDeVoltar) { Fim("A conexão caiu e não voltou"); return; }
                    await Task.Delay(espera, fim.Token).ConfigureAwait(false);
                    espera = Math.Min(espera * 2, 4000);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception e) { Fim("Erro na rede: " + e.Message); }
        }

        static bool QuedaDeRede(Exception e) =>
            e is SocketException or IOException or OperationCanceledException or ObjectDisposedException or AuthenticationException;

        void Fim(string motivo) => Chegou.Enqueue(() => dono.Acabou(motivo));

        /// <returns>true se chegou a estar na sala nesta conexão.</returns>
        async Task<bool> Conversar(MiniWebSocket ws, string pedido)
        {
            // O que ficou na fila é de antes da queda. Quem volta recebe o estado completo, então isso já não serve.
            while (saida.TryDequeue(out _)) { }
            Interlocked.Exchange(ref bytesNaFila, 0);
            Volatile.Write(ref ultimaChegada, Stopwatch.GetTimestamp());
            using var ct = CancellationTokenSource.CreateLinkedTokenSource(fim.Token);
            await ws.EnviarTexto(pedido, ct.Token).ConfigureAwait(false);
            var entrou = new bool[1];
            var tarefas = new[] { Receber(ws, entrou, ct.Token), Mandar(ws, ct.Token), Bater(ct.Token) };
            await Task.WhenAny(tarefas).ConfigureAwait(false);
            ct.Cancel();
            ws.Dispose();
            try { await Task.WhenAll(tarefas).ConfigureAwait(false); }
            catch (Exception e) when (QuedaDeRede(e)) { }
            return entrou[0];
        }

        async Task Bater(CancellationToken ct)
        {
            while (true)
            {
                Controle(new { t = "ping", n = Environment.TickCount64, meu = meuPing });
                await Task.Delay(2000, ct).ConfigureAwait(false);
                if (Stopwatch.GetElapsedTime(Volatile.Read(ref ultimaChegada)) > Silencio) return;
            }
        }

        async Task Mandar(MiniWebSocket ws, CancellationToken ct)
        {
            var quadro = new MemoryStream();
            var junta = new BinaryWriter(quadro);
            while (true)
            {
                await temSaida.WaitAsync(ct).ConfigureAwait(false);
                bool saiu = false;
                while (saida.TryDequeue(out var m))
                {
                    if (m.texto != null)
                    {
                        await ws.EnviarTexto(m.texto, ct).ConfigureAwait(false);
                        saiu |= despedindo && m.texto.Contains("\"sair\"");
                        continue;
                    }
                    // Junta as seguidas que têm o mesmo destino, sem trocar a ordem de nada.
                    quadro.SetLength(0);
                    junta.Write(m.cab);
                    int soma = 0;
                    while (true)
                    {
                        junta.Write7BitEncodedInt(m.dados.Length);
                        junta.Write(m.dados);
                        soma += m.dados.Length;
                        if (!saida.TryPeek(out var p) || p.texto != null || p.cab != m.cab || quadro.Length + p.dados.Length + 5 > MaxQuadro) break;
                        saida.TryDequeue(out m);
                    }
                    junta.Flush();
                    await ws.EnviarBytes(quadro.GetBuffer().AsMemory(0, (int)quadro.Length), ct).ConfigureAwait(false);
                    Interlocked.Add(ref bytesNaFila, -soma);
                }
                if (saiu) { await ws.EnviarFim(ct).ConfigureAwait(false); return; }
                while (temSaida.Wait(0)) { }
                if (!saida.IsEmpty) temSaida.Release();
                await Task.Delay(EsperaEntreEnvios, ct).ConfigureAwait(false);
            }
        }

        async Task Receber(MiniWebSocket ws, bool[] entrou, CancellationToken ct)
        {
            var todo = new MemoryStream();
            while (true)
            {
                int tipo = await ws.Receber(todo, ct).ConfigureAwait(false);
                if (tipo == 8) return;
                Volatile.Write(ref ultimaChegada, Stopwatch.GetTimestamp());
                if (tipo == 1) { if (!LerControle(todo.ToArray(), entrou)) return; }
                else LerDados(todo);
            }
        }

        bool LerControle(byte[] json, bool[] entrou)
        {
            JsonElement d;
            using (var doc = JsonDocument.Parse(json)) d = doc.RootElement.Clone();
            switch (d.GetProperty("t").GetString())
            {
                case "erro":
                    recusa = d.GetProperty("msg").GetString();
                    return false;
                case "sala":
                    volta = JsonSerializer.Serialize(new { t = "voltar", codigo = d.GetProperty("codigo").GetString(), ficha = d.GetProperty("ficha").GetString() });
                    entrou[0] = true;
                    // O retrato da sala substitui tudo que ainda não foi lido de antes da queda.
                    if (d.GetProperty("voltou").GetBoolean()) Chegou.Clear();
                    break;
                case "pong":
                    meuPing = (int)Math.Max(1, Environment.TickCount64 - d.GetProperty("n").GetInt64());
                    break;
            }
            Chegou.Enqueue(() => dono.AplicarControle(d));
            return true;
        }

        void LerDados(MemoryStream m)
        {
            // Jogo parado: em vez de guardar minutos de partida velha, cai e volta pedindo o estado atual.
            if (Chegou.Count > MaxParadas) throw new IOException("mensagens demais sem ler");
            m.Position = 0;
            using var r = new BinaryReader(m, System.Text.Encoding.UTF8, leaveOpen: true);
            byte de = r.ReadByte();
            while (m.Position < m.Length)
            {
                int n;
                try { n = r.Read7BitEncodedInt(); }
                catch (Exception e) when (e is FormatException or EndOfStreamException) { return; }
                if (n <= 0 || n > m.Length - m.Position) return; // quadro estragado: ignora o resto
                var dados = r.ReadBytes(n);
                Chegou.Enqueue(() => dono.Recebido?.Invoke(de, dados));
            }
        }
    }
}
