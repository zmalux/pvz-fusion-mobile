# Multiplayer online por código de sala

- `servidor/`: servidor de salas e relay em Node.js, com uma dependência só (`ws`).
- `cliente/`: o que entra no mod. `SalaOnline.cs` e `MiniWebSocket.cs` não dependem do Unity; `TelaSala.cs` é a janela; `ExemploPlantio.cs` mostra o caminho de um evento com o host mandando.
- `teste/`: prova o cliente contra o servidor de verdade.

## Ligar no PC
Precisa do Windows, do Node.js 24 ou mais novo e do `chave.json`, que assina o aviso para os celulares.

- `iniciar.bat`: liga em uma janela. Na primeira vez baixa o cloudflared e confere a assinatura. Fechar a janela desliga.
- `instalar.bat`: liga junto com o Windows, sem janela e antes do login. `remover.bat` desfaz.

- `status.bat`: mostra se está ligado, quem usa a porta 6768 e as últimas linhas do registro.

O endereço normalmente vem de um túnel gratuito da Cloudflare e muda a cada vez. Às vezes ela abre o túnel e não cria o endereço (erro 1016): o servidor espera 10 minutos antes de pedir outro, porque pedidos demais fazem a Cloudflare bloquear o PC por um tempo (429). Se você tem um endereço que não muda e leva a `http://127.0.0.1:6768`, escreva só o nome dele em `endereco.txt`, nesta pasta, e rode o `instalar.bat`: o cloudflared nem é aberto.

O [Tailscale](https://tailscale.com/download/windows) dá um endereço assim de graça:

```powershell
tailscale up --unattended --hostname=salas --accept-dns=false
tailscale funnel --bg http://127.0.0.1:6768   # na primeira vez, abre uma página para aprovar
```

Medido em 28/12/2026, de um jogador ao outro: cerca de 310 ms pelo Tailscale e 150 ms pela Cloudflare.

O que ele faz fica em `C:\ProgramData\Salas Fusion\registro.txt`. Depois de atualizar os arquivos desta pasta ou o Node.js, rode o `instalar.bat` de novo.

## Segurança
O servidor só guarda quem está em cada sala e repassa bytes: nada que chega da rede vira comando, arquivo ou programa. Mesmo que alguém ache uma falha nele:

| Barreira | O que impede |
|---|---|
| Só escuta em `127.0.0.1`; quem vem de fora passa pelo túnel | Porta aberta no roteador, varredura do IP de casa |
| Modo de permissões do Node (`regras()` no `iniciar.js`) | Abrir cmd ou PowerShell, ler ou gravar arquivos, carregar DLL, `eval` |
| Firewall bloqueia o `salas.exe` (só com o `instalar.bat`) | Conexão de volta para o atacante (shell reverso), acesso à rede de casa |
| Conta LOCAL SERVICE sem privilégios (só com o `instalar.bat`) | Chegar aos arquivos do usuário ou virar administrador |
| Pasta em Arquivos de Programas (só com o `instalar.bat`) | Trocar os arquivos do servidor sem ser administrador |
| Limites por conexão, por IP e de tamanho; mensagem estranha derruba só quem mandou | Derrubar o servidor com lixo |

Isso não protege contra um ataque de volume contra a Cloudflare nem contra falhas novas no Node ou no Windows: mantenha os dois atualizados.

## Ligar em uma VPS (Ubuntu)
Libere as portas TCP 80 e 443 no painel, copie a pasta `servidor` com o `chave.json` e rode:
```
cd servidor && sudo bash instalar-vps.sh
```
Ele usa o IP público com o [sslip.io](https://sslip.io), tira o certificado com o Caddy, isola o servidor como no PC e avisa os celulares. Se você tem domínio: `sudo bash instalar-vps.sh salas.exemplo.com`.

Só um servidor pode avisar os celulares de cada vez. Depois que a VPS responder, rode o `remover.bat` no PC.

## Testar
```
cd servidor && npm install && npm test
PORT=6768 node servidor.js          # em outra janela
cd ../teste && dotnet run -- ws://127.0.0.1:6768
node ../servidor/carga.js ws://127.0.0.1:6768 20 10
```

## Estado
O servidor e o cliente passaram nos testes acima. O cliente também passou no .NET 11 de Android ARM64 emulado, por `ws://`. O cliente está no APK e já ligou celular e emulador na mesma sala.

`wss://` (o túnel da Cloudflare) usa a criptografia do Android, que só funciona depois que o Java carrega `libSystem.Security.Cryptography.Native.Android.so`. Sem isso o processo fecha. O carregador do APK precisa fazer essa carga antes de ligar o .NET.

O .NET 11 emulado só ficou estável com `DOTNET_EnableArm64Rcpc2=0` (9 de 9 execuções certas; sem isso, 19 de 20 fecharam no meio, com `NullReferenceException` ou falha de memória dentro do runtime). Não dá para saber daqui se o defeito é do emulador (qemu 8.2.2) ou do runtime. O carregador deve ligar essa variável antes de `coreclr_initialize`: o custo é desprezível e evita o problema nos dois casos.

## Trocar a chave que assina o aviso

Rode `node trocar-chave.js` na pasta `servidor`. Ele guarda a chave em uso como `chave-antiga.json`, cria outra em `chave.json` e mostra o canal e a chave pública novos, que vão em `cliente/AchaServidor.cs` antes de montar o APK.

Enquanto `chave-antiga.json` existir, o servidor avisa nos dois canais, então os APKs antigos continuam achando a sala. Quando ninguém mais usar a versão antiga, apague esse arquivo e rode `instalar.bat` de novo. Nenhum arquivo `chave*.json` pode ir para o GitHub.
