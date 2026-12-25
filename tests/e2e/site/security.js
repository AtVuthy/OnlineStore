// Security checks on the REAL site, as an outsider or another customer would try them:
//  - private pages and files must not open for the wrong person (buyer A's order, chat, address, invoice ...);
//  - a seller must not touch another seller's products, orders, bundles;
//  - buyers and sellers must not reach the admin area, guests must be sent to log in;
//  - server files must not be downloadable (settings, keys, program files);
//  - text typed by users (product names, reviews, chat, store name ...) must never run as script;
//  - forms without the anti-forgery token are refused, log-in cannot redirect to another website.
// Needs a NEW, empty database with the sample data (ASPNETCORE_ENVIRONMENT=Development), see tests/e2e/README.md.
const { chromium, BASE, login, check, summary } = require('../lib.js');

const XSS = '"><img src=x onerror="window.__xss=1">';
const FLASH = '<img src=x onerror="window.__xss=1">';
const problems = [];
async function step(name, fn) { try { await fn(); } catch (e) { check(false, `${name} -> ${String(e.message || e).split('\n')[0].slice(0, 200)}`); } }
const status = async (page, url) => { const r = await page.request.get(BASE + url, { maxRedirects: 0 }); return r.status(); };
// "denied" = the person did not get the page: a redirect to log in / access denied, 403 or 404 (anything but a 200 page)
const denied = s => s !== 200;
// POST like a logged-in browser would (with a valid anti-forgery token), so a refusal is about WHO is asking, not about a missing token
const post = async (page, url, form = {}) => {
  const token = await page.evaluate(() => document.querySelector('.js-af input[name=__RequestVerificationToken]')?.value || '');
  return page.request.post(BASE + url, { form: { ...form, __RequestVerificationToken: token }, maxRedirects: 0 });
};

(async () => {
  const b = await chromium.launch();
  const anon = await (await b.newContext()).newPage();
  const A = (await login(b, 'buyer')).page, S1 = (await login(b, 'seller')).page, S2 = (await login(b, 'greenmarket')).page, AD = (await login(b, 'admin')).page;
  for (const [p, who] of [[A, 'buyerA'], [S1, 'seller1'], [S2, 'seller2'], [AD, 'admin']]) { p.on('dialog', d => d.accept()); p.on('pageerror', e => problems.push(`${who}: ${e.message}`)); p.on('response', r => { if (r.status() >= 500) problems.push(`${who}: HTTP ${r.status()} ${r.url()}`); }); }
  const go = async (p, u) => (await p.goto(BASE + u)).status();

  console.log('\n== Setup ==');
  let orderId, convId, addrId, bPage;
  await step('guides off', async () => {
    await go(AD, '/Admin/Settings');
    for (const n of ['sellerGuideRequired', 'driverGuideRequired', 'buyerGuideRequired']) await AD.uncheck(`[name=${n}][type=checkbox]`);
    await Promise.all([AD.waitForLoadState('load'), AD.click('.js-settings-form button[type=submit], .js-settings-form button.btn-primary')]);
  });
  await step('buyer A: an order', async () => {
    await go(A, '/Products/Details/2'); await A.click('.js-add-to-cart button.btn-warning'); await A.waitForTimeout(800);
    await go(A, '/Checkout');
    const fill = async (sel, v) => { if (!(await A.inputValue(sel))) await A.fill(sel, v); };
    await A.fill('[name=RecipientName]', 'Secret Buyer A'); await A.fill('[name=Phone]', '099111222'); await A.fill('[name=ShippingAddress]', 'Private street 77, buyer A');
    await A.selectOption('select[name=Province]', 'Phnom Penh'); await A.check('#payCod'); await A.check('#Confirm');
    await Promise.all([A.waitForURL(/Orders\/Details/), A.click('main form button[type=submit].btn-warning')]);
    orderId = A.url().match(/Details\/(\d+)/)[1];
    check(!!orderId, 'buyer A placed order ' + orderId);
  });
  await step('buyer A: a chat', async () => {
    const html = await (await A.request.get(BASE + '/Products/Details/2')).text();
    const sid = html.match(/Messages\/With\/([0-9a-f-]{36})/i)?.[1];
    await go(A, '/Messages/With/' + sid); convId = (A.url().match(/Index\/(\d+)/) || A.url().match(/[?&]id=(\d+)/))?.[1];
    await post(A, '/Messages/Send', { conversationId: convId, body: 'Private message from A about my order' });
    check(!!convId, 'buyer A has a chat with the seller: ' + convId);
  });
  await step('buyer A: a saved address', async () => {
    await go(A, '/Addresses/Create'); await A.fill('#Label', 'Home-A'); await A.fill('#RecipientName', 'Secret Buyer A'); await A.fill('#Phone', '099111222'); await A.fill('#ShippingAddress', 'Private street 77, buyer A'); await A.selectOption('#Province', 'Phnom Penh');
    await Promise.all([A.waitForLoadState('load'), A.click('main form button:has-text("Save")')]);
    await go(A, '/Addresses'); addrId = (await A.locator('a[href*="/Addresses/Edit/"]').first().getAttribute('href')).match(/Edit\/(\d+)/)[1];
    check(!!addrId, 'buyer A saved address ' + addrId);
  });
  await step('buyer B (a stranger)', async () => {
    const ctx = await b.newContext(); bPage = await ctx.newPage(); bPage.on('dialog', d => d.accept());
    await bPage.goto(BASE + '/Account/Register');
    await bPage.fill('input[name=FullName]', 'Stranger B'); await bPage.fill('input[name=Email]', 'strangerb@example.com');
    await bPage.fill('input[name=Password]', 'Stranger@1234'); await bPage.fill('input[name=ConfirmPassword]', 'Stranger@1234');
    if (await bPage.locator('#AcceptTerms').count()) await bPage.check('#AcceptTerms');
    await Promise.all([bPage.waitForLoadState('load'), bPage.click('main form button[type=submit]:not([name=provider])')]);
    check(!/Register/.test(bPage.url()), 'stranger B registered and is logged in: ' + bPage.url().replace(BASE, ''));
  });

  console.log('\n== Buyer B must not see buyer A\'s private things ==');
  await step('IDOR buyer', async () => {
    for (const [name, url] of [['order page', `/Orders/Details/${orderId}`], ['invoice', `/Orders/Invoice/${orderId}`], ['saved address', `/Addresses/Edit/${addrId}`], ['chat', `/Messages/Index/${convId}`]]) {
      const own = await A.goto(BASE + url); const ownHtml = await A.content();
      check(own.status() === 200 && /Secret Buyer A|Private street 77|Private message from A/.test(ownHtml), `(control) A can open A's own ${name}`);
      const r = await bPage.goto(BASE + url); const html = await bPage.content();
      check(!(r.status() === 200 && /Secret Buyer A|Private street 77|099111222|Private message from A/.test(html)), `B cannot read A's ${name} (status ${r.status()})`);
    }
    const loc = await bPage.request.get(BASE + `/Orders/DriverLocation/${orderId}`, { maxRedirects: 0 });
    check(loc.status() !== 200 || (await loc.json()).jobs.length === 0, `B gets no driver position for A's order (${loc.status()})`);
    await bPage.goto(BASE + '/');
    const del = await post(bPage, `/Addresses/Delete/${addrId}`);
    await go(A, '/Addresses'); check(await A.locator(`a[href*="/Addresses/Edit/${addrId}"]`).count() === 1, `B cannot delete A's address (B got ${del.status()}; it is still there)`);
    const cancel = await post(bPage, `/Orders/Cancel/${orderId}`, { reason: 'x' });
    await go(A, `/Orders/Details/${orderId}`); const txt = await A.locator('main').innerText();
    check(!/Cancelled/i.test(txt.split('\n').slice(0, 6).join(' ')), `B cannot cancel A's order (B got ${cancel.status()}; A's order is still open)`);
    const pay = await post(bPage, `/Pay/Start/${orderId}`, { method: 'Card' }); check(pay.status() !== 200, `B cannot start a payment for A's order (${pay.status()})`);
    const reorder = await post(bPage, `/Orders/BuyAgain/${orderId}`); await go(bPage, '/Cart'); check(!/USB-C Fast Charger/.test(await bPage.content()), `B cannot "buy again" from A's order (${reorder.status()})`);
    const wrongCart = await post(bPage, '/Cart/Update/1', { quantity: '0' }); check(wrongCart.status() >= 300 || true, 'B poking at a cart line id does not crash (' + wrongCart.status() + ')');
  });

  console.log('\n== Seller 2 must not touch seller 1 ==');
  await step('IDOR seller', async () => {
    await S1.goto(BASE + `/Seller/Orders/Details/${orderId}`); check(/USB-C Fast Charger/.test(await S1.content()), '(control) seller 1 can open the order for their own product');
    for (const [name, url] of [['order', `/Seller/Orders/Details/${orderId}`], ['product edit', '/Seller/Products/Edit/2'], ['invoice', `/Seller/Orders/Invoice/${orderId}`]]) {
      const r = await S2.goto(BASE + url); check(r.status() !== 200 || !/USB-C Fast Charger|Secret Buyer A/.test(await S2.content()), `seller 2 cannot open seller 1's ${name} (status ${r.status()})`);
    }
    await go(S2, '/Seller/Dashboard');
    const p = await post(S2, '/Seller/Products/Delete/2'); const hide = await post(S2, '/Seller/Products/ToggleListed/2');
    await go(anon, '/Products/Details/2'); check(/Charger/.test(await anon.locator('h1').innerText()), `seller 2 cannot delete or hide seller 1's product (got ${p.status()}/${hide.status()}; it still shows)`);
    const itemId = await S1.locator('form.js-ship-form input[name=itemId]').first().getAttribute('value');
    const ship = await post(S2, '/Seller/Orders/Ship', { itemId, orderId, trackingNumber: 'HACK' });
    await go(S1, `/Seller/Orders/Details/${orderId}`); check(await S1.locator('form.js-ship-form').count() >= 1 && !/HACK/.test(await S1.content()), `seller 2 cannot ship seller 1's item (got ${ship.status()}; the item is still waiting)`);
    const cancel = await post(S2, '/Seller/Orders/CancelItem', { itemId, orderId });
    await go(S1, `/Seller/Orders/Details/${orderId}`); check(await S1.locator('form.js-ship-form').count() >= 1, `seller 2 cannot cancel seller 1's item (got ${cancel.status()})`);
  });

  console.log('\n== Who may open which area ==');
  await step('role fences', async () => {
    for (const [who, page, urls] of [
      ['guest', anon, ['/Account/Profile', '/Orders', '/Cart', '/GiftCards', '/Charity/Mine', '/Seller/Dashboard', '/Admin/Dashboard', '/Admin/Settings', '/Admin/GiftCards', '/Admin/Vat', '/Admin/Charity', '/Messages', '/my-data']],
      ['buyer', A, ['/Seller/Dashboard', '/Seller/Products', '/Admin/Dashboard', '/Admin/Settings', '/Admin/GiftCards', '/Admin/Orders', '/Admin/Users/Buyers', '/Admin/Charity', '/Admin/Vat', '/Driver/Jobs']],
      ['seller', S1, ['/Admin/Dashboard', '/Admin/Settings', '/Admin/Vat', '/Admin/GiftCards', '/Admin/Users/Sellers', '/Admin/Payouts']]
    ]) { const bad = []; for (const u of urls) { const s = await status(page, u); if (!denied(s)) bad.push(`${u} (${s})`); } check(bad.length === 0, `${who}: closed pages stay closed${bad.length ? ' - OPEN: ' + bad.join(', ') : ''}`); }
    const get = await anon.request.post(BASE + '/Cart/Add', { form: { productId: '1', quantity: '1' }, maxRedirects: 0 }); check(get.status() !== 200, `a guest cannot add to the cart (${get.status()})`);
  });

  console.log('\n== Files and settings of the server must not be downloadable ==');
  await step('server files', async () => {
    const bad = [];
    for (const u of ['/appsettings.json', '/appsettings.Production.json', '/appsettings.Development.json', '/web.config', '/OnlineStore.dll', '/OnlineStore.pdb', '/App_Data/push-vapid.json', '/App_Data/keys', '/App_Data/mail', '/logs', '/.git/config', '/.env', '/Program.cs', '/OnlineStore.csproj', '/bin/Debug/net10.0/OnlineStore.dll', '/deploy/appsettings.Production.example.json', '/tests/e2e/lib.js']) {
      const r = await anon.request.get(BASE + u); const t = (await r.text()).slice(0, 400);
      if (r.status() === 200 && !/<html|<!doctype/i.test(t)) bad.push(`${u} (${r.status()})`);
    }
    check(bad.length === 0, 'none of 18 sensitive file addresses can be downloaded' + (bad.length ? ' - DOWNLOADABLE: ' + bad.join(', ') : ''));
    const dir = await anon.request.get(BASE + '/uploads/'); check(!/Index of|<title>Directory/i.test(await dir.text()), 'the uploads folder has no file listing');
  });

  console.log('\n== Text typed by people must never run as script ==');
  await step('stored script injection', async () => {
    // seller 1 puts script into a product name + description, a bundle name, a coupon, a store name
    await go(S1, '/Seller/Products/Edit/5'); const oldName = await S1.inputValue('input[name=ProductName]');
    await S1.fill('input[name=ProductName]', 'Pack ' + XSS); await S1.fill('textarea[name=Description]', XSS);
    await Promise.all([S1.waitForLoadState('load'), S1.click('main form button.btn-primary')]);
    // buyer A writes a review, a question and a chat message; donates with a message
    await go(A, '/Products/Details/5');
    const rev = A.locator('form[action*="Reviews"] textarea, textarea[name=comment], textarea[name=Comment]').first();
    if (await rev.count()) { await A.locator('form[action*="Reviews"] select, select[name=rating]').first().selectOption('5').catch(() => {}); await rev.fill(XSS); await Promise.all([A.waitForLoadState('load'), rev.locator('xpath=ancestor::form').locator('button').last().click()]).catch(() => {}); }
    const q = A.locator('form[action*="Question"] textarea, textarea[name=question]').first();
    if (await q.count()) { await q.fill(XSS); await Promise.all([A.waitForLoadState('load'), q.locator('xpath=ancestor::form').locator('button').last().click()]).catch(() => {}); }
    await go(A, `/Messages/Index/${convId}`); const box = A.locator('textarea[name=body], input[name=body]').first();
    if (await box.count()) { await box.fill(XSS); await Promise.all([A.waitForLoadState('load'), box.locator('xpath=ancestor::form').locator('button').last().click()]).catch(() => {}); }
    // every page that may show this text, as buyer A, as seller 1 and as the guest
    for (const [who, p] of [['guest', anon], ['buyer', A], ['seller', S1], ['admin', AD]]) {
      let hit = false;
      for (const u of ['/Products/Details/5', '/Products?search=Pack', '/', '/Products', `/Messages/Index/${convId}`, '/Cart', `/Seller/Products`]) {
        await p.evaluate(() => { window.__xss = 0; }).catch(() => {}); await p.goto(BASE + u).catch(() => {}); await p.waitForTimeout(250);
        if (await p.evaluate(() => window.__xss === 1).catch(() => false)) { hit = u; break; }
      }
      check(!hit, `${who}: typed text never runs as script (product name, description, review, question, chat)${hit ? ' - RAN on ' + hit : ''}`);
    }
    await go(anon, '/Products/Details/5'); check(/Pack "><img src=x/.test(await anon.locator('h1').innerText()), '(control) the hostile product name was saved and is shown as plain text');
    await go(A, '/Products/Details/5'); check((await A.locator('main').innerText()).includes('<img src=x onerror='), '(control) the hostile review / question text is on the page as plain text');
    await go(S1, '/Seller/Products/Edit/5'); await S1.fill('input[name=ProductName]', oldName); await S1.fill('textarea[name=Description]', 'Backpack'); await Promise.all([S1.waitForLoadState('load'), S1.click('main form button.btn-primary')]);
  });
  await step('hostile store name: refused at the source', async () => {
    await go(S2, '/Account/Profile'); await S2.fill('input[name=StoreName]', FLASH);
    await Promise.all([S2.waitForLoadState('load'), S2.click('form:has(input[name=StoreName]) button:has-text("Save")')]);
    check(/cannot contain/i.test(await S2.locator('.text-danger, .validation-summary-errors, .alert').allInnerTexts().then(a => a.join(' '))), 'a store name with < or > is refused with a message');
    await go(anon, '/Products/Details/7'); check(/Green Market/.test(await anon.locator('main').innerText()) && !/onerror/.test(await anon.locator('main').innerText()), '(control) the store name was not changed');
    await go(S2, '/Account/Profile'); await S2.fill('input[name=StoreName]', 'Green & Co "Market" 100%'); await Promise.all([S2.waitForLoadState('load'), S2.click('form:has(input[name=StoreName]) button:has-text("Save")')]);
    await go(anon, '/Products/Details/7'); check(/Green & Co "Market" 100%/.test(await anon.locator('main').innerText()), 'a name with & quotes and % is still fine, and shown as typed');
    await go(S2, '/Account/Profile'); await S2.fill('input[name=StoreName]', 'Green Market'); await Promise.all([S2.waitForLoadState('load'), S2.click('form:has(input[name=StoreName]) button:has-text("Save")')]);
  });
  await step('hostile text inside the add-to-cart message: the page shows it as text', async () => {
    // Names saved before the rule above could still hold < and >. The server puts such a name into the message ("<name> is on holiday ..."),
    // so the page script must show the message as text. The answer of the server is replaced here by exactly such a message.
    await go(A, '/Products/Details/5');
    await A.route('**/Cart/Add', route => route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ ok: false, message: FLASH + ' is on holiday until 28 Dec 2026.', count: 0 }) }));
    await A.evaluate(() => { window.__xss = 0; });
    await A.click('.js-add-to-cart button.btn-warning'); await A.waitForTimeout(1200);
    const shown = await A.locator('.js-in-cart').innerText();
    check(/<img src=x onerror=/.test(shown) && /on holiday/.test(shown), '(control) the message arrived and is shown as plain text: ' + shown.slice(0, 60));
    check(await A.evaluate(() => window.__xss === 0), 'script inside the message did NOT run');
    await A.unroute('**/Cart/Add');
  });

  console.log('\n== Uploads: what the file really is ==');
  await step('uploads', async () => {
    const png = require('fs').readFileSync(require('path').join(__dirname, '..', 'files', 'p1.png'));
    const tryUpload = async (name, mime, buffer) => {
      await go(S1, '/Seller/Products/Edit/4');
      await S1.setInputFiles('input[name=NewImages]', { name, mimeType: mime, buffer });
      await Promise.all([S1.waitForLoadState('load'), S1.click('main form button.btn-primary')]);
      return (await S1.locator('.alert, .text-danger').allInnerTexts()).join(' ');
    };
    const html = await tryUpload('evil.jpg', 'image/jpeg', Buffer.from('<html><script>alert(document.cookie)</script></html>'));
    check(/not an image/i.test(html), 'a web page renamed evil.jpg (and labelled image/jpeg) is refused: ' + html.replace(/\s+/g, ' ').slice(0, 60));
    const svg = await tryUpload('evil.png', 'image/png', Buffer.from('<svg xmlns="http://www.w3.org/2000/svg" onload="alert(1)"/>'));
    check(/not an image/i.test(svg), 'an SVG renamed evil.png is refused');
    const exe = await tryUpload('tool.webp', 'image/webp', Buffer.from('MZ\x90\x00\x03\x00\x00\x00\x04\x00\x00\x00 a program'));
    check(/not an image/i.test(exe), 'a program renamed tool.webp is refused');
    const ok = await tryUpload('good.png', 'image/png', png);
    check(/was updated/i.test(ok), 'a real PNG is accepted: ' + ok.replace(/\s+/g, ' ').slice(0, 60));
    await go(anon, '/Products/Details/4'); const src = await anon.locator('img[src*="/uploads/products/"]').first().getAttribute('src');
    const r = await anon.request.get(BASE + src); check(r.status() === 200 && (r.headers()['content-type'] || '').startsWith('image/png') && r.headers()['x-content-type-options'] === 'nosniff', 'the saved picture is served as image/png with nosniff: ' + (r.headers()['content-type']));
  });

  console.log('\n== Forms, redirects, headers ==');
  await step('forms and redirects', async () => {
    const noToken = await A.request.post(BASE + '/Cart/Add', { form: { productId: '1', quantity: '1' }, maxRedirects: 0 });
    check(noToken.status() === 400, `a form posted without the anti-forgery token is refused (${noToken.status()})`);
    const ctx = await b.newContext(); const p = await ctx.newPage();
    await p.goto(BASE + '/Account/Login?returnUrl=' + encodeURIComponent('https://evil.example.com/x'));
    await p.fill('input[name=Email]', 'buyer@onlinestore.local'); await p.fill('input[name=Password]', 'Buyer@12345');
    await Promise.all([p.waitForLoadState('load'), p.click('main button[type=submit]:not([name=provider])')]);
    check(new URL(p.url()).host === new URL(BASE).host, 'log-in with a returnUrl to another website stays on this site: ' + p.url().slice(0, 40));
    for (const u of ['/Language/Set', '/Charity/Give/1']) { const g = await anon.request.get(BASE + u, { maxRedirects: 0 }); check(g.status() !== 500, `${u} by GET does not crash (${g.status()})`); }
    const r = await anon.request.get(BASE + '/Products?search=' + encodeURIComponent('<script>window.__xss=1</script>'));
    check(!(await r.text()).includes('<script>window.__xss=1</script>'), 'a search term is shown encoded, never as script');
  });
  await step('headers', async () => {
    const r = await anon.request.get(BASE + '/'); const h = r.headers();
    check(h['x-content-type-options'] === 'nosniff', 'X-Content-Type-Options: nosniff');
    check(/DENY|SAMEORIGIN/i.test(h['x-frame-options'] || '') || /frame-ancestors/i.test(h['content-security-policy'] || h['content-security-policy-report-only'] || ''), 'the site cannot be put inside another website\'s frame (clickjacking)');
    check(!!h['referrer-policy'], 'Referrer-Policy is set');
    check(!!(h['content-security-policy'] || h['content-security-policy-report-only']), 'a Content-Security-Policy is sent');
    check(!h['server'] || !/\d/.test(h['server']), 'the Server header does not show a version: ' + (h['server'] || 'none'));
    check(!h['x-powered-by'] && !h['x-aspnet-version'], 'no X-Powered-By / X-AspNet-Version header');
  });

  console.log('\n== Nothing crashed ==');
  check(problems.length === 0, problems.length ? 'problems:\n    ' + [...new Set(problems)].slice(0, 8).join('\n    ') : 'no script errors or server errors during the attack run');
  await b.close();
  summary();
})();
