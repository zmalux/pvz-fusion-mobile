'use strict';
const {once}=require('node:events');
const assert=require('node:assert/strict');
const WS=require('ws');
const {spawn}=require('node:child_process');
const {ambiente,regras}=require('./iniciar');
async function verificar(){
  const porta=process.env.TEST_PORT || 18761;
  const base='127.0.0.1:'+porta;
  const p=spawn(process.execPath,[...regras(),require.resolve('./servidor')],{env:{...ambiente,PORT:porta},stdio:['pipe','pipe','inherit']});
  const limite=setTimeout(()=>{p.kill();process.exit(1)},8000);
  const clientes=[];
  try{
    await once(p.stdout,'data');
    assert.equal(await (await fetch('http://'+base)).text(),'ok');
    const duplicado = spawn(process.execPath,[...regras(),require.resolve('./servidor')],{env:{...ambiente,PORT:porta},stdio:['pipe','pipe','pipe']});
    let erros = '';
    duplicado.stderr.on('data', d => { erros += d });
    assert.equal((await once(duplicado,'close'))[0],3);
    assert.ok(!erros.includes('Unhandled'));
    const manual = spawn(process.execPath,[require.resolve('./iniciar')],{env:{...process.env,PORT:porta},stdio:['ignore','pipe','pipe']});
    let resposta = '';
    manual.stdout.on('data',d=>{resposta+=d});
    assert.equal((await once(manual,'close'))[0],0);
    assert.match(resposta,/servidor de salas já está ativo/);
    assert.equal(await (await fetch('http://'+base)).text(),'ok');
    console.log('OK: segunda instância recusada sem erro e servidor original intacto.');
    for(let i=0;i<2;i++){
      const ws=new WS('ws://'+base);
      clientes.push(ws);
      await once(ws,'open');
    }
    const [a,b]=clientes;
    a.send(JSON.stringify({t:'criar',nome:'A'}));
    const sala=JSON.parse((await once(a,'message'))[0]);
    assert.ok(sala.codigo);
    b.send(JSON.stringify({t:'entrar',codigo:sala.codigo,nome:'B'}));
    assert.equal(JSON.parse((await once(b,'message'))[0]).membros.length,2);
    a.send(Buffer.from([0,42]));
    assert.deepEqual((await once(b,'message'))[0],Buffer.from([sala.eu,42]));
    console.log('OK: HTTP local, sala, entrada e envio binário.');
  }finally{clearTimeout(limite);for(const ws of clientes)ws.terminate();p.kill()}
}
verificar().catch(e=>{console.error(e);process.exitCode=1});
