#!/usr/bin/env python3
"""Build the Telegram Mini App page from the OpenTick frontend sources.

Usage: python3 tools/build_miniapp.py [path-to-opentick-checkout]
Default checkout: $OPENTICK_DIR, else ../opentick next to this repo.

Inlines web/engine.js into web/terminal.src.html (same as OpenTick's own
tools/build_html.py) and applies the Toobit patches:
  - Telegram WebApp SDK + initData -> session token bootstrap
  - engine pageToken() reads the session token; connect() awaits auth
  - drawings sync to /api/drawings (server-side) and live SSE updates
    (agent drawings + chart view switches) apply without reload
Output: src/Toobit.Agent.Web/wwwroot/index.html (+ OPENTICK-LICENSE.txt)
OpenTick is MIT-licensed (RitOnchain); the license is copied verbatim.
"""
import sys
from pathlib import Path

root = Path(__file__).resolve().parent.parent
opentick = Path(sys.argv[1]) if len(sys.argv) > 1 else Path.home() / "opentick"
if not opentick.is_dir():
    import os
    opentick = Path(os.environ.get("OPENTICK_DIR", "../opentick")).resolve()

src = (opentick / "web" / "terminal.src.html").read_text(encoding="utf-8")
engine = (opentick / "web" / "engine.js").read_text(encoding="utf-8")

def patch(text, old, new, label):
    assert text.count(old) == 1, f"patch '{label}' matched {text.count(old)} times"
    return text.replace(old, new)

# --- engine.js patches ---
engine = patch(
    engine,
    "const pageToken = () => { try { return new URLSearchParams(location.search).get('token') || ''; } catch (_) { return ''; } };",
    "const pageToken = () => { try { return sessionStorage.getItem('toobit_token') || new URLSearchParams(location.search).get('token') || ''; } catch (_) { return ''; } };",
    "pageToken",
)
engine = patch(
    engine,
    "async function connect() {",
    "async function connect() {\n    if (typeof window !== 'undefined' && window.__toobitAuth) { try { await window.__toobitAuth; } catch (_) {} }",
    "connect auth await",
)

# --- terminal.src.html patches ---
src = patch(
    src,
    "<title>OpenTick</title>",
    """<title>Toobit Chart</title>
<script src="https://telegram.org/js/telegram-web-app.js"></script>
<script>
window.__toobitAuth = (async () => { try { const wa = window.Telegram && window.Telegram.WebApp; if (wa && wa.initData) { try { wa.ready(); wa.expand(); } catch (_) {} const r = await fetch('/api/auth/telegram', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-OpenTick': '1' }, body: JSON.stringify({ initData: wa.initData }) }); const j = await r.json().catch(() => null); if (j && j.ok && j.token) { window.__toobitToken = j.token; try { sessionStorage.setItem('toobit_token', j.token); } catch (_) {} } } } catch (_) {} })();
</script>""",
    "telegram bootstrap",
)
src = patch(src, "'LIVE · NATIVE SERVER'", "'LIVE · TOOBIT LIVE'", "mode label")
src = patch(src, "'Connected to the OpenTick binary'", "'Connected to Toobit (live trading)'", "mode title")
src = patch(
    src,
    "const saveDrawings = () => store.set('drawings', S.drawings);",
    """let __dwTimer = null;
const saveDrawings = () => { store.set('drawings', S.drawings); clearTimeout(__dwTimer); __dwTimer = setTimeout(() => { try { const tk = window.__toobitToken || (S.be && S.be.token) || ''; fetch('/api/drawings', { method: 'POST', headers: { 'Content-Type': 'application/json', 'X-OpenTick': '1', ...(tk ? { 'X-OpenTick-Token': tk } : {}) }, body: JSON.stringify({ drawings: S.drawings }) }).catch(() => {}); } catch (_) {} }, 400); };""",
    "saveDrawings sync",
)
src = patch(
    src,
    "S.instruments = await S.be.instruments();",
    """S.instruments = await S.be.instruments();
try { const __dr = await (await fetch('/api/drawings', { headers: { ...((S.be && S.be.token) ? { 'X-OpenTick-Token': S.be.token } : {}) } })).json(); if (__dr && __dr.ok && __dr.drawings) { S.drawings = __dr.drawings; store.set('drawings', S.drawings); } } catch (_) {}""",
    "initial drawings load",
)
src = patch(
    src,
    "S.be.subscribe((p) => {",
    """S.be.subscribe((p) => {
  if (p.drawings) { for (const k of Object.keys(p.drawings)) S.drawings[k] = p.drawings[k]; store.set('drawings', S.drawings); }
  if (p.view && S.instruments.some((i) => i.id === p.view.symbolId)) { S.symbol = p.view.symbolId; if (p.view.tf) S.tf = p.view.tf; S.view.offset = 0; syncHeader(); renderQuotes(); loadCandles(); loadDom(); loadAlerts(); renderWatch(); renderTicket(); }
  p.quotes = p.quotes || []; p.events = p.events || [];""",
    "sse drawings/view handling",
)
src = patch(
    src,
    "if (S.account) { S.account.account = p.account; renderAccountStrip(p.account); }",
    "if (S.account && p.account) { S.account.account = p.account; renderAccountStrip(p.account); }",
    "sse account guard",
)

marker = "<script>/*ENGINE*/</script>"
assert src.count(marker) == 1, "terminal.src.html must contain the engine marker once"
page = src.replace(marker, "<script>\n" + engine + "</script>")
page = "<!-- Built from qezawat-a/opentick (MIT, RitOnchain) by tools/build_miniapp.py; see OPENTICK-LICENSE.txt -->\n" + page

out_dir = root / "src" / "Toobit.Agent.Web" / "wwwroot"
out_dir.mkdir(parents=True, exist_ok=True)
(out_dir / "index.html").write_text(page, encoding="utf-8")
(out_dir / "OPENTICK-LICENSE.txt").write_text((opentick / "LICENSE").read_text(encoding="utf-8"), encoding="utf-8")
print(f"wrote {out_dir / 'index.html'} ({len(page.encode()) / 1024:.1f} KB)")
