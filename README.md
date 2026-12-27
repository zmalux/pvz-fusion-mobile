<p align="center">
  <img src="docs/banner.svg" alt="PvZ Fusion Mobile: o mod já vem dentro, é só instalar e jogar" width="100%">
</p>

<p align="center">
  <a href="../../releases/latest"><img src="https://img.shields.io/badge/⬇_BAIXAR_O_APK-2E7D32?style=for-the-badge" alt="Baixar o APK" height="46"></a>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/Fusion-4.2-F9A825" alt="Fusion 4.2">
  <img src="https://img.shields.io/badge/Android-64_bits-2E7D32" alt="Android 64 bits">
  <img src="https://img.shields.io/badge/etapa-1_(em_teste)-6D4C41" alt="Etapa 1, em teste">
</p>

## 📲 Como instalar

1. Toque em **Baixar o APK** e pegue o arquivo `PvZ-Fusion-Mod.apk` (cerca de 640 MB).
2. Abra o arquivo. Se o celular pedir, permita instalar apps do navegador.
3. Abra o jogo.

Não precisa de Melon, de patch nem de computador. Quando o jogo abrir, este aviso aparece no topo da tela por alguns segundos:

> 🌻 **Oi Fusion 0.4.0 • mod ligado**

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

## 🌱 O que já funciona

| Etapa | O que traz | Situação |
|:-:|---|---|
| 1 | O jogo abre com o mod carregado | 🟡 Em teste |
| 2 em diante | Tradução e multiplayer | ⏳ Depois da etapa 1 |

## 🔧 Para quem desenvolve

O Unity carrega o `liboifusion.so` antes do jogo. O carregador troca dois ponteiros na memória e não altera o código do jogo:

1. O `dlsym` importado pelo `libunity.so`, para saber quando o il2cpp ficou pronto.
2. O ponteiro de `GameAPP.Update`, para contar os quadros.

Se algum passo falhar, o jogo continua sem o mod e o motivo fica no log.

| Arquivo | O que faz |
|---|---|
| [`native/oifusion.c`](native/oifusion.c) | Carregador nativo (ARM64) |
| [`java/oifusion/Carregador.java`](java/oifusion/Carregador.java) | Liga o carregador e mostra o aviso |
| [`montar.sh`](montar.sh) | Compila, coloca no APK, alinha e assina |

Para montar no Linux, instale `javac`, `dalvik-exchange`, `zip`, `zipalign` e `apksigner`. Depois:

```bash
export NDK=/caminho/do/ndk-r26d
export APKTOOL=/caminho/do/apktool-2.11.1.jar
export ANDROID_JAR=/caminho/do/android.jar

bash montar.sh PvZ-Fusion-4.2-English-Android.apk pvz-fusion-release.keystore PvZ-Fusion-Mod.apk
```

O APK de base e a chave vêm do [Pvz-Fusion-Translation-Lite](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite). A chave é pública de propósito, para que uma versão instale por cima da outra. Por isso, a assinatura não prova quem fez o APK: confira o SHA-256.

## 💛 Créditos

- **PvZ Fusion**: LanPiaoPiaoFly e equipe.
- **APK de base em inglês**: [Tproplay](https://github.com/Tproplay/Pvz-Fusion-Translation-Lite).
- **Plants vs. Zombies** é uma marca da Electronic Arts / PopCap. Este é um projeto de fãs, gratuito e sem ligação com elas.
