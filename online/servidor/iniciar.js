'use strict';
// Cuida de dois programas: o servidor de salas, que fala com a internet, e o túnel da Cloudflare.
// O servidor roda isolado: o Node só deixa ele ler o próprio código. Não abre programas, não grava nem lê outros arquivos
// e não enxerga a chave. Este arquivo tem mais acesso, mas nunca lê nada que veio de um jogador.
const { spawn, execFileSync } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const { avisador, esperarTunel, responde } = require('./aviso.js');

const windows = process.platform === 'win32';
const servico = process.argv.includes('--servico'); // ligado pelo Windows, sem janela
const PORTA = Number(process.env.PORT) || 8080;
const local = path.join(__dirname, windows ? 'cloudflared.exe' : 'cloudflared');
const BAIXAR = 'https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-' + (process.arch === 'x64' ? 'amd64' : '386') + '.exe';

const REGISTRO = servico && path.join(process.env.ProgramData || __dirname, 'Salas Fusion', 'registro.txt');
function dizer(texto) {
  const linha = `${new Date().toLocaleString('pt-BR')}  ${texto}`;
  if (!REGISTRO) return console.log(texto);
  try {
    if (fs.existsSync(REGISTRO) && fs.statSync(REGISTRO).size > 1e6) fs.renameSync(REGISTRO, REGISTRO + '.antigo');
    fs.appendFileSync(REGISTRO, linha + '\r\n');
  } catch { /* sem registro, o servidor continua */ }
}

async function tunel() {
  if (fs.existsSync(local)) return local;
  try { execFileSync('cloudflared', ['--version'], { stdio: 'ignore' }); return 'cloudflared'; } catch { /* não está instalado */ }
  if (!windows || servico) throw new Error('Falta o cloudflared.');
  dizer('Baixando o cloudflared do site oficial (só na primeira vez)...');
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

/** O que o servidor de salas pode fazer: rede e ler o próprio código. Todo o resto é negado pelo Node. */
function regras(pasta = __dirname) {
  const [maior] = process.versions.node.split('.').map(Number);
  if (maior < 24) throw new Error('Atualize o Node.js para a versão 24 ou mais nova: é ela que isola o servidor.');
  const le = ['servidor.js', 'package.json', path.join('node_modules', 'ws')].map((f) => '--allow-fs-read=' + path.join(pasta, f));
  return ['--permission', ...(maior >= 25 ? ['--allow-net'] : []), ...le,
    '--disallow-code-generation-from-strings', '--disable-proto=throw', '--max-old-space-size=256'];
}
// Só o mínimo: nada do ambiente do usuário chega ao servidor.
const ambiente = { PORT: String(PORTA), SO_AQUI: '1', NODE_ENV: 'production', ...(windows ? { SystemRoot: process.env.SystemRoot } : {}) };

let fechando = false;
const filhos = new Set();
/** Mantém um programa aberto. Se ele cai logo, espera cada vez mais, até 1 minuto. */
function manter(nome, abrir) {
  let espera = 1000;
  const vez = () => {
    const desde = Date.now(), f = abrir();
    filhos.add(f);
    let acabou = false;
    const fim = (codigo) => {
      if (acabou) return; acabou = true; filhos.delete(f);
      if (fechando) return;
      if (codigo === 3) { dizer('O servidor já está ligado em outro lugar deste PC.'); process.exit(0); }
      espera = Date.now() - desde > 60_000 ? 1000 : Math.min(espera * 2, 60_000);
      dizer(`${nome} fechou. Abrindo de novo em ${espera / 1000} s.`);
      setTimeout(vez, espera);
    };
    f.on('exit', fim); f.on('error', () => fim());
  };
  vez();
}
// Texto que vem de outro programa: só o que dá para ler, e curto.
const limpo = (d) => String(d).replace(/[^\x20-\x7e\u00a0-\u00ff]/g, ' ').trim().slice(0, 200);

if (require.main === module) (async () => {
  const programa = await tunel();
  // O instalador faz uma cópia do Node só para o servidor, para o firewall poder bloquear a saída dela.
  const proprio = path.join(__dirname, 'salas.exe');
  const node = fs.existsSync(proprio) ? proprio : process.execPath;
  const avisar = avisador(dizer);
  if (!avisar) dizer('Falta o arquivo chave.json nesta pasta, então os celulares não vão achar o servidor sozinhos.');

  manter('O servidor', () => {
    const f = spawn(node, [...regras(), path.join(__dirname, 'servidor.js')], { cwd: __dirname, env: ambiente, stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
    f.stdin.on('error', () => {});
    f.stdout.on('data', (d) => dizer(limpo(d))); f.stderr.on('data', (d) => dizer(limpo(d)));
    return f;
  });

  let atual = '', pronto = false, falhas = 0, queixa = '', tubo;
  const trocar = (motivo) => { dizer(motivo + (queixa ? ' Última queixa do cloudflared: ' + queixa : '')); tubo.kill(); };
  manter('O túnel', () => {
    atual = queixa = ''; pronto = false; falhas = 0;
    const f = tubo = spawn(programa, ['tunnel', '--no-autoupdate', '--url', `http://127.0.0.1:${PORTA}`], { cwd: __dirname, stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
    f.stderr.on('data', (d) => {
      const erro = / ERR (.*)/.exec(d); if (erro) queixa = limpo(erro[1]);
      const achado = /https:\/\/([a-z0-9-]+\.trycloudflare\.com)/.exec(d);
      if (!achado || atual || achado[1].startsWith('api.')) return;
      const nome = atual = achado[1], ainda = () => f === tubo && nome === atual;
      // Alguns túneis nascem mudos. Só avisa os celulares de um que responde.
      esperarTunel(nome, { ainda }).then((ok) => {
        if (ok) { pronto = true; dizer(`Endereço de hoje: ${nome}`); if (avisar) avisar(nome); } else if (ainda()) trocar('O túnel novo não respondeu.');
      });
    });
    return f;
  });

  // O túnel também pode parar depois, por exemplo quando o PC dorme. Três falhas seguidas, com internet: abre outro.
  setInterval(async () => {
    const nome = atual;
    if (!pronto) return;
    const ok = await responde(nome);
    if (!pronto || nome !== atual) return;
    falhas = ok ? 0 : falhas + 1;
    if (falhas >= 3 && await responde('www.cloudflare.com') && nome === atual) trocar('O túnel parou de responder.');
  }, 20_000);

  if (!servico) console.log('\n  Deixe esta janela aberta enquanto jogam. Fechar desliga o servidor.\n');
  const sair = () => { fechando = true; for (const f of filhos) f.kill(); process.exit(0); };
  for (const s of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(s, sair);
})().catch((e) => { dizer(e.message); process.exitCode = 1; });

module.exports = { regras, ambiente };
