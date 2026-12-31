using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FusionOnline;

/// <summary>
/// Abre a conexão mesmo quando o DNS ainda não conhece o endereço. O do túnel é novo a cada vez, e quem pergunta por ele cedo
/// demais guarda o "não existe" por vários minutos. Todos os túneis ficam atrás dos mesmos servidores da Cloudflare, que
/// escolhem o destino pelo nome que vai no TLS. Então basta achar "trycloudflare.com", que existe sempre.
/// Se o DNS do celular falhar, pergunta a um DNS público por HTTPS.
/// </summary>
static class Ligacao
{
    const string Tuneis = "trycloudflare.com";

    static readonly (string ip, string nome, string caminho)[] Publicos =
    {
        ("1.1.1.1", "cloudflare-dns.com", "/dns-query"),
        ("8.8.8.8", "dns.google", "/resolve"),
    };

    public static async Task Abrir(TcpClient tcp, string nome, int porta, CancellationToken ct)
    {
        if (nome.EndsWith("." + Tuneis, StringComparison.OrdinalIgnoreCase)) nome = Tuneis;
        IPAddress[] ips = null;
        Exception erro = null;
        if (IPAddress.TryParse(nome, out var direto)) ips = new[] { direto };
        else
        {
            // O DNS da operadora às vezes fica mudo por 20 segundos ou mais. Depois de 1,5 s sem resposta os públicos entram
            // na corrida, e vale quem responder primeiro.
            var corrida = new System.Collections.Generic.List<Task<IPAddress[]>> { Dns.GetHostAddressesAsync(nome, ct) };
            await Task.WhenAny(corrida[0], Task.Delay(1500, ct)).ConfigureAwait(false);
            if (!corrida[0].IsCompletedSuccessfully || corrida[0].Result.Length == 0)
                foreach (var dns in Publicos) corrida.Add(Publico(dns, nome, ct));
            while (corrida.Count > 0 && (ips == null || ips.Length == 0))
            {
                var pronto = await Task.WhenAny(corrida).WaitAsync(ct).ConfigureAwait(false);
                corrida.Remove(pronto);
                try { ips = await pronto.ConfigureAwait(false); }
                catch (Exception e) when (!ct.IsCancellationRequested) { erro ??= e; }
            }
            // quem perdeu a corrida ainda termina sozinho: a falha dele não interessa mais
            foreach (var resto in corrida) _ = resto.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted);
        }
        if (ips == null || ips.Length == 0) throw erro ?? new SocketException((int)SocketError.HostNotFound);
        // IPv4 primeiro: muita rede de celular anuncia IPv6 que não leva a lugar nenhum
        Array.Sort(ips, (x, y) => (x.AddressFamily == AddressFamily.InterNetwork ? 0 : 1) - (y.AddressFamily == AddressFamily.InterNetwork ? 0 : 1));
        await tcp.ConnectAsync(ips, porta, ct).ConfigureAwait(false);
    }

    static async Task<IPAddress[]> Publico((string ip, string nome, string caminho) dns, string nome, CancellationToken ct) =>
        Ler(await Perguntar(dns, nome, ct).ConfigureAwait(false));

    static async Task<string> Perguntar((string ip, string nome, string caminho) dns, string nome, CancellationToken fora)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(fora);
        prazo.CancelAfter(5000);
        var ct = prazo.Token;
        using var tcp = new TcpClient(AddressFamily.InterNetwork) { NoDelay = true };
        await tcp.ConnectAsync(IPAddress.Parse(dns.ip), 443, ct).ConfigureAwait(false);
        await using var tls = new SslStream(tcp.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = dns.nome }, ct).ConfigureAwait(false);
        await tls.WriteAsync(Encoding.ASCII.GetBytes($"GET {dns.caminho}?name={Uri.EscapeDataString(nome)}&type=A HTTP/1.1\r\nHost: {dns.nome}\r\nAccept: application/dns-json\r\nUser-Agent: salas\r\nConnection: close\r\n\r\n"), ct).ConfigureAwait(false);
        await tls.FlushAsync(ct).ConfigureAwait(false);
        var tudo = new MemoryStream();
        var b = new byte[4096];
        for (int n; tudo.Length < 32 * 1024 && (n = await tls.ReadAsync(b, ct).ConfigureAwait(false)) > 0;) tudo.Write(b, 0, n);
        return Encoding.UTF8.GetString(tudo.GetBuffer(), 0, (int)tudo.Length);
    }

    /// <summary>Os endereços IPv4 (tipo 1) da resposta em JSON.</summary>
    internal static IPAddress[] Ler(string resposta)
    {
        var achados = new System.Collections.Generic.List<IPAddress>();
        foreach (Match m in Regex.Matches(resposta, @"""type""\s*:\s*1\s*,[^{}]*?""data""\s*:\s*""(\d{1,3}(?:\.\d{1,3}){3})"""))
            if (IPAddress.TryParse(m.Groups[1].Value, out var ip)) achados.Add(ip);
        return achados.ToArray();
    }
}
