const { chromium, BASE, login, check, summary } = require('./lib');
(async () => {
  const b = await chromium.launch();
  const a = await login(b, 'admin');
  const r = await a.page.goto(BASE + '/Admin/Settings'); check(r.status() === 200, 'admin settings 200');
  check(await a.page.locator('.js-guide-row').count() === 3, '3 guide rows');
  const r2 = await a.page.goto(BASE + '/Admin/Support'); check(r2.status() === 200, 'admin support 200');
  const s = await login(b, 'seller');
  await s.page.goto(BASE + '/Seller/Products/Create');
  check(s.page.url().includes('/Guide/Watch'), 'seller gated to guide: ' + s.page.url());
  const d = await login(b, 'driver');
  await d.page.goto(BASE + '/Driver/Jobs');
  check(d.page.url().includes('/Guide/Watch'), 'driver gated');
  const by = await login(b, 'buyer');
  const r3 = await by.page.goto(BASE + '/Messages'); check(r3.status() === 200, 'buyer messages');
  const r4 = await d.page.goto(BASE + '/Messages/Support'); check(d.page.url().includes('/Messages/Index/'), 'driver support chat opens ' + d.page.url());
  await b.close(); summary();
})();
