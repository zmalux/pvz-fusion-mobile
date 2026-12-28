'use strict';
// Faz o servidor ligar junto com o Windows, antes mesmo do login. Uso: instalar.bat (ou remover.bat).
// - Roda na conta LOCAL SERVICE, que não alcança os arquivos do usuário, e sem os privilégios que ela teria.
// - Os programas ficam em Arquivos de Programas, onde só o administrador grava.
// - O firewall bloqueia qualquer conexão do servidor de salas com fora deste PC.
const { execFileSync, spawnSync } = require('node:child_process');
const fs = require('node:fs');
const net = require('node:net');
const path = require('node:path');
const { regras } = require('./iniciar.js');

const NOME = 'Salas Fusion';
const pasta = path.join(process.env.ProgramFiles, NOME);
const dados = path.join(process.env.ProgramData, NOME);
const registro = path.join(dados, 'registro.txt');
const salas = path.join(pasta, 'salas.exe');
const sistema = path.join(process.env.SystemRoot, 'System32');
const ps = (script) => execFileSync(path.join(sistema, 'WindowsPowerShell', 'v1.0', 'powershell.exe'),
  ['-NoProfile', '-NonInteractive', '-Command', `$ErrorActionPreference='Stop'; [Console]::OutputEncoding=[Text.Encoding]::UTF8; ${script}`],
  { env: { ...process.env, PASTA: pasta, SALAS: salas, NODE: process.execPath, AQUI: __dirname, TUNEL: path.join(__dirname, 'cloudflared.exe') }, stdio: ['ignore', 'pipe', 'inherit'] }).toString().trim();
const icacls = (...a) => execFileSync(path.join(sistema, 'icacls.exe'), a, { stdio: 'ignore' });
const dormir = (ms) => new Promise((r) => setTimeout(r, ms));
const ocupada = () => new Promise((r) => { const c = net.connect(8080, '127.0.0.1', () => { c.destroy(); r(true); }); c.on('error', () => r(false)); });
const [ADM, SISTEMA, SERVICO, USUARIOS] = ['*S-1-5-32-544', '*S-1-5-18', '*S-1-5-19', '*S-1-5-32-545'];

function parar() {
  ps(`Stop-ScheduledTask -TaskName '${NOME}' -ErrorAction SilentlyContinue
    Get-CimInstance Win32_Process | Where-Object { ($_.ExecutablePath -and $_.ExecutablePath.StartsWith($env:PASTA + '\\')) -or ($_.Name -eq 'node.exe' -and "$($_.CommandLine)".Contains($env:PASTA + '\\iniciar.js')) } |
      ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }`);
}
/** Fecha o que o iniciar.bat desta pasta abriu. */
function fecharJanela() {
  ps(`$todos = Get-CimInstance Win32_Process
    $todos | Where-Object { $_.Name -eq 'node.exe' -and "$($_.CommandLine)".Contains($env:AQUI + '\servidor.js') } | ForEach-Object {
      $pai = $_.ParentProcessId; $todos | Where-Object { $_.ProcessId -eq $pai -and $_.Name -eq 'node.exe' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
      Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }
    $todos | Where-Object { $_.ExecutablePath -eq $env:TUNEL } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue }`);
}
function limpar() {
  ps(`Unregister-ScheduledTask -TaskName '${NOME}' -Confirm:$false -ErrorAction SilentlyContinue
    Get-NetFirewallRule -DisplayName '${NOME}*' -ErrorAction SilentlyContinue | Remove-NetFirewallRule`);
}

async function instalar() {
  regras(); // confere a versão do Node antes de mexer em qualquer coisa
  for (const f of ['cloudflared.exe', 'chave.json', path.join('node_modules', 'ws')])
    if (!fs.existsSync(path.join(__dirname, f))) throw new Error(`Falta ${f} nesta pasta. Abra o iniciar.bat uma vez e tente de novo.`);
  if (ps(`$a = Get-AuthenticodeSignature -LiteralPath $env:TUNEL; if ($a.Status -eq 'Valid' -and $a.SignerCertificate.Subject -match 'O="?Cloudflare, Inc') { 'sim' }`) !== 'sim')
    throw new Error('A assinatura do cloudflared.exe não confere. Apague o arquivo e abra o iniciar.bat para baixar outro.');
  parar(); fecharJanela(); await dormir(1500);
  if (await ocupada()) throw new Error('A porta 8080 está ocupada por outro programa. Feche ele e tente de novo.');

  console.log('Copiando os programas...');
  fs.rmSync(pasta, { recursive: true, force: true });
  fs.mkdirSync(pasta, { recursive: true });
  icacls(pasta, '/inheritance:r', '/grant:r', `${ADM}:(OI)(CI)F`, `${SISTEMA}:(OI)(CI)F`, `${SERVICO}:(OI)(CI)RX`);
  for (const f of ['iniciar.js', 'servidor.js', 'aviso.js', 'package.json', 'chave.json', 'cloudflared.exe']) fs.copyFileSync(path.join(__dirname, f), path.join(pasta, f));
  fs.cpSync(path.join(__dirname, 'node_modules', 'ws'), path.join(pasta, 'node_modules', 'ws'), { recursive: true });
  fs.copyFileSync(process.execPath, salas);
  fs.mkdirSync(dados, { recursive: true });
  icacls(dados, '/inheritance:r', '/grant:r', `${ADM}:(OI)(CI)F`, `${SISTEMA}:(OI)(CI)F`, `${SERVICO}:(OI)(CI)M`, `${USUARIOS}:(OI)(CI)RX`);
  fs.rmSync(registro, { force: true });

  console.log('Fechando a rede do servidor e criando a tarefa do Windows...');
  limpar();
  // O Windows não aplica estas regras à comunicação dentro do próprio PC, que é a única de que o servidor precisa.
  ps(`foreach ($d in 'Inbound','Outbound') { New-NetFirewallRule -DisplayName "${NOME} ($d)" -Direction $d -Program $env:SALAS -Action Block -Profile Any | Out-Null }
    $acao = New-ScheduledTaskAction -Execute $env:NODE -Argument ('"' + $env:PASTA + '\\iniciar.js" --servico') -WorkingDirectory $env:PASTA
    $quem = New-ScheduledTaskPrincipal -UserId 'NT AUTHORITY\\LOCAL SERVICE' -LogonType ServiceAccount -RunLevel Limited -RequiredPrivilege 'SeChangeNotifyPrivilege'
    $como = New-ScheduledTaskSettingsSet -ExecutionTimeLimit 0 -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -DontStopOnIdleEnd -StartWhenAvailable -Priority 4
    $quando = @((New-ScheduledTaskTrigger -AtStartup), (New-ScheduledTaskTrigger -AtLogOn))
    Register-ScheduledTask -TaskName '${NOME}' -Description 'Servidor de salas do PvZ Fusion no celular' -Action $acao -Principal $quem -Settings $como -Trigger $quando | Out-Null
    Start-ScheduledTask -TaskName '${NOME}'`);

  console.log('Ligando o servidor...');
  for (let i = 0; i < 60; i++) {
    await dormir(1000);
    const texto = fs.existsSync(registro) ? fs.readFileSync(registro, 'utf8') : '';
    if (texto.includes('Celulares avisados')) { console.log(`\nPronto. O servidor está ligado e vai ligar sozinho com o PC.\nPara ver o que ele está fazendo, abra ${registro}`); return; }
  }
  throw new Error(`O servidor foi instalado, mas ainda não avisou os celulares. Veja ${registro}`);
}

function remover() {
  parar(); limpar();
  spawnSync(path.join(sistema, 'timeout.exe'), ['/t', '2'], { stdio: 'ignore' });
  fs.rmSync(pasta, { recursive: true, force: true }); fs.rmSync(dados, { recursive: true, force: true });
  console.log('Pronto. O servidor não liga mais sozinho. O iniciar.bat continua funcionando.');
}

Promise.resolve().then(process.argv[2] === 'remover' ? remover : instalar).catch((e) => { console.error('\n' + e.message); process.exitCode = 1; });
