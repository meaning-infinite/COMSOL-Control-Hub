import assert from 'node:assert/strict';
import {Readable} from 'node:stream';
import {handler} from './server.mjs';
let calls=0;
const relay=handler('fixture',async(url,options)=>{
  const full_name=calls===0?'meaning-infinite/COMSOL-Control-Hub':'meaning-infinite/COMSOL-Hub';
  assert.equal(options.redirect,'error');
  if(url==='https://api.github.com/repositories/1455127772')
    return {status:200,json:async()=>({id:1455127772,full_name})};
  assert.equal(url,'https://api.github.com/repos/'+full_name+'/issues');
  assert.equal(options.headers.Authorization,'Bearer fixture');
  assert.ok(!options.body.includes('@team'));
  calls++;
  return {status:201,json:async()=>({number:83})};
});
await relay({method:'GET',url:'/healthz'},{
  writeHead:status=>assert.equal(status,200),end:value=>assert.equal(value,'ok')
});
assert.equal(calls,0);
async function post(text,submit=relay) {
  const req=Object.assign(Readable.from([Buffer.from(text)]),{method:'POST',url:'/issues',
    headers:{'x-hub-feedback':'1','content-type':'text/plain; charset=utf-8'},socket:{remoteAddress:'127.0.0.1'}});
  let code;
  await submit(req,{writeHead:n=>{code=n},end:v=>{if(code===201) assert.equal(v,'83')}});
  return code;
}
const title='版本　v4.3.0\r\n类型　Bug 反馈';
const valid=title+'\r\n影响　轻微\r\n\r\n@team 传输菜单';
const missing=handler('',async()=>{throw new Error('Unexpected request')});
for (const [instance,status] of [[missing,503],[relay,200]]) {
  await instance({method:'GET',url:'/readyz'},{
    writeHead:n=>assert.equal(n,status), end:body=>assert.ok(!body.includes('fixture'))
  });
}
assert.equal(await post(valid,missing),503);
assert.equal(await post(valid,handler('fixture',async()=>({status:200,json:async()=>({id:12,full_name:'other/repo'})}))),503);
for(const code of [401,403,404,429,500]) {
  assert.equal(await post(valid,handler('fixture',async()=>({status:code}))),code===429?429:code===500?502:503);
}
assert.equal(await post(title+'\r\n\r\nmissing severity'),400);
assert.equal(await post('x'.repeat(65537)),413);
for(let i=0;i<3;i++) assert.equal(await post(valid),201);
assert.equal(await post(valid),429);
assert.equal(calls,3);
console.log('PASS mock GitHub, severity, length, mentions and throttling');
