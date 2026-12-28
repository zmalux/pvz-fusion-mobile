<p align="center">
  <img src="docs/banner.svg" alt="PvZ Fusion Mobile: o mod já vem dentro, é só instalar e jogar" width="100%">
</p>

<p align="center">
  <a href="https://github.com/zmalux/pvz-fusion-mobile/releases/latest/download/PvZ-Fusion-Mod.apk"><img src="https://img.shields.io/badge/⬇_BAIXAR_O_APK-2E7D32?style=for-the-badge" alt="Baixar o APK" height="46"></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Fusion-4.2-F9A825" alt="Fusion 4.2">
  <img src="https://img.shields.io/badge/Android-64_bits-2E7D32" alt="Android 64 bits">
  <img src="https://img.shields.io/badge/idioma-português_(BR)-6D4C41" alt="Em português do Brasil">
  <img src="https://img.shields.io/badge/multiplayer-código_de_sala-AD1457" alt="Multiplayer por código de sala">
</p>

## 📲 Como instalar

1. Toque em **Baixar o APK** e pegue o arquivo `PvZ-Fusion-Mod.apk` (cerca de 680 MB).
2. Abra o arquivo. Se o celular pedir, permita instalar apps do navegador.
3. Abra o jogo.

Não precisa de Melon, de patch nem de computador. Quando o jogo abrir, este aviso aparece no topo da tela por alguns segundos:

> 🌻 **Fusion 1.0.7 • mod ligado**

## 🛟 Deu algo errado?

<details>
<summary><b>"App não instalado" ou "conflito com um pacote"</b></summary>

<br>Já existe no celular um Fusion com outra assinatura, como o que passou pelo Melon. Você precisa desinstalar esse antes, **e isso apaga o progresso**. Para guardar o progresso:

1. Copie a pasta `Android/data/com.LanPiaoPiao.PlantsVsZombiesRH/files` para outro lugar (pode deixar a pasta `il2cpp` de fora).
2. Desinstale o Fusion antigo e instale este.
3. Abra o jogo uma vez, feche e copie os arquivos de volta.

</details>

<details>
<summary><b>O Play Protect mostrou um aviso</b></summary>

<br>Ele costuma avisar sobre apps que não vêm da Play Store. Confira se você baixou o APK daqui e se o código SHA-256 é o mesmo que está na página da versão.

</details>

<details>
<summary><b>O jogo fechou, ou o aviso verde não apareceu</b></summary>

<br>Abra uma *issue* com o modelo do celular, a versão do Android e este arquivo:

`Android/data/com.LanPiaoPiao.PlantsVsZombiesRH/files/oi-fusion.log`

</details>

## 🎮 Como jogar com amigos

1. No menu do jogo, toque na placa **MULTIPLAYER**.
2. Um de vocês toca em **Criar Sala** e passa o código de 4 letras.
3. Os outros digitam o código e tocam em **Entrar na Sala**.

Não precisa de Steam, de computador nem de digitar endereço. O multiplayer é só entre celulares Android, e o servidor de salas precisa estar ligado.

## 🌱 O que vem no jogo

- **Coop**: todo mundo no mesmo gramado, com chat, marcação no mapa e um robô que ajuda a plantar.
- **Versus**: plantas contra zumbis, com escolha de mapa e neblina.
- **Heróis**: a coroa deixa você controlar uma planta ou um zumbi. Ande com o direcional da esquerda e use as duas habilidades nos botões da direita. Toque para mirar sozinho, ou segure e arraste até o alvo.
- **Treino de heróis**: sozinho na sala, no modo Versus.
- **Tudo em português**: menus, almanaques, avisos, botões, placas e a ajuda do editor de fases.

## 🔧 Para quem desenvolve

O Unity carrega o `liboifusion.so` antes do jogo. O carregador troca dois ponteiros na memória e não altera o código do jogo:

1. O `dlsym` importado pelo `libunity.so`, para saber quando o il2cpp ficou pronto.
2. O ponteiro de `GameAPP.Update`, para contar os quadros.

Se algum passo falhar, o jogo continua sem o mod e o motivo fica no log.

| Arquivo | O que faz |
|---|---|
| [`native/oifusion.c`](native/oifusion.c) | Carregador nativo (ARM64) |
| [`java/oifusion/Carregador.java`](java/oifusion/Carregador.java) | Liga o carregador e mostra o aviso |
| [`native/motor.c`](native/motor.c) e [`motor/`](motor) | Ligam o .NET dentro do jogo e carregam o mod |
| [`online/cliente`](online/cliente) | Salas por código, no lugar da Steam |
| [`online/servidor`](online/servidor) | Servidor de salas em Node.js, com túnel. [Como ligar e como ele é protegido](online/LEIA.md) |
| [`traducao/textos.jsonl`](traducao/textos.jsonl) | Os textos: chinês, inglês e português |
| [`traducao/gravar.py`](traducao/gravar.py) | Grava textos e imagens em português nos arquivos do jogo |
| [`traducao/astc.py`](traducao/astc.py) | Comprime as texturas soltas em ASTC 4x4, com a mesma aparência |
| [`traducao/blocos.py`](traducao/blocos.py) | Regrava os dados em blocos menores, para o jogo abrir mais rápido |
| [`montar.sh`](montar.sh) | Compila, coloca no APK, alinha e assina |

Para montar no Linux, instale `javac`, `dalvik-exchange`, `zip`, `zipalign` e `apksigner`. Depois:

```bash
export NDK=/caminho/do/ndk-r26d
export APKTOOL=/caminho/do/apktool-2.11.1.jar
export ANDROID_JAR=/caminho/do/android.jar

# 1. tradução (precisa dos repositórios do Tproplay e do Teyliu, veja os créditos)
unzip PvZ-Fusion-4.2-English-Android.apk 'assets/bin/Data/data.unity3d' 'assets/bin/Data/Managed/Metadata/*' -d ingles
python traducao/gravar.py Pvz-Fusion-Translation-Lite/scripts ingles/assets/bin/Data \
  PVZF-Translation/PvZ_Fusion_Translator/Localization/Portuguese traduzido

# 2. abertura mais rápida (opcional; pip install UnityPy astc-encoder-py lz4)
python traducao/astc.py traduzido/data.unity3d leve.unity3d
python traducao/blocos.py leve.unity3d traduzido/data.unity3d 16

# 3. APK
bash montar.sh PvZ-Fusion-4.2-English-Android.apk pvz-fusion-release.keystore PvZ-Fusion-Mod.apk traduzido
```

O APK de base e a chave vêm do [Pvz-Fusion-Translation-Lite](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite). A chave é pública de propósito, para que uma versão instale por cima da outra. Por isso, a assinatura não prova quem fez o APK: confira o SHA-256.

## 💛 Créditos

- **PvZ Fusion**: LanPiaoPiaoFly e equipe.
- **Mod de PC**: PvZ Fuzion Multiplayer 0.5.13, que serviu de base para esta versão de celular.
- **Tradução para o português**: EduardoSA8006, Bioxcis, NickZin006, Prats, Shel e Dgamer15, do [PVZF-Translation](https://github.com/Teyliu/PVZF-Translation) (licença [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/)). Os textos foram adaptados, e o que faltava para a 4.2 foi traduzido por IA. A pasta `traducao/` segue a mesma licença.
- **APK de base em inglês**: [Tproplay](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite).
- **Bibliotecas**: [.NET](https://github.com/dotnet/runtime) (MIT), [Il2CppInterop](https://github.com/BepInEx/Il2CppInterop) (LGPL-3.0), [HarmonyX](https://github.com/BepInEx/HarmonyX) e [MonoMod](https://github.com/MonoMod/MonoMod) (MIT) e [ws](https://github.com/websockets/ws) (MIT).
- **Plants vs. Zombies** é uma marca da Electronic Arts / PopCap. Este é um projeto de fãs, gratuito e sem ligação com elas.
