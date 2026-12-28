# Multiplayer online por código de sala

- `servidor/`: servidor de salas e relay em Node.js, com uma dependência só (`ws`).
- `cliente/`: o que entra no mod. `SalaOnline.cs` e `MiniWebSocket.cs` não dependem do Unity; `TelaSala.cs` é a janela; `ExemploPlantio.cs` mostra o caminho de um evento com o host mandando.
- `teste/`: prova o cliente contra o servidor de verdade.

## Ligar no PC
Abra `servidor/iniciar.bat`. Ele liga o servidor e um túnel da Cloudflare, e mostra o endereço para usar no jogo.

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
