'use strict';
// Liga o servidor de salas e um túnel da Cloudflare na mesma janela. Fechar a janela desliga os dois.
const { spawn, execFileSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const { criarServidor } = require('./servidor.js');
const { avisador, esperarTunel } = require('./aviso.js');

const windows = process.platform === 'win32';
const local = path.join(__dirname, windows ? 'cloudflared.exe' : 'cloudflared');
const BAIXAR = 'https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-' + (process.arch === 'x64' ? 'amd64' : '386') + '.exe';

async function tunel() {
  if (fs.existsSync(local)) return local;
  try { execFileSync('cloudflared', ['--version'], { stdio: 'ignore' }); return 'cloudflared'; } catch { /* não está instalado */ }
  if (!windows) throw new Error('Instale o cloudflared e tente de novo.');
  console.log('Baixando o cloudflared do site oficial (só na primeira vez)...');
  const r = await fetch(BAIXAR);
  if (!r.ok) throw new Error('Não consegui baixar o cloudflared: ' + r.status);
  fs.writeFileSync(local + '.parte', Buffer.from(await r.arrayBuffer()));
  // Só usa o arquivo se a assinatura digital for mesmo da Cloudflare.
  const quem = execFileSync('powershell', ['-NoProfile', '-Command',
    `$a = Get-AuthenticodeSignature -LiteralPath $env:ARQ; if ($a.Status -eq 'Valid') { $a.SignerCertificate.Subject }`],
  { env: { ...process.env, ARQ: local + '.parte' } }).toString();
  if (!/O="?Cloudflare, Inc\.?/i.test(quem)) { fs.rmSync(local + '.parte'); throw new Error('A assinatura do cloudflared não confere.'); }
  fs.renameSync(local + '.parte', local);
  return local;
}

function copiar(texto) {
  if (!windows) return false;
  const c = spawn('clip'); c.on('error', () => {}); c.stdin.end(texto);
  return true;
}

(async () => {
  const programa = await tunel();
  // Só aceita conexões deste PC: quem vem de fora passa pelo túnel.
  const servidor = criarServidor({ endereco: '127.0.0.1' });
  const porta = await servidor.abrir();
  console.log('Servidor de salas ligado. Abrindo o túnel...');
  let filho, fechando = false, mostrado = '';
  const avisar = avisador();
  const abrir = () => {
    filho = spawn(programa, ['tunnel', '--no-autoupdate', '--url', `http://127.0.0.1:${porta}`], { stdio: ['ignore', 'pipe', 'pipe'], windowsHide: true });
    const ler = (d) => {
      const achado = /https:\/\/([a-z0-9-]+\.trycloudflare\.com)/.exec(d);
      if (!achado || achado[1] === mostrado || achado[1].startsWith('api.')) return;
      mostrado = achado[1];
      if (avisar) { console.log(`\n  Endereço de hoje: ${mostrado}\n  Deixe esta janela aberta enquanto jogam.\n`); esperarTunel(mostrado).then((pronto) => pronto === mostrado && avisar(pronto)); return; }
      const copiou = copiar(mostrado);
      console.log(`\n  Endereço do servidor:\n\n      ${mostrado}\n\n  ${copiou ? 'Já está copiado.' : ''}\n  Falta o arquivo chave.json nesta pasta, então os celulares não vão achar o servidor sozinhos.\n`);
    };
    filho.stdout.on('data', ler); filho.stderr.on('data', ler);
    filho.on('exit', () => { if (!fechando) { console.log('O túnel caiu, abrindo outro em 5 segundos. O endereço vai mudar.'); setTimeout(abrir, 5000); } });
  };
  abrir();
  const sair = () => { fechando = true; filho.kill(); process.exit(0); };
  for (const s of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(s, sair);

  let antes = '';
  setInterval(() => {
    let gente = 0; for (const s of servidor.salas.values()) gente += s.membros.size;
    const agora = `Salas: ${servidor.salas.size}. Jogadores: ${gente}.`;
    if (agora !== antes) console.log((antes = agora));
  }, 2000);
})().catch((e) => { console.error(e.code === 'EADDRINUSE' ? 'O servidor já está aberto em outra janela.' : e.message); process.exitCode = 1; });
