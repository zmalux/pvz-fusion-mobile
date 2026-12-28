#!/usr/bin/env bash
# Monta o APK pronto: Fusion 4.2 + carregador Oi Fusion.
# Uso: ./montar.sh fusion-original.apk chave.keystore saida.apk pasta-traduzida pasta-das-dlls pasta-nativa-do-.net
# A pasta-traduzida guarda o data.unity3d e o global-metadata.dat feitos por traducao/.
# A pasta-das-dlls sai de motor/pacote.sh. A nativa e a runtimes/android-arm64/native do pacote
# Microsoft.NETCore.App.Runtime.android-arm64 (libcoreclr.so, libclrjit.so, libSystem.*.so e o .dex).
# Precisa de: NDK (variavel NDK), apktool.jar (APKTOOL), android.jar (ANDROID_JAR),
#             javac, dalvik-exchange, zip, zipalign e apksigner.
set -euo pipefail

original=$(realpath "$1"); chave=$(realpath "$2"); saida=$(realpath -m "$3")
traduzido=$(realpath "$4"); dlls=$(realpath "$5"); net=$(realpath "$6")
raiz=$(cd "$(dirname "$0")" && pwd)
versao=$(sed -n 's/.*VERSAO = "\(.*\)";/\1/p' "$raiz/java/oifusion/Carregador.java")
clang="$NDK/toolchains/llvm/prebuilt/linux-x86_64/bin/aarch64-linux-android24-clang"
obra=$(mktemp -d); trap 'rm -rf "$obra"' EXIT
cd "$obra"

echo "1/5 Biblioteca nativa ($versao)"
mkdir -p novo/lib/arm64-v8a
"$clang" -O2 -Wall -Wextra -Werror -fvisibility=hidden -shared -s "-DVERSAO=\"$versao\"" \
  -Wl,-z,max-page-size=16384 -Wl,--build-id=none \
  "$raiz"/native/{oifusion,motor,gancho}.c -o novo/lib/arm64-v8a/liboifusion.so -llog -ldl

cp "$net"/lib{System.Native,System.Globalization.Native,System.IO.Compression.Native,System.Security.Cryptography.Native.Android}.so novo/lib/arm64-v8a/

echo "2/5 Classes Java"
javac -nowarn -source 8 -target 8 -cp "$ANDROID_JAR" -d classes "$raiz"/java/oifusion/*.java 2> javac.txt \
  || { cat javac.txt; exit 1; }
dalvik-exchange --dex --min-sdk-version=22 --output="$obra/novo/classes2.dex" classes
cp "$net/libSystem.Security.Cryptography.Native.Android.dex" novo/classes3.dex
mkdir -p novo/assets/fusion
(cd "$dlls" && zip -q -9 "$obra/novo/assets/fusion/dlls.zip" ./*.dll)
zip -q -9 -j novo/assets/fusion/dlls.zip "$net"/lib{coreclr,clrjit}.so
{ sha256sum novo/assets/fusion/dlls.zip | cut -c1-16; unzip -Z1 novo/assets/fusion/dlls.zip | wc -l; } > novo/assets/fusion/id.txt

echo "3/5 Ligacao na tela do Unity"
mkdir mini && (cd mini && unzip -q "$original" AndroidManifest.xml resources.arsc classes.dex && zip -q ../mini.apk ./*)
java -jar "$APKTOOL" d -q -r -o fonte mini.apk
python3 -I - fonte/smali/com/unity3d/player/UnityPlayerActivity.smali <<'PY'
import sys
arquivo = sys.argv[1]
texto = open(arquivo, encoding="utf-8").read()
CHAMA = "    invoke-static {p0}, Loifusion/Carregador;->%s(Landroid/app/Activity;)V\n\n"
antes = "    new-instance p1, Lcom/unity3d/player/UnityPlayer;\n"
depois = "->requestFocus()Z\n\n"
inicio = texto.index(".method protected onCreate(")
fim = texto.index(".end method", inicio)
corpo = texto[inicio:fim]
assert corpo.count(antes) == 1 and corpo.count(depois) == 1, "o Unity deste APK e diferente do esperado"
corpo = corpo.replace(antes, CHAMA % "preparar" + antes).replace(depois, depois + CHAMA % "mostrar")
open(arquivo, "w", encoding="utf-8").write(texto[:inicio] + corpo + texto[fim:])
PY
java -jar "$APKTOOL" b -q -o ligado.apk fonte
unzip -q -o ligado.apk classes.dex -d novo

echo "4/5 APK"
# O Unity so troca a copia dos textos do codigo (global-metadata.dat) que guarda no celular quando este numero muda.
mkdir -p novo/assets/bin/Data
m=$(sha256sum "$traduzido/global-metadata.dat")
printf %s "${m:0:8}-${m:8:4}-4${m:13:3}-8${m:17:3}-${m:20:12}" > novo/assets/bin/Data/unity_app_guid
cp "$original" junto.apk
zip -q -d junto.apk 'META-INF/*.SF' 'META-INF/*.RSA' 'META-INF/*.MF' classes.dex || true
(cd novo && zip -q -r ../junto.apk .)
mkdir -p trad/assets/bin/Data/Managed/Metadata
ln -s "$traduzido/data.unity3d" trad/assets/bin/Data/data.unity3d
ln -s "$traduzido/global-metadata.dat" trad/assets/bin/Data/Managed/Metadata/global-metadata.dat
# o Unity le o data.unity3d direto do APK: ele precisa ficar sem compressao
(cd trad && zip -q -0 ../junto.apk assets/bin/Data/data.unity3d \
         && zip -q ../junto.apk assets/bin/Data/Managed/Metadata/global-metadata.dat)
zipalign -f 4 junto.apk alinhado.apk

echo "5/5 Assinatura"
apksigner sign --ks "$chave" --ks-pass pass:android --key-pass pass:android \
  --v1-signing-enabled true --v2-signing-enabled true --v3-signing-enabled true --out "$saida" alinhado.apk
rm -f "$saida.idsig"
sha256sum "$saida"
