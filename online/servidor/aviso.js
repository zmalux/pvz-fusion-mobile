'use strict';
// Avisa os celulares do endereço atual. Eles leem o canal em https://ntfy.sh e só aceitam o que esta chave assinou.
const crypto = require('node:crypto');
const fs = require('node:fs');
const https = require('node:https');
const path = require('node:path');

function assinar(privada, endereco, hora = Math.floor(Date.now() / 1000)) {
  const texto = `v1|${hora}|${endereco}`;
  return `${texto}|${crypto.sign('sha256', Buffer.from(texto), { key: privada, dsaEncoding: 'ieee-p1363' }).toString('base64url')}`;
}

/**
 * Avisa no canal novo e, enquanto existir o chave-antiga.json, também no canal das versões velhas do jogo.
 * A chave antiga só alcança quem ainda não atualizou: as versões novas nem leem aquele canal.
 */
function avisadores(dizer = console.log, pasta = __dirname) {
  const novo = avisador(dizer, path.join(pasta, 'chave.json'));
  const antigo = avisador((t) => { if (!t.startsWith('Celulares avisados')) dizer('Versões antigas do jogo: ' + t); }, path.join(pasta, 'chave-antiga.json'));
  if (!novo) return antigo;
  return antigo ? (endereco) => Promise.all([novo(endereco), antigo(endereco)]) : novo;
}

/** Publica agora e de novo a cada 3 horas, porque o canal guarda os avisos por 12. Devolve a função que troca o endereço. */
function avisador(dizer = console.log, arquivo = path.join(__dirname, 'chave.json')) {
  if (!fs.existsSync(arquivo)) return null;
  const { canal, privada } = JSON.parse(fs.readFileSync(arquivo, 'utf8'));
  let endereco = '', relogio, vez = 0;
  const publicar = async (minha) => {
    if (minha !== vez) return;
    let ok = false;
    try { ok = (await fetch(`https://ntfy.sh/${canal}`, { method: 'POST', body: assinar(privada, endereco), signal: AbortSignal.timeout(15000) })).ok; } catch { /* tenta de novo abaixo */ }
    if (minha !== vez) return;
    dizer(ok ? 'Celulares avisados: no jogo é só criar a sala e passar o código.' : 'Ainda não consegui avisar os celulares, tento de novo em 20 segundos.');
    relogio = setTimeout(() => publicar(minha), ok ? 3 * 3600e3 : 20e3);
  };
  return (novo) => {
    endereco = novo;
    clearTimeout(relogio);
    vez++;
    if (novo) return publicar(vez);
  };
}

const TUNEIS = 'trycloudflare.com';
/**
 * Pergunta se a sala já responde, pelo mesmo caminho do celular (Ligacao.cs). Nos túneis da Cloudflare não passa pelo DNS:
 * o nome novo demora a existir nele, e o Windows guardaria o "não existe" por vários minutos.
 */
function responde(nome, informar = () => {}) {
  return new Promise((r) => {
    const host = nome.endsWith('.' + TUNEIS) ? TUNEIS : nome;
    const p = https.get({ host, servername: nome, headers: { host: nome }, path: '/', agent: false, timeout: 6000 }, (res) => {
      let texto = '';
      res.on('data', (d) => { if (texto.length < 4096) texto += d; });
      res.on('error', () => r(false));
      res.on('end', () => {
        if (nome === 'www.cloudflare.com') return r(res.statusCode < 500);
        if (res.statusCode === 200 && texto === 'ok') return r(true); // página de erro ou redirecionamento não vale
        const codigo = /error code: (\d+)/i.exec(texto)?.[1];
        informar(codigo === '1016' ? 'a Cloudflare ainda não criou o endereço (1016)' : 'HTTP ' + res.statusCode + (codigo ? ' / ' + codigo : ''));
        r(false);
      });
    });
    p.on('timeout', () => p.destroy(new Error('sem resposta'))); p.on('error', (e) => { informar(e.code || e.message); r(false); });
  });
}

/** Espera o túnel responder. Devolve falso se ele não respondeu no prazo ou se já não interessa mais. */
async function esperarTunel(nome, { testar = responde, pausa = 1000, prazo = 45_000, ainda = () => true } = {}) {
  for (const fim = Date.now() + prazo; Date.now() < fim && ainda();) {
    if (await testar(nome)) return ainda();
    await new Promise((r) => setTimeout(r, pausa));
  }
  return false;
}

module.exports = { assinar, avisador, avisadores, esperarTunel, responde };
