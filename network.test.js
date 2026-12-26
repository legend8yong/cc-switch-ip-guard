'use strict';
const fs = require('node:fs');
const vm = require('node:vm');
const assert = require('node:assert/strict');
const src = fs.readFileSync(__dirname+'/guard.js', 'utf8');
const fakeFs = {
  existsSync: () => false, statSync: () => ({}), appendFileSync() {},
  readFileSync() { throw Error('isolated'); }, openSync() { throw Error('isolated'); }
};
const live = process.argv.includes('--live');
const target = live && process.argv[process.argv.indexOf('--live') + 1];
if (live && !target) throw Error('Usage: node network.test.js --live <hostname>');
const box = vm.createContext({
  require: name => name==='fs' ? fakeFs : require(name),
  process: {argv: [],env:{},execPath:process.execPath}, console, assert,
  setTimeout,clearTimeout, Buffer, URL, live, target
});
const body = src.slice(0,src.indexOf('const server = http.createServer'));
assert(body.includes('function pollNetwork'));
vm.runInContext(body + '\n(' + tests.toString() + ')()', box).catch(e=>{console.error(e);process.exitCode=1;});
async function tests() {
  const keep = '127.0.0.1 user.local\r\n# \xff\n';
  const block = CFG.blockStart+'\r\n192.0.2.1 example.test\r\n'+CFG.blockEnd+'\n';
  assert.equal(stripGuardBlocks(keep+block+keep+block),keep+keep);
  assert.equal(stripGuardBlocks(keep),keep);
  assert.throws(()=>stripGuardBlocks(keep+CFG.blockStart+'\n'+keep));
  assert.throws(()=>stripGuardBlocks(block+CFG.blockEnd));
  const other = keep + '192.0.2.42 local.test API.TEST # keep both\n';
  const plan = planHosts(other+block, {'api.test':'192.0.2.3','new.test':'192.0.2.2'});
  assert.equal(plan.lines.join(','),'192.0.2.2 new.test');
  assert.equal(stripGuardBlocks(plan.text),other);
  assert.equal(planHosts(plan.text,{}).text,other);
  assert.equal(planHosts(plan.text,{'new.test':'192.0.2.2'}).text, plan.text);
  assert.throws(()=>planHosts(keep+CFG.blockStart+'\n'+keep,{}));
  paused = true;
  await tick();
  assert.equal(tickPromise,null);
  paused = false;
  console.log('PASS: pause, scoped cleanup and damaged markers');
  {
    const db = readProvidersFromDb, liveConfigs = readLiveConfigs, doh = dohLookup;
    readProvidersFromDb = readLiveConfigs = () => { throw Error('Unexpected config access'); };
    CFG.autoDiscover = false;
    CFG.domains = [' API.TEST. ', 'api.test', '127.0.0.1', 'x.local', 'bad host.test', 'a\nb.test', 'foo.github.com', null];
    DOMAIN_PREFS.custom = ['manual.test'];
    DOMAIN_PREFS.disabled = ['api.test'];
    const manual = collectDomains();
    assert.equal([...manual.keys()].join(','), 'api.test,manual.test');
    assert.equal(manual.get('api.test').enabled,false);
    assert.equal(manual.get('manual.test').custom,true);
    CFG.dohFallback = false;
    dohLookup = () => { throw Error('Unexpected public DNS fallback'); };
    await expandPool('api.test', 0);
    pool.clear();
    CFG.autoDiscover = CFG.dohFallback = true;
    readProvidersFromDb = () => [{hosts:['api.test'],label:'demo',current:true}];
    readLiveConfigs = () => [{text:'https://app.test/login',label:'app'}];
    assert.equal(collectDomains().get('api.test').sources.length,2);
    assert(collectDomains().has('app.test'));
    readProvidersFromDb = db; readLiveConfigs = liveConfigs; dohLookup = doh;
    CFG.domains = []; DOMAIN_PREFS.custom = []; DOMAIN_PREFS.disabled = [];
    console.log('PASS: standalone mode, domain filters, opt-out, DNS privacy and discovery');
  }
  const host = 'example.test', old = '192.0.2.1', next = '192.0.2.2';
  const sample = (id, gateway, dns) => parseNetwork(JSON.stringify({ids:[id],rows:[{id:1,gateway,dns}]}));
  const a=sample('a','192.0.2.254',[old]);
  const b=sample('b','192.0.2.254',[old]);
  assert.notEqual(a.id,b.id);
  assert.notEqual(a.id,sample('a','192.0.2.253',[old]).id);
  assert.notEqual(a.id,sample('a','192.0.2.254',[next]).id);
  assert.equal(failureText('ECONNRESET',true),'连接被重置');
  assert.equal(failureText('ETIMEDOUT',false),'TCP 连接超时');
  assert.equal(failureText('ETIMEDOUT',true),'TLS 握手超时');
  assert.equal(failureText('ERR_TLS_CERT_ALTNAME_INVALID',true),'证书校验失败');
  const keyA=fingerprint(a.id), keyB=fingerprint(b.id), now=Date.now();
  assert.notEqual(keyA,keyB);
  restoreCache([{key:keyA,hosts:{[host]:{time:now,ips:[old,'invalid']}}},
    {key:keyB,hosts:{[host]:{time:now,ips:[next]}}}],now);
  networkKey=keyA;seedNetwork(host,now);assert.deepEqual([...pool.get(host)],[old]);
  networkKey=keyB;pool.clear();seedNetwork(host,now);assert.deepEqual([...pool.get(host)],[next]);
  pool.clear();seedNetwork(host,now+cacheTTL);assert(!pool.has(host));
  networkCache.clear();networkKey='';
  const stable=measure({},{ok:true,ms:120},false);
  const erratic=measure({avg:60,loss:.4,jitter:80},{ok:true,ms:55},false);
  assert(erratic.score>stable.score);
  const ht=getHealth(host);
  ht.set(old,{...erratic,ok:true,ms:55});ht.set(next,{...stable,ok:true,ms:120});
  pinned.set(host,{ip:old});
  assert.equal(choosePin(host).ip,next);
  ht.get(old).score=140;
  assert.equal(choosePin(host).ip,old);
  ht.get(old).ok=false;
  assert.equal(choosePin(host).ip,next);
  health.clear();pinned.clear();
  const env={HTTPS_PROXY:'http://127.0.0.1:17890'};
  assert(proxyFor(host,env,{}).url);
  assert(!proxyFor(host,{...env,NO_PROXY:'.test'},{}).url);
  assert(!proxyFor(host,{HTTPS_PROXY:'http://user:pass@localhost:80'},{}).url);
  assert(!proxyFor(host,{HTTPS_PROXY:'http://other.test:80'},{}).url);
  assert.equal(proxyFor(host,{}, {enabled:true,server:'http=localhost:1;https=localhost:2'}).url,'http://localhost:2/');
  assert.equal(httpText(401),'401 需认证');
  assert.equal(httpText(429),'429 限流');
  assert.equal(httpText(503),'HTTP 503');
  console.log('PASS: network profiles, cache expiry, weighted selection, hysteresis, proxy filtering, HTTP codes');
  if(live){
    const current=await readNetwork();
    assert(current && current.servers.length);
    console.log('Network snapshot OK:',current.servers.length,'IPv4 DNS servers');
    assert(isManagedHost(target), 'Please specify a valid, non-excluded hostname');
    const proxy=proxyFor(target,require('node:process').env,current.proxy);
    const actual = await require('node:dns').promises.lookup(target,{family:4});
    console.log('TLS',await tlsProbe(actual.address,target,2500));
    console.log('Direct',await checkHttp(target,actual.address),proxy.label,proxy.url?await checkHttp(target,null,proxy.url):'');
  }
  {
    const original=checkHttp;
    let complete;
    checkHttp=()=>new Promise(resolve=>{complete=resolve;});
    diagnose(host,old);
    assert(routeSummary(host,old).includes('检测中'));
    diagnostics.clear();
    complete('HTTP 200');await sleep(1);
    assert.equal(routeSummary(host,old),'');
    checkHttp=original;
  }
  CFG.apiDiagnostics=false;
  let writes=[], probes=[], chosen=old;
  collectDomains=()=>new Map([[host,{enabled:true}]]);
  saveState=()=>{};
  scheduleFastRetry=()=>{};
  applyHosts=pins=>{writes.push(pins[host]);lastHostsBlock=Object.entries(pins).map(([h,ip])=>ip+' '+h);};
  expandPool=async h=>{if(!pool.has(h))pool.set(h,new Set());if(chosen)pool.get(h).add(chosen);};
  tlsProbe=async ip=>{probes.push(ip);return {ok:true,ms:10};};
  await tick();
  assert.equal(writes.pop(),old);
  chosen=null;
  networkId=a.id;
  readNetwork=async()=>b;
  await pollNetwork();
  assert.equal(generation,1);
  assert.equal(writes.pop(),old);
  assert.equal(probes.length,2);
  let release;
  tlsProbe=()=>new Promise(resolve=>{release=resolve;});
  const running=tick();
  await sleep(1);
  assert.equal(typeof release,'function');
  const change=onNetworkChange(a);
  chosen=next;
  tlsProbe=async ip=>({ok:ip===next,ms:12});
  release({ok:true,ms:1});
  await Promise.all([running,change]);
  assert.equal(writes.length,1);
  assert.equal(writes.pop(),next);
  tlsProbe=async()=>({ok:false,error:'连接被重置'});
  await onNetworkChange(b);
  assert.equal(writes.length,1);
  assert.equal(writes.pop(),undefined);
  assert.equal(state.domains[host].candidates[0].error,'连接被重置');
  pool.clear();
  seedRecent(host,Date.now()+600001);
  assert.equal(pool.has(host),false);
  rememberHealthy(host,new Map(Array.from({length:15},(_,i)=>[i,{ok:true,ms:15-i}])),Date.now());
  assert.equal(recent.get(host).ips.length,8);
  assert.equal(recent.get(host).ips[0],14);
  console.log('PASS: switch, DNS outage, stale tick, revalidation, failure, expiry, limit');
}
