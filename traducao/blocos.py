"""Regrava o data.unity3d com blocos menores onde o jogo le pedacos soltos.

O Unity guarda o arquivo em blocos de 128 KB comprimidos em LZ4 e descompacta o bloco inteiro a cada leitura.
Ao abrir, o jogo le uns 200 mil objetos fora de ordem dentro de resources.assets, e refaz o mesmo trabalho
dezenas de vezes. Com blocos pequenos cada leitura custa pouco. As texturas (.resS) ficam como estavam.
uso: blocos.py ENTRADA SAIDA [KB por bloco, 0 = sem compressao]"""
import sys, struct, time
from concurrent.futures import ThreadPoolExecutor
import lz4.block

GRANDE = 128 << 10
MISTURADO = "resources.assets"
NO_FIM = 0x80 # o indice dos blocos vem depois dos dados

def zstr(b, p):
    q = b.index(0, p); return b[p:q].decode(), q + 1

def ler(b):
    p = 0
    ass, p = zstr(b, p); ver, = struct.unpack_from(">I", b, p); p += 4
    a, p = zstr(b, p); c, p = zstr(b, p)
    tam, cinfo, dinfo, flags = struct.unpack_from(">qIII", b, p); cabeca = p; p += 20
    assert ass == "UnityFS" and tam == len(b), (ass, tam, len(b))
    if ver >= 7: p = (p + 15) & ~15
    if flags & NO_FIM: info = b[len(b) - cinfo:]
    else: info = b[p:p + cinfo]; p += cinfo
    if flags & 0x3F: info = lz4.block.decompress(info, uncompressed_size=dinfo)
    if flags & 0x200: p = (p + 15) & ~15
    q = 16; n, = struct.unpack_from(">I", info, q); q += 4; blocos = []
    for _ in range(n): blocos.append(struct.unpack_from(">IIH", info, q)); q += 10
    m, = struct.unpack_from(">I", info, q); q += 4; nos = []
    for _ in range(m):
        o, s, f = struct.unpack_from(">qqI", info, q); nome, q = zstr(info, q + 20); nos.append((o, s, f, nome))
    return bytes(b[:cabeca]), ver, flags, bytes(info[:16]), blocos, nos, p

def main(entrada, saida, kb="16"):
    t0 = time.time(); kb = int(kb)
    b = memoryview(open(entrada, "rb").read()); b = bytes(b)
    cab, ver, flags, hash_, blocos, nos, p = ler(b)
    posic, q, acum = [], p, 0
    for d, c, f in blocos: posic.append((q, d, c, f, acum)); q += c; acum += d
    assert q == len(b) - (struct.unpack_from('>I', b, len(cab) + 8)[0] if flags & NO_FIM else 0), q
    ini, tam = next((o, s) for o, s, f, nome in nos if nome == MISTURADO)
    # so blocos inteiros dentro da faixa mudam; os outros passam sem tocar
    def novo(x):
        q, d, c, f, a = x
        cru = b[q:q + c]
        if a + d <= ini or a >= ini + tam: return [(d, c, f)], [cru]
        if f & 0x3F: cru = lz4.block.decompress(cru, uncompressed_size=d)
        if kb == 0: return [(d, d, f & ~0x3F)], [cru]
        t, dd = [], []
        for i in range(0, d, kb << 10):
            u = cru[i:i + (kb << 10)]; z = lz4.block.compress(u, mode="high_compression", compression=12, store_size=False)
            if len(z) < len(u): t.append((len(u), len(z), f & ~0x3F | 3)); dd.append(z)
            else: t.append((len(u), len(u), f & ~0x3F)); dd.append(u)
        return t, dd
    with ThreadPoolExecutor() as ex: r = list(ex.map(novo, posic))
    B = [x for t, _ in r for x in t]
    info = hash_ + struct.pack(">I", len(B)) + b"".join(struct.pack(">IIH", *x) for x in B) + struct.pack(">I", len(nos))
    for o, s, f, nome in nos: info += struct.pack(">qqI", o, s, f) + nome.encode() + b"\0"
    ci = lz4.block.compress(info, mode="high_compression", compression=12, store_size=False)
    c = len(cab) + 20
    if ver >= 7: c = (c + 15) & ~15
    ini_d = c if flags & NO_FIM else c + len(ci)
    if flags & 0x200: ini_d = (ini_d + 15) & ~15
    total = ini_d + sum(x[1] for x in B) + (len(ci) if flags & NO_FIM else 0)
    with open(saida, "wb") as g:
        g.write(cab + struct.pack(">qIII", total, len(ci), len(info), flags & ~0x3F | 3)); g.write(bytes(c - g.tell()))
        if not flags & NO_FIM: g.write(ci)
        g.write(bytes(ini_d - g.tell()))
        for _, dd in r:
            for x in dd: g.write(x)
        if flags & NO_FIM: g.write(ci)
        assert g.tell() == total
    print(len(blocos), "blocos viraram", len(B), "-", len(b) >> 20, "MB viraram", total >> 20, "MB em", round(time.time() - t0), "s")

if __name__ == "__main__": main(*sys.argv[1:])
