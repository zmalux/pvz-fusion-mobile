'use strict';
// Salas por código + relay. Não conhece as regras do jogo: só guarda quem está
// em cada sala e repassa bytes. Tudo fica na memória, sem banco de dados.
//
// Texto (JSON)  = controle da sala.
// Binário       = jogo. Do cliente: [destino][dados]. Para o cliente: [remetente][dados].
//   destino: bits 0-6 = id do jogador (0 = todos os outros); bit 7 = descartável.
const http = require('node:http');
const crypto = require('node:crypto');
const { WebSocketServer } = require('ws');

const LETRAS = 'BCDFGHJKLMNPQRSTVWXZ'; // sem vogais: não forma palavras nem confunde O com 0
const DESCARTAVEL = 0x80;

const PADRAO = {
  porta: Number(process.env.PORT) || 8080,
  endereco: undefined,       // undefined = aceita conexões de fora
  maxSalas: 200,
  maxJogadores: 12,          // 8 jogadores + 4 espectadores, como no mod do PC
  gracaMs: 30_000,           // tempo guardando o lugar de quem caiu
  pingMs: 10_000,
  maxQuadro: 256 * 1024,
  msgsPorSeg: 400,
  bytesPorSeg: 256 * 1024,
  filaDescartavel: 64 * 1024, // acima disso, posições velhas são jogadas fora
  filaMaxima: 2 * 1024 * 1024, // acima disso, a conexão está perdida
  errosDeCodigoPorMin: 20,
  maxConexoes: 1500,
  conexoesPorIp: 24,         // várias pessoas podem dividir o mesmo IP (casa, operadora)
  sondaMs: 500,              // de quanto em quanto tempo mede a fila de cada celular
  atrasoMaximo: 150,         // ms de fila; acima disso, posições velhas são jogadas fora
};

function criarServidor(opcoes = {}) {
  const cfg = { ...PADRAO, ...opcoes };
  const salas = new Map();   // código -> sala
  const tentativas = new Map(); // ip -> { n, ate }
  const porIp = new Map();   // ip -> conexões abertas

  const web = http.createServer({ headersTimeout: 10_000, requestTimeout: 10_000, connectionsCheckingInterval: 5_000 }, (req, res) => {
    res.writeHead(200, { 'content-type': 'text/plain', 'x-fusion-server': 'salas' });
    res.end('ok');
  });
  web.maxConnections = cfg.maxConexoes;
  const wss = new WebSocketServer({ server: web, maxPayload: cfg.maxQuadro, perMessageDeflate: false,
    // O jogo não manda Origin; quem manda é página aberta em navegador.
    verifyClient: ({ req }) => !req.headers.origin });

  // ws propaga os erros do servidor HTTP. Durante listen, o erro também
  // chega à promessa abrir(); sem este listener, o Node encerra antes dela.
  wss.on('error', (e) => {
    if (web.listening) console.error('Erro WebSocket: ' + e.message);
  });

  const mandar = (ws, obj) => { if (ws && ws.readyState === 1) ws.send(JSON.stringify(obj)); };
  const avisar = (sala, obj, menos) => {
    const texto = JSON.stringify(obj);
    for (const m of sala.membros.values()) if (m !== menos && m.ws?.readyState === 1) m.ws.send(texto);
  };
  const erro = (ws, codigo, msg) => mandar(ws, { t: 'erro', codigo, msg });

  // Atrás de um túnel, todo mundo chega como 127.0.0.1; só nesse caso o cabeçalho vale.
  function ipDe(req) {
    const direto = req.socket.remoteAddress || '';
    const local = direto === '::1' || direto.endsWith('127.0.0.1');
    // Fora da Cloudflare, qualquer um pode inventar o cf-connecting-ip: só vale o último endereço, que o próprio túnel anotou.
    const cab = cfg.fixo ? req.headers['x-forwarded-for'] : req.headers['cf-connecting-ip'] || req.headers['x-forwarded-for'];
    return local && cab ? String(cab).split(',').at(cfg.fixo ? -1 : 0).trim() : direto;
  }
  function errouDemais(ip) {
    const t = tentativas.get(ip);
    return !!t && t.ate > Date.now() && t.n >= cfg.errosDeCodigoPorMin;
  }
  function contarErro(ip) {
    const t = tentativas.get(ip);
    if (!t || t.ate <= Date.now()) tentativas.set(ip, { n: 1, ate: Date.now() + 60_000 });
    else t.n++;
  }

  function codigoNovo() {
    for (;;) {
      let c = '';
      for (let i = 0; i < 4; i++) c += LETRAS[crypto.randomInt(LETRAS.length)];
      if (!salas.has(c)) return c;
    }
  }
  function idLivre(sala) {
    // Ids não são reaproveitados logo em seguida, para um pacote atrasado não cair na pessoa errada.
    do { sala.ultimoId = (sala.ultimoId % 126) + 1; } while (sala.membros.has(sala.ultimoId));
    return sala.ultimoId;
  }
  // Só texto e número: String({ toString: 1 }) estoura, e isso vinha da rede.
  const limpar = (v, max) => (typeof v === 'string' || typeof v === 'number' ? String(v) : '').replace(/[\u0000-\u001f\u007f<>]/g, '').trim().slice(0, max);

  function colocar(sala, ws, nome) {
    const m = { id: idLivre(sala), nome: limpar(nome, 24) || 'Jogador', ficha: crypto.randomBytes(16).toString('hex'), ws, ping: 0, timer: null };
    sala.membros.set(m.id, m);
    ws.sala = sala; ws.membro = m;
    return m;
  }
  function retrato(sala, m, voltou) {
    return {
      t: 'sala', codigo: sala.codigo, eu: m.id, dono: sala.dono, ficha: m.ficha, voltou, max: sala.max,
      membros: [...sala.membros.values()].map((x) => ({ id: x.id, nome: x.nome, ligado: !!x.ws })),
    };
  }
  function tirar(sala, m, escolha) {
    clearTimeout(m.timer);
    if (m.ws) { m.ws.sala = m.ws.membro = null; m.ws = null; }
    if (!sala.membros.delete(m.id)) return;
    if (sala.membros.size === 0) { salas.delete(sala.codigo); return; }
    avisar(sala, { t: 'saiu', id: m.id, escolha });
    if (sala.dono === m.id) {
      const todos = [...sala.membros.values()];
      sala.dono = (todos.find((x) => x.ws) || todos[0]).id;
      avisar(sala, { t: 'dono', id: sala.dono });
    }
  }

  const comandos = {
    criar(ws, d) {
      if (ws.sala) return erro(ws, 'JA_ESTA', 'Você já está em uma sala');
      if (salas.size >= cfg.maxSalas) return erro(ws, 'SERVIDOR_CHEIO', 'O servidor está cheio, tente daqui a pouco');
      const max = Math.min(cfg.maxJogadores, Math.max(2, Number(d.max) || cfg.maxJogadores));
      const sala = { codigo: codigoNovo(), versao: limpar(d.versao, 40), max, dono: 0, ultimoId: 0, membros: new Map() };
      salas.set(sala.codigo, sala);
      const m = colocar(sala, ws, d.nome);
      sala.dono = m.id;
      mandar(ws, retrato(sala, m, false));
    },
    entrar(ws, d) {
      if (ws.sala) return erro(ws, 'JA_ESTA', 'Você já está em uma sala');
      if (errouDemais(ws.ip)) return erro(ws, 'CALMA', 'Muitos códigos errados. Espere um minuto');
      const sala = salas.get(limpar(d.codigo, 8).toUpperCase());
      if (!sala) { contarErro(ws.ip); return erro(ws, 'NAO_EXISTE', 'Nenhuma sala com esse código'); }
      if (sala.versao !== limpar(d.versao, 40)) return erro(ws, 'VERSAO', `A sala usa a versão ${sala.versao}`);
      if (sala.membros.size >= sala.max) return erro(ws, 'CHEIA', 'A sala está cheia');
      const m = colocar(sala, ws, d.nome);
      mandar(ws, retrato(sala, m, false));
      avisar(sala, { t: 'entrou', id: m.id, nome: m.nome }, m);
    },
    voltar(ws, d) {
      if (ws.sala) return;
      const sala = salas.get(limpar(d.codigo, 8));
      const m = sala && [...sala.membros.values()].find((x) => x.ficha === d.ficha);
      if (!m) return erro(ws, 'NAO_EXISTE', 'A sala fechou enquanto você estava fora');
      clearTimeout(m.timer);
      const velho = m.ws;
      if (velho) { velho.sala = velho.membro = null; velho.terminate(); }
      m.ws = ws; ws.sala = sala; ws.membro = m;
      mandar(ws, retrato(sala, m, true));
      avisar(sala, { t: 'voltou', id: m.id }, m);
    },
    sair(ws) { if (ws.sala) tirar(ws.sala, ws.membro, true); },
    dono(ws, d) {
      const s = ws.sala;
      if (!s || s.dono !== ws.membro.id || !s.membros.get(d.id)?.ws) return;
      s.dono = d.id;
      avisar(s, { t: 'dono', id: d.id });
    },
    expulsar(ws, d) {
      const s = ws.sala, alvo = s?.membros.get(d.id);
      if (!alvo || s.dono !== ws.membro.id || alvo === ws.membro) return;
      erro(alvo.ws, 'EXPULSO', 'Você foi removido da sala');
      tirar(s, alvo, true);
    },
    ping(ws, d) {
      const pings = {};
      if (ws.sala) {
        ws.membro.ping = Math.min(9999, Math.max(0, Number(d.meu) || 0));
        for (const m of ws.sala.membros.values()) pings[m.id] = m.ws ? m.ping : -1;
      }
      mandar(ws, { t: 'pong', n: d.n, pings });
    },
  };

  // Numa rede lenta, o que já saiu daqui fica parado no caminho e tudo chega velho, sem o bufferedAmount subir.
  // O eco de um ping passa pela mesma fila: se ele demora mais que o normal do celular, há fila.
  function sondar(ws, agora) {
    if (ws.sondaEm) return; // o anterior ainda não voltou
    ws.sondaEm = agora; ws.ping();
  }
  function eco(ws) {
    ws.vivo = true;
    if (!ws.sondaEm) return;
    ws.volta = performance.now() - ws.sondaEm; ws.sondaEm = 0;
    ws.normal = Math.min(ws.volta, ws.normal * 1.01 + 0.1); // esquece devagar, para quem troca de rede
  }
  const atrasado = (ws) => Math.max(ws.volta, ws.sondaEm ? performance.now() - ws.sondaEm : 0) > ws.normal + cfg.atrasoMaximo;

  function repassar(ws, dados) {
    const sala = ws.sala;
    if (!sala || dados.length < 2) return;
    const para = dados[0] & 0x7f, descartavel = (dados[0] & DESCARTAVEL) !== 0;
    dados[0] = ws.membro.id; // quem carimba o remetente é o servidor, ninguém se passa por outro
    const enviar = (m) => {
      const s = m.ws;
      if (!s || s.readyState !== 1) return;
      if (descartavel && (s.bufferedAmount > cfg.filaDescartavel || atrasado(s))) return;
      if (s.bufferedAmount > cfg.filaMaxima) return s.terminate();
      s.send(dados, { binary: true });
    };
    if (para) { const m = sala.membros.get(para); if (m && m !== ws.membro) enviar(m); }
    else for (const m of sala.membros.values()) if (m !== ws.membro) enviar(m);
  }

  wss.on('connection', (ws, req) => {
    ws.ip = ipDe(req);
    const abertas = (porIp.get(ws.ip) || 0) + 1;
    porIp.set(ws.ip, abertas);
    ws.once('close', () => { const n = porIp.get(ws.ip) - 1; if (n > 0) porIp.set(ws.ip, n); else porIp.delete(ws.ip); });
    ws.on('error', () => {});
    if (abertas > cfg.conexoesPorIp) return ws.close(1013, 'conexões demais');
    ws.sondaEm = 0; ws.volta = 0; ws.normal = Infinity;
    ws.vivo = true; ws.sala = null; ws.membro = null;
    let msgs = cfg.msgsPorSeg * 2, bytes = cfg.bytesPorSeg * 4, antes = Date.now();
    req.socket.setNoDelay(true);
    const semSala = setTimeout(() => { if (!ws.sala) ws.terminate(); }, 15_000).unref();

    ws.on('pong', () => eco(ws));
    ws.on('message', (dados, binario) => {
      const agora = Date.now(), dt = (agora - antes) / 1000; antes = agora;
      msgs = Math.min(cfg.msgsPorSeg * 2, msgs + dt * cfg.msgsPorSeg) - 1;
      bytes = Math.min(cfg.bytesPorSeg * 4, bytes + dt * cfg.bytesPorSeg) - dados.length;
      if (msgs < 0 || bytes < 0) return ws.close(1008, 'limite');
      ws.vivo = true;
      if (binario) return repassar(ws, dados);
      if (dados.length > 1024) return;
      let d; try { d = JSON.parse(dados.toString()); } catch { return; }
      if (!d || typeof d.t !== 'string' || !Object.hasOwn(comandos, d.t)) return;
      // Uma mensagem estranha custa a conexão de quem mandou, nunca o servidor.
      try { comandos[d.t](ws, d); } catch { ws.terminate(); }
    });
    ws.on('close', () => {
      clearTimeout(semSala);
      const sala = ws.sala, m = ws.membro;
      if (!sala || m.ws !== ws) return;
      m.ws = null;
      avisar(sala, { t: 'caiu', id: m.id });
      m.timer = setTimeout(() => tirar(sala, m, false), cfg.gracaMs).unref();
    });
  });

  const batida = setInterval(() => {
    for (const ws of wss.clients) {
      if (!ws.vivo) { ws.terminate(); continue; }
      ws.vivo = false; ws.ping();
    }
    for (const [ip, t] of tentativas) if (t.ate <= Date.now()) tentativas.delete(ip);
  }, cfg.pingMs);
  const sonda = setInterval(() => {
    const agora = performance.now();
    for (const ws of wss.clients) if (ws.sala && ws.sala.membros.size > 1 && ws.readyState === 1) sondar(ws, agora);
  }, cfg.sondaMs);

  return {
    salas,
    abrir: () => new Promise((ok, ruim) => {
      const falhou = (e) => { clearInterval(batida); clearInterval(sonda); ruim(e); };
      web.once('error', falhou);
      web.listen({ port: cfg.porta, host: cfg.endereco }, () => {
        web.removeListener('error', falhou);
        web.on('error', e => console.error('Erro HTTP: ' + e.message));
        ok(web.address().port);
      });
    }),
    fechar: () => {
      clearInterval(batida); clearInterval(sonda);
      for (const s of salas.values()) for (const m of s.membros.values()) clearTimeout(m.timer);
      for (const ws of wss.clients) ws.terminate();
      return new Promise((ok) => web.close(ok));
    },
  };
}

module.exports = { criarServidor };

if (require.main === module) {
  const servidor = criarServidor({ endereco: process.env.SO_AQUI ? '127.0.0.1' : undefined, fixo: !!process.env.FIXO });
  servidor.abrir().then(
    (porta) => console.log(`Servidor de salas no ar na porta ${porta}`),
    (e) => { console.error(e.code === 'EADDRINUSE' ? 'Essa porta já está em uso.' : e.message); process.exit(e.code === 'EADDRINUSE' ? 3 : 1); },
  );
  let antes = '';
  setInterval(() => {
    let gente = 0; for (const s of servidor.salas.values()) gente += s.membros.size;
    const agora = `Salas: ${servidor.salas.size}. Jogadores: ${gente}.`;
    if (agora !== antes) console.log((antes = agora));
  }, 2000).unref();
  // Aberto pelo iniciar.js: se ele morrer, a entrada fecha e o servidor sai junto.
  if (process.env.SO_AQUI) process.stdin.on('end', () => process.exit(0)).resume();
}
