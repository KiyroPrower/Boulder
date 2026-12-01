namespace Boulder.Web;

internal static class DashboardHtml
{
    public const string Page = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width,initial-scale=1" />
<title>Boulder — Terraria Server Control Plane</title>
<style>
  :root {
    --bg: #0c0f16; --panel: #141925; --panel-2: #1b2232; --border: #28324a;
    --text: #e6ecf8; --muted: #8b9bb8; --accent: #7c5cff; --ok: #3ddc97;
    --warn: #f7c948; --err: #ff6b6b; --info: #4ecdc4;
  }
  * { box-sizing: border-box; }
  body { margin: 0; font-family: Inter, Segoe UI, system-ui, sans-serif; background: var(--bg); color: var(--text); }
  header { display: flex; align-items: center; justify-content: space-between; padding: 14px 22px; background: var(--panel); border-bottom: 1px solid var(--border); gap: 12px; flex-wrap: wrap; }
  .brand { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 18px; letter-spacing: .3px; }
  .badge { font-size: 11px; padding: 3px 8px; border-radius: 999px; background: rgba(124,92,255,.18); color: #bdaaff; border: 1px solid rgba(124,92,255,.4); }
  .auth { display: flex; gap: 8px; align-items: center; }
  input, button { font: inherit; border-radius: 8px; border: 1px solid var(--border); background: var(--panel-2); color: var(--text); padding: 7px 11px; }
  button { cursor: pointer; background: var(--accent); border-color: transparent; font-weight: 600; transition: opacity .15s; }
  button:hover { opacity: .88; }
  button.secondary { background: var(--panel-2); border-color: var(--border); }
  button.danger { background: rgba(255,107,107,.16); color: var(--err); border-color: rgba(255,107,107,.35); }
  main { max-width: 1360px; margin: 20px auto; padding: 0 18px 36px; display: grid; gap: 16px; }
  .cards { display: grid; grid-template-columns: repeat(auto-fit, minmax(190px, 1fr)); gap: 12px; }
  .card { background: var(--panel); border: 1px solid var(--border); border-radius: 12px; padding: 14px 16px; }
  .card .label { font-size: 12px; color: var(--muted); text-transform: uppercase; letter-spacing: .6px; }
  .card .val { font-size: 26px; font-weight: 700; margin-top: 6px; }
  .card .sub { font-size: 12px; color: var(--muted); margin-top: 4px; }
  .grid-2 { display: grid; grid-template-columns: 1.25fr 1fr; gap: 16px; }
  @media (max-width: 960px) { .grid-2 { grid-template-columns: 1fr; } }
  .panel { background: var(--panel); border: 1px solid var(--border); border-radius: 12px; padding: 16px; display: flex; flex-direction: column; gap: 12px; }
  .panel h2 { margin: 0; font-size: 15px; display: flex; justify-content: space-between; align-items: center; }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  th, td { text-align: left; padding: 8px 10px; border-bottom: 1px solid var(--border); }
  th { color: var(--muted); font-weight: 600; font-size: 12px; }
  #consoleLog { height: 280px; overflow-y: auto; background: #080a10; border: 1px solid var(--border); border-radius: 8px; padding: 10px; font-family: Cascadia Code, Consolas, monospace; font-size: 12px; line-height: 1.45; }
  .log-WARN { color: var(--warn); } .log-ERROR, .log-CRIT { color: var(--err); } .log-INFO { color: #d3ddf0; }
  .cmd-bar { display: flex; gap: 8px; }
  .cmd-bar input { flex: 1; font-family: Cascadia Code, Consolas, monospace; }
  canvas { width: 100%; height: 90px; background: #0a0d14; border-radius: 8px; border: 1px solid var(--border); }
  .status-dot { width: 9px; height: 9px; border-radius: 50%; display: inline-block; background: var(--err); }
  .status-dot.live { background: var(--ok); box-shadow: 0 0 8px var(--ok); }
</style>
</head>
<body>
<header>
  <div class="brand">
    <span class="status-dot" id="connDot"></span>
    <span>BOULDER</span>
    <span class="badge" id="verBadge">v0.6.0-alpha.1</span>
  </div>
  <div class="auth">
    <input id="tokenInput" type="password" placeholder="Paste WebAdmin ApiToken from boulder.json" style="width:300px" />
    <button onclick="connect()">Connect</button>
  </div>
</header>
<main>
  <section class="cards">
    <div class="card"><div class="label">Tick Rate</div><div class="val" id="mTps">--</div><div class="sub" id="mTick">avg -- ms / p95 -- ms</div></div>
    <div class="card"><div class="label">Online Players</div><div class="val" id="mPlayers">0 / 0</div><div class="sub" id="mWorld">World: --</div></div>
    <div class="card"><div class="label">Memory</div><div class="val" id="mMem">-- MB</div><div class="sub" id="mGc">GC Heap: -- MB</div></div>
    <div class="card"><div class="label">Packet Firewall</div><div class="val" id="mPkts">0</div><div class="sub" id="mDropped">Dropped: 0</div></div>
  </section>

  <section class="panel">
    <h2>Live 60 TPS Sparkline <span style="font-size:12px;color:var(--muted)" id="mUptime">Uptime: --</span></h2>
    <canvas id="tpsCanvas" width="800" height="90"></canvas>
  </section>

  <div class="grid-2">
    <section class="panel">
      <h2>Live Console (WebSocket) <button class="secondary" onclick="clearConsole()">Clear</button></h2>
      <div id="consoleLog"></div>
      <div class="cmd-bar">
        <input id="cmdInput" placeholder="Enter Boulder command (e.g. /status, /plugins list, /tps)..." onkeydown="if(event.key==='Enter')sendCmd()" />
        <button onclick="sendCmd()">Run</button>
      </div>
    </section>

    <section class="panel">
      <h2>Hot-Reloadable Plugins <button class="secondary" onclick="refreshAll()">Refresh</button></h2>
      <table>
        <thead><tr><th>Plugin</th><th>Version</th><th>Reloads</th><th>Actions</th></tr></thead>
        <tbody id="pluginsBody"><tr><td colspan="4" style="color:var(--muted)">Connect with API token to manage plugins.</td></tr></tbody>
      </table>
    </section>
  </div>

  <div class="grid-2">
    <section class="panel">
      <h2>Online Players</h2>
      <table>
        <thead><tr><th>Name</th><th>Group</th><th>HP</th><th>Coords</th><th>Action</th></tr></thead>
        <tbody id="playersBody"><tr><td colspan="5" style="color:var(--muted)">No players online.</td></tr></tbody>
      </table>
    </section>

    <section class="panel">
      <h2>60 TPS Subsystem & Plugin Profiler</h2>
      <table>
        <thead><tr><th>Subsystem</th><th>Calls</th><th>Avg (ms)</th><th>Max (ms)</th></tr></thead>
        <tbody id="profBody"><tr><td colspan="4" style="color:var(--muted)">Waiting for samples...</td></tr></tbody>
      </table>
    </section>
  </div>

  <section class="panel" id="legacyPanel" style="display:none">
    <h2>Bridged TShock 6.x Plugins (<span id="legacyCount">0</span>)</h2>
    <table>
      <thead><tr><th>Plugin</th><th>Version</th><th>Author</th><th>Description</th></tr></thead>
      <tbody id="legacyBody"></tbody>
    </table>
  </section>
</main>
<script>
  let token = sessionStorage.getItem('boulder_token') || '';
  document.getElementById('tokenInput').value = token;
  let ws = null, pollTimer = null;
  const tpsHistory = [];

  async function api(path, method = 'GET', body = null) {
    const res = await fetch(path, {
      method,
      headers: { 'Authorization': 'Bearer ' + token, 'Content-Type': 'application/json' },
      body: body ? JSON.stringify(body) : null
    });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    return res.json();
  }

  function connect() {
    token = document.getElementById('tokenInput').value.trim();
    sessionStorage.setItem('boulder_token', token);
    if (pollTimer) clearInterval(pollTimer);
    if (ws) { ws.close(); ws = null; }
    refreshAll();
    pollTimer = setInterval(refreshAll, 2000);
    openWs();
  }

  function openWs() {
    const proto = location.protocol === 'https:' ? 'wss:' : 'ws:';
    ws = new WebSocket(`${proto}//${location.host}/ws/console?token=${encodeURIComponent(token)}`);
    ws.onopen = () => document.getElementById('connDot').classList.add('live');
    ws.onclose = () => document.getElementById('connDot').classList.remove('live');
    ws.onmessage = (ev) => {
      try {
        const e = JSON.parse(ev.data);
        const box = document.getElementById('consoleLog');
        const line = document.createElement('div');
        line.className = 'log-' + e.level;
        const ts = new Date(e.timestampUtc).toLocaleTimeString();
        line.textContent = `[${ts} ${e.level}] [${e.category}] ${e.message}`;
        box.appendChild(line);
        if (box.childNodes.length > 350) box.removeChild(box.firstChild);
        box.scrollTop = box.scrollHeight;
      } catch {}
    };
  }

  async function refreshAll() {
    if (!token) return;
    try {
      const [mData, players, plugins, legacy] = await Promise.all([
        api('/api/v1/metrics'), api('/api/v1/players'), api('/api/v1/plugins'), api('/api/v1/legacy-plugins')
      ]);
      const m = mData.metrics, w = mData.world;
      document.getElementById('mTps').textContent = m.currentTps.toFixed(1) + ' TPS';
      document.getElementById('mTick').textContent = `avg ${m.averageTickMs.toFixed(2)}ms / p50 ${m.p50TickMs.toFixed(2)}ms / p95 ${m.p95TickMs.toFixed(2)}ms / p99 ${m.p99TickMs.toFixed(2)}ms / max ${m.maxTickMs.toFixed(2)}ms`;
      document.getElementById('mPlayers').textContent = `${m.onlinePlayers} / ${m.maxPlayers}`;
      document.getElementById('mWorld').textContent = `World: ${w.name} (${w.width}x${w.height})`;
      document.getElementById('mMem').textContent = `${m.workingSetMb.toFixed(1)} MB`;
      document.getElementById('mGc').textContent = `GC Heap: ${m.gcHeapMb.toFixed(1)} MB`;
      document.getElementById('mPkts').textContent = m.totalInboundPackets.toLocaleString();
      document.getElementById('mDropped').textContent = `Dropped: ${m.totalDroppedPackets.toLocaleString()}`;
      document.getElementById('mUptime').textContent = `Uptime: ${m.uptime}`;

      tpsHistory.push(m.currentTps);
      if (tpsHistory.length > 60) tpsHistory.shift();
      drawTps();

      document.getElementById('playersBody').innerHTML = players.length === 0
        ? '<tr><td colspan="5" style="color:var(--muted)">No players online.</td></tr>'
        : players.map(p => `<tr><td>${esc(p.name)}</td><td>${esc(p.groupName)}</td><td>${p.health}/${p.maxHealth}</td><td>${p.tileX}, ${p.tileY}</td><td><button class="danger" onclick="kickPlayer(${p.index})">Kick</button></td></tr>`).join('');

      document.getElementById('pluginsBody').innerHTML = plugins.length === 0
        ? '<tr><td colspan="4" style="color:var(--muted)">No plugins loaded. Drop DLLs into plugins/.</td></tr>'
        : plugins.map(p => `<tr><td><strong>${esc(p.name)}</strong><br><span style="color:var(--muted);font-size:11px">${esc(p.id)}</span></td><td>${esc(p.version)}</td><td>${p.reloadCount}</td><td style="display:flex;gap:6px"><button onclick="reloadPlugin('${esc(p.id)}')">Hot-Reload</button><button class="danger" onclick="unloadPlugin('${esc(p.id)}')">Unload</button></td></tr>`).join('');

      document.getElementById('profBody').innerHTML = m.subsystemTimings.length === 0
        ? '<tr><td colspan="4" style="color:var(--muted)">No subsystem timings yet.</td></tr>'
        : m.subsystemTimings.slice(0, 10).map(s => `<tr><td>${esc(s.name)}</td><td>${s.invocations}</td><td>${s.avgMs.toFixed(3)}</td><td>${s.maxMs.toFixed(3)}</td></tr>`).join('');

      const lp = document.getElementById('legacyPanel');
      if (legacy && legacy.length > 0) {
        lp.style.display = 'flex';
        document.getElementById('legacyCount').textContent = legacy.length;
        document.getElementById('legacyBody').innerHTML = legacy.map(p => `<tr><td><strong>${esc(p.name)}</strong></td><td>${esc(p.version)}</td><td>${esc(p.author)}</td><td style="color:var(--muted)">${esc(p.description)}</td></tr>`).join('');
      } else {
        lp.style.display = 'none';
      }
    } catch {}
  }

  function drawTps() {
    const c = document.getElementById('tpsCanvas'), ctx = c.getContext('2d');
    ctx.clearRect(0, 0, c.width, c.height);
    if (tpsHistory.length < 2) return;
    ctx.strokeStyle = '#3ddc97'; ctx.lineWidth = 2; ctx.beginPath();
    tpsHistory.forEach((v, i) => {
      const x = (i / (tpsHistory.length - 1)) * c.width;
      const y = c.height - (Math.min(60, Math.max(0, v)) / 60) * (c.height - 12) - 6;
      if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
    });
    ctx.stroke();
  }

  async function sendCmd() {
    const inp = document.getElementById('cmdInput');
    const cmd = inp.value.trim();
    if (!cmd) return;
    inp.value = '';
    if (ws && ws.readyState === WebSocket.OPEN) { ws.send(cmd); return; }
    await api('/api/v1/command', 'POST', { command: cmd });
  }
  async function reloadPlugin(id) { await api(`/api/v1/plugins/${encodeURIComponent(id)}/reload`, 'POST'); refreshAll(); }
  async function unloadPlugin(id) { await api(`/api/v1/plugins/${encodeURIComponent(id)}/unload`, 'POST'); refreshAll(); }
  async function kickPlayer(id) { await api(`/api/v1/players/${id}/kick`, 'POST', { reason: 'Kicked via Web Admin' }); refreshAll(); }
  function clearConsole() { document.getElementById('consoleLog').innerHTML = ''; }
  function esc(s) { return String(s ?? '').replace(/[&<>"']/g, m => ({'&':'&amp;','<':'&lt;','>':'&gt;','"':'&quot;',"'":'&#39;'}[m])); }
  if (token) connect();
</script>
</body>
</html>
""";
}
