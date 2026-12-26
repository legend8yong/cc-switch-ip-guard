#!/usr/bin/env node
'use strict';

/**
 * HTTPS Host Selector
 * ------------------
 * 实时监测 CC Switch / Claude Code / Codex 配置里用到的 API 域名，
 * 对每个域名解析全部候选 IP 并做 TLS 健康探测，把最稳的 IP 自动写入 hosts。
 *
 * 运行：需要管理员权限（写 hosts）；通常由计划任务 CCSwitchIpGuard 以最高权限开机自启。
 * 面板：http://127.0.0.1:17891/
 */

const fs = require('fs');
const path = require('path');
const os = require('os');
const dns = require('dns');
const tls = require('tls');
const net = require('net');
const http = require('http');
const { execFileSync, execFile, spawn } = require('child_process');

const HOME = os.homedir();
const DIR = (() => {
  // 以 node guard.js 方式运行时是脚本所在目录；打包成 exe（SEA）后是 exe 所在目录
  try {
    if (typeof __dirname === 'string' && __dirname && fs.existsSync(path.join(__dirname, 'dashboard.html'))) return __dirname;
  } catch (_) {}
  return path.dirname(process.execPath);
})();
const VERSION = '1.10.0';
const ARGS = new Set(process.argv.slice(1).map((a) => String(a).toLowerCase()));
let IS_SEA = false;
try { IS_SEA = require('node:sea').isSea(); } catch (_) {}

// 打开界面：优先启动同目录的原生 Windows 桌面窗口（CCSwitchIpGuardUi.exe，非网页）
// 找不到原生界面时才退回浏览器。
function openDashboard() {
  try {
    const uiExe = path.join(DIR, 'CCSwitchIpGuardUi.exe');
    if (fs.existsSync(uiExe)) {
      const child = spawn(uiExe, [], { windowsHide: false, detached: true, stdio: 'ignore' });
      child.on('error', (e) => log(`启动原生界面失败: ${e.message}`));
      child.unref();
      log(`已打开原生界面窗口 (pid ${child.pid || '?'})`);
      return;
    }
    log(`未找到原生界面 ${uiExe}，改用浏览器打开`);
  } catch (e) { log(`启动原生界面异常: ${e.message}`); }
  const url = `http://127.0.0.1:${CFG.dashboardPort}/`;
  const pf = process.env.ProgramFiles || 'C:\\Program Files';
  const pf86 = process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)';
  const local = process.env.LOCALAPPDATA || '';
  const candidates = [
    path.join(pf86, 'Microsoft', 'Edge', 'Application', 'msedge.exe'),
    path.join(pf, 'Microsoft', 'Edge', 'Application', 'msedge.exe'),
    path.join(pf, 'Google', 'Chrome', 'Application', 'chrome.exe'),
    path.join(local, 'Google', 'Chrome', 'Application', 'chrome.exe'),
  ];
  for (const exe of candidates) {
    try {
      if (!fs.existsSync(exe)) continue;
      const profile = path.join(DIR, '.app-window');
      const child = execFile(exe, [
        `--app=${url}`, '--window-size=1180,900', `--user-data-dir=${profile}`,
        '--no-first-run', '--no-default-browser-check', '--disable-features=Translate',
      ], { windowsHide: false, detached: true });
      child.unref();
      return;
    } catch (_) {}
  }
  try {
    execFile('cmd', ['/c', 'start', '', url], { windowsHide: true });
  } catch (_) {}
}

// 非管理员被双击启动时：弹 UAC 以管理员身份重新拉起自己，然后退出
function relaunchElevated() {
  try {
    const ps = IS_SEA
      ? `Start-Process -FilePath '${process.execPath.replace(/'/g, "''")}' -Verb RunAs`
      : `Start-Process -FilePath '${process.execPath.replace(/'/g, "''")}' -ArgumentList '${path.join(DIR, 'guard.js').replace(/'/g, "''")}' -Verb RunAs`;
    execFileSync('powershell', ['-NoProfile', '-Command', ps], { windowsHide: true, timeout: 15000 });
    return true;
  } catch (_) { return false; }
}

if (ARGS.has('--version') || ARGS.has('-v')) {
  console.log(`https-host-selector ${VERSION}`);
  process.exit(0);
}
const STATE_FILE = path.join(DIR, 'guard-state.json');
const LOG_FILE = path.join(DIR, 'guard.log');
const CONFIG_FILE = path.join(DIR, 'config.json');
const DASHBOARD_HTML = path.join(DIR, 'dashboard.html');
const DOMAINS_FILE = path.join(DIR, 'domains.json');

// 用户对域名列表的选择：custom = 手动添加的域名；disabled = 已取消勾选（不监控）的域名
function loadDomainPrefs() {
  try {
    const j = JSON.parse(fs.readFileSync(DOMAINS_FILE, 'utf8'));
    return {
      custom: Array.isArray(j.custom) ? j.custom.map((s) => String(s).toLowerCase()).filter(Boolean) : [],
      disabled: Array.isArray(j.disabled) ? j.disabled.map((s) => String(s).toLowerCase()).filter(Boolean) : [],
    };
  } catch (_) { return { custom: [], disabled: [] }; }
}
const DOMAIN_PREFS = loadDomainPrefs();
function saveDomainPrefs() {
  try { fs.writeFileSync(DOMAINS_FILE, JSON.stringify(DOMAIN_PREFS, null, 2), 'utf8'); }
  catch (e) { log(`写 domains.json 失败: ${e.message}`); }
}

const DEFAULTS = {
  adaptiveChecks: true, poolLimit: 32,
  smartMode: true, ipv6: true,
  autoDiscover: true, domains: [], dohFallback: true,
  apiDiagnostics: true,
  proxyDiagnostics: true,
  apiPath: '/v1/models', apiPaths: {},
  intervalMs: 10000,          // 健康探测/选路周期
  fastRetryMs: 3000,          // 有域名没有健康 IP 时的加快重试周期
  quickScanMs: 2000,          // 配置变化扫描周期
  probeTimeoutMs: 2500,       // 单个 IP 的 TLS 探测超时
  probePort: 443,
  dashboardPort: 17891,
  dnsQueriesPerTick: 4,       // 每轮每个域名向 DNS 查询几次（轮询多个服务器以拿全 IP 池）
  dnsServers: [],             // 空 = 自动读取系统网卡 DNS
  extraDnsServers: ['223.5.5.5', '119.29.29.29'],
  autoNetworkSwitch: true,    // 自动适应网络切换：检测到换网/断网恢复时刷新 DNS、清空旧候选并立即重测
  netWatchMs: 2000,           // 网络变化检测周期
  hysteresisRatio: 0.35,      // 新 IP 至少要比当前固定 IP 快 35% 才切换，避免来回抖
  hysteresisMs: 60,
  skipDomains: [
    'openai.com', 'chatgpt.com', 'oaistatic.com', 'oaiusercontent.com',
    'anthropic.com', 'claude.ai', 'claudeusercontent.com',
    'googleapis.com', 'google.com', 'gstatic.com',
    'github.com', 'githubusercontent.com', 'githubcopilot.com',
    'deepseek.com', 'moonshot.cn', 'moonshot.ai', 'bigmodel.cn',
    'minimaxi.com', 'aliyuncs.com', 'volces.com', 'x.ai', 'groq.com',
    'openrouter.ai', 'together.xyz', 'fireworks.ai', 'huggingface.co',
    'azure.com', 'cloudflare.com',
  ],
  hostsPath: path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'drivers', 'etc', 'hosts'),
  blockStart: '# >>> cc-switch-ip-guard >>>',
  blockEnd: '# <<< cc-switch-ip-guard <<<',
};

function loadConfig() {
  if (!fs.existsSync(CONFIG_FILE)) return {...DEFAULTS};
  try {
    const user = JSON.parse(fs.readFileSync(CONFIG_FILE, 'utf8').replace(/^\uFEFF/, ''));
    if (!user || typeof user !== 'object' || Array.isArray(user)) throw Error('config.json');
    for (const key of ['adaptiveChecks','smartMode','ipv6','autoDiscover','dohFallback','apiDiagnostics','proxyDiagnostics']) {
      if (key in user && typeof user[key] !== 'boolean') throw Error(key);
    }
    for (const key of ['domains','dnsServers','extraDnsServers','skipDomains']) {
      if (key in user && !Array.isArray(user[key])) throw Error(key);
    }
    return {...DEFAULTS, ...user};
  } catch (e) {
    log('config.json 格式错误，已禁用自动发现、公共 DNS 和接口诊断，请检查配置后重新启动');
    return {...DEFAULTS, autoDiscover:false, extraDnsServers:[], dohFallback:false, apiDiagnostics:false};
  }
}
const CFG = loadConfig();
CFG.poolLimit=clampNum(CFG.poolLimit,4,128,32);
CFG.intervalMs=clampNum(CFG.intervalMs,5000,120000,10000);
CFG.fastRetryMs=clampNum(CFG.fastRetryMs,2000,15000,3000);

// ---------------- 日志 ----------------
try {
  const st = fs.statSync(LOG_FILE);
  if (st.size > 2 * 1024 * 1024) fs.renameSync(LOG_FILE, LOG_FILE + '.old');
} catch (_) {}
log('===== start v' + VERSION + ' =====');
function log(msg) {
  try { fs.appendFileSync(LOG_FILE, `[${new Date().toISOString()}] ${msg}\n`); } catch (_) {}
}

// ---------------- 工具 ----------------
const nowIso = () => new Date().toISOString();
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

// 读取当前处于 Up 状态的网卡的 DNS（换网后自动更新）
// 网络标识只在本机内存比较，避免记录 Wi-Fi 名称。
const SYS_DNS_PS = [
  "$ErrorActionPreference='Stop'",
  "$rows = foreach ($nic in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {",
  " if ($nic.OperationalStatus -ne 'Up' -or $nic.NetworkInterfaceType -eq 'Loopback') { continue }",
  " $ip=$nic.GetIPProperties()",
  " $gw=@($ip.GatewayAddresses | ForEach-Object { $_.Address.IPAddressToString })",
  " $dns=@($ip.DnsAddresses | ForEach-Object { $_.IPAddressToString })",
  " [pscustomobject]@{ id=$nic.Id; gateway=($gw -join ','); dns=$dns }",
  "}",
  "$ids=@()",
  "try { $ids=@(Get-NetConnectionProfile | ForEach-Object { $_.InstanceID } | Sort-Object) } catch {}",
  "$pr=Get-ItemProperty -LiteralPath 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings' -ErrorAction SilentlyContinue",
  "$proxy=@{ enabled=($pr.ProxyEnable -eq 1); server=$pr.ProxyServer; bypass=$pr.ProxyOverride; pac=[bool]$pr.AutoConfigURL }",
  "ConvertTo-Json -Compress -Depth 4 -InputObject @{ rows=@($rows | Sort-Object id); ids=$ids; proxy=$proxy }"
].join('\n');
function parseNetwork(out) {
  const {rows, ids, proxy} = JSON.parse(out);
  const servers = [...new Set(rows.flatMap(r => r.dns).filter(ip => validIP(ip)))];
  return {servers, proxy:proxy || {}, id: JSON.stringify([ids, rows.map(r => [r.id, r.gateway]), servers.slice().sort()])};
}
function readNetwork() {
  return new Promise(resolve => {
    execFile('powershell.exe', ['-NoProfile', '-NonInteractive', '-Command', SYS_DNS_PS],
      { encoding: 'utf8', timeout: 6000, windowsHide: true }, (err, out) => {
        if (err) return resolve(null);
        try { resolve(parseNetwork(out)); } catch { resolve(null); }
      });
  });
}
let SYS_DNS = [];
let networkId = null;
let DNS_SERVERS = [];
function calcDnsServers() {
  return [...new Set([...(CFG.dnsServers || []), ...SYS_DNS, ...(CFG.extraDnsServers || [])])];
}
DNS_SERVERS = calcDnsServers();
function refreshDnsServers(newSysList) {
  if (Array.isArray(newSysList)) SYS_DNS = newSysList;
  const next = calcDnsServers();
  const changed = next.join(',') !== DNS_SERVERS.join(',');
  if (changed) {
    const prev = DNS_SERVERS.join(',') || '(无)';
    DNS_SERVERS = next;
    if (typeof state !== 'undefined' && state) state.dnsServers = next;
    log(`DNS 服务器已刷新: ${prev} -> ${next.join(',')}`);
  }
  return changed;
}

function isElevated() {
  // 真实探测：能否以写方式打开 hosts（比 fs.accessSync 在 Windows 上可靠）
  try {
    const fd = fs.openSync(CFG.hostsPath, 'r+');
    fs.closeSync(fd);
    return true;
  } catch (_) { return false; }
}

// 从任意文本里提取 url 的 host
function extractHosts(text) {
  const out = new Set();
  if (!text) return out;
  const re = /https?:\/\/([A-Za-z0-9](?:[A-Za-z0-9\-_.]*[A-Za-z0-9])?)/g;
  let m;
  while ((m = re.exec(String(text)))) out.add(m[1].toLowerCase().replace(/\.+$/, ''));
  return out;
}

const IPV4_RE = /^\d{1,3}(\.\d{1,3}){3}$/;
const HOST_RE = /^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?(\.[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?)+$/;
function isManagedHost(host) {
  if (!host || host.length > 253 || !HOST_RE.test(host) || net.isIP(host) || IPV4_RE.test(host)) return false;
  if (host === 'localhost' || host.endsWith('.local') || host.endsWith('.localhost')) return false;
  if (!host.includes('.')) return false;
  for (const s of CFG.skipDomains || []) {
    const suf = String(s).toLowerCase();
    if (host === suf || host.endsWith('.' + suf)) return false;
  }
  return true;
}

// ---------------- 配置来源读取 ----------------
const fileCache = new Map(); // path -> { mtimeMs, size, content }
function readFileCached(p) {
  try {
    const st = fs.statSync(p);
    const prev = fileCache.get(p);
    if (prev && prev.mtimeMs === st.mtimeMs && prev.size === st.size) return prev.content;
    const content = fs.readFileSync(p, 'utf8');
    fileCache.set(p, { mtimeMs: st.mtimeMs, size: st.size, content });
    return content;
  } catch (_) { return ''; }
}

let providersCache = null; // { sig, list }
function readProvidersFromDb() {
  const dbFile = path.join(HOME, '.cc-switch', 'cc-switch.db');
  try {
    if (!fs.existsSync(dbFile)) return [];
    const a = fs.statSync(dbFile);
    let b = null;
    try { b = fs.statSync(dbFile + '-wal'); } catch (_) {}
    const sig = [a.mtimeMs, a.size, b ? b.mtimeMs : 0, b ? b.size : 0].join(':');
    if (providersCache && providersCache.sig === sig) return providersCache.list;

    const { DatabaseSync } = require('node:sqlite');
    const db = new DatabaseSync(dbFile, { readOnly: true });
    const rows = db.prepare('select id, app_type, name, settings_config, is_current from providers').all();
    let eps = [];
    try { eps = db.prepare('select provider_id, app_type, url from provider_endpoints').all(); } catch (_) {}
    db.close();

    const list = [];
    for (const r of rows) {
      const urls = new Set(extractHosts(r.settings_config || ''));
      for (const e of eps) if (e.provider_id === r.id && e.app_type === r.app_type) for (const h of extractHosts(e.url || '')) urls.add(h);
      list.push({
        label: `${r.app_type} · ${r.name}${r.is_current ? '（当前）' : ''}`,
        current: !!r.is_current,
        hosts: [...urls],
      });
    }
    providersCache = { sig, list };
    return list;
  } catch (e) {
    if (!providersCache) log(`读取 cc-switch.db 失败: ${e.message}`);
    return providersCache ? providersCache.list : [];
  }
}

function readLiveConfigs() {
  const out = [];
  const claude = readFileCached(path.join(HOME, '.claude', 'settings.json'));
  if (claude) out.push({ label: 'claude-code 实时配置', text: claude });
  const claudeLocal = readFileCached(path.join(HOME, '.claude', 'settings.local.json'));
  if (claudeLocal) out.push({ label: 'claude-code 本地配置', text: claudeLocal });
  const codex = readFileCached(path.join(HOME, '.codex', 'config.toml'));
  if (codex) out.push({ label: 'codex 实时配置', text: codex });
  return out;
}

// 汇总当前所有被引用的、需要守护的域名（含手动添加的域名；enabled=false 表示用户在列表里取消了勾选）
function collectDomains() {
  const map = new Map(); // host -> { host, active, custom, enabled, sources:Set, providers:[] }
  const add = (host, label, active, custom) => {
    const h = String(host).toLowerCase();
    if (!isManagedHost(h)) return;
    let d = map.get(h);
    if (!d) { d = { host: h, active: false, custom: false, enabled: true, sources: new Set(), providers: [] }; map.set(h, d); }
    if (label && !d.sources.has(label)) d.sources.add(label);
    if (active) d.active = true;
    if (custom) d.custom = true;
  };
  const providers = CFG.autoDiscover === false ? [] : readProvidersFromDb();
  for (const p of providers) {
    for (const h of p.hosts) add(h, p.label, p.current);
  }
  for (const l of (CFG.autoDiscover === false ? [] : readLiveConfigs())) {
    for (const h of extractHosts(l.text)) add(h, l.label, true);
  }
  for (const h of (Array.isArray(CFG.domains) ? CFG.domains : [])) {
    if (typeof h === 'string') add(h.trim().replace(/\.+$/, ''), 'config.json', false);
  }
  for (const h of DOMAIN_PREFS.custom) add(h, '手动添加', false, true);
  for (const d of map.values()) {
    d.sources = [...d.sources];
    for (const p of providers) if (p.hosts.includes(d.host)) d.providers.push(p.label);
    d.providers = [...new Set(d.providers)];
    d.enabled = !DOMAIN_PREFS.disabled.includes(d.host);
  }
  return map;
}

// ---------------- DNS 候选池 ----------------
// host -> Set<ip>
const pool = new Map();

function validIP(ip) {
  return typeof ip === 'string' && !ip.includes('%') && net.isIP(ip) !== 0;
}
function hasIPv6() {
  return CFG.ipv6 && Object.values(os.networkInterfaces()).flat().some(a =>
    a && a.family === 'IPv6' && !a.internal && !/^fe[89ab]/i.test(a.address));
}
async function queryRecords(server, host, family) {
  try {
    const r = new dns.promises.Resolver({ timeout: 2000, tries: 1 });
    r.setServers([server]);
    const ips = family === 6 ? await r.resolve6(host,{ttl:true}) : await r.resolve4(host,{ttl:true});
    return ips.filter(r => validIP(r.address) && net.isIP(r.address) === family);
  } catch { return []; }
}

let dnsCursor = 0;

// DoH 兜底：某些校园网/公司网会拦截或封掉到公共 DNS 的 UDP 53，这时改用 HTTPS(443) 解析
const DOH_ENDPOINTS = [
  { name: 'alidns DoH', ip: '223.5.5.5', sni: 'dns.alidns.com', path: (h) => `/resolve?name=${encodeURIComponent(h)}&type=A` },
  { name: 'dnspod DoH', ip: '1.12.12.12', sni: 'doh.pub', path: (h) => `/dns-query?name=${encodeURIComponent(h)}&type=A` },
];
let dohCursor = 0;

function dohLookup(ep, host, family) {
  return new Promise((resolve) => {
    let done = false, s = null, buf = '';
    const finish = (ips) => {
      if (done) return;
      done = true;
      clearTimeout(timer);
      try { if (s) s.destroy(); } catch (_) {}
      resolve(ips);
    };
    const timer = setTimeout(() => finish([]), 1800);
    try {
      s = tls.connect({ host: ep.ip, port: 443, servername: ep.sni, rejectUnauthorized: true }, () => {
        s.write(`GET ${ep.path(host).replace('type=A',family===6?'type=AAAA':'type=A')} HTTP/1.1\r\nHost: ${ep.sni}\r\nAccept: application/dns-json\r\nUser-Agent: https-host-selector\r\nConnection: close\r\n\r\n`);
      });
      s.on('data', (d) => { buf += d.toString('utf8'); });
      s.on('end', () => {
        const k = buf.indexOf('\r\n\r\n');
        const body = k >= 0 ? buf.slice(k + 4) : buf;
        const ips = [];
        try {
          const j = JSON.parse(body);
          for (const a of (j.Answer || [])) if (a && a.type === (family===6?28:1) && net.isIP(a.data)===family && validIP(a.data)) ips.push(String(a.data));
        } catch (_) {}
        finish(ips);
      });
      s.on('error', () => finish([]));
    } catch (_) { finish([]); }
  });
}

// Query adapter resolvers directly so our own hosts entry cannot bias the comparison.
const baselines = new Map(), decisions = new Map();
async function expandPool(host, queries) {
  if (!pool.has(host)) pool.set(host, new Set());
  const set = pool.get(host);
  const dual = hasIPv6();
  if (!dual) for (const ip of set) if (net.isIPv6(ip)) set.delete(ip);
  const system = new Set();
  const servers = CFG.smartMode ? [...SYS_DNS] : [];
  for (let i = 0; DNS_SERVERS.length && i < queries; i++) {
    servers.push(DNS_SERVERS[dnsCursor++ % DNS_SERVERS.length]);
  }
  const families = dual ? [4,6] : [4];
  const received = new Set();
  await Promise.all(servers.map(async (server, i) => {
    // Always ask adapter resolvers for both families. Split other queries across A and AAAA.
    const baseline = CFG.smartMode && i < SYS_DNS.length;
    const types = baseline || i === 0 ? families : [families[i % families.length]];
    await Promise.all(types.map(async family => {
      const ips = await queryRecords(server, host, family);
      for (const record of ips) {
        const ip=record.address || record;
        recordAddress(host,set,ip,record.ttl,Date.now());
        received.add(family);
        if (baseline) system.add(ip);
      }
    }));
  }));
  if (!received.size && CFG.dohFallback !== false) {
    const ep = DOH_ENDPOINTS[dohCursor++ % DOH_ENDPOINTS.length];
    await Promise.all(families.map(async family => {
      for (const ip of await dohLookup(ep, host, family)) recordAddress(host,set,ip,null,Date.now());
    }));
  }
  baselines.set(host, system);
  return set;
}

// ---------------- TLS 探测 ----------------
function failureText(code, connected) {
  if (code === 'ECONNRESET') return '连接被重置';
  if (code === 'ECONNREFUSED') return '连接被拒绝';
  if (code === 'ETIMEDOUT') return connected ? 'TLS 握手超时' : 'TCP 连接超时';
  if (code === 'EHOSTUNREACH' || code === 'ENETUNREACH') return '网络不可达';
  if (/CERT|ISSUER|VERIFY|SELF_SIGNED/.test(code)) return '证书校验失败';
  return connected ? 'TLS 握手失败' : 'TCP 连接失败';
}
function tlsProbe(ip, host, timeoutMs) {
  return new Promise(resolve => {
    const t0 = Date.now();
    let socket, done = false, connected = false;
    function finish(ok, code) {
      if (done) return;
      done = true;
      clearTimeout(timer);
      if (socket) socket.destroy();
      resolve({ok, ms: Date.now() - t0, error: ok ? null : failureText(code, connected), code});
    }
    const timer = setTimeout(() => finish(false, 'ETIMEDOUT'), timeoutMs);
    try {
      socket = tls.connect({host: ip, port: CFG.probePort, servername: host, rejectUnauthorized: true});
      socket.once('connect', () => { connected = true; });
      socket.once('secureConnect', () => finish(true));
      socket.once('error', err => finish(false, err.code || 'ERROR'));
      socket.once('close', () => finish(false, 'CLOSED'));
    } catch (err) { finish(false, err.code || 'ERROR'); }
  });
}

const health = new Map();
// pinned: host -> { ip, since, ms, manual }
const pinned = new Map();
// 用户手动指定固定 IP：host -> ip（该 IP 一旦失效自动恢复自动选路）
const manualPins = new Map();
// 固定 IP 切换历史（最多 60 条），供界面展示时间线
const history = [];
function pushHistory(entry) {
  history.push(entry);
  while (history.length > 60) history.shift();
}

function getHealth(host) {
  if (!health.has(host)) health.set(host, new Map());
  return health.get(host);
}

// Scheduling is per domain. Only a completed probe round advances its counters.
const plans = new Map(), poolInfo = new Map();
function scheduleDomain(host, now, failed) {
  const prior=plans.get(host);
  const decision=decisions.get(host);
  const ip=pinned.get(host)?.ip || decision?.systemIp;
  const waiting=decision?.slow===1 || (decision?.recovered>0 && decision.recovered<3);
  // DNS round-robin can rotate the reference IP while the system route stays healthy.
  const fixed=pinned.get(host)?.ip;
  const changed=!prior || prior.fixed!==fixed || prior.failed || prior.at>now;
  const stableSince=failed || waiting || changed ? now : prior.stableSince;
  const age=now-stableSince;
  let interval=CFG.intervalMs;
  if (failed) interval=CFG.fastRetryMs;
  else if (CFG.adaptiveChecks) interval=waiting || changed ? 5000 :
    age>=3600000 ? 180000 : age>=600000 ? 60000 : 30000;
  plans.set(host,{ip,fixed,at:now,stableSince,failed,interval,due:now+interval});
}
function dueNow(plan,now) {
  return !plan || now<plan.at || now>=plan.due;
}
function infoFor(host) {
  if(!poolInfo.has(host)) poolInfo.set(host,{expiry:new Map(),blocked:new Map()});
  return poolInfo.get(host);
}
function recordAddress(host, set, ip, ttl, now) {
  if (!validIP(ip)) return;
  const meta=infoFor(host);
  set.add(ip);
  // Keep a short grace period for rotating answers. Each retained IP still needs TLS validation.
  meta.expiry.set(ip,now+1000*(Number.isFinite(ttl)?Math.min(900,Math.max(60,ttl)):900));
}
function maintainPool(host, now, force) {
  const set=pool.get(host);
  if (!set) return;
  const meta=infoFor(host), table=getHealth(host);
  const limit=clampNum(CFG.poolLimit,4,128,32);
  const system=baselines.get(host) || new Set();
  const protectedIP=ip=>ip===manualPins.get(host) || ip===pinned.get(host)?.ip;
  for (const [ip,end] of meta.blocked) if(now>=end || force) meta.blocked.delete(ip);
  const available = new Set(set);
  for (const ip of set) {
    if (!meta.expiry.has(ip)) meta.expiry.set(ip,now+600000);
    const healthRow=table.get(ip);
    if (protectedIP(ip) && healthRow?.ok!==false) continue;
    if (healthRow?.failStreak>=3 && !force) {
      if (!meta.blocked.has(ip)) meta.blocked.set(ip,now+300000);
    }
    if (meta.expiry.get(ip)<=now || meta.blocked.has(ip)) set.delete(ip);
  }
  const rank=ip=>protectedIP(ip)?0:system.has(ip)?1:table.get(ip)?.ok?2:table.has(ip)?4:3;
  if(set.size>limit) {
    const sorted=[...set].sort((a,b)=>rank(a)-rank(b) ||
      (table.get(a)?.score??Infinity)-(table.get(b)?.score??Infinity) ||
      meta.expiry.get(b)-meta.expiry.get(a));
    // Leave a place for each address family when available.
    const keep=new Set(sorted.filter(protectedIP));
    for (const family of [4,6]) {
      const ip=sorted.find(a=>net.isIP(a)===family);
      if(ip) keep.add(ip);
    }
    const trial=sorted.find(ip=>!table.has(ip));
    if(trial && keep.size<limit && !sorted.slice(0,limit).some(ip=>!table.has(ip))) keep.add(trial);
    for(const ip of sorted) if(keep.size<limit) keep.add(ip);
    for(const ip of set) if(!keep.has(ip)) set.delete(ip);
  }
  // If all answers failed, allow one retry instead of waiting through the entire cooldown.
  if(!set.size && meta.blocked.size) {
    const ip=[...meta.blocked.keys()].find(ip=>available.has(ip) && meta.expiry.get(ip)>now);
    if(ip) {set.add(ip);meta.blocked.delete(ip);}
  }
  for(const ip of meta.expiry.keys()) if(!set.has(ip)) meta.expiry.delete(ip);
  for(const ip of table.keys()) if(!set.has(ip)) table.delete(ip);
  for(const ip of system) if(!set.has(ip)) system.delete(ip);
  while(meta.blocked.size>limit*2) meta.blocked.delete(meta.blocked.keys().next().value);
}

async function probeHost(host, force=true) {
  const ips = [...(pool.get(host) || [])];
  const table = getHealth(host);
  const now=Date.now();
  const primary=plans.get(host)?.ip;
  const focus=new Set([primary,manualPins.get(host),pinned.get(host)?.ip,...(baselines.get(host)||[])]);
  const best=choosePin(host);
  if(best) focus.add(best.ip);
  const pending=[];
  async function probe(ip) {
    const prev = table.get(ip) || { failStreak: 0, ok: false };
    let r = await tlsProbe(ip, host, CFG.probeTimeoutMs);
    // 之前是好的却偶发失败：立刻复测一次，避免把偶发抖动当成掉线而频繁换 IP
    const retried = !r.ok && !!prev.ok;
    if (retried) r = await tlsProbe(ip, host, CFG.probeTimeoutMs);
    const failStreak = r.ok ? 0 : (prev.failStreak || 0) + 1;
    table.set(ip, { ...measure(prev,r,retried), ok: r.ok, ms: r.ok ? r.ms : null, failStreak, error: r.error, code: r.code, checkedAt: Date.now() });
  }
  const checks=[];
  for(const ip of ips) {
    const last=table.get(ip);
    if(force || !CFG.adaptiveChecks || !last || focus.has(ip) ||
       now<last.checkedAt || now-last.checkedAt>=300000) checks.push(probe(ip));
    else pending.push(ip);
  }
  await Promise.all(checks);
  // A cached backup cannot take over until freshly tested. Refresh all on primary failure.
  if(pending.length && ((primary && !table.get(primary)?.ok) ||
      pending.includes(choosePin(host)?.ip) || ![...focus].some(ip=>table.get(ip)?.ok))) {
    await Promise.all(pending.map(probe));
  }
  // 清理已经不在池子里的
  for (const ip of [...table.keys()]) if (!ips.includes(ip)) table.delete(ip);
}

// A healthy adapter answer is a conservative proxy for the system route.
function smartChoice(host, candidate) {
  const table = getHealth(host);
  const answers = baselines.get(host) || new Set();
  const best = [...answers].filter(ip => table.get(ip)?.ok)
    .sort((a,b) => table.get(a).score - table.get(b).score)[0];
  const base = table.get(best);
  const prior = decisions.get(host);
  const active = pinned.has(host) && !pinned.get(host).manual;
  const row = {systemIp:best, systemMs:base?.ms, slow:0, recovered:0};
  decisions.set(host,row);
  if (!candidate) return null;
  const gain = base ? base.score - candidate.score : 0;
  const improve = !base || (gain > 0 && gain >= CFG.hysteresisMs && gain >= base.score*CFG.hysteresisRatio);
  // Do not let a historical failure penalty mask three good recovery samples.
  const liveGain = base ? base.ms - candidate.ms : 0;
  const recovered = base && (liveGain <= 0 || liveGain < CFG.hysteresisMs || liveGain < base.ms * CFG.hysteresisRatio);
  if (improve && !recovered) {
    row.slow = Math.min(2,(prior?.slow || 0)+1);
    row.note = base ? '系统线路较慢' : answers.size ? '系统地址握手失败' : '网卡 DNS 无结果';
    if (active || row.slow >= 2) return candidate;
    row.note += ' · 等待复测';
    return null;
  }
  if (active && table.get(pinned.get(host).ip)?.ok) {
    row.recovered = Math.min(3,(prior?.recovered || 0)+1);
    if (row.recovered < 3) {
      row.note = '系统恢复观察 ' + row.recovered + '/3';
      return candidate;
    }
  }
  row.note = '使用系统解析';
  return null;
}

function choosePin(host) {
  const table = getHealth(host);
  const healthy = [...table].filter(([,h]) => h.ok)
    .map(([ip,h]) => ({ip, ms:h.ms, score:h.score ?? h.ms}))
    .sort((a,b) => a.score-b.score);
  const best=healthy[0];
  if (!best) return null;
  const cur=healthy.find(h=>h.ip===pinned.get(host)?.ip);
  if (cur) {
    const gain=cur.score-best.score;
    if (cur.ip===best.ip || gain < CFG.hysteresisMs || gain < cur.score*CFG.hysteresisRatio)
      return {...cur, kept:true};
  }
  return {...best,kept:false};
}

// ---------------- hosts 维护 ----------------
// Preserve existing mappings, including aliases and comments, byte for byte.
function planHosts(original, pins) {
  // hosts is read as latin1 to preserve arbitrary bytes. Keep the UTF-8 BOM outside the block.
  if (original.startsWith('\xef\xbb\xbf')) {
    const plan = planHosts(original.slice(3),pins);
    plan.text = original.slice(0,3) + plan.text;
    return plan;
  }
  const clean = stripGuardBlocks(original);
  const occupied = new Set();
  for (const line of clean.split('\n')) {
    const [address, ...names] = line.split('#', 1)[0].trim().split(/\s+/);
    if (!address) continue;
    for (const name of names) occupied.add(name.toLowerCase().replace(/\.$/, ''));
  }
  const lines = Object.entries(pins)
    .filter(([host]) => !occupied.has(host))
    .map(([host, ip]) => ip + ' ' + host);
  const current = [];
  let inside = false;
  for (const line of original.split('\n')) {
    const t = line.trim();
    if (t === CFG.blockStart) inside = true;
    else if (t === CFG.blockEnd) inside = false;
    else if (inside && t) current.push(t);
  }
  // Ignore reordering by other tools.
  if (current.sort().join('\n') === [...lines].sort().join('\n')) return {text:original, lines, occupied};
  const separator = clean && !clean.endsWith('\n') ? '\r\n' : '';
  const block = [CFG.blockStart, ...lines, CFG.blockEnd, ''].join('\r\n');
  return {text: lines.length ? clean + separator + block : clean, lines, occupied};
}

let lastHostsBlock = [];
let hostsError = false;
let externalMappings = new Set();
function applyHosts(pins) {
  lastHostsBlock = [];
  hostsError = false;
  externalMappings.clear();
  try {
    const original = fs.readFileSync(CFG.hostsPath, 'latin1');
    const plan = planHosts(original, pins);
    externalMappings = plan.occupied;
    if (plan.text !== original) fs.writeFileSync(CFG.hostsPath, plan.text, 'latin1');
    lastHostsBlock = plan.lines;
    if (plan.text === original) return false;
  } catch (e) {
    hostsError = true;
    log('hosts 更新失败: ' + e.message);
    return false;
  }
  try { execFileSync('ipconfig', ['/flushdns'], { windowsHide: true, timeout: 8000 }); } catch (_) {}
  log('hosts 已更新: ' + (lastHostsBlock.join(' | ') || '(空)'));
  return true;
}

// ---------------- 状态与面板 ----------------
let state = {
  app: 'cc-switch-ip-guard', version: VERSION,
  startedAt: nowIso(), updatedAt: null,
  elevated: isElevated(),
  hostsPath: CFG.hostsPath,
  dnsServers: DNS_SERVERS,
  domains: {},
  hostsBlock: [],
  tickCount: 0,
};
let generation = 0, paused = false, stopping = false;
let switching = false;
const recent = new Map();
// 每个网络只保存可重新验证的 IP，不持久化网络名、网关、代理地址或认证信息。
const networkCache = new Map();
const diagnostics = new Map();
let systemProxy = {};
let networkKey = '';
const cacheTTL = 7 * 86400000;
function fingerprint(id) {
  return id ? require('node:crypto').createHash('sha256').update(id).digest('hex') : '';
}
function restoreCache(entries, now) {
  if (!Array.isArray(entries)) return;
  for (const item of entries.slice(-8)) {
    if (!item || !/^[0-9a-f]{64}$/.test(item.key) || !item.hosts) continue;
    const hosts = new Map();
    for (const [h, v] of Object.entries(item.hosts)) {
      if (!HOST_RE.test(h) || !Array.isArray(v?.ips) || !Number.isFinite(v.time) ||
          now < v.time || now-v.time >= cacheTTL) continue;
      const ips = v.ips.filter(ip => typeof ip === 'string' && validIP(ip)).slice(0,8);
      if (ips.length) hosts.set(h,{time:v.time,ips});
    }
    if (hosts.size) networkCache.set(item.key,hosts);
  }
}
function rememberNetwork(domains, now) {
  for (const [key, hosts] of networkCache) {
    for (const [h,v] of hosts) if (!domains.has(h) || now < v.time || now-v.time >= cacheTTL) hosts.delete(h);
    if (!hosts.size) networkCache.delete(key);
  }
  if (!networkKey) return;
  const hosts = networkCache.get(networkKey) || new Map();
  for (const h of domains.keys()) {
    const v = recent.get(h);
    if (v && v.time === now && [...getHealth(h).values()].some(x=>x.ok)) hosts.set(h,v);
  }
  if (hosts.size) {
    networkCache.delete(networkKey);
    networkCache.set(networkKey,hosts);
    while (networkCache.size > 8) networkCache.delete(networkCache.keys().next().value);
  }
}
function seedNetwork(host, now) {
  const v = networkCache.get(networkKey)?.get(host);
  if (v && now>=v.time && now-v.time<cacheTTL) pool.set(host,new Set(v.ips));
  else seedRecent(host,now);
}

// 评分越低越好。将握手抖动、近期失败和重试折算成耗时。
function measure(prev, r, retried) {
  const prior = prev.avg ?? r.ms ?? 0;
  const avg = r.ok ? prior * .7 + r.ms * .3 : prev.avg;
  const jitter = (prev.jitter || 0) * .7 + (r.ok ? Math.abs(prior-r.ms) * .3 : 0);
  const loss = (prev.loss || 0) * .8 + (r.ok ? (retried ? .1 : 0) : .2);
  const score = r.ok ? Math.round(avg + .5*jitter + 1000*loss) : null;
  return {avg,jitter,loss,score};
}

// 仅测试本机无认证代理；不把凭据交给子进程或状态 API。
function proxyFor(host, env, sys) {
  if (CFG.proxyDiagnostics === false) return {label:'已关闭'};
  const inherited = env.HTTPS_PROXY || env.https_proxy || env.ALL_PROXY || env.all_proxy;
  let raw = inherited || (sys.enabled ? sys.server : '');
  if (!raw) return {label:sys.pac ? '代理 PAC 未测' :
    env.HTTP_PROXY || env.http_proxy ? '仅配置 HTTP 代理' : '代理未配置'};
  if (!inherited && raw.includes('=')) {
    raw = raw.split(';').map(s=>s.trim()).find(s=>/^https=/i.test(s))?.slice(6);
    if (!raw) return {label:'无 HTTPS 代理'};
  }
  const bypass = inherited ? env.NO_PROXY || env.no_proxy : sys.bypass;
  for (let rule of String(bypass || '').toLowerCase().split(/[,;]/)) {
    rule = rule.trim().replace(/:443$/,'');
    if (!rule) continue;
    const suffix = rule.replace(/^\*?\./,'');
    if (rule==='*' || host===suffix || host.endsWith('.'+suffix)) return {label:'已排除'};
  }
  try {
    const url = new URL(raw.includes('://') ? raw : 'http://'+raw);
    if (url.username || url.password || url.search || url.hash || url.pathname!=='/') return {label:'特殊配置未测'};
    if (!['127.0.0.1','localhost','[::1]'].includes(url.hostname)) return {label:'非本机未测'};
    if (!['http:','https:','socks5:','socks5h:'].includes(url.protocol)) return {label:'协议未测'};
    return {url:url.href,label:inherited?'环境代理':'系统代理'};
  } catch { return {label:'配置无效'}; }
}
function probePath(host) {
  const value = CFG.apiPaths?.[host] || CFG.apiPath || '/v1/models';
  return /^\/(?!\/)[a-z0-9_./~-]{0,180}$/i.test(value) && !value.includes('..') ? value : '/v1/models';
}
function httpText(status) {
  if (status===401) return '401 需认证';
  if (status===403) return '403 拒绝';
  if (status===429) return '429 限流';
  if (status===404) return '404 路径未找到';
  if (status===407) return '407 代理需认证';
  return 'HTTP '+status;
}
function checkHttp(host, ip, proxy) {
  return new Promise(resolve => {
    if (!HOST_RE.test(host) || (!proxy && !validIP(ip))) return resolve('未检测');
    const port = Number(CFG.probePort);
    const args = ['-q','--silent','--max-time','4','--connect-timeout','3',
      '--max-filesize','1048576','--output','NUL','--write-out','%{http_code} %{http_connect}'];
    if (proxy) args.push('--proxy',proxy);
    else args.push('--noproxy','*','--resolve',host+':'+port+':'+(net.isIPv6(ip)?'['+ip+']':ip));
    args.push('https://'+host+':'+port+probePath(host));
    const root = process.env.SystemRoot || 'C:\\Windows';
    execFile(path.join(root,'System32','curl.exe'),args,{
      env:{SystemRoot:root,WINDIR:root}, windowsHide:true,timeout:5200,encoding:'utf8'
    },(err,out)=>{
      const [status,tunnel] = String(out||'').trim().split(/\s+/).map(Number);
      if (status>=100 && status<=599) return resolve(httpText(status));
      if (tunnel>=400) return resolve('隧道 '+tunnel);
      resolve(({7:'连接失败',28:'超时',35:'TLS 失败',60:'证书失败',ENOENT:'缺少 curl'})[err?.code] || '请求失败');
    });
  });
}
let pendingChecks = 0;
function routeSummary(host, ip) {
  const d = diagnostics.get(host);
  if (!d || d.ip!==ip || CFG.apiDiagnostics===false) return '';
  return '直连 '+d.direct+' · '+d.proxyLabel+(d.proxyResult?' '+d.proxyResult:'');
}
// 后台执行，不让某个慢 API 卡住 hosts 切换；不把代理结果当成某个直连 IP 的健康证明。
function diagnose(host, ip) {
  if (!validIP(ip) || CFG.apiDiagnostics===false || pendingChecks>=3 || !HOST_RE.test(host)) return;
  const proxy=proxyFor(host,process.env,systemProxy);
  const prev=diagnostics.get(host);
  const key=JSON.stringify([ip,proxy.url,proxy.label,probePath(host)]);
  if (prev?.key===key && Date.now()-prev.time<60000) return;
  const d={ip,key,time:Date.now(),direct:ip?'检测中':'无可用 IP',proxyLabel:proxy.label,proxyResult:proxy.url?'检测中':''};
  diagnostics.set(host,d);
  pendingChecks++;
  Promise.all([ip?checkHttp(host,ip):d.direct,proxy.url?checkHttp(host,null,proxy.url):''])
    .then(([direct,proxied])=>{
      if (diagnostics.get(host)!==d) return;
      d.direct=direct; d.proxyResult=proxied;
      const row=state.domains[host];
      if (row?.enabled && (row.pinnedIp || row.systemIp)===ip) row.routeSummary=routeSummary(host,ip);
    }).catch(()=>{ d.direct='检测异常'; d.proxyResult=''; })
    .finally(()=>{pendingChecks--;});
}


function rememberHealthy(host, table, now) {
  const good = [...table].filter(([, h]) => h.ok).sort((a,b) => (a[1].score ?? a[1].ms) - (b[1].score ?? b[1].ms));
  if (good.length) recent.set(host, {time: now, ips: good.slice(0, 8).map(([ip]) => ip)});
}
function seedRecent(host, now) {
  const last = recent.get(host);
  if (last && now - last.time < 600000 && now >= last.time) pool.set(host, new Set(last.ips));
  else recent.delete(host);
}

function snapshotState(domains, pins) {
  const applied = new Set(lastHostsBlock);
  const out = { ...state, updatedAt: nowIso(), elevated: isElevated(), hostsBlock: lastHostsBlock, domains: {} };
  for (const [host, d] of domains) {
    const table = getHealth(host);
    const cands = [...table.entries()].map(([ip, h]) => ({ ip, ok: h.ok, ms: h.ms, score:h.score, error: h.error, code: h.code, failStreak: h.failStreak || 0, checkedAt: h.checkedAt || null }))
      .sort((a, b) => (a.ok === b.ok ? (a.ms || 99999) - (b.ms || 99999) : (a.ok ? -1 : 1)));
    const written = pins[host] && applied.has(pins[host] + " " + host);
    const p = written ? { pinnedIp: pins[host], pinnedMs: table.get(pins[host]) ? table.get(pins[host]).ms : null } : {};
    const decision = decisions.get(host);
    const systemRoute = !!(decision?.note && !pins[host] && !externalMappings.has(host) && !hostsError);
    out.domains[host] = {
      systemRoute, systemIp:decision?.systemIp, systemMs:decision?.systemMs,
      routeReason:decision?.note, smartMode:CFG.smartMode,
      active: d.active,
      custom: !!d.custom,
      enabled: d.enabled !== false,
      sources: d.sources,
      providers: d.providers,
      routeSummary: routeSummary(host,p.pinnedIp || decision?.systemIp),
      checkIntervalMs:plans.get(host)?.interval, nextCheckAt:plans.get(host)?.due,
      lastCheckAt:plans.get(host)?.at, poolLimit:CFG.poolLimit, adaptiveChecks:CFG.adaptiveChecks,
      candidateCount: cands.length,
      healthyCount: cands.filter((c) => c.ok).length,
      candidates: cands,
      ...p,
      pinnedSince: written && pinned.get(host) ? pinned.get(host).since : null,
      manual: !!written && manualPins.has(host),
      note: d.enabled === false ? '已取消勾选：不探测、不写 hosts'
        : externalMappings.has(host) ? '已有外部 hosts 映射，未接管'
        : hostsError ? 'hosts 状态未确认，请检查权限及日志'
        : systemRoute ? decision.note
        : pins[host] && !written ? 'hosts 写入未确认，请检查权限及日志'
        : (cands.length === 0 ? '尚无 IP 候选（DNS 查询失败）' : (cands.filter((c) => c.ok).length === 0 ? '当前没有健康 IP，暂用系统 DNS 原结果' : '')),
    };
  }
  // 持久化候选池
  out.pools = {};
  for (const [h, s] of pool) out.pools[h] = [...s];
  out.manualPins = Object.fromEntries(manualPins);
  out.history = history.slice();
  out.networkKey = networkKey;
  out.networkCache = [...networkCache].map(([key,m])=>({key,hosts:Object.fromEntries(m)}));
  return out;
}

function saveState(s) {
  state = s;
  try {
    const tmp = STATE_FILE + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(s, null, 2), 'utf8');
    fs.renameSync(tmp, STATE_FILE);
  } catch (e) { log(`写状态文件失败: ${e.message}`); }
}

// ---------------- 主循环 ----------------
let currentDomains = new Map();
let tickPromise = null;

function tick(force=true) {
  if (paused || stopping || switching) return Promise.resolve();
  if (tickPromise) return tickPromise;
  tickPromise = doTick(force).finally(() => { tickPromise = null; });
  return tickPromise;
}

async function doTick(force) {
  const round = generation;
  try {
    const allDomains = collectDomains();
    currentDomains = allDomains;
    // 只监控被勾选的域名（多选列表里 enabled=true 的）
    const domains = new Map([...allDomains].filter(([, d]) => d.enabled !== false));

    const start=Date.now();
    const due=new Set([...domains.keys()].filter(h=>force || dueNow(plans.get(h),start)));
    // 1) DNS 扩池（只对被勾选的域名；并行查询。首次/换网后池为空时一次多查几轮；每 6 轮再做一次全量刷新）
    const fullRound = ((state.tickCount || 0) % 6) === 5;
    await Promise.all([...due].map((host) => {
      if (!pool.has(host)) seedNetwork(host,Date.now());
      const first = !pool.has(host) || pool.get(host).size === 0;
      const n = !force && plans.get(host)?.failed ? Math.min(3,CFG.dnsQueriesPerTick) :
        first ? 16 : (fullRound ? Math.max(CFG.dnsQueriesPerTick, 12) : CFG.dnsQueriesPerTick);
      return expandPool(host, n);
    }));
    if (round !== generation || (CFG.autoNetworkSwitch && netSignature() !== netSig)) return;
    for (const map of [baselines,decisions,plans,poolInfo]) for (const h of map.keys()) if (!domains.has(h)) map.delete(h);
    for (const host of diagnostics.keys()) if (!domains.has(host)) diagnostics.delete(host);
    for (const host of recent.keys()) if (!domains.has(host)) recent.delete(host);
    // 清理已不再出现 / 已取消勾选的域名状态（被取消勾选的域名从 hosts 里移除）
    for (const host of [...pool.keys()]) if (!domains.has(host)) pool.delete(host);
    for (const host of [...health.keys()]) if (!domains.has(host)) health.delete(host);
    for (const host of [...pinned.keys()]) {
      if (!domains.has(host)) {
        const oldIp = pinned.get(host).ip;
        pinned.delete(host);
        if (allDomains.has(host)) {
          pushHistory({ time: nowIso(), host, from: oldIp, to: null, ms: null, reason: '已取消勾选，已从 hosts 移除' });
          log(`${host}: 已取消勾选监控，移除 hosts 固定 ${oldIp}`);
        }
      }
    }
    for (const host of [...manualPins.keys()]) if (!domains.has(host)) manualPins.delete(host);

    // 2) 健康探测
    await Promise.all([...due].map(async host=>{
      maintainPool(host,Date.now(),force);
      await probeHost(host,force);
      maintainPool(host,Date.now(),false);
    }));

    if (round !== generation || (CFG.autoNetworkSwitch && netSignature() !== netSig)) return;
    const sampledAt = Date.now();
    for (const host of due) rememberHealthy(host, getHealth(host), sampledAt);
    rememberNetwork(domains,sampledAt);
    // 3) 为每个域名选固定 IP
    const wantPins = {};

    for (const [host, d] of domains) {
      if (!due.has(host)) {
        if (pinned.has(host)) wantPins[host]=pinned.get(host).ip;
        continue;
      }
      const table = getHealth(host);
      let c = null;
      const mIp = manualPins.get(host);
      if (mIp) {
        const mh = table.get(mIp);
        if (mh && mh.ok) {
          c = { ip: mIp, ms: mh.ms, manual: true };
        } else {
          manualPins.delete(host);
          pushHistory({ time: nowIso(), host, from: mIp, to: null, ms: null, reason: '手动选用的 IP 失效，恢复自动' });
          log(`${host}: 手动选用的 ${mIp} 当前不可用，恢复自动选择`);
        }
      }
      if (!c) {
        const choice = choosePin(host);
        if (CFG.smartMode) {
          c = smartChoice(host, choice);
          if (choice && !c) {
            if (pinned.has(host)) {
              pushHistory({time:nowIso(),host,from:pinned.get(host).ip,to:null,ms:null,reason:'智能模式恢复系统解析'});
              pinned.delete(host);
            }
            continue;
          }
        } else c = choice;
      } else decisions.delete(host);
      if (!c) {

        // 没有任何健康 IP：不要把死 IP 留在 hosts 里（移出区块，交回系统 DNS）
        if (pinned.has(host)) {
          const oldIp = pinned.get(host).ip;
          pinned.delete(host);
          pushHistory({ time: nowIso(), host, from: oldIp, to: null, ms: null, reason: '无健康 IP，已从 hosts 移除' });
          log(`${host}: 当前无健康 IP，已移除原固定 ${oldIp}`);
        }
        continue;
      }
      const prev = pinned.get(host);
      if (!prev || prev.ip !== c.ip) {
        let reason;
        if (!prev) reason = c.manual ? '手动选择' : '首次选择';
        else if (c.manual) reason = '手动选择';
        else {
          const ph = table.get(prev.ip);
          reason = (!ph || !ph.ok) ? '原 IP 失效，自动切换' : '新地址综合表现更好，自动切换';
        }
        pinned.set(host, { ip: c.ip, since: nowIso(), ms: c.ms, manual: !!c.manual });
        pushHistory({ time: nowIso(), host, from: prev ? prev.ip : null, to: c.ip, ms: c.ms, reason });
        log(`${host}: 固定 IP -> ${c.ip} (${c.ms}ms)${prev ? `，原 ${prev.ip}` : ''}  [${reason}]`);
      } else {
        prev.ms = c.ms;
        prev.manual = !!c.manual;
      }
      wantPins[host] = pinned.get(host).ip;
    }

    // 4) 写 hosts
    applyHosts(wantPins);

    // 5) 落盘状态
    for(const h of due) {
      const old=plans.get(h)?.ip;
      const failed=hostsError || ![...getHealth(h).values()].some(v=>v.ok) ||
        (old && getHealth(h).get(old)?.ok===false);
      scheduleDomain(h,Date.now(),!!failed);
    }
    state = snapshotState(allDomains, wantPins);
    for (const host of due) {
      const row=state.domains[host];
      diagnose(host,row.pinnedIp || row.systemIp);
      row.routeSummary=routeSummary(host,row.pinnedIp || row.systemIp);
    }
    state.tickCount++;
    saveState(state);
  } catch (e) {
    for (const [h,d] of currentDomains) if (d.enabled) scheduleDomain(h,Date.now(),true);
    log(`tick 异常: ${e && e.stack ? e.stack : e}`);
  }
}
// 配置变化快扫：域名集合 / 勾选状态变了就立刻触发一轮
let lastDomainSig = '';
function quickScan() {
  if (paused || stopping) return;
  const domains = collectDomains();
  const sig = [...domains.keys()].sort().map((h) => {
    const d = domains.get(h);
    return h + ':' + (d.active ? 1 : 0) + ':' + (d.enabled ? 1 : 0) + ':' + (d.custom ? 1 : 0);
  }).join('|');
  if (sig !== lastDomainSig) {
    if (tickPromise) return;
    lastDomainSig = sig;
    log(`发现受监控地址: ${sig || '(空)'}`);
    tick(false);
  }
}

// ---------------- 控制面板 HTTP ----------------
function readJsonBody(req) {
  return new Promise((resolve) => {
    let b = '';
    req.on('data', (c) => { b += c; if (b.length > 65536) req.destroy(); });
    req.on('end', () => { try { resolve(JSON.parse(b || '{}')); } catch (_) { resolve({}); } });
  });
}
function sendJson(res, code, obj) {
  res.writeHead(code, { 'content-type': 'application/json; charset=utf-8', 'cache-control': 'no-store' });
  res.end(JSON.stringify(obj));
}
async function freshTick() {
  while (switching) await sleep(100);
  if (tickPromise) { try { await tickPromise; } catch (_) {} }
  await tick();
}

// ---------------- 网络切换自动适应（换 Wi-Fi / 断网重连 / 开关节點都无需手动操作） ----------------
function netSignature() {
  // 本机所有非回环 IPv4/IPv6 网卡（名字 + 地址 + 掩码）；换网/断网时必然变化
  const ifs = os.networkInterfaces();
  const parts = [];
  for (const name of Object.keys(ifs).sort()) {
    for (const a of ifs[name] || []) {
      if (a && (a.family === 'IPv4' || a.family === 'IPv6') && !a.internal) parts.push(`${name}:${a.address}/${a.netmask}`);
    }
  }
  return parts.join('|');
}
let netSig = netSignature();
let netBusy = false;
let readingNetwork = false;
let lastNetCheck = 0, lastDnsCheck = 0;
async function onNetworkChange(snapshot) {
  if (netBusy) return;
  netBusy = true;
  switching = true;
  generation++;
  try {
    log('网络环境变化，废弃旧探测结果并重新检测');
    const sig = netSignature();
    const [, current] = await Promise.all([tickPromise, snapshot ? Promise.resolve(snapshot) : readNetwork()]);
    netSig = sig;
    networkId = current?.id ?? null;
    networkKey = fingerprint(networkId);
    systemProxy = current?.proxy || {};
    diagnostics.clear();
    refreshDnsServers(current?.servers ?? []);
    decisions.clear(); baselines.clear(); plans.clear(); poolInfo.clear();
    pool.clear();
    health.clear();
    pinned.clear();
    manualPins.clear();
    dnsCursor = dohCursor = 0;

    // 只复用候选地址，所有结果在新网络重新验证。
    switching = false;
    await tick();
    log('换网重测完成，当前固定 ' + (lastHostsBlock.join(' | ') || '(无)'));
  } catch (e) { log('换网重测失败 ' + e.message); }
  finally { switching = false; netBusy = false; }
}

async function pollNetwork() {
  if (paused || stopping) return;
  if (netBusy) return;
  const now = Date.now();
  const auto = CFG.autoNetworkSwitch !== false;
  if (auto && now - lastNetCheck >= Math.max(800, CFG.netWatchMs || 2000)) {
    lastNetCheck = now;
    if (netSignature() !== netSig) return onNetworkChange();
  }
  if (readingNetwork || now - lastDnsCheck < 10000) return;
  readingNetwork = true;
  lastDnsCheck = now;
  const start = generation;
  try {
    const snapshot = await readNetwork();
    if (!snapshot || start !== generation || netBusy) return;
    systemProxy = snapshot.proxy;
    if (auto && networkId !== snapshot.id) return await onNetworkChange(snapshot);
    if (!auto && networkId !== snapshot.id) diagnostics.clear();
    networkId = snapshot.id;
    networkKey = fingerprint(networkId);
    if (refreshDnsServers(snapshot.servers)) await freshTick();
  } finally { readingNetwork = false; }
}

function clampNum(v, lo, hi, def) {
  const n = Number(v);
  if (!isFinite(n)) return def;
  return Math.min(hi, Math.max(lo, Math.round(n)));
}
function readRawConfig() {
  try {
    const j = JSON.parse(fs.readFileSync(CONFIG_FILE, 'utf8').replace(/^\uFEFF/, ''));
    return (j && typeof j === 'object' && !Array.isArray(j)) ? j : {};
  } catch (_) { return {}; }
}
function updateSettings(patch) {
  patch = patch || {};
  const raw = readRawConfig();
  const out = {};
  if ('intervalMs' in patch) { CFG.intervalMs = out.intervalMs = clampNum(patch.intervalMs, 5000, 120000, CFG.intervalMs); raw.intervalMs = CFG.intervalMs; }
  if ('fastRetryMs' in patch) { CFG.fastRetryMs = out.fastRetryMs = clampNum(patch.fastRetryMs, 2000, 15000, CFG.fastRetryMs); raw.fastRetryMs = CFG.fastRetryMs; }
  if ('netWatchMs' in patch) { CFG.netWatchMs = out.netWatchMs = clampNum(patch.netWatchMs, 800, 10000, CFG.netWatchMs); raw.netWatchMs = CFG.netWatchMs; }
  if ('dnsQueriesPerTick' in patch) { CFG.dnsQueriesPerTick = out.dnsQueriesPerTick = clampNum(patch.dnsQueriesPerTick, 1, 24, CFG.dnsQueriesPerTick); raw.dnsQueriesPerTick = CFG.dnsQueriesPerTick; }
  for (const name of ['apiDiagnostics','proxyDiagnostics']) {
    if (typeof patch[name] === 'boolean' && CFG[name] !== patch[name]) {
      CFG[name] = raw[name] = out[name] = patch[name];
      diagnostics.clear();
      for (const row of Object.values(state.domains)) row.routeSummary = '';
    }
  }
  let reroute = 'intervalMs' in out || 'fastRetryMs' in out;
  if ('poolLimit' in patch) {
    CFG.poolLimit=raw.poolLimit=out.poolLimit=clampNum(patch.poolLimit,4,128,32);
    reroute=true;
  }
  for (const key of ['adaptiveChecks','smartMode','ipv6','autoDiscover']) {
    if (typeof patch[key] === 'boolean' && CFG[key] !== patch[key]) {
      CFG[key] = raw[key] = out[key] = patch[key];
      reroute = true;
    }
  }
  if (reroute) {
    decisions.clear();
    plans.clear();
    baselines.clear();
    providersCache = null;
    fileCache.clear();
    generation++;
    freshTick().catch(e => log(e.message));
  }
  if ('autoNetworkSwitch' in patch) { CFG.autoNetworkSwitch = out.autoNetworkSwitch = !!patch.autoNetworkSwitch; raw.autoNetworkSwitch = CFG.autoNetworkSwitch; }
  try { fs.writeFileSync(CONFIG_FILE, JSON.stringify(raw, null, 2), 'utf8'); } catch (e) { log(`写 config.json 失败: ${e.message}`); }
  if (Object.keys(out).length) log(`设置已更新: ${JSON.stringify(out)}`);
  return out;
}
function settingsPayload() {
  return {
    ok: true, version: VERSION, dir: DIR, logFile: LOG_FILE, configFile: CONFIG_FILE, elevated: isElevated(),
    settings: {
      adaptiveChecks: CFG.adaptiveChecks, poolLimit: CFG.poolLimit,
      intervalMs: CFG.intervalMs, fastRetryMs: CFG.fastRetryMs, netWatchMs: CFG.netWatchMs,
      smartMode: CFG.smartMode, ipv6: CFG.ipv6,
      autoDiscover: CFG.autoDiscover !== false,
      apiDiagnostics: CFG.apiDiagnostics !== false, proxyDiagnostics: CFG.proxyDiagnostics !== false,
      autoNetworkSwitch: CFG.autoNetworkSwitch !== false, dnsQueriesPerTick: CFG.dnsQueriesPerTick,
    },
    autostart: autostartStatus(),
  };
}

const TASK_NAME = 'CCSwitchIpGuard';
const RUN_KEY = 'HKCU\\Software\\Microsoft\\Windows\\CurrentVersion\\Run';
const RUN_VAL = 'CCSwitchIpGuard';
function ensureRunHiddenVbs() {
  const vbs = path.join(DIR, 'run-hidden.vbs');
  const exe = path.join(DIR, 'CCSwitchIpGuard.exe');
  const line = 'Set sh = CreateObject("WScript.Shell")\r\nsh.Run """' + exe + '"" --silent", 0, False\r\n';
  try { fs.writeFileSync(vbs, line, 'ascii'); } catch (e) { log(`写 run-hidden.vbs 失败: ${e.message}`); }
  return vbs;
}
function autostartStatus() {
  const sp = require('child_process').spawnSync;
  let task = false, run = false;
  try { task = sp('schtasks', ['/Query', '/TN', TASK_NAME], { windowsHide: true, timeout: 8000 }).status === 0; } catch (_) {}
  try { run = sp('reg', ['query', RUN_KEY, '/v', RUN_VAL], { windowsHide: true, timeout: 8000 }).status === 0; } catch (_) {}
  return { task, run, mode: task ? 'task' : (run ? 'run' : 'off'), enabled: task || run };
}
function setAutostart(enabled, mode) {
  const sp = require('child_process').spawnSync;
  const wscript = path.join(process.env.SystemRoot || 'C:\\Windows', 'System32', 'wscript.exe');
  const vbs = ensureRunHiddenVbs();
  const tr = `"${wscript}" //nologo "${vbs}"`;
  const wantTask = enabled && mode !== 'run';
  const wantRun = enabled && mode === 'run';
  if (wantTask && !isElevated()) throw new Error('注册计划任务需要管理员权限');
  // 只保留选中的那一种自启方式
  if (!wantTask) sp('schtasks', ['/Delete', '/TN', TASK_NAME, '/F'], { windowsHide: true, timeout: 15000 });
  if (!wantRun) sp('reg', ['delete', RUN_KEY, '/v', RUN_VAL, '/f'], { windowsHide: true, timeout: 15000 });
  if (wantRun) {
    const r = sp('reg', ['add', RUN_KEY, '/v', RUN_VAL, '/t', 'REG_SZ', '/d', tr, '/f'], { windowsHide: true, timeout: 15000, encoding: 'utf8' });
    if (r.status !== 0) throw new Error('写入注册表 Run 失败: ' + String(r.stderr || r.stdout || '').trim());
  }
  if (wantTask) {
    const r = sp('schtasks', ['/Create', '/TN', TASK_NAME, '/TR', tr, '/SC', 'ONLOGON', '/RL', 'HIGHEST', '/F'], { windowsHide: true, timeout: 15000, encoding: 'utf8' });
    if (r.status !== 0) throw new Error('注册计划任务失败: ' + String(r.stderr || r.stdout || '').trim());
  }
  const st = autostartStatus();
  log(`开机自启已更新: enabled=${!!enabled} mode=${mode || 'task'} => ${JSON.stringify(st)}`);
  return st;
}

// Preserve bytes, line endings and mappings outside our own marked blocks.
function stripGuardBlocks(text) {
  if (text.startsWith('\xef\xbb\xbf')) return text.slice(0,3) + stripGuardBlocks(text.slice(3));
  let inside = false, result = '';
  for (const line of text.match(/[^\n]*\n|[^\n]+$/g) || []) {
    if (line.trim() === CFG.blockStart) {
      if (inside) throw Error('hosts 标记重复，已取消清理');
      inside = true;
    } else if (line.trim() === CFG.blockEnd) {
      if (!inside) throw Error('hosts 标记不完整，已取消清理');
      inside = false;
    } else if (!inside) result += line;
  }
  if (inside) throw Error('hosts 标记不完整，已取消清理');
  return result;
}
function cleanupGuardBlock() {
  const raw = fs.readFileSync(CFG.hostsPath,'latin1');
  const clean = stripGuardBlocks(raw);
  if (clean === raw) return;
  fs.writeFileSync(CFG.hostsPath,clean,'latin1');
  try { execFileSync('ipconfig',['/flushdns'],{windowsHide:true,timeout:8000}); } catch (_) {}
}
function controlGuard(action, res) {
  if (action === 'shutdown') {
    try { cleanupGuardBlock(); }
    catch (e) { return sendJson(res,500,{ok:false,error:'清理 hosts 失败，守护仍在运行。'+e.message}); }
    stopping = true;
    generation++;
    log('完全退出，已清理托管区块');
    server.close();
    res.setHeader('Connection','close');
    res.once('finish',()=>setTimeout(()=>process.exit(0),100));
    setTimeout(()=>process.exit(0),1500).unref();
  } else {
    paused = action === 'pause';
    generation++;
    log(paused ? '暂停守护，保留当前映射' : '恢复守护');
    if (!paused) freshTick().catch(e=>log(e.message));
  }
  sendJson(res,200,{ok:true,paused});
}

const server = http.createServer((req, res) => {
  const url = (req.url || '').split('?')[0];
  const local = '127.0.0.1:' + CFG.dashboardPort;
  if (req.headers.host !== local || (req.headers.origin && req.headers.origin !== 'http://' + local))
    return sendJson(res,403,{ok:false,error:'仅允许本机面板访问'});
  if (stopping) return sendJson(res,409,{ok:false,error:'正在退出'});
  if (['/api/pause','/api/resume','/api/shutdown'].includes(url)) {
    if (req.method !== 'POST' || req.headers.origin || req.headers['x-guard-desktop'] !== '1' ||
        req.headers.host !== '127.0.0.1:'+CFG.dashboardPort)
      return sendJson(res,403,{ok:false,error:'请使用本机托盘菜单'});
    return controlGuard(url.slice(5),res);
  }
  if (paused && (req.method==='POST' || url==='/api/check'))
    return sendJson(res,409,{ok:false,error:'请先在托盘菜单恢复守护'});
  if (url === '/api/state') {
    sendJson(res, 200, {...state,paused});
    return;
  }
  // 读取设置 / 自启状态
  if (url === '/api/settings' && req.method === 'GET') {
    try { sendJson(res, 200, settingsPayload()); }
    catch (e) { sendJson(res, 500, { ok: false, error: String(e && e.message || e) }); }
    return;
  }
  // 保存设置（检测周期、重试周期、网络自适应等，实时生效并写回 config.json）
  if (url === '/api/settings' && req.method === 'POST') {
    readJsonBody(req).then((body) => {
      updateSettings(body);
      sendJson(res, 200, settingsPayload());
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 开机自启开关 / 方式切换（task=计划任务最高权限；run=当前用户注册表 Run）
  if (url === '/api/autostart' && req.method === 'POST') {
    readJsonBody(req).then((body) => {
      try {
        const st = setAutostart(!!body.enabled, body.mode === 'run' ? 'run' : 'task');
        sendJson(res, 200, { ok: true, autostart: st });
      } catch (e) { sendJson(res, 500, { ok: false, error: String(e && e.message || e) }); }
    });
    return;
  }
  if (url === '/api/check') {
    freshTick().then(() => sendJson(res, 200, { ok: true })).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 手动把某个候选 IP 设为固定 IP
  if (url === '/api/pin' && req.method === 'POST') {
    readJsonBody(req).then(async (body) => {
      const host = String(body.host || '').toLowerCase();
      const ip = String(body.ip || '').trim();
      const dom = currentDomains.get(host);
      if (!dom || dom.enabled === false) return sendJson(res, 400, { ok: false, error: '未知域名或该域名已取消勾选' });
      const set = pool.get(host);
      if (!set || !set.has(ip)) return sendJson(res, 400, { ok: false, error: '该 IP 不在候选池中' });
      const h = getHealth(host).get(ip);
      if (!h || !h.ok) return sendJson(res, 400, { ok: false, error: '该 IP 当前探测无效，不能选用' });
      manualPins.set(host, ip);
      log(`${host}: 用户手动指定固定 IP -> ${ip}`);
      await freshTick();
      if (state.domains[host]?.pinnedIp !== ip) return sendJson(res, 409, { ok: false, error: '固定失败，请刷新检测结果并检查 hosts 写入权限' });
      sendJson(res, 200, { ok: true, pinnedIp: ip });
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 取消手动指定，恢复自动选路
  if (url === '/api/auto' && req.method === 'POST') {
    readJsonBody(req).then(async (body) => {
      const host = String(body.host || '').toLowerCase();
      if (!currentDomains.has(host)) return sendJson(res, 400, { ok: false, error: '未知域名' });
      if (manualPins.delete(host)) log(`${host}: 用户恢复自动选路`);
      await freshTick();
      sendJson(res, 200, { ok: true });
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 勾选 / 取消勾选某个域名（多选列表）
  if (url === '/api/domain/enable' && req.method === 'POST') {
    readJsonBody(req).then(async (body) => {
      const host = String(body.host || '').toLowerCase();
      const on = !!body.enabled;
      const cur = collectDomains();
      if (!cur.has(host)) return sendJson(res, 400, { ok: false, error: '未知域名' });
      const set = new Set(DOMAIN_PREFS.disabled);
      if (on) set.delete(host); else set.add(host);
      DOMAIN_PREFS.disabled = [...set];
      saveDomainPrefs();
      log(`${host}: ${on ? '勾选启用监控' : '取消勾选（不监控）'}`);
      await freshTick();
      sendJson(res, 200, { ok: true, enabled: on });
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 手动添加要监控的域名
  if (url === '/api/domains/add' && req.method === 'POST') {
    readJsonBody(req).then(async (body) => {
      let host = String(body.host || '').trim().toLowerCase();
      host = host.replace(/^[a-z][a-z0-9+.-]*:\/\//, '').split(/[\/?#:\s]/)[0].replace(/\.+$/, '');
      if (!HOST_RE.test(host)) return sendJson(res, 400, { ok: false, error: '域名格式不对，示例：api.example.com' });
      if (!isManagedHost(host)) return sendJson(res, 400, { ok: false, error: '请检查域名格式及 config.json 中的 skipDomains 排除列表' });
      if (!DOMAIN_PREFS.custom.includes(host)) DOMAIN_PREFS.custom.push(host);
      DOMAIN_PREFS.disabled = DOMAIN_PREFS.disabled.filter((h) => h !== host);
      saveDomainPrefs();
      log(`${host}: 已添加到监控列表`);
      await freshTick();
      sendJson(res, 200, { ok: true, host });
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  // 从监控列表移除手动添加的域名
  if (url === '/api/domains/remove' && req.method === 'POST') {
    readJsonBody(req).then(async (body) => {
      const host = String(body.host || '').toLowerCase();
      if (!DOMAIN_PREFS.custom.includes(host)) return sendJson(res, 400, { ok: false, error: '只能移除手动添加的域名，其他来源可取消勾选' });
      DOMAIN_PREFS.custom = DOMAIN_PREFS.custom.filter((h) => h !== host);
      DOMAIN_PREFS.disabled = DOMAIN_PREFS.disabled.filter((h) => h !== host);
      saveDomainPrefs();
      log(`${host}: 已从监控列表移除`);
      await freshTick();
      sendJson(res, 200, { ok: true });
    }).catch((e) => sendJson(res, 500, { ok: false, error: String(e && e.message || e) }));
    return;
  }
  if (url === '/' || url === '/index.html') {
    try {
      const html = fs.readFileSync(DASHBOARD_HTML, 'utf8');
      res.writeHead(200, { 'content-type': 'text/html; charset=utf-8' });
      res.end(html);
    } catch (e) {
      res.writeHead(500, { 'content-type': 'text/plain; charset=utf-8' });
      res.end('dashboard.html 缺失');
    }
    return;
  }
  res.writeHead(404); res.end('not found');
});
server.on('error', (e) => {
  if (e.code === 'EADDRINUSE') {
    // 已有实例在跑：交互双击时顺手打开界面
    if (!ARGS.has('--silent')) { openDashboard(); setTimeout(() => process.exit(0), 300); return; }
    log(`面板端口 ${CFG.dashboardPort} 已被占用，可能已有实例在运行，退出`);
    process.exit(0);
  }
  log(`HTTP 服务错误: ${e.message}`);
});

// ---------------- 启动 ----------------
async function isAlreadyRunning() {
  return new Promise((resolve) => {
    const sock = net.connect({ host: '127.0.0.1', port: CFG.dashboardPort });
    const done = (v) => { try { sock.destroy(); } catch (_) {} resolve(v); };
    sock.once('connect', () => done(true));
    sock.once('error', () => done(false));
    sock.setTimeout(800, () => done(false));
  });
}

(async () => {
  // 已经有实例在跑：交互双击时直接打开界面，然后退出
  if (await isAlreadyRunning()) {
    if (!ARGS.has('--silent')) {
      openDashboard();
      await sleep(300);
    }
    process.exit(0);
  }

  // 非管理员（例如直接双击 exe）→ 弹 UAC 提权后重新启动自己
  if (!isElevated() && (IS_SEA || process.argv.includes('--elevate'))) {
    log('当前不是管理员权限，请求提权重启…');
    if (relaunchElevated()) process.exit(0);
  }

  const initial = await readNetwork();
  if (initial) {
    networkId = initial.id;
    networkKey = fingerprint(networkId);
    systemProxy = initial.proxy;
    refreshDnsServers(initial.servers);
  }
  // 恢复上次的候选池 / 固定 IP / 手动选择 / 历史（加快首次探测，重启后不丢状态）
  try {
    const prev = JSON.parse(fs.readFileSync(STATE_FILE, 'utf8'));
    restoreCache(prev.networkCache,Date.now());
    if (networkKey && prev.networkKey===networkKey) {
      for (const [h,d] of Object.entries(prev.domains || {})) {
        if (!d || !validIP(d.pinnedIp) || !networkCache.get(networkKey)?.has(h)) continue;
        pinned.set(h,{ip:d.pinnedIp,since:d.pinnedSince || nowIso(),ms:d.pinnedMs,manual:!!d.manual});
        seedNetwork(h,Date.now());
        pool.get(h)?.add(d.pinnedIp);
        if (prev.manualPins?.[h]===d.pinnedIp) manualPins.set(h,d.pinnedIp);
      }
    }
    for (const e of prev.history || []) history.push(e);
    while (history.length > 60) history.shift();
  } catch (_) {}

  server.listen(CFG.dashboardPort, '127.0.0.1', () => {
    log(`listening dashboard http://127.0.0.1:${CFG.dashboardPort}  elevated=${isElevated()}  dns=${DNS_SERVERS.join(',')}`);
    // 交互模式（直接双击 exe，不带 --silent）启动后自动打开面板
    if (!ARGS.has('--silent')) openDashboard();
  });


  lastDnsCheck = Date.now();
  setInterval(() => pollNetwork().catch(e => log('网络检查失败 ' + e.message)), 500);
  // 首次全量
  quickScan();
  await tick();
  // 动态周期调度：设置页修改「检测周期」后实时生效，无需重启
  let lastQuick = Date.now();
  setInterval(() => {
    const now = Date.now();
    if (now - lastQuick >= Math.max(500, CFG.quickScanMs || 2000)) { lastQuick = now; quickScan(); }
    if (!tickPromise && [...plans.values()].some(plan=>dueNow(plan,now))) tick(false);
  }, 400);
})();