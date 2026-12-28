using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace FusionOnline;

/// <summary>
/// WebSocket de cliente, só o necessário para as salas.
/// Existe porque o ClientWebSocket do .NET usa a criptografia do sistema até para sortear a máscara
/// dos quadros, e no Android ela passa pelo Java: sem a JVM registrada na biblioteca nativa, o jogo fecha.
/// Aqui o ws:// não toca em criptografia nenhuma; só o wss:// (TLS) precisa dela.
/// Um envio e uma leitura podem acontecer ao mesmo tempo; dois envios, não.
/// </summary>
sealed class MiniWebSocket : IDisposable
{
    const int MaxMensagem = 512 * 1024;
    readonly TcpClient tcp = new() { NoDelay = true };
    readonly SemaphoreSlim vezDeEnviar = new(1, 1);
    readonly byte[] cabecalho = new byte[8];
    Stream fio;
    byte[] saida = new byte[4096];

    public async Task Conectar(Uri uri, CancellationToken ct)
    {
        await Ligacao.Abrir(tcp, uri.Host, uri.Port, ct).ConfigureAwait(false);
        Stream s = tcp.GetStream();
        if (uri.Scheme == "wss")
        {
            var tls = new SslStream(s);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = uri.Host }, ct).ConfigureAwait(false);
            s = tls;
        }
        var chave = new byte[16];
        Random.Shared.NextBytes(chave); // o servidor só devolve um resumo dela; não é segredo
        string pedido = $"GET {uri.PathAndQuery} HTTP/1.1\r\nHost: {uri.Authority}\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                        $"Sec-WebSocket-Version: 13\r\nSec-WebSocket-Key: {Convert.ToBase64String(chave)}\r\nUser-Agent: salas\r\n\r\n";
        await s.WriteAsync(Encoding.ASCII.GetBytes(pedido), ct).ConfigureAwait(false);
        await s.FlushAsync(ct).ConfigureAwait(false);

        var resposta = new StringBuilder();
        var um = new byte[1]; // byte a byte para não engolir o começo do primeiro quadro
        while (resposta.Length < 16 * 1024)
        {
            await s.ReadExactlyAsync(um, ct).ConfigureAwait(false);
            resposta.Append((char)um[0]);
            if (um[0] == '\n' && resposta.Length >= 4 && resposta.ToString(resposta.Length - 4, 4) == "\r\n\r\n") break;
        }
        if (!resposta.ToString().StartsWith("HTTP/1.1 101", StringComparison.Ordinal))
            throw new IOException("o servidor não aceitou a conexão");
        fio = s;
    }

    public Task EnviarTexto(string t, CancellationToken ct) => Enviar(1, Encoding.UTF8.GetBytes(t), ct);
    public Task EnviarBytes(ReadOnlyMemory<byte> d, CancellationToken ct) => Enviar(2, d, ct);
    public Task EnviarFim(CancellationToken ct) => Enviar(8, new byte[] { 0x03, 0xE8 }, ct); // 1000

    async Task Enviar(byte tipo, ReadOnlyMemory<byte> dados, CancellationToken ct)
    {
        await vezDeEnviar.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            int n = Montar(tipo, dados.Span);
            await fio.WriteAsync(saida.AsMemory(0, n), ct).ConfigureAwait(false);
            await fio.FlushAsync(ct).ConfigureAwait(false);
        }
        finally { vezDeEnviar.Release(); }
    }

    int Montar(byte tipo, ReadOnlySpan<byte> dados)
    {
        if (saida.Length < dados.Length + 14) saida = new byte[dados.Length + 14];
        int p = 0;
        saida[p++] = (byte)(0x80 | tipo);
        if (dados.Length < 126) saida[p++] = (byte)(0x80 | dados.Length);
        else if (dados.Length <= 0xFFFF) { saida[p++] = 0x80 | 126; saida[p++] = (byte)(dados.Length >> 8); saida[p++] = (byte)dados.Length; }
        else
        {
            saida[p++] = 0x80 | 127;
            for (int i = 7; i >= 0; i--) saida[p++] = (byte)((ulong)dados.Length >> (8 * i));
        }
        int mascara = p;
        Random.Shared.NextBytes(saida.AsSpan(p, 4)); p += 4;
        for (int i = 0; i < dados.Length; i++) saida[p + i] = (byte)(dados[i] ^ saida[mascara + (i & 3)]);
        return p + dados.Length;
    }

    /// <summary>Lê uma mensagem inteira. Devolve 1 = texto, 2 = binário, 8 = o servidor fechou.</summary>
    public async Task<int> Receber(MemoryStream destino, CancellationToken ct)
    {
        destino.SetLength(0);
        int tipoDaMensagem = 0;
        while (true)
        {
            await fio.ReadExactlyAsync(cabecalho.AsMemory(0, 2), ct).ConfigureAwait(false);
            bool fim = (cabecalho[0] & 0x80) != 0;
            int tipo = cabecalho[0] & 0x0F;
            if ((cabecalho[1] & 0x80) != 0) throw new IOException("quadro inválido"); // servidor nunca mascara
            long n = cabecalho[1] & 0x7F;
            if (n >= 126)
            {
                int bytes = n == 126 ? 2 : 8;
                await fio.ReadExactlyAsync(cabecalho.AsMemory(0, bytes), ct).ConfigureAwait(false);
                n = 0;
                for (int i = 0; i < bytes; i++) n = (n << 8) | cabecalho[i];
            }
            bool controle = tipo >= 8;
            if (n < 0 || n > MaxMensagem || (controle && n > 125) || (!controle && destino.Length + n > MaxMensagem)) throw new IOException("mensagem grande demais");
            var corpo = new byte[n];
            await fio.ReadExactlyAsync(corpo, ct).ConfigureAwait(false);
            if (tipo == 8) return 8;
            if (tipo == 9) { await Enviar(10, corpo, ct).ConfigureAwait(false); continue; }
            if (controle) continue;
            if (tipo != 0) tipoDaMensagem = tipo;
            destino.Write(corpo, 0, corpo.Length);
            if (fim) return tipoDaMensagem;
        }
    }

    public void Dispose() { fio?.Dispose(); tcp.Dispose(); }
}
