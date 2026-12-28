"""Troca as texturas do jogo guardadas soltas (RGBA32) por ASTC 4x4: a aparencia e a mesma,
ocupam um quarto da memoria de video e o jogo abre mais rapido.
uso: astc.py ENTRADA SAIDA"""
import sys, time, collections
from concurrent.futures import ProcessPoolExecutor
import UnityPy, astc_encoder as A
from UnityPy.streams import EndianBinaryReader

RGBA32, ASTC4 = 4, 48
MINIMO = 64 << 10   # abaixo disto o ganho nao aparece
COR = 1             # m_ColorSpace: 0 sao mascaras e dados, que precisam do valor exato

def tamanhos(w, h, mips):
    return [(max(1, w >> k), max(1, h >> k)) for k in range(mips)]

def comprime(t):
    pid, w, h, mips, dados = t
    cx = A.ASTCContext(A.ASTCConfig(A.ASTCProfile.LDR_SRGB, 4, 4, 1, 60), 1)
    sw = A.ASTCSwizzle.from_str("RGBA")
    sai, p = [], 0
    for x, y in tamanhos(w, h, mips):
        n = x * y * 4
        sai.append(cx.compress(A.ASTCImage(A.ASTCType.U8, x, y, 1, dados[p:p + n]), sw)); p += n
        assert len(sai[-1]) == (x + 3) // 4 * ((y + 3) // 4) * 16
    return pid, b"".join(sai)

def main(entrada, saida):
    t0 = time.time()
    env = UnityPy.load(entrada)
    F = env.file.files
    nome = "resources.assets.resS"
    velho = F[nome]
    b = bytearray(velho.bytes)
    alvo, lista = {}, []
    for v in F["resources.assets"].objects.values():
        if v.type.name != "Texture2D": continue
        d = v.parse_as_object(); s = d.m_StreamData
        if d.m_TextureFormat != RGBA32 or d.m_IsReadable or not s or s.size < MINIMO or d.m_ColorSpace != COR: continue
        if not s.path.endswith(nome) or d.m_ImageCount != 1: continue
        assert s.size == sum(x * y * 4 for x, y in tamanhos(d.m_Width, d.m_Height, d.m_MipCount)), d.m_Name
        alvo[v.path_id] = d
        lista.append((v.path_id, d.m_Width, d.m_Height, d.m_MipCount, bytes(b[s.offset:s.offset + s.size])))
    antes = depois = 0
    lista.sort(key=lambda t: -len(t[4]))
    with ProcessPoolExecutor() as ex:
        for pid, novo in ex.map(comprime, lista):
            d = alvo[pid]; s = d.m_StreamData
            antes += s.size; depois += len(novo)
            b[s.offset:s.offset + s.size] = novo + bytes(s.size - len(novo)) # o resto vira zeros, que somem na compressao
            s.size = d.m_CompleteImageSize = len(novo); d.m_TextureFormat = ASTC4
            d.save()
    r = EndianBinaryReader(bytes(b)); r.flags = velho.flags; F[nome] = r
    print(len(lista), "texturas,", antes >> 20, "MB viraram", depois >> 20, "MB em", round(time.time() - t0), "s", flush=True)
    open(saida, "wb").write(env.file.save(packer="lz4"))
    print("gravado em", round(time.time() - t0), "s")

if __name__ == "__main__": main(*sys.argv[1:])
