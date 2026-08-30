'use strict';

const COMMANDS = ['help', 'h', 'accounts', 'acc', 'offers', 'of', 'orders', 'ord',
  'trades', 'tr', 'closed', 'cl', 'summary', 'sum', 'getinfo', 'gi', 'buy', 'sell',
  'close', 'modify', 'mod', 'delete', 'del', 'edit', 'breakeven', 'be', 'trail',
  'sub', 'unsub', 'status', 'exit', 'quit', 'q'];
const SUB_COMMANDS = { of: ['all', 'add', 'remove', 'rm', 'clean'], close: ['all'] };

const state = {
  profiles: [],
  sessions: new Map(),
  activeId: null,
  conn: null,
};

window.addEventListener('error', e => toast('JS 错误: ' + e.message, 6000));
window.addEventListener('unhandledrejection', e => toast('请求异常: ' + (e.reason?.message || e.reason), 6000));

let term = null;
let fitAddon = null;

const $ = (sel) => document.querySelector(sel);

async function api(path, opt = {}) {
  const res = await fetch(path, {
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json' },
    ...opt,
  });
  const data = await res.json().catch(() => ({}));
  if (!res.ok) {
    if (res.status === 401 && state.activeId !== null) showLogin();
    const err = new Error(data.error || ('HTTP ' + res.status));
    err.status = res.status;
    throw err;
  }
  return data;
}

function toast(msg, ms = 2600) {
  const el = $('#toast');
  el.textContent = msg;
  el.classList.remove('hidden');
  clearTimeout(el._t);
  el._t = setTimeout(() => el.classList.add('hidden'), ms);
}

function setStatus(s) { $('#conn-status').dataset.state = s; }

/* ---------------- screens ---------------- */

function showLogin() {
  $('#screen-main').classList.add('hidden');
  $('#screen-login').classList.remove('hidden');
  setTimeout(() => $('#login-password').focus(), 50);
}

function showMain() {
  $('#screen-login').classList.add('hidden');
  $('#screen-main').classList.remove('hidden');
}

/* ---------------- discipline ---------------- */

class Discipline {
  constructor(term, send) {
    this.term = term;
    this.send = send;
    this.buf = '';
    this.cursor = 0;
    this.hist = [];
    this.histIdx = null;
    this.draft = '';
    this.passwordMode = false;
    this.pwPos = 0;
    this.lastPrompt = null;
  }

  mask(s) { return this.passwordMode ? '*'.repeat([...s].length) : s; }

  insert(str) {
    if (this.cursor === this.buf.length) {
      this.buf += str;
      this.cursor += str.length;
      this.term.write(this.mask(str));
    } else {
      this.buf = this.buf.slice(0, this.cursor) + str + this.buf.slice(this.cursor);
      this.cursor += str.length;
      const rest = this.buf.slice(this.cursor);
      this.term.write(this.mask(rest) + '\x1b[K' + '\x1b[' + [...rest].length + 'D');
    }
  }

  erase(n) {
    if (this.cursor >= n) {
      this.buf = this.buf.slice(0, this.cursor - n) + this.buf.slice(this.cursor);
      this.cursor -= n;
      const rest = this.buf.slice(this.cursor);
      this.term.write('\x1b[' + n + 'D' + this.mask(rest) + ' \x1b[' + ([...rest].length + 1) + 'D');
    }
  }

  backspace() {
    if (this.cursor > 0) {
      if (this.cursor === this.buf.length) {
        this.buf = this.buf.slice(0, -1);
        this.cursor--;
        this.term.write('\b \b');
      } else {
        this.erase(1);
      }
    }
  }

  del() {
    if (this.cursor < this.buf.length) {
      this.buf = this.buf.slice(0, this.cursor) + this.buf.slice(this.cursor + 1);
      const rest = this.buf.slice(this.cursor);
      this.term.write(this.mask(rest) + ' \x1b[' + ([...rest].length + 1) + 'D');
    }
  }

  left(n = 1) { if (this.cursor >= n) { this.cursor -= n; this.term.write('\x1b[' + n + 'D'); } }
  right(n = 1) { if (this.cursor <= this.buf.length - n) { this.cursor += n; this.term.write('\x1b[' + n + 'C'); } }
  home() { while (this.cursor > 0) this.left(Math.min(this.cursor, 20)); }
  end() { const n = this.buf.length - this.cursor; if (n > 0) this.right(n); }

  killToEnd() {
    if (this.cursor < this.buf.length) {
      this.buf = this.buf.slice(0, this.cursor);
      this.term.write('\x1b[K');
    }
  }

  killToStart() {
    if (this.cursor > 0) {
      this.buf = this.buf.slice(this.cursor);
      this.home();
      this.term.write(this.mask(this.buf) + '\x1b[K');
    }
  }

  delWord() {
    let i = this.cursor;
    while (i > 0 && this.buf[i - 1] === ' ') i--;
    while (i > 0 && this.buf[i - 1] !== ' ') i--;
    const n = this.cursor - i;
    if (n > 0) this.erase(n);
  }

  redrawLine(newBuf, newCursor) {
    this.term.write('\r\x1b[K');
    if (this.lastPrompt) this.term.write(this.lastPrompt);
    this.term.write(this.mask(newBuf));
    this.buf = newBuf;
    this.cursor = newCursor;
    const back = [...newBuf].length - newCursor;
    if (back > 0) this.term.write('\x1b[' + back + 'D');
  }

  histUp() {
    if (!this.lastPrompt || this.hist.length === 0) return;
    if (this.histIdx === null) { this.draft = this.buf; this.histIdx = this.hist.length; }
    if (this.histIdx > 0) {
      this.histIdx--;
      this.redrawLine(this.hist[this.histIdx], this.hist[this.histIdx].length);
    }
  }

  histDown() {
    if (this.histIdx === null) return;
    if (this.histIdx < this.hist.length - 1) {
      this.histIdx++;
      this.redrawLine(this.hist[this.histIdx], this.hist[this.histIdx].length);
    } else {
      this.histIdx = null;
      this.redrawLine(this.draft, this.draft.length);
    }
  }

  ctrlC() {
    this.term.write('^C\r\n');
    this.buf = '';
    this.cursor = 0;
    this.histIdx = null;
    this.passwordMode = false;
    if (this.lastPrompt) this.term.write(this.lastPrompt);
  }

  complete() {
    if (!this.lastPrompt) return;
    const uptoCursor = this.buf.slice(0, this.cursor);
    const parts = uptoCursor.split(' ');
    const last = parts[parts.length - 1];
    let pool = null;
    if (parts.length <= 1) pool = COMMANDS;
    else if (SUB_COMMANDS[parts[0]]) pool = SUB_COMMANDS[parts[0]].filter(c => c !== last);
    if (!pool) return;
    const matches = pool.filter(c => c.startsWith(last));
    if (matches.length === 0) return;
    if (matches.length === 1) {
      const completion = matches[0].slice(last.length) + ' ';
      this.insert(completion);
      return;
    }
    let prefix = matches[0];
    for (const m of matches) { while (!m.startsWith(prefix)) prefix = prefix.slice(0, -1); }
    if (prefix.length > last.length) { this.insert(prefix.slice(last.length)); return; }
    this.term.write('\r\n' + matches.join('   ') + '\r\n');
    if (this.lastPrompt) this.term.write(this.lastPrompt);
    this.term.write(this.mask(this.buf));
    const back = [...this.buf].length - this.cursor;
    if (back > 0) this.term.write('\x1b[' + back + 'D');
  }

  submit(presetLine) {
    const isPreset = presetLine !== undefined;
    const line = isPreset ? presetLine : this.buf;
    if (line && line !== this.hist[this.hist.length - 1]) {
      this.hist.push(line);
      if (this.hist.length > 100) this.hist.shift();
    }
    if (isPreset) {
      this.term.write('\r\x1b[K');
      if (this.lastPrompt) this.term.write(this.lastPrompt);
      this.term.write(this.mask(line));
    }
    this.send(line + '\n');
    this.term.write('\r\n');
    this.buf = '';
    this.cursor = 0;
    this.histIdx = null;
    this.draft = '';
    this.passwordMode = false;
  }

  feed(data) {
    switch (data) {
      case '\r': return this.submit();
      case '\x7f': return this.backspace();
      case '\x03': return this.ctrlC();
      case '\t': return this.complete();
      case '\x01': return this.home();
      case '\x05': return this.end();
      case '\x0b': return this.killToEnd();
      case '\x15': return this.killToStart();
      case '\x17': return this.delWord();
      case '\x1b[A': return this.histUp();
      case '\x1b[B': return this.histDown();
      case '\x1b[C': return this.right();
      case '\x1b[D': return this.left();
      case '\x1b[H': return this.home();
      case '\x1b[F': return this.end();
      case '\x1b[3~': return this.del();
    }
    if ([...data].every(ch => ch >= ' ' || ch.codePointAt(0) >= 160)) this.insert(data);
  }
}

/* ---------------- terminal ---------------- */

function ensureTerm() {
  if (term) return;
  const mobile = window.innerWidth < 600;
  term = new Terminal({
    cursorBlink: true,
    fontFamily: '"JetBrains Mono", Consolas, Menlo, monospace',
    fontSize: mobile ? 12 : 14,
    scrollback: 8000,
    convertEol: true,
    theme: {
      background: '#0d1117',
      foreground: '#e6edf3',
      cursor: '#2ea043',
      selectionBackground: '#264f78',
      black: '#484f58', red: '#ff7b72', green: '#3fb950', yellow: '#d29922',
      blue: '#58a6ff', magenta: '#bc8cff', cyan: '#39c5cf', white: '#b1bac4',
    },
  });
  fitAddon = new FitAddon.FitAddon();
  term.loadAddon(fitAddon);
  term.open($('#terminal-host'));
  requestAnimationFrame(fit);
  term.onData(d => { if (state.conn?.disc) state.conn.disc.feed(d); });
  $('#terminal-host').addEventListener('click', () => term.focus());
  window.addEventListener('resize', () => requestAnimationFrame(fit));
}

function fit() { try { fitAddon?.fit(); } catch { } }

function setFontSize(delta) {
  if (!term) return;
  const v = Math.min(22, Math.max(10, term.options.fontSize + delta));
  term.options.fontSize = v;
  fit();
}

/* ---------------- connections ---------------- */

function profileLabel(profileId, fallback) {
  const p = state.profiles.find(x => x.id === profileId);
  return p ? p.name : fallback;
}

function renderChips() {
  const host = $('#session-chips');
  host.innerHTML = '';
  for (const [id, s] of state.sessions) {
    const chip = document.createElement('div');
    chip.className = 'chip' + (id === state.activeId ? ' active' : '') + (s.dead ? ' dead' : '');
    const name = s.profileId >= 0 ? profileLabel(s.profileId, s.label) : s.label;
    chip.append(Object.assign(document.createElement('span'), { textContent: name }));
    const x = Object.assign(document.createElement('span'), { className: 'x', textContent: '\u00d7' });
    x.onclick = async (e) => {
      e.stopPropagation();
      try { await api('/api/sessions/' + id, { method: 'DELETE' }); } catch { }
      if (state.conn?.sessionId === id) teardownConn();
      state.sessions.delete(id);
      if (state.activeId === id) { state.activeId = null; setStatus('off'); }
      renderChips();
    };
    chip.appendChild(x);
    chip.onclick = () => { if (!s.dead && id !== state.activeId) connectSession(id); };
    host.appendChild(chip);
  }
}

function teardownConn() {
  if (!state.conn) return;
  state.conn.manualClose = true;
  try { state.conn.ws.close(); } catch { }
  state.conn = null;
}

function markDead(id) {
  const s = state.sessions.get(id);
  if (s) s.dead = true;
  renderChips();
}

async function connectSession(id) {
  teardownConn();
  state.activeId = id;
  ensureTerm();
  term.reset();
  renderChips();

  const decoder = new TextDecoder('utf-8');
  const proto = location.protocol === 'https:' ? 'wss' : 'ws';
  const ws = new WebSocket(`${proto}://${location.host}/ws/term/${id}`);
  const conn = {
    sessionId: id,
    ws,
    decoder,
    tail: '',
    manualClose: false,
    attempts: 0,
    disc: new Discipline(term, (line) => { if (ws.readyState === WebSocket.OPEN) ws.send(line); }),
  };
  state.conn = conn;
  setStatus('wait');

  ws.binaryType = 'arraybuffer';

  ws.onopen = () => {
    if (state.conn !== conn) return;
    conn.attempts = 0;
    setStatus('on');
    fit();
    term.focus();
  };

  ws.onmessage = (ev) => {
    if (state.conn !== conn) return;
    const text = typeof ev.data === 'string'
      ? ev.data
      : conn.decoder.decode(new Uint8Array(ev.data), { stream: true });
    onServerText(conn, text);
  };

  ws.onclose = (ev) => {
    if (state.conn !== conn) return;
    if (conn.manualClose) return;
    if (ev.code === 4000) {
      markDead(id);
      setStatus('off');
      toast('会话进程已退出');
      return;
    }
    scheduleReconnect(conn, id);
  };

  ws.onerror = () => { };
}

async function scheduleReconnect(conn, id) {
  setStatus('wait');
  conn.attempts++;
  const delay = Math.min(8000, 1000 * 2 ** Math.min(conn.attempts, 3));
  await new Promise(r => setTimeout(r, delay));
  if (state.conn !== conn) return;
  try {
    const list = await api('/api/sessions');
    const sess = Array.isArray(list) ? list.find(x => x.id === id) : null;
    if (!sess || sess.hasExited) {
      markDead(id);
      setStatus('off');
      toast('会话已结束');
      return;
    }
    connectSession(id);
  } catch {
    scheduleReconnect(conn, id);
  }
}

function onServerText(conn, text) {
  const d = conn.disc;
  term.write(text);

  conn.tail = (conn.tail + text).slice(-300);

  const pwMatch = conn.tail.match(/pass(?:word)?\s*[:：][^\n]*$/i);
  if (pwMatch) {
    d.passwordMode = true;
    d.pwPos = conn.tail.length - pwMatch[0].length;
  } else if (d.passwordMode) {
    const nl = conn.tail.lastIndexOf('\n');
    if (nl > d.pwPos) d.passwordMode = false;
  }

  const seg = conn.tail.split(/\r?\n/).pop();
  if (seg.length > 0 && (/fxcmcli>\s*$/.test(seg) || /[:：]\s*$/.test(seg))) {
    d.lastPrompt = seg;
  }
}

async function startSession(payload, hint) {
  const r = await api('/api/sessions', { method: 'POST', body: JSON.stringify(payload) });
  state.sessions.set(r.id, { id: r.id, label: r.label, profileId: payload.profileId ?? -1, dead: false });
  renderChips();
  connectSession(r.id);
  if (hint) toast(hint);
}

/* ---------------- modal ---------------- */

async function openModal() {
  try { state.profiles = await api('/api/profiles'); } catch { return; }
  const body = $('#modal-body');
  body.innerHTML = '';
  if (state.profiles.length === 0) {
    body.innerHTML = '<div class="empty-hint">还没有 Profile。<br>点击下方「新建 Profile 向导」，在终端里按提示输入账号信息。</div>';
  }
  for (const p of state.profiles) {
    const item = document.createElement('div');
    item.className = 'profile-item';
    item.innerHTML =
      `<span class="badge ${p.type.toLowerCase() === 'real' ? 'real' : 'demo'}">${p.type}</span>` +
      `<div><div class="p-name">#${p.id} ${p.name}</div>` +
      `<div class="p-meta">${p.accNumMasked} · ${p.platform} · watchlist ${p.watchListCount}</div></div>` +
      `<span class="p-go">连接 ›</span>`;
    item.onclick = async () => {
      closeModal();
      await startSession({ profileId: p.id });
    };
    body.appendChild(item);
  }
  $('#modal').classList.remove('hidden');
}

function closeModal() { $('#modal').classList.add('hidden'); }

/* ---------------- auth ---------------- */

$('#form-login').addEventListener('submit', async (e) => {
  e.preventDefault();
  const btn = $('#btn-login');
  btn.disabled = true;
  $('#login-error').textContent = '';
  try {
    await api('/api/auth/login', {
      method: 'POST',
      body: JSON.stringify({ password: $('#login-password').value }),
    });
    $('#login-password').value = '';
    state.profiles = await api('/api/profiles');
    showMain();
  } catch (ex) {
    $('#login-error').textContent = ex.message;
  } finally {
    btn.disabled = false;
  }
});

$('#btn-logout').onclick = async () => {
  try { await api('/api/auth/logout', { method: 'POST' }); } catch { }
  teardownConn();
  showLogin();
};

$('#btn-password').onclick = async () => {
  const cur = prompt('当前访问密码:');
  if (cur === null) return;
  const next = prompt('新密码（至少 6 位）:');
  if (next === null) return;
  try {
    await api('/api/auth/password', { method: 'POST', body: JSON.stringify({ current: cur, newPassword: next }) });
    toast('密码已修改');
  } catch (ex) {
    toast('失败: ' + ex.message);
  }
};

/* ---------------- header / quickbar ---------------- */

$('#btn-new-session').onclick = openModal;
$('#modal-close').onclick = closeModal;
$('#modal').addEventListener('click', (e) => { if (e.target === $('#modal')) closeModal(); });

$('#modal-add-profile').onclick = async () => {
  const name = prompt('新 Profile 名称:');
  if (!name) return;
  closeModal();
  await startSession({ profileId: -1, mode: 'addprofile', setupName: name },
    '请在终端中按提示输入账号/密码等信息');
};

$('#modal-remove-profile').onclick = async () => {
  if (!confirm('将在终端中进入交互式删除流程，确认继续？')) return;
  closeModal();
  await startSession({ profileId: -1, mode: 'removeprofile' }, '请在终端中按提示操作');
};

for (const btn of document.querySelectorAll('#quickbar button[data-cmd]')) {
  btn.onclick = () => {
    if (btn.dataset.confirm && !confirm(btn.dataset.confirm)) return;
    if (!state.conn?.disc) { toast('未连接会话'); return; }
    state.conn.disc.submit(btn.dataset.cmd);
    term.focus();
  };
}

$('#btn-font-minus').onclick = () => setFontSize(-1);
$('#btn-font-plus').onclick = () => setFontSize(1);
$('#btn-clear').onclick = () => {
  if (!term) return;
  term.clear();
  const d = state.conn?.disc;
  if (d) {
    term.write('\r' + (d.lastPrompt ?? '') + d.mask(d.buf) + '\x1b[K');
  }
  term.focus();
};

/* ---------------- trade template buttons (A2) ---------------- */

const DEFAULT_TRADE_BTNS = [
  'buy {instrument} {amount}',
  'sell {instrument} {amount}',
  'buy limit {instrument} {amount} {rate}',
  'sell limit {instrument} {amount} {rate}',
  'close {tradeId或品种}',
  'modify {tradeId} stop={止损价}',
  'modify {tradeId} limit={止盈价}',
  'breakeven',
  'breakeven {tradeId}',
  'trail set {tradeId} {周期分钟} {method} {参数} [interval=2]',
  'sub {instrument}',
  'unsub {instrument}',
  'gi {tradeId}',
];
const USER_BTNS_KEY = 'fxcm_user_btns_v1';
const TPL_LAST_KEY = 'fxcm_tpl_last_v1';

function getUserBtns() {
  try {
    const raw = localStorage.getItem(USER_BTNS_KEY);
    if (raw) {
      const arr = JSON.parse(raw);
      if (Array.isArray(arr) && arr.length > 0) return arr;
    }
  } catch { }
  return [...DEFAULT_TRADE_BTNS];
}

function saveUserBtns(arr) {
  try { localStorage.setItem(USER_BTNS_KEY, JSON.stringify(arr)); } catch { }
  renderUserBtns();
}

function parseTpl(tpl) {
  const tokens = [];
  let i = 0, buf = '';
  while (i < tpl.length) {
    const ch = tpl[i];
    if (ch === '{' || ch === '[') {
      const closeCh = ch === '{' ? '}' : ']';
      const end = tpl.indexOf(closeCh, i);
      if (end > i) {
        if (buf) { tokens.push({ t: 'lit', v: buf }); buf = ''; }
        const inner = tpl.slice(i + 1, end);
        const eq = inner.indexOf('=');
        tokens.push({
          t: ch === '{' ? 'req' : 'opt',
          name: eq >= 0 ? inner.slice(0, eq) : inner,
          def: eq >= 0 ? inner.slice(eq + 1) : '',
        });
        i = end + 1;
        continue;
      }
    }
    buf += ch;
    i++;
  }
  if (buf) tokens.push({ t: 'lit', v: buf });
  return tokens;
}

function tplShortLabel(tpl) {
  const tokens = parseTpl(tpl);
  let label = '';
  for (const tk of tokens) {
    if (tk.t === 'lit') label += tk.v;
    else { label += '…'; break; }
  }
  return label.trim() || tpl;
}

function isNumericish(name) {
  return /amount|数量|rate|价|param|参数|周期|id|Id/i.test(name);
}

let activeTpl = null;
let activeTokens = [];

function runTemplate(tpl) {
  if (!state.conn?.disc) return toast('未连接会话');
  activeTpl = tpl;
  activeTokens = parseTpl(tpl);
  const phs = activeTokens.filter(t => t.t !== 'lit');
  if (phs.length === 0) {
    state.conn.disc.submit(tpl);
    term.focus();
    return;
  }

  let last = {};
  try { last = JSON.parse(localStorage.getItem(TPL_LAST_KEY))?.[tpl] || {}; } catch { }

  const fields = $('#tpl-fields');
  fields.innerHTML = '';
  for (const ph of phs) {
    const wrap = document.createElement('label');
    wrap.className = 'tpl-field';
    const span = document.createElement('span');
    span.textContent = ph.name + (ph.t === 'opt' ? '（可选）' : '');
    const input = document.createElement('input');
    input.type = 'text';
    input.dataset.phName = ph.name;
    input.inputMode = isNumericish(ph.name) ? 'decimal' : 'text';
    input.value = last[ph.name] ?? ph.def ?? '';
    input.placeholder = ph.t === 'opt' ? '留空则省略' : '';
    input.addEventListener('input', updateTplPreview);
    wrap.append(span, input);
    fields.appendChild(wrap);
  }

  $('#tpl-title').textContent = tplShortLabel(tpl);
  $('#tpl-modal').classList.remove('hidden');
  updateTplPreview();
  setTimeout(() => fields.querySelector('input')?.focus(), 80);
}

function collectTplValues() {
  const vals = {};
  let missing = null;
  for (const ph of activeTokens) {
    if (ph.t === 'lit') continue;
    const input = $('#tpl-fields').querySelector(`input[data-ph-name="${CSS.escape(ph.name)}"]`);
    const v = input ? input.value.trim() : '';
    if (v) vals[ph.name] = v;
    else if (ph.t === 'req' && !missing) missing = ph.name;
  }
  return { vals, missing };
}

function assembleTpl(vals) {
  return activeTokens.map(tk => {
    if (tk.t === 'lit') return tk.v;
    const v = vals[tk.name];
    return v != null && v !== '' ? v : '';
  }).join('').replace(/\s+/g, ' ').trim();
}

function updateTplPreview() {
  const { vals } = collectTplValues();
  $('#tpl-preview').textContent = '» ' + assembleTpl(vals);
}

function closeTplModal() {
  $('#tpl-modal').classList.add('hidden');
  activeTpl = null;
  activeTokens = [];
}

function sendTplCommand() {
  const { vals, missing } = collectTplValues();
  if (missing) return toast(`缺少必填参数：${missing}`);
  const cmd = assembleTpl(vals);
  try {
    const all = JSON.parse(localStorage.getItem(TPL_LAST_KEY)) || {};
    all[activeTpl] = vals;
    localStorage.setItem(TPL_LAST_KEY, JSON.stringify(all));
  } catch { }
  closeTplModal();
  state.conn.disc.submit(cmd);
  term.focus();
}

$('#tpl-send').onclick = sendTplCommand;
$('#tpl-cancel').onclick = closeTplModal;
$('#tpl-modal').addEventListener('click', e => { if (e.target === $('#tpl-modal')) closeTplModal(); });

/* ---------------- trade buttons management ---------------- */

let editOpen = false;

function renderEditList() {
  const list = $('#edit-list');
  list.innerHTML = '';
  const btns = getUserBtns();
  btns.forEach((tpl, idx) => {
    const row = document.createElement('div');
    row.className = 'edit-row';
    const up = Object.assign(document.createElement('button'), { textContent: '↑', className: 'mini', title: '上移' });
    up.onclick = () => { if (idx > 0) { const a = getUserBtns(); [a[idx - 1], a[idx]] = [a[idx], a[idx - 1]]; saveUserBtns(a); renderEditList(); } };
    const down = Object.assign(document.createElement('button'), { textContent: '↓', className: 'mini', title: '下移' });
    down.onclick = () => { const a = getUserBtns(); if (idx < a.length - 1) { [a[idx + 1], a[idx]] = [a[idx], a[idx + 1]]; saveUserBtns(a); renderEditList(); } };
    const del = Object.assign(document.createElement('button'), { textContent: '✕', className: 'mini danger', title: '删除' });
    del.onclick = () => { saveUserBtns(getUserBtns().filter((_, i) => i !== idx)); renderEditList(); };
    const label = Object.assign(document.createElement('span'), { textContent: tpl, className: 'edit-tpl' });
    label.title = tpl;
    label.onclick = () => {
      const nv = prompt('修改模板（{必填} [可选=默认]）:', tpl);
      if (nv && nv.trim()) { const a = getUserBtns(); a[idx] = nv.trim(); saveUserBtns(a); renderEditList(); }
    };
    row.append(up, down, del, label);
    list.appendChild(row);
  });
}

$('#btn-tpl-manage').onclick = () => {
  editOpen = true;
  renderEditList();
  $('#edit-modal').classList.remove('hidden');
};
$('#edit-done').onclick = () => { $('#edit-modal').classList.add('hidden'); };
$('#edit-add').onclick = () => {
  const nv = prompt('输入命令模板：\n{名称} 必填   [名称=默认值] 可选\n示例: buy {instrument} {amount}');
  if (!nv || !nv.trim()) return;
  const a = getUserBtns();
  a.push(nv.trim());
  saveUserBtns(a);
  renderEditList();
};
$('#edit-reset').onclick = () => {
  if (!confirm('恢复默认交易按钮列表？')) return;
  saveUserBtns([...DEFAULT_TRADE_BTNS]);
  renderEditList();
};
$('#edit-modal').addEventListener('click', e => { if (e.target === $('#edit-modal')) $('#edit-modal').classList.add('hidden'); });

/* ---------------- init ---------------- */

(async function init() {
  try {
    state.profiles = await api('/api/profiles');
    showMain();
    ensureTerm();
    renderChips();
    renderUserBtns();
  } catch {
    showLogin();
  }
})();

function renderUserBtns() {
  const host = $('#user-btns');
  if (!host) return;
  host.innerHTML = '';
  for (const tpl of getUserBtns()) {
    const b = document.createElement('button');
    b.className = 'tbtn';
    b.textContent = tplShortLabel(tpl);
    b.title = tpl;
    b.onclick = () => runTemplate(tpl);
    host.appendChild(b);
  }
}
