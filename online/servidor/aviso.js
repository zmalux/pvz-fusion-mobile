'use strict';
// Avisa os celulares do endereço atual. Eles leem o canal em https://ntfy.sh e só aceitam o que esta chave assinou.
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

function assinar(privada, endereco, hora = Math.floor(Date.now() / 1000)) {
  const texto = `v1|${hora}|${endereco}`;
  return `${texto}|${crypto.sign('sha256', Buffer.from(texto), { key: privada, dsaEncoding: 'ieee-p1363' }).toString('base64url')}`;
}

/** Publica agora e de novo a cada 3 horas, porque o canal guarda os avisos por 12. Devolve a função que troca o endereço. */
function avisador(arquivo = path.join(__dirname, 'chave.json')) {
  if (!fs.existsSync(arquivo)) return null;
  const { canal, privada } = JSON.parse(fs.readFileSync(arquivo, 'utf8'));
  let endereco = '', relogio, vez = 0;
  const publicar = async (minha) => {
    if (minha !== vez) return;
    let ok = false;
    try { ok = (await fetch(`https://ntfy.sh/${canal}`, { method: 'POST', body: assinar(privada, endereco), signal: AbortSignal.timeout(15000) })).ok; } catch { /* tenta de novo abaixo */ }
    if (minha !== vez) return;
    console.log(ok ? 'Celulares avisados: no jogo é só criar a sala e passar o código.' : 'Ainda não consegui avisar os celulares, tento de novo em 20 segundos.');
    relogio = setTimeout(() => publicar(minha), ok ? 3 * 3600e3 : 20e3);
  };
  return (novo) => { endereco = novo; clearTimeout(relogio); return publicar(++vez); };
}

/**
 * Espera o endereço do túnel existir na internet antes de avisar. Quem pergunta por ele cedo demais guarda o "não existe"
 * por vários minutos. Pergunta por HTTPS a um DNS público, para não estragar o DNS desta casa. Desiste depois de 1 minuto.
 */
async function esperarNome(nome, { buscar = fetch, pausa = 3000, vezes = 20 } = {}) {
  for (let i = 0; i < vezes; i++) {
    await new Promise((r) => setTimeout(r, pausa));
    try {
      const r = await buscar(`https://1.1.1.1/dns-query?name=${nome}&type=A`, { headers: { accept: 'application/dns-json' }, signal: AbortSignal.timeout(5000) });
      if (((await r.json()).Answer || []).some((a) => a.type === 1)) break;
    } catch { /* tenta de novo */ }
  }
  return nome;
}

module.exports = { assinar, avisador, esperarNome };
