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
