'use strict';
// Troca a chave que assina o endereço do servidor. A antiga vira chave-antiga.json e continua avisando só as versões velhas do jogo.
// Mostra apenas o que é público: o canal e a chave pública, que vão no AchaServidor.cs da próxima versão.
const crypto = require('node:crypto');
const fs = require('node:fs');
const path = require('node:path');

function trocar(pasta = __dirname) {
  const atual = path.join(pasta, 'chave.json'), antiga = path.join(pasta, 'chave-antiga.json');
  if (fs.existsSync(antiga)) throw new Error('Já existe um chave-antiga.json: a chave já foi trocada. Apague-o quando ninguém mais usar a versão velha.');
  const { publicKey, privateKey } = crypto.generateKeyPairSync('ec', { namedCurve: 'P-256' });
  const publica = publicKey.export({ type: 'spki', format: 'der' }).toString('base64');
  const canal = 'fzn-' + crypto.randomBytes(12).toString('hex');
  if (fs.existsSync(atual)) fs.renameSync(atual, antiga);
  fs.writeFileSync(atual, JSON.stringify({ canal, publica, privada: privateKey.export({ type: 'pkcs8', format: 'pem' }) }), { flag: 'wx', mode: 0o600 });
  return { canal, publica };
}

if (require.main === module) {
  try { console.log(JSON.stringify(trocar(), null, 1)); } catch (e) { console.error(e.message); process.exitCode = 1; }
}
module.exports = { trocar };
