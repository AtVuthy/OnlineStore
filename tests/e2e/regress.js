const { chromium, BASE, login, check, summary } = require('./lib');
const { execSync } = require('child_process');
const sql = q => execSync(`${__dirname}/sql.sh "${q}"`).toString().trim();
const sleep = ms => new Promise(r => setTimeout(r, ms));
(async () => {
  const b = await chromium.launch();
  sql("UPDATE AspNetUsers SET SellerGuideWatched=99, DriverGuideWatched=99, BuyerGuideWatched=99");
  const techId = sql("SELECT Id FROM AspNetUsers WHERE Email='seller@onlinestore.local'");
  const by = await login(b, 'buyer'), se = await login(b, 'seller');
  await by.page.goto(BASE + '/Messages/With/' + techId + '?productId=2');
  await by.page.fill('.js-chat-input', 'Is this charger in stock?'); await by.page.keyboard.press('Enter'); await sleep(1200);
  await se.page.goto(BASE + '/Seller/Dashboard');
  check((await se.page.locator('.js-unread').first().innerText()).trim() === '1', 'seller unread 1 from buyer');
  await se.page.goto(BASE + '/Messages'); await se.page.click('.js-conv'); await se.page.waitForLoadState('load');
  await se.page.fill('.js-chat-input', 'Yes, 30 left.'); await se.page.keyboard.press('Enter'); await sleep(1200);
  check(await by.page.locator('.js-msg').count() === 2, 'buyer received reply live');
  await se.page.goto(BASE + '/Seller/Dashboard');
  check(await se.page.locator('.js-unread.d-none').count() >= 1, 'seller unread cleared');
  const pages = { buyer: ['/', '/Products', '/Cart', '/Orders', '/Wishlist', '/Messages', '/Guide'], seller: ['/Seller/Dashboard', '/Seller/Products', '/Seller/Orders', '/Seller/Earnings', '/Seller/Settings/Payments', '/Messages'],
    driver: ['/Driver/Jobs', '/Driver/Earnings', '/Driver/Profile', '/Messages'], admin: ['/Admin/Dashboard', '/Admin/Orders', '/Admin/Settings', '/Admin/Support', '/Admin/Conversations', '/Admin/Users/Sellers', '/Admin/Drivers', '/Admin/Settings/Watched?role=Driver'] };
  for (const [who, list] of Object.entries(pages)) {
    const u = await login(b, who);
    for (const c of ['en', 'km', 'zh-Hans']) {
      await u.ctx.addCookies([{ name: '.AspNetCore.Culture', value: `c=${c}|uic=${c}`, url: BASE }]);
      let bad = [];
      for (const p of list) { const r = await u.page.goto(BASE + p); if (r.status() !== 200 || u.page.url().includes('/Guide/Watch')) bad.push(p + ':' + r.status()); }
      check(bad.length === 0, `${who} pages in ${c} ${bad.join(' ')}`);
    }
  }
  await b.close(); summary();
})();
