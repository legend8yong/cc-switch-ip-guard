'use strict';
const assert = require('node:assert/strict');
const {providers, summarize, query} = require('./quota');
const key = 'test-only';
const origin = 'https://example.org';
function profile(url, token = key) {
  return {app_type:'claude',settings_config:JSON.stringify({env:{ANTHROPIC_BASE_URL:url,ANTHROPIC_AUTH_TOKEN:token}})};
}
function codex(config) {
  return {app_type:'codex',settings_config:JSON.stringify({config,auth:{OPENAI_API_KEY:key}})};
}
const line = 'base_url = "https://example.org/v1"';
const list = providers([profile(origin),codex(line),profile(origin,'second'),
  profile('http://example.org'), profile('https://user@example.org'),
  profile(origin+'?secret=1'),codex(line+'\n'+line),{app_type:'claude',settings_config:'invalid'}]);
assert.equal(list.length,2);
assert.deepEqual(list[0].clients,['Claude','Codex']);
const info = {quota_display_type:'CNY',quota_per_unit:100,usd_exchange_rate:7};
const limited = {total_available:0,total_used:100,unlimited_quota:false};
assert.equal(summarize(limited,info).value,'令牌剩余 ¥0.0000');
assert.equal(summarize(limited).value,'令牌剩余 0 点');
const unlimited = {...limited,unlimited_quota:true,total_available:100000000};
assert.equal(summarize(unlimited,info).value,'账户余额未知');
assert.equal(summarize({...unlimited,user_quota:{total_available:200}},info).value,'账户剩余 ¥14.0000');
assert.equal(summarize({total_available:null,unlimited_quota:false}),undefined);

(async () => {
  const calls = [];
  const row = await query(list[0],null,async (url,ip,path,credential) => {
    calls.push([url.origin,path,credential]);
    return {status:200,json:{data:path === '/api/status' ? info : {...limited,name:key}}};
  });
  assert.deepEqual(calls,[[origin,'/api/usage/token/',key],[origin,'/api/status',undefined]]);
  assert.equal(row.value,'令牌剩余 ¥0.0000');
  assert(!JSON.stringify(row).includes(key));
  assert.equal((await query(list[0],null,async () => ({status:403}))).value,'访问被拒绝');
  assert.equal((await query(list[0],null,async () => {throw Error(key);})).value,'连接失败');
  console.log('Quota tests passed');
})().catch(e => {console.error(e); process.exitCode = 1;});
