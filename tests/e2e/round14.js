// Round 14: follow a store, wishlist price-drop e-mails, "Buy again".
// Start the app on a fresh database with ShopperAlerts__IntervalSeconds=3 so store news and price drops are looked for every few seconds.
const { chromium, BASE, login, check, summary } = require('./lib');
const { execSync } = require('child_process');
const fs = require('fs'), path = require('path');
const sql = q => execSync(`${__dirname}/sql.sh "${q}"`).toString().trim();
const sleep = ms => new Promise(r => setTimeout(r, ms));
const submit = (p, sel) => Promise.all([p.waitForLoadState('load'), p.click(sel)]);
const alertText = async p => (await p.locator('.alert').allInnerTexts()).join(' | ');
const MAIL = process.env.MAIL_DIR || path.join(__dirname, '../../App_Data/mail');
const readMails = () => fs.existsSync(MAIL) ? fs.readdirSync(MAIL).sort((x, y) => fs.statSync(path.join(MAIL, x)).mtimeMs - fs.statSync(path.join(MAIL, y)).mtimeMs).map(f => {
  const raw = fs.readFileSync(path.join(MAIL, f), 'utf8'); const [head, ...body] = raw.split(/\r?\n\r?\n/);
  const text = /base64/i.test(head) ? Buffer.from(body.join('').replace(/\s+/g, ''), 'base64').toString('utf8') : body.join('\n');
  return head + '\n' + text;
}) : [];
const buyerMails = since => readMails().slice(since).filter(m => /^To:.*buyer@onlinestore\.local/mi.test(m));
async function waitFor(fn, ms = 15000) { const end = Date.now() + ms; while (Date.now() < end) { if (await fn()) return true; await sleep(500); } return false; }
const clearCart = email => sql(`DELETE ci FROM CartItems ci JOIN Carts c ON c.CartId=ci.CartId JOIN AspNetUsers u ON u.Id=c.BuyerId WHERE u.Email='${email}'`);
const cartQty = id => +sql(`SELECT ISNULL(SUM(ci.Quantity),0) FROM CartItems ci JOIN Carts c ON c.CartId=ci.CartId JOIN AspNetUsers u ON u.Id=c.BuyerId WHERE u.Email='buyer@onlinestore.local' AND ci.ProductId=${id}`);
// Pretend 21 hours went by since the last news e-mail: that e-mail and everything that happened before it move 21 hours back.
const rewindFollow = () => sql("DECLARE @t datetime2 = (SELECT MAX(LastNotifiedAtUtc) FROM StoreFollows); "
  + "UPDATE Products SET CreatedAtUtc=DATEADD(hour,-21,CreatedAtUtc) WHERE CreatedAtUtc<=@t; "
  + "UPDATE Products SET ApprovalCheckedAtUtc=DATEADD(hour,-21,ApprovalCheckedAtUtc) WHERE ApprovalCheckedAtUtc<=@t; "
  + "UPDATE Products SET SaleSetAtUtc=DATEADD(hour,-21,SaleSetAtUtc) WHERE SaleSetAtUtc<=@t; "
  + "UPDATE StoreFollows SET CreatedAtUtc=DATEADD(hour,-21,CreatedAtUtc), LastNotifiedAtUtc=DATEADD(hour,-21,LastNotifiedAtUtc) WHERE LastNotifiedAtUtc IS NOT NULL");
async function setSale(SP, id, price) {
  await SP.goto(BASE + `/Seller/Products/Edit/${id}`);
  const d = new Date(); d.setDate(d.getDate() + 5);
  await SP.fill('#SalePrice', price); await SP.fill('#SaleEndsOn', d.toLocaleDateString('en-CA'));
  await submit(SP, 'main form button.btn-primary');
}

(async () => {
  const b = await chromium.launch();
  sql("UPDATE AspNetUsers SET SellerGuideWatched=99, DriverGuideWatched=99, BuyerGuideWatched=99");
  const admin = await login(b, 'admin'); const AP = admin.page; AP.on('dialog', d => d.accept());
  const seller = await login(b, 'seller'); const SP = seller.page;
  const buyer = await login(b, 'buyer'); const BP = buyer.page;
  const anon = await (await b.newContext()).newPage();
  const tech = sql("SELECT Id FROM AspNetUsers WHERE Email='seller@onlinestore.local'");
  clearCart('buyer@onlinestore.local');

  console.log('1. Follow a store');
  await anon.goto(BASE + '/Products?sellerId=' + tech);
  check(await anon.locator('.js-follow-login').count() === 1, 'guest sees "Follow" (asks to log in)');
  check((await anon.locator('.js-followers').innerText()).includes('0 follower'), 'store page shows 0 followers');
  await BP.goto(BASE + '/Products?sellerId=' + tech);
  await submit(BP, '.js-follow-btn');
  check((await alertText(BP)).includes('You follow TechHub Phnom Penh now.'), 'buyer follows the store');
  check(await BP.locator('.js-following').count() === 1 && (await BP.locator('.js-followers').innerText()).includes('1 follower'), 'button shows "Following" and 1 follower');
  await BP.goto(BASE + '/Products/Details/1');
  check(await BP.locator('.js-following').count() === 1, 'product page shows "Following" too');
  check(await BP.locator('.js-nav-follows').count() === 1, 'buyer menu has "Stores I follow"');
  await BP.goto(BASE + '/Follows');
  check(await BP.locator('.js-follow-row').count() === 1, '"Stores I follow" lists the store');
  await SP.goto(BASE + '/Seller/Dashboard');
  check((await SP.locator('.js-dashboard-followers').innerText()).includes('1 follower'), 'seller dashboard shows 1 follower');
  await SP.goto(BASE + '/Products?sellerId=' + tech);
  check(await SP.locator('.js-follow-btn').count() === 0, 'a seller can\'t follow (no button)');
  let m0 = readMails().length;
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('News from')), 'no news, no e-mail');
  // The store adds a product: it waits for approval, so no news yet.
  await SP.goto(BASE + '/Seller/Products/Create');
  await SP.fill('#ProductName', 'Follow Test Speaker'); await SP.fill('#Price', '35.00'); await SP.fill('#Stock', '9');
  await SP.selectOption('#CategoryId', { index: 1 });
  await submit(SP, 'main form button.btn-primary');
  const spk = sql("SELECT ProductId FROM Products WHERE ProductName='Follow Test Speaker'");
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('News from')), 'a product waiting for approval is not news yet');
  await AP.goto(BASE + '/Admin/Products/Approvals');
  await submit(AP, `.js-approval-card[data-id="${spk}"] .js-approve`);
  check(sql(`SELECT Approval FROM Products WHERE ProductId=${spk}`) === 'Approved', 'admin approves the new product');
  check(await waitFor(() => buyerMails(m0).some(m => m.includes('News from TechHub Phnom Penh') && m.includes('Follow Test Speaker'))), 'follower gets "News from TechHub Phnom Penh" with the new product');
  const news = buyerMails(m0).find(m => m.includes('News from'));
  check(news.includes('New products:') && news.includes('Follow Test Speaker – $35.00') && !news.includes('Wireless Earbuds Pro'), 'e-mail lists only the new product, with its price');
  // A sale the same day waits (at most one e-mail a day per store).
  m0 = readMails().length;
  await setSale(SP, 2, '19.90');
  check(sql('SELECT CASE WHEN SaleSetAtUtc IS NOT NULL THEN 1 ELSE 0 END FROM Products WHERE ProductId=2') === '1', 'setting a sale price records when it was set');
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('News from')), 'second news the same day waits (one e-mail a day)');
  rewindFollow();
  check(await waitFor(() => buyerMails(m0).some(m => m.includes('On sale now:'))), 'next day: e-mail "On sale now"');
  const sale = buyerMails(m0).find(m => m.includes('On sale now:'));
  check(sale.includes('now $19.90 (was $24.50)') && !sale.includes('Follow Test Speaker'), 'sale e-mail shows new and old price, and not the product already sent');
  // Closed store: news waits.
  m0 = readMails().length;
  sql("UPDATE AspNetUsers SET HolidayFrom=CAST(GETDATE() AS date), HolidayUntil=DATEADD(day,2,CAST(GETDATE() AS date)) WHERE Email='seller@onlinestore.local'");
  await setSale(SP, 3, '49.00');
  rewindFollow();
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('News from')), 'no news e-mails while the store is on holiday');
  sql("UPDATE AspNetUsers SET HolidayFrom=NULL, HolidayUntil=NULL WHERE Email='seller@onlinestore.local'");
  check(await waitFor(() => buyerMails(m0).some(m => m.includes('News from') && m.includes('now $49.00 (was $59.00)'))), 'when the store is open again, the news is sent');
  await BP.goto(BASE + '/Follows');
  await submit(BP, '.js-unfollow');
  check((await alertText(BP)).includes("You don't follow TechHub Phnom Penh any more.") && await BP.locator('.js-no-follows').count() === 1, 'buyer stops following');
  check(sql('SELECT COUNT(*) FROM StoreFollows') === '0', 'the follow is removed');
  sql('UPDATE Products SET SalePrice=NULL, SaleEndsAtUtc=NULL, SaleSetAtUtc=NULL WHERE ProductId IN (2,3)');

  console.log('2. Price-drop e-mails');
  await BP.goto(BASE + '/Products/Details/3');
  await BP.click('.js-wish-text'); await sleep(800);
  await BP.goto(BASE + '/Products/Details/4');
  await BP.click('.js-wish-text'); await sleep(800);
  check(sql("SELECT COUNT(*) FROM WishlistItems w JOIN AspNetUsers u ON u.Id=w.UserId WHERE u.Email='buyer@onlinestore.local' AND w.ProductId IN (3,4)") === '2', 'buyer saves two products to the wishlist');
  await BP.goto(BASE + '/Wishlist');
  check((await BP.locator('.js-price-alert-note').innerText()).includes('5% cheaper'), 'wishlist page says we e-mail when prices drop');
  await BP.goto(BASE + '/Account/Profile');
  check(await BP.locator('.js-price-alerts').isChecked(), 'profile: price-drop e-mails on by default');
  m0 = readMails().length;
  sql('UPDATE Products SET Price=58.00 WHERE ProductId=3');   // 1.7% less
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('Price dropped')), 'a small change (under 5%) sends nothing');
  await setSale(SP, 3, '49.00');
  check(await waitFor(() => buyerMails(m0).some(m => m.includes('Price dropped:'))), 'sale price 15% lower: buyer gets "Price dropped"');
  const drop = buyerMails(m0).find(m => m.includes('Price dropped:'));
  check(drop.includes('now $49.00 (was $59.00)'), 'e-mail shows the new and the old price');
  check(sql("SELECT LastAlertPrice FROM WishlistItems WHERE ProductId=3") === '49.00', 'the price told is remembered');
  m0 = readMails().length;
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('Price dropped')), 'no second e-mail for the same price');
  await setSale(SP, 3, '48.00');
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('Price dropped')), 'only 2% lower than the last e-mail: nothing');
  sql('UPDATE Products SET SalePrice=44.00 WHERE ProductId=3; UPDATE Products SET Price=39.99 WHERE ProductId=4');
  check(await waitFor(() => buyerMails(m0).some(m => m.includes('2 items in your wishlist are cheaper now'))), 'two lower prices at once: one e-mail "2 items … cheaper"');
  const two = buyerMails(m0).find(m => m.includes('2 items in your wishlist'));
  check(two.includes('now $44.00 (was $49.00)') && two.includes('now $39.99 (was $49.99)'), 'it lists both, each against the last price told');
  await BP.goto(BASE + '/Account/Profile');
  await BP.uncheck('.js-price-alerts'); await submit(BP, 'main button.btn-primary:has-text("Save changes")');
  check(sql("SELECT PriceAlertsOff FROM AspNetUsers WHERE Email='buyer@onlinestore.local'") === '1', 'buyer switches price-drop e-mails off');
  m0 = readMails().length;
  sql('UPDATE Products SET SalePrice=30.00 WHERE ProductId=3');
  await sleep(5000);
  check(!buyerMails(m0).some(m => m.includes('Price dropped') || m.includes('cheaper now')), 'switched off: no e-mail');
  sql("UPDATE AspNetUsers SET PriceAlertsOff=0 WHERE Email='buyer@onlinestore.local'");
  sql('UPDATE Products SET SalePrice=NULL, SaleEndsAtUtc=NULL, Price=59.00 WHERE ProductId=3; UPDATE Products SET Price=49.99 WHERE ProductId=4');

  console.log('3. Buy again');
  clearCart('buyer@onlinestore.local');
  await BP.goto(BASE + '/Orders');
  check(await BP.locator('.js-buy-again').count() === +sql("SELECT COUNT(*) FROM Orders o JOIN AspNetUsers u ON u.Id=o.BuyerId WHERE u.Email='buyer@onlinestore.local'"), '"Buy again" on every order in My orders');
  await BP.goto(BASE + '/Orders/Details/1');
  await submit(BP, '.js-buy-again');
  check(BP.url().endsWith('/Cart') && (await alertText(BP)).includes('2 item(s) from order'), 'order with 2 items: both go back in the cart');
  check(cartQty(1) === 1 && cartQty(8) === 1, 'same products and quantities as the order');
  clearCart('buyer@onlinestore.local');
  sql('UPDATE Products SET Stock=1 WHERE ProductId=7');
  await BP.goto(BASE + '/Orders/Details/2');
  await submit(BP, '.js-buy-again');
  check(cartQty(7) === 1 && (await alertText(BP)).includes('only 1 in stock, so 1 added'), 'not enough stock: adds what is left and says so');
  clearCart('buyer@onlinestore.local');
  sql('UPDATE Products SET Stock=0 WHERE ProductId=8');
  await BP.goto(BASE + '/Orders/Details/1');
  await submit(BP, '.js-buy-again');
  const a1 = await alertText(BP);
  check(cartQty(1) === 1 && cartQty(8) === 0 && a1.includes('Mondulkiri Coffee 500g: sold out'), 'sold-out item is skipped, the rest is added');
  clearCart('buyer@onlinestore.local');
  sql('UPDATE Products SET IsActive=0 WHERE ProductId=1');
  await BP.goto(BASE + '/Orders/Details/1');
  await submit(BP, '.js-buy-again');
  const a2 = await alertText(BP);
  check(a2.includes('Nothing could be added to your cart.') && a2.includes('Wireless Earbuds Pro: no longer sold'), 'nothing can be added: says why for each item');
  sql('UPDATE Products SET IsActive=1 WHERE ProductId=1; UPDATE Products SET Stock=25 WHERE ProductId=8; UPDATE Products SET Stock=58 WHERE ProductId=7');
  sql("UPDATE AspNetUsers SET HolidayFrom=CAST(GETDATE() AS date), HolidayUntil=CAST(GETDATE() AS date) WHERE Email='seller@onlinestore.local'");
  await BP.goto(BASE + '/Orders/Details/1');
  await submit(BP, '.js-buy-again');
  check(cartQty(1) === 0 && cartQty(8) === 1 && (await alertText(BP)).includes('is on holiday'), 'item from a store on holiday is skipped');
  sql("UPDATE AspNetUsers SET HolidayFrom=NULL, HolidayUntil=NULL WHERE Email='seller@onlinestore.local'");
  await BP.goto(BASE + '/Orders/Details/1');
  await BP.evaluate(() => { document.querySelector('form:has(.js-buy-again)').action = '/Orders/BuyAgain/99999'; });
  const [resp] = await Promise.all([BP.waitForNavigation(), BP.click('.js-buy-again')]);
  check(resp.status() === 404, 'someone else\'s or unknown order can\'t be bought again (404)');
  clearCart('buyer@onlinestore.local');

  console.log('4. Translations');
  await buyer.ctx.addCookies([{ name: '.AspNetCore.Culture', value: 'c=km|uic=km', url: BASE }]);
  await BP.goto(BASE + '/Follows');
  check(!(await BP.locator('h1').innerText()).includes('Stores I follow'), '"Stores I follow" is in Khmer');
  await BP.goto(BASE + '/Orders');
  check(!(await BP.locator('.js-buy-again').first().innerText()).includes('Buy again'), '"Buy again" is in Khmer');
  const zh = await b.newContext(); await zh.addCookies([{ name: '.AspNetCore.Culture', value: 'c=zh-Hans|uic=zh-Hans', url: BASE }]);
  const zp = await zh.newPage(); await zp.goto(BASE + '/Products?sellerId=' + tech);
  check(!(await zp.locator('.js-follow-login').innerText()).includes('Follow'), '"Follow" is in Chinese');

  await b.close();
  summary();
})();
