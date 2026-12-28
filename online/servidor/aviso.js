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

module.exports = { assinar, avisador };
