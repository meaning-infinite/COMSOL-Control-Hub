// Maintainer only. Run separately from the public desktop distribution.
import {createServer} from 'node:https';
import {createServer as httpServer} from 'node:http';
import {readFileSync} from 'node:fs';
import {pathToFileURL} from 'node:url';

export function handler(token, send=fetch, now=Date.now) {
  const configured=typeof token==='string' && token.trim().length>0;
  const used = new Map();
  let reset=now()+3600000, remaining=30;
  return async (req,res)=>{
    const finish=(status,value='')=>{
      res.writeHead(status,{'Cache-Control':'no-store','Content-Type':'text/plain'});
      res.end(value);
    };
    if (req.method==='GET' && req.url==='/healthz') return finish(200,'ok');
    // Liveness lets a new instance start before the maintainer adds its secret.
    // Readiness reports configuration only and never writes a public issue.
    if (req.method==='GET' && req.url==='/readyz') return finish(configured?200:503,configured?'configured':'unavailable');
    if (req.method!=='POST' || req.url!=='/issues') return finish(404);
    if (req.headers.origin || req.headers['x-hub-feedback']!=='1' ||
        !/^text\/plain(;|$)/i.test(req.headers['content-type']||'')) return finish(403);
    if (!configured) return finish(503);
    if (Number(req.headers['content-length'])>65536) return finish(413);
    try {
      const chunks=[];
      let size=0;
      for await (const chunk of req) {
        size+=chunk.length;
        if(size>65536) return finish(413);
        chunks.push(chunk);
      }
      const text=Buffer.concat(chunks).toString('utf8').replace(/\r\n/g,'\n').trim();
      const match=/^版本　(v?\d+\.\d+\.\d+)\n类型　(产品建议|界面设计|Bug 反馈|网络连接|文件传输|其他)(?:\n影响　(轻微|影响使用|阻断工作))?\n\n([\s\S]+)$/.exec(text);
      if(!match || (match[2]==='Bug 反馈')!==!!match[3] || !match[4].trim() ||
          match[4].length>16000 || /[\u0000-\u0008\u000b-\u001f]/.test(text)) return finish(400);
      const ip=req.socket.remoteAddress;
      if(now()>=reset){ remaining=30;reset=now()+3600000;used.clear(); }
      if(remaining<=0 || (used.get(ip)||0)>=3) return finish(429);
      remaining--;
      used.set(ip,(used.get(ip)||0)+1);
      // Render anonymous text as a code block without active mentions.
      const body='来自桌面端的免登录反馈，由服务代发。内容未经维护者核实。\n\n'+
        text.replace(/@/g,'＠').split('\n').map(line=>'    '+line).join('\n');
      const title='['+match[2]+'] '+match[1]+(match[3]?' · '+match[3]:'')+' · 用户反馈';
      // Resolve the immutable repository id before posting. Never follow a redirect
      // with a write token or accept a repository name from the desktop client.
      const headers={Authorization:'Bearer '+token,'User-Agent':'COMSOL-Hub',Accept:'application/vnd.github+json'};
      const signal=AbortSignal.timeout(10000);
      const meta=await send('https://api.github.com/repositories/1455127772',{headers,redirect:'error',signal});
      if(meta.status!==200)return finish(meta.status===429?429:meta.status>=500?502:503);
      const repo=await meta.json();
      if(repo.id!==1455127772 || !/^meaning-infinite\/COMSOL-(Control-)?Hub$/.test(repo.full_name))return finish(503);
      const response=await send('https://api.github.com/repos/'+repo.full_name+'/issues',{
        method:'POST',redirect:'error',signal,
        headers:{...headers,'Content-Type':'application/json'},
        body:JSON.stringify({title,body})
      });
      if(response.status===401 || response.status===403 || response.status===404) return finish(503);
      if(response.status===429) return finish(429);
      if(response.status!==201) return finish(502);
      const {number}=await response.json();
      if(!Number.isSafeInteger(number) || number<1) return finish(502);
      return finish(201,String(number));
    } catch {return finish(502);}
  };
}

if(process.argv[1] && import.meta.url===pathToFileURL(process.argv[1]).href) {
  const env=process.env;
  const token=env.HUB_ISSUE_TOKEN || env.GITHUB_TOKEN;
  if(env.RENDER==='true' && env.HUB_MANAGED_TLS==='1') {
    // Only Render terminates TLS. Direct deployments require a certificate.
    httpServer({requestTimeout:15000,headersTimeout:10000},handler(token))
      .listen(Number(env.PORT || 10000),'0.0.0.0');
  } else createServer({key:readFileSync(env.HUB_TLS_KEY),cert:readFileSync(env.HUB_TLS_CERT),
    requestTimeout:15000,headersTimeout:10000},handler(token))
    .listen(Number(env.PORT||8443));
}
