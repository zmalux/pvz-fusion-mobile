'use strict';
const test = require('node:test');
const assert = require('node:assert/strict');
const { WebSocket } = require('ws');
const { criarServidor } = require('./servidor.js');

async function montar(t, opcoes) {
  const s = criarServidor({ porta: 0, ...opcoes });
  const porta = s.porta = await s.abrir();
  t.after(() => s.fechar());
  const ligar = () => new Promise((ok, ruim) => {
    const ws = new WebSocket(`ws://127.0.0.1:${porta}`);
    const fila = [], espera = [];
    ws.on('message', (d, bin) => {
      const m = bin ? { bin: [...d] } : JSON.parse(d);
      const i = espera.findIndex((e) => e.f(m));
      if (i >= 0) espera.splice(i, 1)[0].ok(m); else fila.push(m);
    });
    const c = {
      ws, fila,
      manda: (o) => ws.send(JSON.stringify(o)),
      bytes: (...b) => ws.send(Buffer.from(b)),
      ate: (tipo) => new Promise((ok2, ruim2) => {
        const f = (m) => (tipo === 'bin' ? !!m.bin : m.t === tipo);
        const i = fila.findIndex(f);
        if (i >= 0) return ok2(fila.splice(i, 1)[0]);
        const r = setTimeout(() => ruim2(new Error('não chegou: ' + tipo)), 3000);
        espera.push({ f, ok: (m) => { clearTimeout(r); ok2(m); } });
      }),
    };
    ws.once('open', () => ok(c)); ws.once('error', ruim);
  });
  const sala = async (n) => {
    const a = await ligar(); a.manda({ t: 'criar', nome: 'A', versao: '1' });
    const ra = await a.ate('sala'); a.eu = ra; const lista = [a];
    for (let i = 1; i < n; i++) {
      const b = await ligar(); b.manda({ t: 'entrar', codigo: ra.codigo.toLowerCase(), nome: 'P' + i, versao: '1' });
      b.eu = await b.ate('sala'); lista.push(b);
    }
    return lista;
  };
  return { s, ligar, sala };
}
const dormir = (ms) => new Promise((r) => setTimeout(r, ms));

test('cria sala com código de 4 letras e aceita minúsculas', async (t) => {
  const { sala } = await montar(t);
  const [a, b] = await sala(2);
  assert.match(a.eu.codigo, /^[B-Z]{4}$/);
  assert.equal(a.eu.dono, a.eu.eu);
  assert.deepEqual(b.eu.membros.map((m) => m.nome), ['A', 'P1']);
  assert.equal((await a.ate('entrou')).id, b.eu.eu);
});

test('recusa código errado, versão diferente e sala cheia', async (t) => {
  const { ligar } = await montar(t);
  const a = await ligar(); a.manda({ t: 'criar', nome: 'A', versao: '1', max: 2 });
  const { codigo } = await a.ate('sala');
  const b = await ligar();
  b.manda({ t: 'entrar', codigo: 'AAAA', versao: '1' }); assert.equal((await b.ate('erro')).codigo, 'NAO_EXISTE');
  b.manda({ t: 'entrar', codigo, versao: '2' }); assert.equal((await b.ate('erro')).codigo, 'VERSAO');
  b.manda({ t: 'entrar', codigo, versao: '1' }); await b.ate('sala');
  const c = await ligar();
  c.manda({ t: 'entrar', codigo, versao: '1' }); assert.equal((await c.ate('erro')).codigo, 'CHEIA');
});

test('segura quem fica chutando códigos', async (t) => {
  const { ligar } = await montar(t, { errosDeCodigoPorMin: 3 });
  const b = await ligar(); let ultimo;
  for (let i = 0; i < 4; i++) { b.manda({ t: 'entrar', codigo: 'AAAA', versao: '1' }); ultimo = await b.ate('erro'); }
  assert.equal(ultimo.codigo, 'CALMA');
});

test('repassa para todos, para um só, e carimba o remetente', async (t) => {
  const { sala } = await montar(t);
  const [a, b, c] = await sala(3);
  a.bytes(0, 7, 8);
  assert.deepEqual((await b.ate('bin')).bin, [a.eu.eu, 7, 8]);
  assert.deepEqual((await c.ate('bin')).bin, [a.eu.eu, 7, 8]);
  b.bytes(c.eu.eu, 9);
  assert.deepEqual((await c.ate('bin')).bin, [b.eu.eu, 9]);
  await dormir(50);
  assert.equal(a.fila.filter((m) => m.bin).length, 0);
});

test('salas diferentes não se misturam', async (t) => {
  const { sala } = await montar(t);
  const [a] = await sala(2); const [, d] = await sala(2);
  a.bytes(0, 1); await dormir(80);
  assert.equal(d.fila.filter((m) => m.bin).length, 0);
});

test('quem cai volta para o mesmo lugar', async (t) => {
  const { sala, ligar } = await montar(t);
  const [a, b] = await sala(2);
  b.ws.terminate(); assert.equal((await a.ate('caiu')).id, b.eu.eu);
  const b2 = await ligar(); b2.manda({ t: 'voltar', codigo: b.eu.codigo, ficha: b.eu.ficha });
  const r = await b2.ate('sala');
  assert.equal(r.eu, b.eu.eu); assert.equal(r.voltou, true);
  await a.ate('voltou');
  a.bytes(0, 5); assert.deepEqual((await b2.ate('bin')).bin, [a.eu.eu, 5]);
});

test('host que não volta passa a sala adiante, e sala vazia some', async (t) => {
  const { sala, s } = await montar(t, { gracaMs: 60 });
  const [a, b, c] = await sala(3);
  a.ws.terminate();
  assert.deepEqual(await b.ate('saiu'), { t: 'saiu', id: a.eu.eu, escolha: false });
  assert.equal((await c.ate('dono')).id, b.eu.eu);
  await c.ate('saiu');
  b.manda({ t: 'sair' }); assert.equal((await c.ate('saiu')).escolha, true);
  c.ws.close(); await dormir(200);
  assert.equal(s.salas.size, 0);
});

test('só o dono expulsa e passa a sala', async (t) => {
  const { sala } = await montar(t);
  const [a, b, c] = await sala(3);
  b.manda({ t: 'expulsar', id: c.eu.eu }); b.manda({ t: 'dono', id: b.eu.eu }); await dormir(50);
  assert.equal(c.fila.some((m) => m.t === 'erro' || m.t === 'dono'), false);
  a.manda({ t: 'expulsar', id: c.eu.eu }); assert.equal((await c.ate('erro')).codigo, 'EXPULSO');
  a.manda({ t: 'dono', id: b.eu.eu }); assert.equal((await b.ate('dono')).id, b.eu.eu);
});

test('derruba quem passa do limite e ignora lixo', async (t) => {
  const { sala } = await montar(t, { msgsPorSeg: 20 });
  const [a, b] = await sala(2);
  b.ws.send('{nao é json'); b.manda({ t: 'constructor' }); b.manda({ t: 'ping', n: 1 });
  assert.equal((await b.ate('pong')).n, 1);
  const fechou = new Promise((ok) => b.ws.once('close', ok));
  for (let i = 0; i < 100; i++) b.bytes(0, 1);
  assert.equal(await fechou, 1008); await a.ate('caiu');
});

test('mensagem malformada não derruba o servidor', async (t) => {
  const { ligar } = await montar(t);
  const ruins = ['{"t":"criar","nome":{"toString":1}}', '{"t":"entrar","codigo":{"toString":1}}', '{"t":"voltar","codigo":{"toString":1}}',
    '{"t":{"toString":1}}', '{"t":"__proto__"}', '{"t":"criar","__proto__":{"x":1}}', '[]', 'null', '1', '{"t":"dono","id":{}}', '{"t":"expulsar"}', '{"t":"ping","meu":{"valueOf":1}}'];
  for (const r of ruins) { const c = await ligar(); c.ws.send(r); c.ws.send(Buffer.alloc(0)); c.ws.send(Buffer.from([0x7f, 1])); }
  await dormir(100);
  const a = await ligar(); a.manda({ t: 'criar', nome: 'A', versao: '1' });
  assert.ok((await a.ate('sala')).codigo);
});

test('recusa páginas de navegador', async (t) => {
  const { s } = await montar(t);
  const { porta } = s;
  const ws = new WebSocket(`ws://127.0.0.1:${porta}`, { origin: 'https://exemplo.com' });
  assert.match(await new Promise((ok) => ws.once('error', (e) => ok(e.message))), /401/);
});

test('limita conexões do mesmo IP', async (t) => {
  const { ligar } = await montar(t, { conexoesPorIp: 2 });
  await ligar(); await ligar(); const c = await ligar();
  assert.equal(await new Promise((ok) => c.ws.once('close', ok)), 1013);
});

test('com endereço fixo, IP inventado no cabeçalho não escapa do limite', async (t) => {
  const { s } = await montar(t, { conexoesPorIp: 2, fixo: true });
  const abrir = (i) => new WebSocket(`ws://127.0.0.1:${s.porta}`, { headers: { 'cf-connecting-ip': '1.1.1.' + i, 'x-forwarded-for': `9.9.9.${i}, 7.7.7.7` } });
  for (const i of [1, 2]) await new Promise((ok, ruim) => { const w = abrir(i); w.once('open', ok); w.once('error', ruim); });
  assert.equal(await new Promise((ok) => abrir(3).once('close', ok)), 1013);
});
