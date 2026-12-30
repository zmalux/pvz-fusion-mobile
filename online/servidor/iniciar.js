'use strict';
// Cuida de dois programas: o servidor de salas, que fala com a internet, e o túnel da Cloudflare.
// O servidor roda isolado: o Node só deixa ele ler o próprio código. Não abre programas, não grava nem lê outros arquivos
// e não enxerga a chave. Este arquivo tem mais acesso, mas nunca lê nada que veio de um jogador.
const { spawn, execFileSync } = require('node:child_process');
const fs = require('node:fs');
const net = require('node:net');
const path = require('node:path');
const { avisadores, esperarTunel, responde } = require('./aviso.js');

const windows = process.platform === 'win32';
const servico = process.argv.includes('--servico'); // ligado pelo Windows, sem janela
const PORTA = servico ? 6768 : Number(process.env.PORT) || 6768;
const local = path.join(__dirname, windows ? 'cloudflared.exe' : 'cloudflared');
const BAIXAR = 'https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-' + (process.arch === 'x64' ? 'amd64' : '386') + '.exe';

// Endereço que não muda (Tailscale Funnel, domínio próprio...). Com ele, o cloudflared nem é aberto.
const FIXO = path.join(__dirname, 'endereco.txt');
function enderecoFixo(arquivo = FIXO) {
  if (!fs.existsSync(arquivo)) return '';
  const nome = fs.readFileSync(arquivo, 'utf8').replace(/^\uFEFF/, '').trim().toLowerCase().replace(/^https:\/\//, '').replace(/[/.]+$/, '');
  if (!/^(?=.{4,100}$)[a-z0-9-]+(\.[a-z0-9-]+)+$/.test(nome)) throw new Error('O endereco.txt deve ter só o nome do endereço, como pc.exemplo.ts.net');
  return nome;
}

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
  return ['--permission', ...(process.allowedNodeEnvironmentFlags.has('--allow-net') ? ['--allow-net'] : []), ...le,
    '--disallow-code-generation-from-strings', '--disable-proto=throw', '--max-old-space-size=256'];
}
// Só o mínimo: nada do ambiente do usuário chega ao servidor.
const ambiente = { PORT: String(PORTA), SO_AQUI: '1', NODE_ENV: 'production', ...(windows ? { SystemRoot: process.env.SystemRoot } : {}) };

// Não inicia um segundo túnel nem um segundo servidor se a porta já está ocupada.
function portaOcupada(porta = PORTA) {
  return new Promise(resolve => {
    const c = net.connect(porta, '127.0.0.1');
    const fim = valor => { c.destroy(); resolve(valor); };
    c.once('connect', () => fim(true));
    c.once('error', () => fim(false));
    c.setTimeout(1500, () => fim(true));
  });
}

async function informarConflito() {
  let fusion = false;
  try {
    const r = await fetch('http://127.0.0.1:' + PORTA + '/', {
      signal: AbortSignal.timeout(2000), redirect: 'manual'
    });
    fusion = r.status === 200 && r.headers.get('x-fusion-server') === 'salas' && await r.text() === 'ok';
  } catch {}
  dizer(fusion
    ? 'O servidor de salas já está ativo na porta ' + PORTA + '. Nenhuma segunda instância foi iniciada.'
    : 'A porta ' + PORTA + ' já está ocupada. Pode ser o servidor instalado ou outro programa.');
  if (!servico) dizer('Confira status.bat. Se a tarefa Salas Fusion estiver em execução, você pode fechar esta janela.');
}

function iniciarTarefaExistente() {
  if (!windows || servico || PORTA !== 6768) return false;
  const exe = path.join(process.env.SystemRoot, 'System32', 'schtasks.exe');
  try {
    execFileSync(exe, ['/Query', '/TN', 'Salas Fusion'], { stdio: 'ignore', windowsHide: true });
  } catch { return false; }
  try {
    execFileSync(exe, ['/Run', '/TN', 'Salas Fusion'], { stdio: 'ignore', windowsHide: true });
    dizer('Inicialização solicitada à tarefa Salas Fusion. Use status.bat para conferir.');
  } catch {
    dizer('A tarefa Salas Fusion já existe. Confira status.bat ou execute instalar.bat como administrador para atualizá-la.');
  }
  return true;
}

let fechando = false;
const filhos = new Set();
/** Mantém um programa aberto. Se ele cai logo, espera cada vez mais, até o máximo. */
function manter(nome, abrir, maximo = 60_000, vingou = (durou) => durou > 60_000) {
  let espera = 1000;
  const vez = () => {
    const desde = Date.now(), f = abrir();
    filhos.add(f);
    let acabou = false;
    const fim = (codigo) => {
      if (acabou) return; acabou = true; filhos.delete(f);
      if (fechando) return;
      if (nome === 'O servidor' && codigo === 3) {
        fechando = true;
        for (const filho of filhos) filho.kill();
        informarConflito().finally(() => process.exit(servico ? 1 : 0));
        return;
      }
      espera = vingou(Date.now() - desde) ? 1000 : Math.min(espera * 2, maximo);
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
  if (await portaOcupada()) {
    await informarConflito();
    if (servico) process.exitCode = 1;
    return;
  }
  if (iniciarTarefaExistente()) return;
  const fixo = enderecoFixo();
  const programa = fixo ? '' : await tunel();
  // O instalador faz uma cópia do Node só para o servidor, para o firewall poder bloquear a saída dela.
  const proprio = path.join(__dirname, 'salas.exe');
  const node = fs.existsSync(proprio) ? proprio : process.execPath;
  const avisar = avisadores(dizer);
  if (!avisar) dizer('Falta o arquivo chave.json nesta pasta, então os celulares não vão achar o servidor sozinhos.');

  let ligado = false, iniciarTunel, jaFuncionou = false;
  manter('O servidor', () => {
    const f = spawn(node, [...regras(), path.join(__dirname, 'servidor.js')], { cwd: __dirname, env: fixo ? { ...ambiente, FIXO: '1' } : ambiente, stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true });
    f.stdin.on('error', () => {});
    let saida = '';
    f.stdout.on('data', (d) => {
      dizer(limpo(d));
      saida = (saida + d).slice(-500);
      if (!ligado && saida.includes('Servidor de salas no ar na porta')) {
        ligado = true;
        iniciarTunel?.();
        iniciarTunel = null;
      }
    });
    f.once('exit', () => { ligado = false; }); f.stderr.on('data', (d) => dizer(String(d).trim().slice(0, 2000)));
    return f;
  });

  let atual = '', pronto = false, falhas = 0, queixa = '', tubo;
  const trocar = (motivo) => { dizer(motivo + (queixa ? ' Última queixa do cloudflared: ' + queixa : '')); tubo.kill(); };
  const cuidarDoFixo = async () => {
    let avisado = false, ultima = '';
    for (;;) {
      queixa = '';
      const ok = ligado && await responde(fixo, (m) => { queixa = m; });
      if (ok && !avisado) { dizer(`Endereço fixo: ${fixo}`); avisar?.(fixo); avisado = true; ultima = ''; }
      if (!ok && queixa && queixa !== ultima) { dizer(`O endereço ${fixo} não respondeu: ${queixa}`); ultima = queixa; }
      await new Promise((r) => setTimeout(r, ok ? 60_000 : 5000));
    }
  };
  iniciarTunel = fixo ? cuidarDoFixo : () => manter('O túnel', () => {
    jaFuncionou = false;
    atual = queixa = ''; pronto = false; falhas = 0;
    const f = tubo = spawn(programa, ['tunnel', '--no-autoupdate', '--url', `http://127.0.0.1:${PORTA}`], { cwd: __dirname, stdio: ['ignore', 'ignore', 'pipe'], windowsHide: true });
    let trecho = '';
    const limite = setTimeout(() => { if (tubo === f && !atual) trocar('Túnel sem endereço após 90 s.'); }, 90000);
    f.once('close', () => {
      clearTimeout(limite);
      if (tubo === f) { pronto = false; atual = ''; avisar?.(null); tubo = null; }
    });
    f.stderr.on('data', (d) => {
      if (tubo !== f || f.killed) return;
      trecho = (trecho + d).slice(-4096);
      const erro = / ERR (.*)/.exec(d); if (erro) queixa = limpo(erro[1]);
      const recusa = /provisioning failed with status (\d+)/.exec(d);
      if (recusa) dizer(recusa[1] === '429' ? 'A Cloudflare recusou por excesso de pedidos (429). Vou esperar mais.' : 'A Cloudflare não criou o túnel: erro ' + recusa[1]);
      const achado = /https:\/\/((?!api\.)[a-z0-9-]+\.trycloudflare\.com)/.exec(trecho);
      if (!achado || atual || achado[1].startsWith('api.')) return;
      const nome = atual = achado[1], ainda = () => f === tubo && !f.killed && nome === atual;
      // Alguns túneis nascem mudos, e às vezes o endereço demora. Só avisa os celulares quando responde, e tem paciência:
      // pedir túnel atrás de túnel faz a Cloudflare bloquear este PC.
      esperarTunel(nome, { ainda, pausa: 3000, prazo: 600_000,
        testar: host => ligado && responde(host, motivo => { queixa = motivo; })
      }).then((ok) => {
        if (ok) { pronto = jaFuncionou = true; dizer(`Endereço de hoje: ${nome}`); if (avisar) avisar(nome); } else if (ainda()) trocar('O túnel novo não respondeu.');
      });
    });
    return f;
  }, 15 * 60_000, () => jaFuncionou);

  // O túnel também pode parar depois, por exemplo quando o PC dorme. Três falhas seguidas, com internet: abre outro.
  setInterval(async () => {
    const nome = atual;
    if (!pronto) return;
    const ok = await responde(nome);
    if (!pronto || nome !== atual) return;
    falhas = ok ? 0 : falhas + 1;
    if (falhas >= 3 && await responde('www.cloudflare.com') && nome === atual && tubo) trocar('O túnel parou de responder.');
  }, 20_000);

  if (!servico) console.log('\n  Deixe esta janela aberta enquanto jogam. Fechar desliga o servidor.\n');
  const sair = () => { fechando = true; for (const f of filhos) f.kill(); process.exit(0); };
  for (const s of ['SIGINT', 'SIGTERM', 'SIGHUP']) process.on(s, sair);
})().catch((e) => { dizer(e.message); process.exitCode = 1; });

module.exports = { regras, ambiente, enderecoFixo };
