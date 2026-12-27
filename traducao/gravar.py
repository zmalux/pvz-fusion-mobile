"""Grava a traducao em portugues dentro do Fusion 4.2 (Android, versao em ingles).

Uso: python gravar.py <kit> <pasta-en> <imagens-pt> <saida>
  kit         pasta scripts/ do repositorio Tproplay/Pvz-Fusion-Translation-Lite
  pasta-en    assets/bin/Data tirado do APK em ingles
  imagens-pt  Localization/Portuguese do repositorio Teyliu/PVZF-Translation
  saida       recebe data.unity3d e global-metadata.dat, para o montar.sh
Precisa de: pip install "UnityPy==1.25.3"
"""
import collections
import json
import pathlib
import re
import sys

import UnityPy
from PIL import Image

AQUI = pathlib.Path(__file__).resolve().parent
ICONES = "ui/travelrogue/"


def ler_textos():
    literais, telas, arquivos = {}, {}, collections.defaultdict(list)
    icones = collections.defaultdict(set)
    limpo = lambda s: re.sub(r"<[^>]+>", "", s).strip()
    for linha in open(AQUI / "textos.jsonl", encoding="utf-8"):
        t = json.loads(linha)
        if t["onde"] == "meta":
            literais[t["id"]] = t
            for nome in (t["zh"], t["en"]):
                icones[limpo(nome).lower()].add(limpo(t["pt"]))
        elif t["onde"].startswith("ui"):
            telas[tuple(t["id"])] = t
        else:
            arquivo, objeto, caminho = t["id"]
            arquivos[arquivo, objeto].append((caminho, t["en"], t["pt"]))
    return literais, telas, arquivos, icones


def gravar_literais(metadata, literais, analisar, montar):
    base = metadata.read_bytes()
    desenho, atual = analisar(base)
    novos = [x.raw for x in atual]
    for i, t in literais.items():
        if atual[i].text != t["en"]:
            raise SystemExit(f"O literal {i} nao e o esperado: este APK e outro.")
        novos[i] = t["pt"].encode()
    return montar(base, desenho, novos)


def trocar_json(obj, trocas):
    dados = obj.read()
    marca = "\ufeff" if dados.m_Script.startswith("\ufeff") else ""
    texto = dados.m_Script.lstrip("\ufeff")
    arvore = json.loads(texto)
    for caminho, antes, depois in trocas:
        no = arvore
        for passo in caminho[:-1]:
            no = no[passo]
        if no[caminho[-1]] != antes:
            raise SystemExit(f"O texto em {caminho} nao e o esperado.")
        no[caminho[-1]] = depois
    recuo = re.match(r"\s*[\{\[]\r?\n( +)", texto)
    dados.m_Script = marca + json.dumps(arvore, ensure_ascii=False, indent=len(recuo.group(1)) if recuo else None)
    dados.save()


def trocar_imagem(obj, arquivo):
    dados, nova = obj.read(), Image.open(arquivo).convert("RGBA")
    tamanho = (dados.m_Width, dados.m_Height)
    if nova.size != tamanho:
        escala = min(tamanho[0] / nova.width, tamanho[1] / nova.height)
        menor = nova.resize((round(nova.width * escala), round(nova.height * escala)), Image.LANCZOS)
        nova = Image.new("RGBA", tamanho)
        nova.paste(menor, (0, 0))
    dados.image = nova
    dados.save()


def apelidar_icones(obj, icones):
    """O jogo acha o icone do equipamento pelo nome traduzido; a lista tem de ficar em ordem."""
    dados = obj.read()
    lista = list(dados.m_Container)
    tem = {(chave, valor.path_id) for chave, valor in lista}
    for chave, valor in list(lista):
        if not chave.startswith(ICONES) or "/cards/" in chave:
            continue
        for nome in icones.get(chave[len(ICONES):].lower(), ()):
            # o Unity pode so baixar as letras sem acento: guarda as duas formas
            for forma in {nome.lower(), "".join(c.lower() if c.isascii() else c for c in nome)}:
                nova = ICONES + forma
                if len(forma) < 60 and (nova, valor.path_id) not in tem:
                    tem.add((nova, valor.path_id))
                    lista.append((nova, valor))
    dados.m_Container = sorted(lista, key=lambda par: par[0].encode())
    dados.save()


def main():
    kit, ingles, imagens, saida = map(pathlib.Path, sys.argv[1:5])
    sys.path.insert(0, str(kit))
    from lib.bundle_ui import discover_ui_script_ids
    from lib.il2cpp_metadata import build_metadata, parse_metadata
    from lib.unity_binary import read_ui_text, replace_input_field_text, replace_tmp_text, replace_ui_text

    literais, telas, arquivos, icones = ler_textos()
    saida.mkdir(parents=True, exist_ok=True)
    (saida / "global-metadata.dat").write_bytes(
        gravar_literais(ingles / "Managed/Metadata/global-metadata.dat", literais, parse_metadata, build_metadata))

    figuras = {f.stem: f for pasta in (imagens / "Textures", imagens / "Sprites", AQUI / "imagens")
               for f in pasta.rglob("*.png")}
    ambiente = UnityPy.load(str(ingles / "data.unity3d"))
    textos_ui = discover_ui_script_ids(ambiente)[1]
    conta = collections.Counter()
    for obj in ambiente.objects:
        chave, tipo = (obj.assets_file.name, obj.path_id), obj.type.name
        if chave in telas:
            t, cru = telas[chave], obj.get_raw_data()
            if t["onde"] == "ui-tmp":
                cru = replace_tmp_text(cru, t["pt"])
            elif t["onde"] == "ui-ui":
                cru = replace_ui_text(cru, t["pt"], textos_ui if read_ui_text(cru, textos_ui) else None)
            else:
                cru = replace_input_field_text(cru, t["pt"])
            obj.set_raw_data(cru)
            conta["telas"] += 1
        elif chave in arquivos:
            trocar_json(obj, arquivos[chave])
            conta["arquivos"] += 1
        elif tipo == "Texture2D" and obj.peek_name() in figuras:
            trocar_imagem(obj, figuras[obj.peek_name()])
            conta["imagens"] += 1
        elif tipo == "ResourceManager":
            apelidar_icones(obj, icones)
    (saida / "data.unity3d").write_bytes(ambiente.file.save(packer="lz4"))
    print("literais", len(literais), dict(conta))


if __name__ == "__main__":
    main()
