// Browser check of the pinned / auto-hiding top menu bar, with the real site.css, Bootstrap and menu-bar.js (no database, no site needed):
//   cd tests/e2e/menu-bar && node run.js        (needs the "playwright" package, as the other tests here)
const { chromium } = require('playwright'); const http = require('http'); const fs = require('fs'); const path = require('path');
const www = path.join(__dirname, '..', '..', '..', 'wwwroot');
const types = { '.js': 'text/javascript', '.css': 'text/css', '.woff2': 'font/woff2', '.woff': 'font/woff' };
const srv = http.createServer((q, r) => { const u = q.url.split('?')[0]; const f = u === '/site.css' ? path.join(www, 'css', 'site.css') : path.join(www, u);
  if (u === '/page') { r.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8' }); return r.end(page(new URL(q.url, 'http://x').searchParams.get('cls') || '')); }
  if (fs.existsSync(f) && fs.statSync(f).isFile()) { r.writeHead(200, { 'Content-Type': types[path.extname(f)] || 'application/octet-stream' }); r.end(fs.readFileSync(f)); } else { r.writeHead(404); r.end(); } }).listen(8767);
// The same structure as Views/Shared/_Layout.cshtml: <html class> + <header class="site-header"><nav class="navbar navbar-expand-lg ...">
const page = cls => `<!DOCTYPE html><html lang="en" class="${cls}"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<link rel="stylesheet" href="/lib/bootstrap/dist/css/bootstrap.min.css"><link rel="stylesheet" href="/site.css"></head>
<body class="d-flex flex-column min-vh-100"><header class="site-header"><nav class="navbar navbar-expand-lg navbar-dark bg-dark shadow-sm"><div class="container">
<a class="navbar-brand" href="/">Shop</a><button class="navbar-toggler" type="button" data-bs-toggle="collapse" data-bs-target="#mainNav"><span class="navbar-toggler-icon"></span></button>
<div class="collapse navbar-collapse" id="mainNav"><ul class="navbar-nav me-auto">${Array.from({ length: 30 }, (_, i) => `<li class="nav-item"><a class="nav-link" href="#">Menu item ${i + 1}</a></li>`).join('')}</ul>
<form class="d-flex"><input class="form-control" id="q" placeholder="Search"></form></div></div></nav></header>
<main class="container py-4"><a id="toTarget" href="#target">go</a><div style="height:1200px">top</div><div id="target" style="height:50px">TARGET</div>
<div id="overlap" style="position:relative;z-index:5;background:#c00;height:40px">overlap</div><div style="height:2500px">bottom</div></main></body>
<script src="/lib/bootstrap/dist/js/bootstrap.bundle.min.js"></script><script src="/js/menu-bar.js"></script></html>`;
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) process.exitCode = 1; };
const DESKTOP = { width: 1280, height: 800 }, PHONE = { width: 390, height: 844 };
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const b = await chromium.launch();
  const open = async (cls, size) => { const ctx = await b.newContext({ viewport: size }); const p = await ctx.newPage(); const errs = []; p.on('pageerror', e => errs.push(String(e))); await p.goto('http://localhost:8767/page?cls=' + encodeURIComponent(cls)); p.errs = errs; p.ctx = ctx; return p; };
  const scrollTo = async (p, y) => { await p.evaluate(v => window.scrollTo(0, v), y); await sleep(450); };
  const top = p => p.evaluate(() => Math.round(document.querySelector('header.site-header').getBoundingClientRect().top));
  const bottom = p => p.evaluate(() => Math.round(document.querySelector('header.site-header').getBoundingClientRect().bottom));
  const hidden = p => p.evaluate(() => document.querySelector('header.site-header').classList.contains('is-hidden'));

  // ---- the three modes on a computer
  for (const [name, cls, pinned] of [['pinned', 'nav-pin nav-pin-all', true], ['not pinned', '', false]]) {
    const p = await open(cls, DESKTOP); await scrollTo(p, 1500);
    const t = await top(p); ok(pinned ? t === 0 : t < -20, `computer, ${name}: after scrolling the bar is ${pinned ? 'at the top (0)' : 'gone (' + t + ')'}`);
    ok(p.errs.length === 0, `computer, ${name}: no JavaScript errors`); await p.ctx.close();
  }
  // ---- the three modes on a phone
  for (const [name, cls, pinned] of [['pinned', 'nav-pin nav-pin-all', true], ['not pinned', '', false]]) {
    const p = await open(cls, PHONE); await scrollTo(p, 1500);
    const t = await top(p); ok(pinned ? t === 0 : t < -20, `phone, ${name}: bar ${pinned ? 'stays at the top' : 'scrolls away'}`); await p.ctx.close();
  }
  // ---- "applies to"
  { const c = await open('nav-pin nav-pin-phones', DESKTOP); await scrollTo(c, 1500); ok(await top(c) < -20, 'phones-only: a computer screen scrolls away'); await c.ctx.close();
    const ph = await open('nav-pin nav-pin-phones', PHONE); await scrollTo(ph, 1500); ok(await top(ph) === 0, 'phones-only: a phone screen is pinned'); await ph.ctx.close();
    const c2 = await open('nav-pin nav-pin-computers', DESKTOP); await scrollTo(c2, 1500); ok(await top(c2) === 0, 'computers-only: a computer screen is pinned'); await c2.ctx.close();
    const ph2 = await open('nav-pin nav-pin-computers', PHONE); await scrollTo(ph2, 1500); ok(await top(ph2) < -20, 'computers-only: a phone screen scrolls away'); await ph2.ctx.close(); }
  // ---- hide while scrolling down, show while scrolling up
  { const p = await open('nav-pin nav-pin-all nav-autohide', PHONE);
    await scrollTo(p, 40); ok(!(await hidden(p)), 'auto-hide: near the top the bar is never hidden');
    await scrollTo(p, 600); ok(await hidden(p) && await bottom(p) <= 0, 'auto-hide: scrolling down hides it completely');
    await scrollTo(p, 500); ok(!(await hidden(p)) && await top(p) === 0, 'auto-hide: scrolling up shows it again');
    await scrollTo(p, 900); ok(await hidden(p), 'auto-hide: hides again on the next scroll down');
    await scrollTo(p, 0); ok(!(await hidden(p)), 'auto-hide: back at the top it is shown');
    // keep it while it is being used
    await scrollTo(p, 300); await p.click('.navbar-toggler'); await sleep(400); await scrollTo(p, 700);
    ok(!(await hidden(p)), 'auto-hide: stays while the folded menu is open'); await p.click('.navbar-toggler'); await sleep(400);
    await p.evaluate(() => window.scrollTo(0, 0)); await sleep(300);
    ok(p.errs.length === 0, 'auto-hide: no JavaScript errors'); await p.ctx.close(); }
  { const p = await open('nav-pin nav-pin-all nav-autohide', DESKTOP); await scrollTo(p, 300);
    await p.focus('#q'); await scrollTo(p, 800); ok(!(await hidden(p)), 'auto-hide: stays while the search box has the cursor'); await p.ctx.close(); }
  { const p = await open('nav-pin nav-pin-phones nav-autohide', DESKTOP); await scrollTo(p, 600); ok(!(await hidden(p)), 'auto-hide for phones only: nothing is hidden on a computer'); await p.ctx.close(); }
  // ---- links to #sections, layers, tall folded menu
  { const p = await open('nav-pin nav-pin-all', DESKTOP); await p.click('#toTarget'); await sleep(500);
    const t = await p.evaluate(() => Math.round(document.getElementById('target').getBoundingClientRect().top)); const h = await bottom(p);
    ok(t >= h, `anchor link: the section (top ${t}) is not hidden under the pinned bar (bottom ${h})`); await p.ctx.close(); }
  { const p = await open('nav-pin nav-pin-all', DESKTOP); await scrollTo(p, 1200 + 80);
    const el = await p.evaluate(() => { const o = document.getElementById('overlap').getBoundingClientRect(); const x = o.left + 20; const y = Math.min(Math.max(o.top, 5), 30);
      const hit = document.elementFromPoint(x, y); return { overlapTop: Math.round(o.top), inHeader: !!hit.closest('header.site-header') }; });
    ok(el.overlapTop < 60 ? el.inHeader : true, `layers: a positioned element (z-index 5) scrolls UNDER the bar (overlap top ${el.overlapTop})`); await p.ctx.close(); }
  { const p = await open('nav-pin nav-pin-all', PHONE); await scrollTo(p, 600); await p.click('.navbar-toggler'); await sleep(500);
    const r = await p.evaluate(() => { const c = document.getElementById('mainNav'); return { bottom: Math.round(document.querySelector('header.site-header').getBoundingClientRect().bottom), scrolls: c.scrollHeight > c.clientHeight, vh: innerHeight }; });
    ok(r.bottom <= r.vh && r.scrolls, `phone: a long folded menu fits the screen (header bottom ${r.bottom} <= ${r.vh}) and scrolls inside`); await p.ctx.close(); }
  { const p = await open('nav-pin nav-pin-computers', PHONE); await scrollTo(p, 600); await p.click('.navbar-toggler'); await sleep(500);
    const r = await p.evaluate(() => { const c = document.getElementById('mainNav'); return c.scrollHeight <= c.clientHeight + 1; });
    ok(r, 'computers-only: on a phone the folded menu is not given a scroll box (bar is not pinned there)'); await p.ctx.close(); }
  await b.close(); srv.close();
})();
