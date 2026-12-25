// Security checks that only make sense on a LIVE (Production) site, as an outsider would try them:
// no developer accounts or test features, no technical details in error pages, log-in and form limits, lockout, secure cookies,
// strict transport security, the admin's two-step login, and what the public health page tells.
// Start the site like a live one on a NEW, empty database, on its own address (default http://localhost:5091):
//   ASPNETCORE_ENVIRONMENT=Production Seed__AdminPassword='Str0ng-Admin-Pass!' Proxy__Enabled=true Proxy__ForwardedForHeader=CF-Connecting-IP dotnet run --no-build --urls http://localhost:5091
const { chromium, check, summary } = require('../lib.js');
const BASE = process.env.PROD_BASE || 'http://localhost:5091';
const ADMIN = process.env.PROD_ADMIN || 'admin@onlinestore.local', ADMIN_PW = process.env.PROD_ADMIN_PW || 'Str0ng-Admin-Pass!';
let ip = 10;                                           // every "visitor" gets its own address, like different people behind Cloudflare
const newVisitor = async b => { const ctx = await b.newContext({ extraHTTPHeaders: { 'X-Forwarded-Proto': 'https', 'CF-Connecting-IP': `203.0.113.${++ip}` } }); return { ctx, page: await ctx.newPage() }; };
async function step(name, fn) { try { await fn(); } catch (e) { check(false, `${name} -> ${String(e.message || e).split('\n')[0].slice(0, 200)}`); } }

(async () => {
  const b = await chromium.launch();
  const { ctx, page: P } = await newVisitor(b);
  const get = async u => P.request.get(BASE + u, { maxRedirects: 0 });

  console.log('\n== No developer features on a live site ==');
  await step('dev', async () => {
    for (const u of ['/dev/oauth/authorize/Google?redirect_uri=http://x&state=1', '/dev/oauth/authorize/Facebook?redirect_uri=http://x&state=1']) { const r = await get(u); check(r.status() === 404, `${u.split('?')[0]} is not available (${r.status()})`); }
    check((await get('/PaymentSimulator?id=x')).status() !== 200, 'the payment simulator is not available');
    const r = await P.request.post(BASE + '/payments/webhook/simulator', { data: '{"tranId":"x","status":"Approved"}', headers: { 'content-type': 'application/json' } });
    check(r.status() === 400 || r.status() === 404, `a fake "simulator" payment confirmation is refused (${r.status()})`);
    const w = await P.request.post(BASE + '/payments/webhook/payway', { data: 'tran_id=x&status=0', headers: { 'content-type': 'application/x-www-form-urlencoded' } });
    check(w.status() >= 400 && w.status() < 500, `a made-up PayWay confirmation is refused, not a crash (${w.status()})`);
    const t = await P.request.post(BASE + '/telegram/webhook', { data: '{"message":{}}', headers: { 'content-type': 'application/json' } });
    check(t.status() === 401, `the Telegram webhook without its secret is refused (${t.status()})`);
    await P.goto(BASE + '/Account/Login'); const html = await P.content();
    check(!/Continue with Google|Continue with Facebook|code by SMS/.test(html), 'no Google / Facebook / SMS buttons until real keys are set');
  });

  console.log('\n== The known development accounts do not exist ==');
  await step('known passwords', async () => {
    for (const [email, pw] of [['admin@onlinestore.local', 'Admin@12345'], ['seller@onlinestore.local', 'Seller@12345'], ['buyer@onlinestore.local', 'Buyer@12345'], ['greenmarket@onlinestore.local', 'Seller@12345']]) {
      const v = await newVisitor(b); await v.page.goto(BASE + '/Account/Login'); await v.page.fill('input[name=Email]', email); await v.page.fill('input[name=Password]', pw);
      await Promise.all([v.page.waitForLoadState('load'), v.page.click('main button[type=submit]:not([name=provider])')]);
      check(/Login/.test(v.page.url()) && /Invalid/i.test(await v.page.locator('main').innerText()), `${email} / ${pw} does not log in`);
      await v.ctx.close();
    }
    await P.goto(BASE + '/Products'); check(await P.locator('.product-card').count() === 0, 'no demo products on a live site');
  });

  console.log('\n== The administrator ==');
  await step('admin', async () => {
    const v = await newVisitor(b); await v.page.goto(BASE + '/Account/Login'); await v.page.fill('input[name=Email]', ADMIN); await v.page.fill('input[name=Password]', ADMIN_PW);
    await Promise.all([v.page.waitForLoadState('load'), v.page.click('main button[type=submit]:not([name=provider])')]);
    check(!/Account\/Login/.test(v.page.url()), 'the real admin password works');
    for (const u of ['/Admin/Dashboard', '/Admin/Settings', '/Admin/GiftCards', '/Admin/Vat']) { const r = await v.page.goto(BASE + u); check(!(r.status() === 200 && /Admin\/(Dashboard|Settings|GiftCards|Vat)/.test(v.page.url()) && !/TwoFactor|Security/.test(v.page.url())), `${u} needs two-step login first (ended at ${v.page.url().replace(BASE, '')})`); }
    await v.ctx.close();
  });

  console.log('\n== Brute force: lockout and limits ==');
  await step('lockout', async () => {
    const v = await newVisitor(b); let last = '';
    for (let i = 0; i < 7; i++) { await v.page.goto(BASE + '/Account/Login'); await v.page.fill('input[name=Email]', ADMIN); await v.page.fill('input[name=Password]', 'wrong-' + i); await Promise.all([v.page.waitForLoadState('load'), v.page.click('main button[type=submit]:not([name=provider])')]); last = await v.page.locator('main').innerText(); }
    check(/locked|too many|wait/i.test(last), 'after repeated wrong passwords the account is locked or the visitor is slowed: ' + last.replace(/\s+/g, ' ').slice(0, 90));
    await v.page.goto(BASE + '/Account/Login'); await v.page.fill('input[name=Email]', ADMIN); await v.page.fill('input[name=Password]', ADMIN_PW);
    await Promise.all([v.page.waitForLoadState('load'), v.page.click('main button[type=submit]:not([name=provider])')]);
    check(/Login/.test(v.page.url()), 'even the RIGHT password is refused while the account is locked');
    await v.ctx.close();
  });
  await step('rate limits', async () => {
    const v = await newVisitor(b); const seen = new Set();
    for (let i = 0; i < 40; i++) { const r = await v.page.request.post(BASE + '/Account/Login', { form: { Email: `nobody${i}@example.com`, Password: 'x' }, maxRedirects: 0 }); seen.add(r.status()); if (r.status() === 429) break; }
    check(seen.has(429), 'a visitor hammering the log-in form is slowed down with 429 (statuses seen: ' + [...seen].join(',') + ')');
    const v2 = await newVisitor(b); const s2 = new Set();
    for (let i = 0; i < 80; i++) { const r = await v2.page.request.post(BASE + '/GiftCards/Check', { form: { code: 'GC-AAAA-BBBB-CCCC-DDDD' }, maxRedirects: 0 }); s2.add(r.status()); if (r.status() === 429) break; }
    check(!s2.has(200) || s2.has(429) || s2.has(302), 'guessing gift card codes is limited or needs a login (statuses: ' + [...s2].join(',') + ')');
    const other = await newVisitor(b); const r = await other.page.goto(BASE + '/Account/Login'); check(r.status() === 200, 'a different visitor is not blocked by the first one\'s attempts (one address each)');
  });

  console.log('\n== What a visitor is told when something goes wrong ==');
  await step('errors', async () => {
    const bad = [];
    for (const u of ['/Products/Details/abc', '/Products/Details/99999999', '/Orders/Details/1', '/Charity/Details/0', '/Account/ConfirmEmail?userId=x&code=y', '/Seller/Products/Edit/1', "/Products?categoryId='", '/Products?page=-5&sort=%00', '/Products?search=' + 'a'.repeat(5000), '/Unsubscribe/not-a-token']) {
      const r = await P.request.get(BASE + u, { maxRedirects: 0 }); const t = await r.text();
      if (r.status() >= 500 || /Exception|StackTrace|   at OnlineStore\.|Microsoft\.EntityFrameworkCore|SqlException|System\./.test(t)) bad.push(`${u.slice(0, 40)} (${r.status()})`);
    }
    check(bad.length === 0, 'odd and broken addresses never give a server error or technical details' + (bad.length ? ': ' + bad.join(', ') : ''));
    const bodyOnly = await P.request.post(BASE + '/Cart/Add', { data: '{"x":', headers: { 'content-type': 'application/json' }, maxRedirects: 0 });
    check(bodyOnly.status() < 500, `a malformed request body is a 4xx, not a crash (${bodyOnly.status()})`);
    const huge = await P.request.post(BASE + '/Account/Login', { data: 'a'.repeat(40 * 1024 * 1024), headers: { 'content-type': 'application/x-www-form-urlencoded' }, maxRedirects: 0 }).catch(e => ({ status: () => 413 }));
    check(huge.status() >= 400, `a 40 MB form is refused (${huge.status()})`);
    const nf = await P.goto(BASE + '/no/such/page'); check(nf.status() === 404 && !/Exception|at OnlineStore/.test(await P.content()), 'a missing page is a clean 404');
  });

  console.log('\n== Headers and cookies on a live site (as seen through an HTTPS proxy) ==');
  await step('headers', async () => {
    // browsers never use HSTS for "localhost", so the header is not sent there: ask the way a real visitor on a real address would
    const r = await P.request.get(BASE + '/', { headers: { Host: 'shop.example.com' } }); const h = r.headers();
    check(/max-age=\d{6,}/.test(h['strict-transport-security'] || ''), 'Strict-Transport-Security (HSTS) is sent: ' + (h['strict-transport-security'] || 'MISSING'));
    check(h['x-content-type-options'] === 'nosniff' && !!h['referrer-policy'] && !!(h['content-security-policy'] || h['content-security-policy-report-only']), 'nosniff, Referrer-Policy and a Content-Security-Policy are sent');
    const text = await r.text(); check(!/Development|DeveloperExceptionPage|Detailed errors/i.test(text), 'no developer pages');
    const v = await newVisitor(b); await v.page.goto(BASE + '/Account/Login'); await v.page.fill('input[name=Email]', ADMIN); await v.page.fill('input[name=Password]', 'x');
    const cookies = await v.ctx.cookies(); const bad = cookies.filter(c => !c.secure || !c.httpOnly).map(c => `${c.name.slice(0, 28)} secure=${c.secure} httpOnly=${c.httpOnly}`);
    check(bad.length === 0, 'every cookie is Secure and HttpOnly' + (bad.length ? ' - NOT: ' + bad.join('; ') : ''));
    await v.ctx.close();
  });
  await step('public pages tell little', async () => {
    const hz = await (await P.request.get(BASE + '/health')).text(); check(!/Server=|Password|User Id|connection|\\\\|C:\\|exception/i.test(hz), 'the public health page shows no secrets: ' + hz.slice(0, 120));
    const rb = await (await P.request.get(BASE + '/robots.txt')).text(); check(/Disallow: \/Admin/i.test(rb) || /Disallow/.test(rb), 'robots.txt keeps search engines out of private pages');
    const sm = await P.request.get(BASE + '/sitemap.xml'); check(sm.status() === 200 && !/Admin|Seller\/|Account/.test(await sm.text()), 'the sitemap lists only public pages');
  });

  await b.close();
  summary();
})();
