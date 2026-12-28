# Multiplayer online por código de sala

- `servidor/`: servidor de salas e relay em Node.js, com uma dependência só (`ws`).
- `cliente/`: o que entra no mod. `SalaOnline.cs` e `MiniWebSocket.cs` não dependem do Unity; `TelaSala.cs` é a janela; `ExemploPlantio.cs` mostra o caminho de um evento com o host mandando.
- `teste/`: prova o cliente contra o servidor de verdade.

## Ligar no PC
Abra `servidor/iniciar.bat`. Ele baixa o cloudflared na primeira vez (conferindo a assinatura), liga o servidor e o túnel e copia o endereço para usar no jogo. Fechar a janela desliga os dois. Precisa do Node.js 20 ou mais novo.

Conferido em um Windows 11: dois jogadores pelo túnel, com 145 ms de ida e volta entre eles.

## Ligar em uma VPS (Ubuntu)
```
cd servidor && sudo bash instalar-vps.sh 8080
```

## Testar
```
cd servidor && npm install && npm test
PORT=8080 node servidor.js          # em outra janela
cd ../teste && dotnet run -- ws://127.0.0.1:8080
node ../servidor/carga.js ws://127.0.0.1:8080 20 10
```

## Estado
O servidor e o cliente passaram nos testes acima. O cliente também passou no .NET 11 de Android ARM64 emulado, por `ws://`. A janela compila contra o jogo 4.2, mas ainda não foi vista em um celular, e nada disto está no APK ainda.

`wss://` (o túnel da Cloudflare) usa a criptografia do Android, que só funciona depois que o Java carrega `libSystem.Security.Cryptography.Native.Android.so`. Sem isso o processo fecha. O carregador do APK precisa fazer essa carga antes de ligar o .NET.

O .NET 11 emulado só ficou estável com `DOTNET_EnableArm64Rcpc2=0` (9 de 9 execuções certas; sem isso, 19 de 20 fecharam no meio, com `NullReferenceException` ou falha de memória dentro do runtime). Não dá para saber daqui se o defeito é do emulador (qemu 8.2.2) ou do runtime. O carregador deve ligar essa variável antes de `coreclr_initialize`: o custo é desprezível e evita o problema nos dois casos.
