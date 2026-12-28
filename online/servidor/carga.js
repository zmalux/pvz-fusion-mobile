'use strict';
// Teste de carga: node carga.js ws://127.0.0.1:8080 [salas] [segundos]
// Cada sala tem 4 jogadores. O host manda 40 quadros/s de 1.500 bytes para todos; os outros mandam 40/s de 60 bytes para o host.
const { WebSocket } = require('ws');
const [url = 'ws://127.0.0.1:8080', nSalas = 20, seg = 10] = process.argv.slice(2);
const atrasos = []; let mandadas = 0;
const abrir = (o) => new Promise((ok, ruim) => {
  const ws = new WebSocket(url);
  ws.on('open', () => ws.send(JSON.stringify(o))); ws.on('error', ruim);
  ws.on('message', (d, bin) => {
    if (bin) return atrasos.push(performance.now() - d.readDoubleLE(1));
    const m = JSON.parse(d); if (m.t === 'sala') ok({ ws, m }); if (m.t === 'erro') ruim(new Error(m.msg));
  });
});
(async () => {
  const todos = [];
  for (let i = 0; i < nSalas; i++) {
    const h = await abrir({ t: 'criar', nome: 'h', versao: 'carga' }); todos.push([h, 1500, 0, 3]);
    for (let j = 0; j < 3; j++) todos.push([await abrir({ t: 'entrar', codigo: h.m.codigo, nome: 'c', versao: 'carga' }), 60, h.m.eu, 1]);
  }
  const relogios = todos.map(([c, tam, para, chegam]) => setInterval(() => {
    const b = Buffer.alloc(tam); b[0] = para; b.writeDoubleLE(performance.now(), 1); c.ws.send(b); mandadas += chegam;
  }, 25));
  setTimeout(() => {
    relogios.forEach(clearInterval);
    setTimeout(() => {
      atrasos.sort((a, b) => a - b);
      const p = (q) => atrasos[Math.floor(atrasos.length * q)].toFixed(1);
      console.log(`${nSalas} salas, ${todos.length} jogadores: ${atrasos.length} de ${mandadas} entregas; atraso mediano ${p(0.5)} ms, 99% em até ${p(0.99)} ms`);
      process.exit(0);
    }, 500);
  }, seg * 1000);
})().catch((e) => { console.error(e.message); process.exit(1); });
