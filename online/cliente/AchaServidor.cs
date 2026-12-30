using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace FusionOnline;

/// <summary>
/// Descobre sozinho o endereço do servidor de salas, que muda a cada vez que o túnel abre.
/// O iniciar.js publica "v1|hora|endereço|assinatura" num canal do ntfy.sh. Qualquer um pode escrever no canal,
/// então só vale o aviso assinado com a chave que fica no PC do servidor; entre os válidos, vale o mais novo.
/// </summary>
static class AchaServidor
{
    const string Casa = "ntfy.sh", Canal = "fzn-b37e97aa13bb84fa0126c4ed";
    const string ChavePublica = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE63bo8k87AKns/NUh7+RxccRSE0kc37lepaHXTA3LNLvNYMmnrhdNYkRrAr49bhlbfgLgPYrHdML0JJZYdOSaEw==";

    public static async Task<Uri> Achar(CancellationToken ct)
    {
        string endereco = Escolher(await Baixar(ct).ConfigureAwait(false), ChavePublica);
        return endereco == null ? null : SalaOnline.Endereco(endereco);
    }

    static async Task<string> Baixar(CancellationToken ct)
    {
        using var tcp = new TcpClient { NoDelay = true };
        await Ligacao.Abrir(tcp, Casa, 443, ct).ConfigureAwait(false);
        await using var tls = new SslStream(tcp.GetStream());
        await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = Casa }, ct).ConfigureAwait(false);
        await tls.WriteAsync(Encoding.ASCII.GetBytes($"GET /{Canal}/json?poll=1&since=12h HTTP/1.0\r\nHost: {Casa}\r\nUser-Agent: salas\r\nConnection: close\r\n\r\n"), ct).ConfigureAwait(false);
        await tls.FlushAsync(ct).ConfigureAwait(false);
        var tudo = new MemoryStream();
        var b = new byte[8192];
        for (int n; tudo.Length < 256 * 1024 && (n = await tls.ReadAsync(b, ct).ConfigureAwait(false)) > 0;) tudo.Write(b, 0, n);
        return Encoding.UTF8.GetString(tudo.GetBuffer(), 0, (int)tudo.Length);
    }

    internal static string Escolher(string texto, string chavePublica)
    {
        using var chave = ECDsa.Create();
        chave.ImportSubjectPublicKeyInfo(Convert.FromBase64String(chavePublica), out _);
        long melhor = 0;
        string endereco = null;
        foreach (Match m in Regex.Matches(texto, @"(v1\|(\d{10})\|([a-z0-9.-]{4,100}))\|([A-Za-z0-9_-]{86})(?![A-Za-z0-9_-])"))
        {
            long hora = long.Parse(m.Groups[2].Value);
            if (hora <= melhor) continue;
            var assinatura = Convert.FromBase64String(m.Groups[4].Value.Replace('-', '+').Replace('_', '/') + "==");
            if (!chave.VerifyData(Encoding.ASCII.GetBytes(m.Groups[1].Value), assinatura, HashAlgorithmName.SHA256)) continue;
            melhor = hora;
            endereco = m.Groups[3].Value;
        }
        return endereco;
    }
}
