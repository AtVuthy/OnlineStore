// Round 11: store games — lucky draws and prize wheels made by sellers, approved by the marketplace.
// Start the app on a fresh database with Giveaways__IntervalSeconds=3 so entries and draws happen within seconds.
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
const pad = n => String(n).padStart(2, '0');
const localDate = d => `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}`;
const days = n => { const d = new Date(); d.setDate(d.getDate() + n); return localDate(d); };
async function loginAs(b, email, pw) {
  const ctx = await b.newContext(); const page = await ctx.newPage();
  await page.goto(BASE + '/Account/Login');
  await page.fill('input[name=Email]', email); await page.fill('input[name=Password]', pw);
  await Promise.all([page.waitForLoadState('load'), page.click('main button[type=submit]:not([name=provider])')]);
  return { ctx, page };
}
const status = async (p, url) => { const r = await p.goto(BASE + url); return p.url().includes('AccessDenied') ? 403 : p.url().includes('/Account/Login') ? 401 : r.status(); };
const clearCart = email => sql(`DELETE ci FROM CartItems ci JOIN Carts c ON c.CartId=ci.CartId JOIN AspNetUsers u ON u.Id=c.BuyerId WHERE u.Email='${email}'`);
async function addToCart(P, id) { await P.goto(BASE + '/Products/Details/' + id); await P.click('.js-add-to-cart button.btn-warning'); await sleep(800); }
async function placeOrder(P) {
  await P.goto(BASE + '/Checkout');
  await P.fill('input[name=Phone]', '012345678').catch(() => {});
  await P.fill('textarea[name=ShippingAddress], input[name=ShippingAddress]', 'Street 1, Phnom Penh').catch(() => {});
  if (!(await P.locator('select[name=Province]').inputValue())) await P.selectOption('select[name=Province]', 'Phnom Penh');
  await P.check('#payCod'); await P.check('#Confirm');
  await Promise.all([P.waitForURL(/Orders\/Details/), P.click('main form button[type=submit].btn-warning')]);
  return P.url().match(/Details\/(\d+)/)[1];
}
const deliver = id => sql(`UPDATE OrderItems SET FulfilmentStatus='Delivered', DeliveredAtUtc=GETUTCDATE() WHERE OrderId=${id}; UPDATE Orders SET Status='Delivered' WHERE OrderId=${id}`);
async function waitFor(fn, ms = 15000) { const end = Date.now() + ms; while (Date.now() < end) { if (await fn()) return true; await sleep(500); } return false; }
// Fills the prize lines of the seller's game form: [type, value, productId, quantity, weight]
async function setPrizes(P, rows) {
  for (let i = 0; i < 8; i++) {
    const r = rows[i] || ['', '', '', '1', '10'];
    await P.selectOption(`select[name="Prizes[${i}].Type"]`, r[0]);
    await P.fill(`input[name="Prizes[${i}].Value"]`, String(r[1]));
    await P.selectOption(`select[name="Prizes[${i}].ProductId"]`, String(r[2]));
    await P.fill(`input[name="Prizes[${i}].Quantity"]`, String(r[3]));
    if (await P.locator(`input[name="Prizes[${i}].Weight"][type=number]`).count()) await P.fill(`input[name="Prizes[${i}].Weight"]`, String(r[4] ?? 10));
  }
}
const gameId = P => P.url().match(/Details\/(\d+)/)[1];

(async () => {
  const b = await chromium.launch();
  sql("UPDATE AspNetUsers SET SellerGuideWatched=99, DriverGuideWatched=99, BuyerGuideWatched=99");
  const admin = await login(b, 'admin'); const AP = admin.page; AP.on('dialog', d => d.accept());
  const seller = await login(b, 'seller'); const SP = seller.page; SP.on('dialog', d => d.accept());
  const buyer = await login(b, 'buyer'); const BP = buyer.page;
  const support = await loginAs(b, 'support@onlinestore.local', 'Staff@12345');

  console.log('1. Seller makes a lucky draw');
  await SP.goto(BASE + '/Seller/Giveaways');
  check(await SP.locator('.js-no-games').count() === 1, 'seller sees "No games yet" and the menu link works');
  await SP.goto(BASE + '/Seller/Dashboard');
  check(await SP.locator('.js-nav-seller-games').count() === 1, '"Games & prizes" is in the seller menu');
  await SP.goto(BASE + '/Seller/Giveaways'); await submit(SP, '.js-new-draw');
  check(await SP.locator('input[name="Prizes[0].Weight"][type=number]').count() === 0, 'lucky draw form has no "chance" column');
  check(!(await SP.locator('select[name="Prizes[0].Type"] option').allTextContents()).includes('Try again'), 'lucky draw cannot have "Try again"');
  await SP.fill('#Title', 'December lucky draw');
  await SP.fill('#StartsOn', days(0)); await SP.fill('#EndsOn', days(-1));
  await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('last day must be on or after the first day'), 'last day before first day is refused');
  await SP.fill('#EndsOn', days(80)); await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('62 days'), 'a game longer than 62 days is refused');
  await SP.fill('#EndsOn', days(20));
  await setPrizes(SP, []); await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('at least one prize'), 'a game without prizes is refused');
  await setPrizes(SP, [['CouponPercent', '95', '', '1']]); await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('1% and 90%'), 'a 95% coupon is refused');
  await setPrizes(SP, [['CouponAmount', '10', '', '1']]);
  const mails0 = readMails().length;
  await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('was sent to the marketplace for approval'), 'valid lucky draw is sent for approval');
  const drawId = gameId(SP);
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${drawId}`) === 'Pending', 'new game waits for approval (Pending)');
  check((await SP.locator('.js-game-status').innerText()).includes('Waiting for approval'), 'seller sees "Waiting for approval"');
  check(readMails().slice(mails0).some(m => m.includes('Store game to approve') && m.includes('December lucky draw')), 'admins get an e-mail to check the game');

  console.log('2. Seller makes a prize wheel');
  await SP.goto(BASE + '/Seller/Giveaways/Create?kind=SpinWheel');
  check(await SP.locator('input[name="Prizes[0].Weight"][type=number]').count() === 1, 'wheel form has a "chance" column');
  await SP.fill('#Title', 'Spin after every order');
  await SP.selectOption('select[name="Prizes[3].Type"]', ''); await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('Try again'), 'a wheel without a "Try again" slot is refused');
  await SP.selectOption('select[name="Prizes[3].Type"]', 'Nothing'); await submit(SP, '.js-game-save');
  check((await alertText(SP)).includes('was sent to the marketplace for approval'), 'wheel with the suggested prizes is sent for approval');
  const wheelId = gameId(SP);
  check(sql(`SELECT COUNT(*) FROM GiveawayPrizes WHERE GiveawayId=${wheelId}`) === '4', 'wheel saved with 4 slots');
  check(await status(BP, '/Games/Details/' + wheelId) === 404, 'a game that is not approved has no public page');

  console.log('3. Marketplace approves or rejects');
  check(await status(support.page, '/Admin/Giveaways') === 403, 'staff member (Support only) cannot open store games');
  await AP.goto(BASE + '/Admin/Giveaways');
  check(await AP.locator('.js-game-row').count() === 2 && (await AP.locator('.js-pending-count').innerText()) === '2', '"To approve" lists both games');
  await AP.goto(BASE + '/Admin/Giveaways/Details/' + drawId);
  await AP.evaluate(() => document.querySelector('#rejectNote').removeAttribute('required'));
  await submit(AP, '.js-reject');
  check((await alertText(AP)).includes('Please write why'), 'reject without a reason is refused');
  await AP.fill('#rejectNote', 'Please describe how the winners are told.');
  const mails1 = readMails().length;
  await submit(AP, '.js-reject');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${drawId}`) === 'Rejected', 'admin rejects the lucky draw');
  check(readMails().slice(mails1).some(m => m.includes('Your game was not approved') && m.includes('how the winners are told')), 'seller gets an e-mail with the reason');
  await SP.goto(BASE + '/Seller/Giveaways/Details/' + drawId);
  check((await SP.locator('.js-review-note').innerText()).includes('how the winners are told'), 'seller sees the reason on the game page');
  await submit(SP, '.js-game-edit');
  await SP.fill('#Description', 'Winners are picked at random and told by e-mail.');
  await submit(SP, '.js-game-save');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${drawId}`) === 'Pending', 'after the fix the game waits for approval again');
  await AP.goto(BASE + '/Admin/Giveaways/Details/' + drawId);
  const mails2 = readMails().length;
  await submit(AP, '.js-approve');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${drawId}`) === 'Approved', 'admin approves the lucky draw');
  check(readMails().slice(mails2).some(m => m.includes('Your game was approved')), 'seller gets an "approved" e-mail');
  await AP.goto(BASE + '/Admin/Giveaways/Details/' + wheelId);
  check((await AP.locator('.js-points-note').innerText()).includes('paid by the marketplace'), 'approval page says points prizes are paid by the marketplace');
  await submit(AP, '.js-approve');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${wheelId}`) === 'Approved', 'admin approves the wheel');
  await SP.goto(BASE + '/Seller/Giveaways/Details/' + wheelId);
  check(await SP.locator('.js-game-edit').count() === 0, 'an approved game cannot be edited');

  console.log('4. Buyers see the games');
  await BP.goto(BASE + '/Products?sellerId=' + sql("SELECT Id FROM AspNetUsers WHERE Email='seller@onlinestore.local'"));
  check(await BP.locator('.js-store-game').count() === 2, 'store page shows both running games');
  await BP.goto(BASE + '/Products/Details/2');
  check(await BP.locator('.js-store-game').count() === 2, 'product page links to the store\'s games');
  await BP.goto(BASE + '/Products/Details/1');
  const anon = await (await b.newContext()).newPage();
  check(await status(anon, '/Games/Details/' + drawId) === 200, 'public game page opens without logging in');
  check(await anon.locator('.js-game-timer[data-countdown]').count() === 1 && await anon.locator('.js-prize').count() === 1, 'public page shows the countdown and the prizes');
  check(await status(anon, '/Games') === 401, '"My games" needs a buyer login');

  console.log('5. Delivered orders give entries and spins');
  clearCart('buyer@onlinestore.local'); await addToCart(BP, 2);
  const mails3 = readMails().length;
  const order1 = await placeOrder(BP); deliver(order1);
  check(await waitFor(() => sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE OrderId=${order1}`) === '2'), 'one delivered order = one lucky-draw entry + one spin');
  await sleep(1500);
  check(readMails().slice(mails3).some(m => m.includes('You have a free spin from TechHub')), 'buyer gets a "free spin" e-mail');
  check(readMails().slice(mails3).some(m => m.includes('You are in the lucky draw of TechHub')), 'buyer gets a "you are in the lucky draw" e-mail');
  await sleep(4000);
  check(sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE OrderId=${order1}`) === '2', 'the same order is not counted twice');
  await BP.goto(BASE + '/Games');
  check((await BP.locator('.js-spins-badge').innerText()) === '1', 'menu shows 1 spin waiting');
  check(await BP.locator('.js-wheel-card').count() === 1 && await BP.locator('.prize-wheel-label').count() === 4, 'My games shows the wheel with 4 slots');
  check((await BP.locator('.js-draw').innerText()).includes('1 of 1'), 'My games shows the lucky draw entry');
  // Only the points slot can come up, so the result is known.
  sql(`UPDATE GiveawayPrizes SET Weight=0 WHERE GiveawayId=${wheelId} AND Type<>'Points'`);
  const pts0 = Number(sql("SELECT ISNULL(SUM(t.Points),0) FROM PointsTransactions t JOIN AspNetUsers u ON u.Id=t.UserId WHERE u.Email='buyer@onlinestore.local'"));
  await BP.click('.js-spin');
  await BP.waitForSelector('.js-win, .js-lose, .alert-danger', { timeout: 10000 });
  check((await BP.locator('.js-spin-result').innerText()).includes('You won: 50 points'), 'spinning the wheel wins the prize');
  check(Number(sql("SELECT ISNULL(SUM(t.Points),0) FROM PointsTransactions t JOIN AspNetUsers u ON u.Id=t.UserId WHERE u.Email='buyer@onlinestore.local'")) === pts0 + 50, '50 points are added to the buyer');
  check(sql("SELECT COUNT(*) FROM PointsTransactions WHERE Reason='GiveawayPrize'") === '1', 'points are marked "Prize from a store game"');
  check(await BP.locator('.js-spin').isDisabled(), 'no spins left: the button is off');
  const entry1 = sql(`SELECT GiveawayEntryId FROM GiveawayEntries WHERE OrderId=${order1} AND GiveawayId=${wheelId}`);
  const again = await BP.evaluate(async id => { const t = document.querySelector('.js-af input').value; const r = await fetch('/Games/Spin', { method: 'POST', headers: { RequestVerificationToken: t, 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'id=' + id }); return [r.status, (await r.json()).error]; }, entry1);
  check(again[0] === 400 && again[1].includes('already used'), 'the same spin cannot be used twice');

  console.log('6. Quantity limit and coupon prizes');
  clearCart('buyer@onlinestore.local'); await addToCart(BP, 2);
  const order2 = await placeOrder(BP); deliver(order2);
  await waitFor(() => sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE OrderId=${order2}`) === '2');
  sql(`UPDATE GiveawayPrizes SET Quantity=1 WHERE GiveawayId=${wheelId} AND Type='Points'; UPDATE GiveawayPrizes SET Weight=40 WHERE GiveawayId=${wheelId} AND Type='Nothing'`);
  await BP.goto(BASE + '/Games'); await BP.click('.js-spin');
  await BP.waitForSelector('.js-win, .js-lose', { timeout: 10000 });
  check(await BP.locator('.js-lose').count() === 1, 'a prize that is all given away cannot come up again ("Try again")');
  clearCart('buyer@onlinestore.local'); await addToCart(BP, 2);
  const order3 = await placeOrder(BP); deliver(order3);
  await waitFor(() => sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE OrderId=${order3}`) === '2');
  sql(`UPDATE GiveawayPrizes SET Weight=CASE WHEN Type='CouponPercent' THEN 10 ELSE 0 END WHERE GiveawayId=${wheelId}`);
  await BP.goto(BASE + '/Games'); await BP.click('.js-spin');
  await BP.waitForSelector('.js-win', { timeout: 10000 });
  const code = (await BP.locator('.js-win code').innerText()).trim();
  check(/^WIN[A-Z2-9]{7}$/.test(code), 'coupon prize shows a personal code');
  check(sql(`SELECT CONCAT(c.Type,'|',CAST(c.Value AS int),'|',c.UsageLimit,'|',CASE WHEN c.OnlyForUserId=u.Id THEN 'me' ELSE 'other' END) FROM Coupons c JOIN AspNetUsers u ON u.Email='buyer@onlinestore.local' WHERE c.Code='${code}'`) === 'Percent|10|1|me', 'coupon: 10%, one use, only for the winner');
  await BP.goto(BASE + '/Games');
  check(await BP.locator('.js-my-prize').count() === 2 && (await BP.locator('.js-prize-code').innerText()) === code, '"Prizes you won" lists the prizes and the code');

  console.log('7. Prize codes are personal');
  const otherCtx = await b.newContext(); const OP = await otherCtx.newPage();
  const otherEmail = `gamer${Date.now()}@example.com`;
  await OP.goto(BASE + '/Account/Register');
  await OP.fill('#FullName', 'Second Buyer'); await OP.fill('#Email', otherEmail);
  await OP.fill('#Password', 'Gamer@12345'); await OP.fill('#ConfirmPassword', 'Gamer@12345');
  await OP.check('#AcceptTerms');   // Terms of Use and Privacy Policy
  await submit(OP, 'main form button[type=submit].btn-primary');
  sql(`UPDATE AspNetUsers SET BuyerGuideWatched=99 WHERE Email='${otherEmail}'`);
  await addToCart(OP, 2); await OP.goto(BASE + '/Cart');
  await OP.fill('input[name=code]', code); await submit(OP, 'form[action*=ApplyCoupon] button');
  check((await alertText(OP)).includes('not valid'), 'another buyer cannot use the winner\'s code');
  await addToCart(BP, 2); await BP.goto(BASE + '/Cart');
  await BP.fill('input[name=code]', code); await submit(BP, 'form[action*=ApplyCoupon] button');
  check(await BP.locator('.js-applied-coupon').count() === 1 && await BP.locator('.js-coupon-error').count() === 0, 'the winner can use the code');
  clearCart('buyer@onlinestore.local');

  console.log('8. Lucky draw picks the winner');
  sql(`UPDATE Giveaways SET EndsAtUtc=DATEADD(second,-1,GETUTCDATE()) WHERE GiveawayId=${drawId}`);
  const mails4 = readMails().length;
  check(await waitFor(() => sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${drawId}`) === 'Drawn'), 'when the last day ends, the winners are picked automatically');
  check(sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE GiveawayId=${drawId} AND PrizeId IS NOT NULL`) === '1', 'one winner for one prize');
  check(sql(`SELECT COUNT(*) FROM GiveawayEntries WHERE GiveawayId=${drawId} AND UsedAtUtc IS NULL`) === '0', 'all entries are closed after the draw');
  await sleep(1500);
  check(readMails().slice(mails4).some(m => m.includes('You won: $10.00 off coupon')), 'winner gets a "You won" e-mail');
  check(readMails().slice(mails4).some(m => m.includes('Winners picked: December lucky draw')), 'seller gets a "winners picked" e-mail');
  await anon.goto(BASE + '/Games/Details/' + drawId);
  check((await anon.locator('.js-winner').innerText()).includes('D*** B.') && !(await anon.locator('.js-winners').innerText()).includes('Buyer'), 'public page shows the winner with the name hidden');
  await SP.goto(BASE + '/Seller/Giveaways/Details/' + drawId);
  check((await SP.locator('.js-winner').innerText()).includes('WIN'), 'seller sees the winner and the coupon code');

  console.log('9. Free product prizes');
  await SP.goto(BASE + '/Seller/Giveaways/Create?kind=LuckyDraw');
  await SP.fill('#Title', 'Gift draw'); await SP.fill('#StartsOn', days(0)); await SP.fill('#EndsOn', days(5));
  await setPrizes(SP, [['FreeProduct', '', '5', '1'], ['FreeProduct', '', '4', '1']]);
  await submit(SP, '.js-game-save');
  const giftId = gameId(SP);
  await AP.goto(BASE + '/Admin/Giveaways/Details/' + giftId); await submit(AP, '.js-approve');
  clearCart('buyer@onlinestore.local'); await addToCart(BP, 2); const order4 = await placeOrder(BP); deliver(order4);
  clearCart(otherEmail); await addToCart(OP, 2); const order5 = await placeOrder(OP); deliver(order5);
  check(await waitFor(() => sql(`SELECT COUNT(DISTINCT BuyerId) FROM GiveawayEntries WHERE GiveawayId=${giftId}`) === '2'), 'both buyers are in the gift draw');
  sql("UPDATE Products SET Stock=0 WHERE ProductId=4");   // sold out before the draw → a coupon worth it instead
  sql(`UPDATE Giveaways SET EndsAtUtc=DATEADD(second,-1,GETUTCDATE()) WHERE GiveawayId=${giftId}`);
  check(await waitFor(() => sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${giftId}`) === 'Drawn'), 'gift draw is drawn');
  check(sql(`SELECT COUNT(DISTINCT BuyerId) FROM GiveawayEntries WHERE GiveawayId=${giftId} AND PrizeId IS NOT NULL`) === '2', 'two prizes go to two different buyers');
  const prizeOrder = sql(`SELECT PrizeOrderId FROM GiveawayEntries WHERE GiveawayId=${giftId} AND PrizeOrderId IS NOT NULL`);
  check(/^\d+$/.test(prizeOrder), 'free product: a prize order is made');
  check(sql(`SELECT CONCAT(CAST(o.TotalAmount AS decimal(9,2)),'|',i.UnitPrice,'|',LEFT(i.ProductName,2)) FROM Orders o JOIN OrderItems i ON i.OrderId=o.OrderId WHERE o.OrderId=${prizeOrder}`).startsWith('0.00|0.00|'), 'prize order costs $0');
  check(sql("SELECT Stock FROM Products WHERE ProductId=5") === '17', 'prize product stock goes down by one');
  check(sql(`SELECT CONCAT(c.Type,'|',c.Value) FROM GiveawayEntries e JOIN Coupons c ON c.Code=e.CouponCode WHERE e.GiveawayId=${giftId}`) === 'Fixed|49.99', 'sold-out prize: winner gets a coupon worth the product');
  await SP.goto(BASE + '/Seller/Giveaways/Details/' + giftId);
  check(await SP.locator(`.js-winner a[href*="/Seller/Orders/Details/${prizeOrder}"]`).count() === 1, 'seller sees the prize order to send');
  await SP.goto(BASE + '/Seller/Orders/Details/' + prizeOrder);
  check((await SP.content()).includes('🎁'), 'seller can open the prize order');
  sql("UPDATE Products SET Stock=3 WHERE ProductId=4");

  console.log('10. Stop and cancel');
  await AP.goto(BASE + '/Admin/Giveaways/Details/' + wheelId);
  await AP.fill('#stopNote', 'Prizes are not clear.');
  const mails5 = readMails().length;
  await submit(AP, '.js-stop');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${wheelId}`) === 'Stopped', 'admin stops a running game');
  check(readMails().slice(mails5).some(m => m.includes('Your game was stopped') && m.includes('Prizes are not clear')), 'seller gets an e-mail with the reason');
  await BP.goto(BASE + '/Products?sellerId=' + sql("SELECT Id FROM AspNetUsers WHERE Email='seller@onlinestore.local'"));
  check(await BP.locator('.js-store-game').count() === 0, 'a stopped game is no longer shown on the store page');
  await SP.goto(BASE + '/Seller/Giveaways/Create?kind=SpinWheel');
  await SP.fill('#Title', 'Wheel to cancel'); await SP.fill('#StartsOn', days(2)); await SP.fill('#EndsOn', days(9));
  await submit(SP, '.js-game-save');
  const cancelId = gameId(SP);
  await submit(SP, '.js-game-cancel');
  check(sql(`SELECT Status FROM Giveaways WHERE GiveawayId=${cancelId}`) === 'Cancelled', 'seller cancels a game that has not started');
  await AP.goto(BASE + '/Admin/Activity?section=Giveaways');
  check(await AP.locator('.js-activity-row[data-action=Approve]').count() === 3 && await AP.locator('.js-activity-row[data-action=Reject]').count() === 2 && await AP.locator('.js-activity-row[data-action=Stop]').count() === 1, 'approve / reject / stop are in the activity log');

  console.log('11. Translations');
  const km = await b.newContext(); await km.addCookies([{ name: '.AspNetCore.Culture', value: 'c=km|uic=km', url: BASE }]);
  const kp = await km.newPage();
  await kp.goto(BASE + '/Games/Details/' + drawId);
  check(!(await kp.locator('.js-game-hero').innerText()).includes('Every delivered order'), 'public game page is in Khmer');
  await seller.ctx.addCookies([{ name: '.AspNetCore.Culture', value: 'c=zh-Hans|uic=zh-Hans', url: BASE }]);
  await SP.goto(BASE + '/Seller/Giveaways');
  check(!(await SP.locator('h1').innerText()).includes('Games'), 'seller games page is in Chinese');
  await admin.ctx.addCookies([{ name: '.AspNetCore.Culture', value: 'c=km|uic=km', url: BASE }]);
  await AP.goto(BASE + '/Admin/Giveaways?tab=all');
  check(!(await AP.locator('h1').innerText()).includes('Store games'), 'admin store games page is in Khmer');

  await b.close();
  summary();
})();
