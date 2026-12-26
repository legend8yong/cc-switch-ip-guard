'use strict';

// This module runs in a short-lived process, never in the dashboard server.
const https = require('node:https');
const path = require('node:path');
const fs = require('node:fs');
const apps = new Map([['claude','Claude'],['claude-desktop','Claude Desktop'],['codex','Codex']]);

function providers(rows) {
  const list = [];
  for (const row of rows) {
    const app = apps.get(row.app_type);
    if (!app) continue;
    try {
      const s = JSON.parse(row.settings_config);
      let base, key;
      if (row.app_type === 'codex') {
        const lines = s.config.split(/\r?\n/).filter(l => /^\s*base_url\s*=/.test(l));
        if (lines.length !== 1) continue;
        base = lines[0].match(/^\s*base_url\s*=\s*["'](https:\/\/[^"']+)["']\s*(?:#.*)?$/)?.[1];
        key = s.auth?.OPENAI_API_KEY;
      } else {
        base = s.env.ANTHROPIC_BASE_URL;
        key = s.env.ANTHROPIC_AUTH_TOKEN || s.env.ANTHROPIC_API_KEY;
      }
      if (typeof key !== 'string' || !/^[\x21-\x7e]+$/.test(key)) continue;
      const url = new URL(base);
      if (url.protocol !== 'https:' || url.username || url.password || url.search || url.hash ||
          !/^[a-z0-9.-]+\.[a-z]{2,}$/i.test(url.hostname) || /[\\\s]/.test(base)) continue;
      let item = list.find(p => p.origin === url.origin && p.key === key);
      if (!item) list.push(item = {origin:url.origin, key, clients:[]});
      if (!item.clients.includes(app)) item.clients.push(app);
    } catch { /* missing or invalid provider */ }
  }
  return list;
}

function readProviders() {
  const file = path.join(require('node:os').homedir(), '.cc-switch', 'cc-switch.db');
  const db = new (require('node:sqlite').DatabaseSync)(file, {readOnly:true});
  try {
    return providers(db.prepare("SELECT app_type, settings_config FROM providers WHERE app_type IN ('claude','claude-desktop','codex') ORDER BY app_type,id").all());
  } finally { db.close(); }
}

function request(url, ip, endpoint, key) {
  // No redirects, cookies, remote scripts or response bodies in error messages.
  return new Promise((resolve, reject) => {
    const headers = {Host:url.host, Accept:'application/json'};
    if (key) headers.Authorization = 'Bearer ' + key;
    https.get({hostname:ip || url.hostname, port:url.port || 443, servername:url.hostname,
      rejectUnauthorized:true, path:endpoint, headers, agent:false, signal:AbortSignal.timeout(4500)}, res => {
      const status = res.statusCode;
      let body = '';
      res.setEncoding('utf8');
      res.on('error', reject);
      res.on('data', chunk => {
        body += chunk;
        if (body.length > 262144) res.destroy(new Error('size'));
      });
      res.on('end', () => {
        let json;
        if (status === 200) try { json = JSON.parse(body); } catch {}
        resolve({status,json});
      });
    }).on('error', reject);
  });
}

function format(n, info) {
  const unit = info?.quota_per_unit;
  const currency = info?.quota_display_type;
  if (Number.isFinite(unit) && unit > 0) {
    if (currency === 'USD') return '$' + (n/unit).toFixed(4);
    if (currency === 'CNY' && Number.isFinite(info.usd_exchange_rate) && info.usd_exchange_rate > 0)
      return '¥' + (n/unit*info.usd_exchange_rate).toFixed(4);
  }
  return n.toLocaleString('en-US') + ' 点';
}

function summarize(data, info) {
  const account = data?.user_quota?.total_available;
  const token = data?.total_available;
  const parts = [];
  if (data?.unlimited_quota === true) parts.push('令牌不限额');
  else if (data?.unlimited_quota === false && Number.isFinite(token)) parts.push('令牌剩余 ' + format(token,info));
  if (Number.isFinite(data?.total_used)) parts.push('令牌已用 ' + format(data.total_used,info));
  if (Number.isFinite(account)) return {value:'账户剩余 ' + format(account,info), detail:parts.join('  ·  ')};
  if (data?.unlimited_quota === false && Number.isFinite(token))
    return {value:parts.shift(), detail:parts.concat('账户余额未知').join('  ·  ')};
  if (parts.length) return {value:'账户余额未知',detail:parts.join('  ·  ')};
}

async function query(provider, ip, get = request) {
  const url = new URL(provider.origin);
  const base = {origin:url.origin, clients:provider.clients.join(' / ')};
  try {
    const read = async (endpoint, key) => {
      try { return await get(url,ip,endpoint,key); }
      catch (err) { if (!ip) throw err; return get(url,null,endpoint,key); }
    };
    const [usage, status] = await Promise.all([
      read('/api/usage/token/',provider.key),
      read('/api/status').catch(() => ({}))
    ]);
    const data = usage.json?.success === false ? null : usage.json?.data;
    const result = summarize(data,status.json?.data);
    if (result) return {...base,...result};
    if (usage.status === 401 || usage.status === 403)
      return {...base,value:'访问被拒绝',detail:'请检查 CC Switch 中的密钥和查询权限'};
    return {...base,value:'未获取额度',detail:'平台未提供兼容的额度数据，请到平台查看'};
  } catch {
    return {...base,value:'连接失败',detail:'请检查网络和平台地址后刷新'};
  }
}

async function main() {
  let domains = {};
  try {
    const dir = require('node:sea').isSea() ? path.dirname(process.execPath) : __dirname;
    domains = JSON.parse(fs.readFileSync(path.join(dir,'guard-state.json'),'utf8')).domains || {};
  } catch {}
  const list = readProviders();
  const rows = [];
  let index = 0;
  async function worker() {
    while (index < list.length) {
      const i = index++, p = list[i];
      const host = new URL(p.origin).hostname;
      const ip = domains[host]?.candidates?.find(c => c.ok && require('node:net').isIP(c.ip))?.ip;
      rows[i] = await query(p,ip);
    }
  }
  await Promise.all(Array.from({length:4},worker));
  return rows;
}

if (process.argv.includes('--quota-json')) {
  main().then(rows => process.stdout.write(JSON.stringify(rows))).catch(() => { process.exitCode = 1; });
} else module.exports = {providers,summarize,query};
