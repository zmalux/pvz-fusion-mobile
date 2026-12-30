'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const { enderecoFixo } = require('./iniciar.js');

test('endereco.txt: aceita o nome com ou sem https e recusa o resto', () => {
  const f = path.join(fs.mkdtempSync(path.join(os.tmpdir(), 'salas-')), 'endereco.txt');
  assert.equal(enderecoFixo(f), '');
  for (const bom of ['pc.casa.ts.net', '\uFEFFhttps://PC.casa.ts.net/\r\n']) { fs.writeFileSync(f, bom); assert.equal(enderecoFixo(f), 'pc.casa.ts.net'); }
  for (const ruim of ['', 'localhost', 'a.b/../c', 'pc.ts.net|x', 'http://pc.ts.net']) { fs.writeFileSync(f, ruim); assert.throws(() => enderecoFixo(f)); }
});

test('trocar a chave avisa os dois canais, cada um com a sua assinatura', async (t) => {
  const os = require('node:os'), crypto = require('node:crypto');
  const { trocar } = require('./trocar-chave.js'), { avisadores } = require('./aviso.js');
  const pasta = fs.mkdtempSync(path.join(os.tmpdir(), 'chave-'));
  t.after(() => fs.rmSync(pasta, { recursive: true, force: true }));
  const velha = trocar(pasta), nova = trocar(pasta);
  assert.notEqual(velha.canal, nova.canal);
  assert.throws(() => trocar(pasta), /já foi trocada/);
  const enviados = {};
  t.mock.method(globalThis, 'fetch', async (url, o) => { enviados[url.split('/').pop()] = o.body; return { ok: true }; });
  const avisar = avisadores(() => {}, pasta);
  await avisar('pc.exemplo.ts.net');
  avisar(null);
  for (const k of [velha, nova]) {
    const [v, hora, endereco, assinatura] = enviados[k.canal].split('|');
    const chave = crypto.createPublicKey({ key: Buffer.from(k.publica, 'base64'), format: 'der', type: 'spki' });
    const confere = (c) => crypto.verify('sha256', Buffer.from(`${v}|${hora}|${endereco}`), { key: c, dsaEncoding: 'ieee-p1363' }, Buffer.from(assinatura, 'base64url'));
    assert.equal(endereco, 'pc.exemplo.ts.net');
    assert.ok(confere(chave));
  }
});
