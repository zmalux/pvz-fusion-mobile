#!/usr/bin/env bash
# Junta em uma pasta as DLLs que vão no APK, pré-compiladas para ARM64 onde ajuda a abrir mais rápido.
# Uso: pacote.sh pasta-das-dlls pasta-do-.net crossgen2 fecho.dll saida
set -euo pipefail
il=$(realpath "$1"); net=$(realpath "$2"); crossgen=$(realpath "$3"); fecho=$(realpath "$4"); mkdir -p "$5"; saida=$(realpath "$5")
rm -f "$saida"/*.dll
# mscorlib e netstandard: o Harmony pede pelo nome, sem referência escrita
dotnet "$fecho" "$il:$net" Motor PvZFuzionMultiplayer System.Private.CoreLib System.Runtime mscorlib netstandard 2>/dev/null | xargs cp -t "$saida"
# UnityEngine.CoreModule fica de fora: o crossgen2 11.0.1 quebra em um tipo das pontes. Ela roda pelo JIT.
precompila="Motor PvZFuzionMultiplayer 0Harmony MonoMod.Utils Mono.Cecil Il2CppInterop.Runtime Il2CppInterop.Common Il2CppInterop.HarmonySupport Assembly-CSharp Il2Cppmscorlib Unity.TextMeshPro UnityEngine.UI Core"
obra=$(mktemp -d); trap 'rm -rf "$obra"' EXIT
printf '%s\n' $precompila | xargs -P "$(nproc)" -I{} sh -c "'$crossgen' '$il/{}.dll' -o '$obra/{}.dll' -r '$il/*.dll' -r '$net/*.dll' --targetos android --targetarch arm64 -O > '$obra/{}.log' 2>&1 || { echo 'não pré-compilei {}'; rm -f '$obra/{}.dll'; }"
cp "$obra"/*.dll "$saida"/
du -sh "$saida"
