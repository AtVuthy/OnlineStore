// Browser tests of the features added after the earlier test rounds, on the REAL site and a real SQL Server:
// pre-orders, bundles, gift cards, charity (one form), VAT, the DailyGo look, the installable app icons.
// It only uses the website itself (no database access), so it runs the same on a laptop and in GitHub Actions.
// Needs a NEW, empty database with the sample data (ASPNETCORE_ENVIRONMENT=Development), see tests/e2e/README.md.
const { chromium, BASE, login, check, summary } = require('../lib.js');

const problems = [];                       // anything the browser itself complains about, on any page
function watch(page, who) {
  page.on('pageerror', e => problems.push(`${who}: script error: ${e.message}`));
  page.on('console', m => { if (m.type() === 'error' && !/fonts\.(googleapis|gstatic)|favicon|ERR_(NAME|INTERNET|CONNECTION|TUNNEL)|Failed to load resource.*(40[34])/i.test(m.text())) problems.push(`${who}: console error: ${m.text().slice(0, 160)}`); });
  page.on('response', r => { if (r.status() >= 500) problems.push(`${who}: HTTP ${r.status()} ${r.url()}`); });
}
async function step(name, fn) {
  try { await fn(); } catch (e) { check(false, `${name} -> ${String(e.message || e).split('\n')[0].slice(0, 200)}`); }
}
const flash = async p => ((await p.locator('.alert').allInnerTexts()).join(' | ')).replace(/\s+/g, ' ');
const money = t => parseFloat((t.match(/\$([\d,]+\.\d\d)/) || [])[1]?.replace(',', '') ?? 'NaN');
const day = n => { const d = new Date(Date.now() + n * 864e5); return d.toISOString().slice(0, 10); };

(async () => {
  const b = await chromium.launch();
  const anon = await b.newPage(); watch(anon, 'guest');
  const admin = await login(b, 'admin'); const A = admin.page; watch(A, 'admin'); A.on('dialog', d => d.accept());
  const seller = await login(b, 'seller'); const S = seller.page; watch(S, 'seller'); S.on('dialog', d => d.accept());
  const buyer = await login(b, 'buyer'); const B = buyer.page; watch(B, 'buyer'); B.on('dialog', d => d.accept());
  const go = async (p, url) => { const r = await p.goto(BASE + url); return r.status(); };

  console.log('\n== Setup: guides off, VAT on, store registered ==');
  await step('admin settings', async () => {
    await go(A, '/Admin/Settings');
    for (const n of ['sellerGuideRequired', 'driverGuideRequired', 'buyerGuideRequired']) await A.uncheck(`[name=${n}][type=checkbox]`);
    await Promise.all([A.waitForLoadState('load'), A.click('.js-settings-form button[type=submit], .js-settings-form button.btn-primary')]);
    check(/saved/i.test(await flash(A)), 'guide settings saved');
    await go(A, '/Admin/Settings');
    await A.check('#vatEnabled'); await A.fill('#vatRatePercent', '10');
    await Promise.all([A.waitForLoadState('load'), A.click('.js-vat-save')]);
    check(/saved/i.test(await flash(A)), 'VAT switched on at 10%');
    await go(A, '/Admin/Settings');
    check(await A.isChecked('#vatEnabled') && (await A.inputValue('#vatRatePercent')) === '10', 'VAT setting is kept after reload');
  });

  console.log('\n== The look (guest) ==');
  await step('look', async () => {
    check(await go(anon, '/') === 200, 'home page loads');
    check(await anon.locator('.js-brand-hero').count() === 1 && await anon.locator('.js-trust-strip .trust-item').count() === 4, 'brand banner and the 4-item trust strip are there');
    check((await anon.locator('.navbar').evaluate(e => getComputedStyle(e).backgroundColor)) === 'rgb(37, 61, 48)', 'top bar is the dark brand green');
    check(await anon.locator('.navbar-brand img[src*="logo-mark-light.svg"]').count() === 1, 'logo mark in the top bar');
    check((await anon.locator('body').evaluate(e => getComputedStyle(e).fontFamily)).startsWith('Poppins'), 'body font is Poppins');
    check((await anon.locator('.btn-warning').first().evaluate(e => getComputedStyle(e).backgroundColor)) === 'rgb(244, 185, 66)', 'gold accent buttons');
    check((await anon.locator('.card').first().evaluate(e => getComputedStyle(e).backgroundColor)) === 'rgb(255, 255, 255)', 'cards are white');
    const m = await (await anon.request.get(BASE + '/manifest.webmanifest')).json();
    check(m.icons.length === 6 && m.theme_color === '#253D30', 'manifest: 6 icons and the brand colour');
    let ok = true; for (const i of m.icons) { const r = await anon.request.get(BASE + i.src); ok = ok && r.status() === 200 && (r.headers()['content-type'] || '').includes('image/png'); }
    check(ok, 'every manifest icon downloads as a PNG');
    // the top bar must not wrap at a laptop width
    for (const w of [1280, 1100]) { await anon.setViewportSize({ width: w, height: 700 }); await go(anon, '/'); check((await anon.locator('.navbar .container').evaluate(e => e.getBoundingClientRect().height)) < 80, `top bar stays on one line at ${w}px`); }
    await anon.setViewportSize({ width: 1280, height: 800 });
  });

  console.log('\n== Guests: public pages and who must log in ==');
  await step('guest pages', async () => {
    check(await go(anon, '/Charity') === 200 && await anon.locator('.js-no-campaigns').count() === 1, 'Charity page: no campaign yet');
    check(await go(anon, '/Charity/Details/9999') === 404 && await anon.locator('.js-not-found').count() === 1, 'unknown campaign: a friendly "page not found" page with status 404');
    check((await anon.request.get(BASE + '/Charity/Details/9999')).status() === 404, 'the same address for a script is a plain 404');
    await go(anon, '/GiftCards'); check(/Account\/Login/.test(anon.url()), 'gift cards need a login');
    await go(anon, '/Charity/Mine'); check(/Account\/Login/.test(anon.url()), 'My gifts needs a login');
    await go(anon, '/Admin/Charity'); check(/Account\/(Login|AccessDenied)/.test(anon.url()), 'admin charity is closed to guests');
    check((await anon.request.post(BASE + '/Charity/Give/1', { form: { amount: '5' }, maxRedirects: 0 })).status() >= 300, 'a guest cannot post a gift');
  });

  console.log('\n== Admin: make a charity campaign ==');
  let campaignId;
  await step('charity campaign', async () => {
    check(await go(A, '/Admin/Charity') === 200, 'admin charity page loads');
    await go(A, '/Admin/Charity/Create');
    await A.fill('#Title', 'Ten Cents for Angkor Hospital for Children (test)'); await A.fill('#Summary', 'Small gifts, big care.');
    await A.fill('#Story', 'Every child deserves to grow up healthy.'); await A.fill('#GoalAmount', '1000'); await A.fill('#NeededSupplies', 'Vitamins\nMasks');
    await Promise.all([A.waitForLoadState('load'), A.click('main form button.btn-primary')]);
    check(await A.locator('.js-campaign-row').count() === 1, 'campaign saved and listed');
    campaignId = (await A.locator('.js-campaign-row a[href*="Donations"]').first().getAttribute('href')).match(/Donations\/(\d+)/)[1];
    await go(anon, '/Charity'); check(await anon.locator('.js-campaign').count() === 1, 'it shows on the public Charity page');
    await go(anon, '/Charity/Details/' + campaignId); check(await anon.locator('.js-login-needed').count() === 1 && await anon.locator('.js-updates, .js-thanks').count() >= 1, 'guest sees the campaign and a log-in prompt, not the give form');
    // validation
    await go(A, '/Admin/Charity/Create'); await A.fill('#Title', 'Bad dates'); await A.fill('#StartsOn', day(5)); await A.fill('#EndsOn', day(1));
    await Promise.all([A.waitForLoadState('load'), A.click('main form button.btn-primary')]);
    check(/can't be before/i.test(await flash(A) + ' ' + await A.locator('.alert, .text-danger, .validation-summary-errors').allInnerTexts()), 'last day before first day is refused');
  });

  console.log('\n== Admin: make a gift card ==');
  let code;
  await step('gift card', async () => {
    check(await go(A, '/Admin/GiftCards') === 200, 'admin gift cards page loads');
    await A.click('details summary'); await A.fill('.js-issue-form #amount', '50');
    await Promise.all([A.waitForURL(/GiftCards\/Details/), A.click('.js-issue-form button.btn-primary')]);
    code = (await A.locator('h1.font-monospace').innerText()).trim();
    check(/^GC-[A-Z2-9]{4}(-[A-Z2-9]{4}){3}$/.test(code), 'card made with a good code: ' + code);
    check(money(await A.locator('.js-balance').innerText()) === 50, 'balance is $50.00');
    check(await A.locator('.js-entry').count() === 1, 'history has the first line');
  });

  console.log('\n== Seller: VAT, bundle, pre-order ==');
  await step('seller vat', async () => {
    check(await go(S, '/Seller/Vat') === 200, 'seller VAT page loads');
    await S.check('#registered'); await S.fill('#vatNumber', 'K001-900000001');
    await Promise.all([S.waitForLoadState('load'), S.click('.js-vat-form button.btn-primary')]);
    check(/saved/i.test(await flash(S)), 'store registered for VAT');
    await go(S, '/Seller/Vat'); check(await S.isChecked('#registered') && (await S.inputValue('#vatNumber')) === 'K001-900000001', 'registration and number are kept');
    await S.fill('#vatNumber', '');
    await Promise.all([S.waitForLoadState('load'), S.click('.js-vat-form button.btn-primary')]);
    check(/enter your VAT number/i.test(await flash(S)), 'registered without a number is refused');
    await go(S, '/Seller/Vat'); check((await S.inputValue('#vatNumber')) === 'K001-900000001', 'and nothing was lost');
  });
  await step('seller bundle', async () => {
    await go(S, '/Seller/Bundles/Create');
    await S.fill('#Name', 'Charger + Backpack'); await S.fill('#Price', '45');
    await S.selectOption('select[name="Rows[0].ProductId"]', '2'); await S.selectOption('select[name="Rows[1].ProductId"]', '5');
    await Promise.all([S.waitForLoadState('load'), S.click('main form button.btn-primary')]);
    check(await S.locator('.js-bundle-row').count() === 1, 'bundle (24.50 + 29.00 for 45.00) saved');
    await go(S, '/Seller/Bundles/Create'); await S.fill('#Name', 'Too dear'); await S.fill('#Price', '99');
    await S.selectOption('select[name="Rows[0].ProductId"]', '2'); await S.selectOption('select[name="Rows[1].ProductId"]', '5');
    await Promise.all([S.waitForLoadState('load'), S.click('main form button.btn-primary')]);
    check(/lower than buying/i.test(await S.locator('.alert-danger').innerText()), 'a bundle dearer than the items is refused');
  });
  await step('seller pre-order', async () => {
    await go(S, '/Seller/Products/Edit/6');                         // Phone Case Clear, stock 0
    await S.check('.js-preorder'); await S.fill('input[name=PreOrderReleaseOn]', day(-2)); await S.fill('input[name=Stock]', '5');
    await Promise.all([S.waitForLoadState('load'), S.click('main form button.btn-primary:has-text("Save"), main form button.btn-primary')]);
    check(/after today/i.test(await S.locator('.text-danger, .alert-danger').allInnerTexts().then(a => a.join(' '))), 'a release day in the past is refused');
    await S.check('.js-preorder'); await S.fill('input[name=PreOrderReleaseOn]', day(10)); await S.fill('input[name=Stock]', '5');
    await Promise.all([S.waitForLoadState('load'), S.click('main form button.btn-primary')]);
    check(/was updated/i.test(await flash(S)), 'pre-order saved');
    await go(S, '/Seller/Products'); check(await S.locator('tr:has-text("Phone Case") >> text=Pre-order').count() >= 1, 'seller product list marks the pre-order');
  });

  console.log('\n== Buyer: product pages, bundle, pre-order, gift card, VAT ==');
  let orderId;
  await step('buyer shopping', async () => {
    check(await go(B, '/Products/Details/6') === 200 && await B.locator('.js-preorder-badge').count() === 1 && await B.locator('.js-preorder-note').count() === 1, 'pre-order badge and note on the product page');
    await go(B, '/Products'); check(await B.locator('.js-preorder-badge').count() >= 1, 'pre-order badge on the product card');
    await go(B, '/Products/Details/2'); check(await B.locator('.js-bundles .js-bundle').count() === 1, '"Buy together and save" offer on the charger page');
    const offer = await B.locator('.js-bundle').innerText(); const nums = [...offer.matchAll(/\$([\d.]+)/g)].map(m => parseFloat(m[1]));   // regular, bundle price, saving
    check(nums.length === 3 && Math.abs(nums[0] - nums[1] - nums[2]) < 0.005 && nums[2] > 0, `the offer adds up: $${nums[0]} - $${nums[1]} = save $${nums[2]}`);
    await Promise.all([B.waitForLoadState('load'), B.click('.js-bundle button.btn-warning')]);
    check(/added to your cart/i.test(await flash(B)), 'Add all to cart works');
    await go(B, '/Cart');
    check(await B.locator('.js-bundle-row').count() === 1, 'cart shows the bundle discount row');
    check(Math.abs(money(await B.locator('.js-bundle-row').innerText()) - nums[2]) < 0.005, 'and the discount in the cart equals the saving on the offer');
    await go(B, '/Products/Details/6'); await B.click('.js-add-to-cart button.btn-warning'); await B.waitForTimeout(800);
    await go(B, '/Cart'); check(await B.locator('.js-preorder-note').count() === 1, 'cart shows "Pre-order: ships from ..."');
  });
  await step('checkout with a gift card', async () => {
    await go(B, '/Checkout');
    const fill = async (sel, v) => { if (!(await B.inputValue(sel))) await B.fill(sel, v); };
    await fill('[name=RecipientName]', 'Demo Buyer'); await fill('[name=Phone]', '012345678'); await fill('[name=ShippingAddress]', 'House 1, Street 2');
    await B.selectOption('select[name=Province]', 'Phnom Penh');
    await B.fill('.js-giftcard-code', code.toLowerCase());          // typed in lower case on purpose
    await B.click('.js-giftcard-check'); await B.waitForSelector('.js-giftcard-result:not(:empty)');
    check(/\$50\.00/.test(await B.locator('.js-giftcard-result').innerText()), 'the Check button shows the $50.00 balance');
    await B.fill('.js-giftcard-code', 'GC-AAAA-BBBB-CCCC-DDDD'); await B.click('.js-giftcard-check'); await B.waitForSelector('.js-giftcard-result.text-danger');
    check(await B.locator('.js-giftcard-result.text-danger').count() === 1, 'a wrong code shows an error');
    await B.fill('.js-giftcard-code', code);
    await B.check('#payCod'); await B.check('#Confirm');
    await Promise.all([B.waitForURL(/Orders\/Details/), B.click('main form button[type=submit].btn-warning')]);
    orderId = B.url().match(/Details\/(\d+)/)[1];
    const text = await B.locator('main').innerText();
    check(await B.locator('.js-giftcard-row').count() === 1, 'order page: "Paid with gift card"');
    check(await B.locator('.js-vat-row').count() === 1, 'order page: "Prices include VAT"');
    check(await B.locator('.js-bundle-note').count() >= 1, 'order lines show the bundle');
    check(await B.locator('.js-preorder-note').count() === 1, 'the pre-order line says when it ships');
    const total = money(await B.locator('li:has-text("Total") .fs-5, li.fw-bold.fs-5').first().innerText());
    check(total > 40, 'order total shown: $' + total);
  });
  await step('invoice', async () => {
    check(await go(B, '/Orders/Invoice/' + orderId) === 200, 'invoice opens');
    check(await B.locator('.js-inv-vat').count() >= 1 && /K001-900000001/.test(await B.locator('main, body').first().innerText()), 'invoice has the VAT line with the store VAT number');
  });
  await step('gift card balance', async () => {
    await go(A, '/Admin/GiftCards'); await go(A, '/Admin/GiftCards?q=' + encodeURIComponent(code));
    await A.click('.js-giftcard-row a.btn'); await A.waitForURL(/Details/);
    check(money(await A.locator('.js-balance').innerText()) < 50 && await A.locator('.js-entry').count() === 2, 'card balance went down and the history shows the use');
  });

  console.log('\n== Buyer: charity in one form, and buying a gift card ==');
  await step('charity give', async () => {
    await go(B, '/Charity/Details/' + campaignId);
    check(await B.locator('.js-give .js-give-money').count() === 1 && await B.locator('.js-give .js-give-supplies').count() === 1, 'one form with both parts');
    await B.click('.js-give-submit'); await B.waitForLoadState('load');
    check(/money, supplies or both/i.test(await flash(B)), 'an empty form is refused with a clear message');
    await B.fill('#amount', '20'); await B.fill('#transferReference', 'TRF-E2E-1'); await B.fill('input[name=supplies]', 'Rice, 20 kg'); await B.fill('input[name=phone]', '012 345 678');
    await B.fill('input[name=message]', 'With love');
    await Promise.all([B.waitForLoadState('load'), B.click('.js-give-submit')]);
    check(/Thank you/i.test(await flash(B)) && await B.locator('.js-my-gifts li').count() === 2, 'money + supplies sent together: two waiting gifts');
    await B.fill('#amount', '5'); await B.fill('#transferReference', '');
    await Promise.all([B.waitForLoadState('load'), B.click('.js-give-submit')]);
    check(/reference/i.test(await flash(B)) && await B.locator('.js-my-gifts li').count() === 2, 'a mistake in one part saves nothing');
    check(await go(B, '/Charity/Mine') === 200 && await B.locator('.js-my-gifts li').count() >= 2, 'My gifts lists them');
  });
  await step('buy a gift card', async () => {
    await go(B, '/GiftCards'); await B.fill('#amount', '25'); await B.fill('#transferReference', 'TRF-GC-1');
    await Promise.all([B.waitForLoadState('load'), B.click('.js-giftcard-buy button.btn-warning')]);
    check(/Thank you/i.test(await flash(B)) && await B.locator('.js-my-purchases li').count() === 1, 'gift card purchase is waiting for the admin');
    await B.fill('.js-giftcard-code', code); await B.click('.js-giftcard-check'); await B.waitForSelector('.js-giftcard-result:not(:empty)');
    check(/Balance/i.test(await B.locator('.js-giftcard-result').innerText()), 'Check a gift card works on the gift card page');
  });

  console.log('\n== Admin: confirm the gifts, see participants, export ==');
  await step('charity admin', async () => {
    await go(A, '/Admin/Charity/Donations/' + campaignId);
    check(await A.locator('.js-donation').count() === 2, 'participants list shows both gifts');
    check(/Demo Buyer/.test(await A.locator('.js-donation').first().innerText()), 'with the donor name');
    while (await A.locator('.js-confirm').count() > 0) { await Promise.all([A.waitForLoadState('load'), A.locator('.js-confirm').first().click()]); }
    check(money(await A.locator('.js-raised').innerText()) === 20, 'only the confirmed money counts: $20.00 raised');
    const csv = await A.request.get(BASE + '/Admin/Charity/Export/' + campaignId);
    check(csv.status() === 200 && (csv.headers()['content-type'] || '').includes('text/csv') && (await csv.text()).includes('TRF-E2E-1'), 'CSV export downloads with the data');
    await go(A, '/Admin/Charity/Donations/' + campaignId); await A.click('summary:has-text("update")');
    await A.fill('textarea[name=text]', 'We delivered the rice.'); await Promise.all([A.waitForLoadState('load'), A.click('details form button.btn-primary')]);
    await go(anon, '/Charity/Details/' + campaignId);
    check(await anon.locator('.js-updates').count() === 1 && /Demo Buyer/.test(await anon.locator('.js-thanks').innerText()), 'public page shows the news and thanks the donor');
    check(/\$20\.00/.test(await anon.locator('.js-charity-progress').innerText()) && /1 people/.test(await anon.locator('.js-charity-progress').innerText()), 'progress shows $20.00 and 1 person');
  });
  await step('gift card admin', async () => {
    await go(A, '/Admin/GiftCards/Purchases');
    check(await A.locator('.js-purchase').count() === 1, 'the gift card purchase is waiting');
    await Promise.all([A.waitForLoadState('load'), A.click('.js-confirm')]);
    check(/sent/i.test(await flash(A)), 'confirmed: the card is made');
    await go(B, '/GiftCards'); check(await B.locator('.js-my-cards li').count() === 1, 'the buyer sees the new card');
  });

  console.log('\n== Seller: pre-order held back, deliver, VAT report ==');
  await step('seller order', async () => {
    await go(S, '/Seller/Orders'); await Promise.all([S.waitForLoadState('load'), S.click(`a[href$="/Seller/Orders/Details/${orderId}"], a[href*="Details/${orderId}"]`)]);
    check(await S.locator('.js-preorder-note').count() === 1, 'seller sees "you can ship it from ..." on the pre-order line');
    check(await S.locator('.js-ship-form').count() === 2, 'only the 2 ordinary items have a ship form');
    for (let n = 0; n < 2; n++) {
      const f = S.locator('.js-ship-form').first();
      if (await f.locator('.js-courier').count()) { const opts = await f.locator('.js-courier option').evaluateAll(o => o.map(x => [x.value, x.dataset.own])); const pick = opts.find(([v, own]) => v && own !== '1') || opts.find(([v]) => v); await f.locator('.js-courier').selectOption(pick[0]); if (pick[1] === '1') await f.locator('.js-driver-phone').fill('012999888'); }
      await Promise.all([S.waitForLoadState('load'), f.locator('button').first().click()]);
    }
    check(await S.locator('.js-ship-form').count() === 0, 'both ordinary items shipped');
    for (const form of await S.locator('form[action*="/Deliver"]').all()) { await Promise.all([S.waitForLoadState('load'), form.locator('button').click()]).catch(() => {}); }
    while (await S.locator('form[action*="/Deliver"] button').count() > 0) { await Promise.all([S.waitForLoadState('load'), S.locator('form[action*="/Deliver"] button').first().click()]); }
    await go(S, '/Seller/Vat');
    const row = await S.locator('.js-vat-row').count();
    check(row === 1, 'seller VAT report has this month');
    if (row) { const t = await S.locator('.js-vat-row').innerText(); check(money(t.replace(/(\d)\s+\$/g, '$1 $')) > 0 || /\d/.test(t), 'with numbers: ' + t.replace(/\s+/g, ' ')); }
    const csv = await S.request.get(BASE + '/Seller/Vat/Export'); check(csv.status() === 200 && /VAT to pay/.test(await csv.text()), 'seller VAT CSV downloads');
    await go(A, '/Admin/Vat'); check(await A.locator('.js-vat-row').count() === 1 && await A.locator('.js-vat-total').count() === 1, 'admin VAT report lists the store with a total');
    const acsv = await A.request.get(BASE + '/Admin/Vat/Export'); check(acsv.status() === 200 && (acsv.headers()['content-type'] || '').includes('text/csv'), 'admin VAT CSV downloads');
  });

  console.log('\n== Invite a seller or a driver (money bonus) ==');
  let inviteCode = '';
  await step('admin sets the bonus', async () => {
    await go(A, '/Admin/Settings');
    check(await A.locator('#sellerReferralBonus').count() === 1 && await A.locator('#driverReferralBonus').count() === 1, 'admin sees the seller and driver bonus fields');
    await A.fill('#sellerReferralBonus', '7.50'); await A.fill('#driverReferralBonus', '2.25');
    await A.click('.js-loyalty-save');
    check(/saved/i.test(await flash(A)), 'loyalty settings saved with the new bonuses');
    await go(A, '/Admin/Settings');
    check((await A.inputValue('#sellerReferralBonus')) === '7.50' && (await A.inputValue('#driverReferralBonus')) === '2.25', 'bonuses are kept after reload');
  });
  await step('seller sees the invite card', async () => {
    await go(S, '/Seller/Earnings');
    check(await S.locator('.js-invite-box').count() === 1, 'seller earnings page has the invite card');
    const sellerLink = await S.inputValue('#inviteUrl'); const driverLink = await S.inputValue('#inviteDriverUrl');
    inviteCode = (sellerLink.match(/ref=([A-Z0-9]+)/) || [])[1] || '';
    check(/\/Account\/Register\?seller=true&ref=[A-Z0-9]{8}$/.test(sellerLink), 'seller link opens seller sign-up: ' + sellerLink);
    check(/\/Account\/Register\?driver=true&ref=[A-Z0-9]{8}$/.test(driverLink), 'driver link opens driver sign-up');
    const text = await S.locator('.js-invite-box').innerText();
    check(text.includes('$7.50') && text.includes('$2.25'), 'card shows the two bonus amounts');
  });
  await step('the link opens sign-up for a seller', async () => {
    const ctx = await b.newContext(); const p = await ctx.newPage(); watch(p, 'invited');
    const r = await p.goto(BASE + '/Account/Register?seller=true&ref=' + inviteCode);
    check(r.status() === 200 && await p.isChecked('#typeSeller'), 'invite link opens the sign-up page with "seller" chosen');
    check((await ctx.cookies()).some(c => c.name === 'os_invite' && c.value === inviteCode), 'the invite is remembered for sign-up');
    await ctx.close();
  });
  await step('buyers and admins have no seller card', async () => {
    await go(A, '/Admin/Settings'); await A.fill('#sellerReferralBonus', '0'); await A.fill('#driverReferralBonus', '0'); await A.click('.js-loyalty-save');
    await go(S, '/Seller/Earnings'); check(await S.locator('.js-invite-box').count() === 0, 'with both bonuses at 0 the invite card is hidden');
    await go(A, '/Admin/Settings'); await A.fill('#sellerReferralBonus', '5'); await A.fill('#driverReferralBonus', '3'); await A.click('.js-loyalty-save');
  });

  console.log('\n== Home page banners in five picture styles ==');
  await step('banner styles', async () => {
    const path = require('path');
    const img = f => path.join(__dirname, '..', 'files', f);
    const click = (p, sel) => Promise.all([p.waitForLoadState('load'), p.click(sel)]);
    await go(A, '/Admin/Banners/Create');
    await A.fill('#Title', 'Street Food Week'); await A.fill('#Subtitle', 'Four dishes from four kitchens');
    await A.check('input[name=Style][value="4"]');
    await A.setInputFiles('#BackgroundImage', img('p3.png'));
    await click(A, '.js-banner-save');
    check(/\/Admin\/Banners\/Edit\/\d+/.test(A.url()), 'a new picture-style banner opens its picture list next');
    check(await A.locator('.js-banner-need-pictures').count() === 1, 'the admin is told to add at least 2 pictures');
    const add = async (file, title, product, link) => {
      await A.setInputFiles('.js-banner-add-picture input[name=Image]', img(file));
      await A.fill('.js-banner-add-picture input[name=Title]', title);
      if (product) await A.fill('.js-banner-add-picture input[name=ProductId]', String(product));
      if (link) await A.fill('.js-banner-add-picture input[name=LinkUrl]', link);
      await click(A, '.js-picture-add');
    };
    await add('p1.png', 'Papaya Salad', 1, '');
    check(await A.locator('.js-banner-picture').count() === 1 && /Picture added/i.test(await flash(A)), 'first picture added');
    await go(anon, '/');
    check(await anon.locator('.js-banner-styled').count() === 0, 'with only 1 picture the banner is not shown yet');
    await add('p2.png', 'Beef Skewers', '', '/Products?onSale=true');
    await add('p3.png', 'Bad link', '', 'javascript:alert(1)');
    check(/must be a page of this shop/i.test(await flash(A)) && await A.locator('.js-banner-picture').count() === 2, 'an unsafe picture link is refused');
    await add('p1.png', 'No such product', 999999, '');
    check(/no product with number/i.test(await flash(A)) && await A.locator('.js-banner-picture').count() === 2, 'an unknown product number is refused');
    await go(anon, '/');
    check(await anon.locator('.js-banner-styled[data-style="D"]').count() === 1 && await anon.locator('.bn-pol').count() === 2, 'style D shows its 2 pictures on the home page');
    check(await anon.locator('.bn-bgimg').count() === 1, 'the background picture is used');
    // Pictures open through the click counter (/b/go/<banner>/<picture>), which then sends the visitor on.
    const hrefs = async () => { const raw = await anon.locator('.bn-pol').evaluateAll(a => a.map(x => x.getAttribute('href'))); const out = [];
      for (const h of raw) { const r = await anon.context().request.get(BASE + h, { maxRedirects: 0 }); out.push(r.headers()['location']); } return out; };
    check(JSON.stringify(await hrefs()) === JSON.stringify(['/Products/Details/1', '/Products?onSale=true']), 'a picture opens its product, another opens its link (through the click counter)');
    await click(A, '.js-banner-picture >> nth=1 >> form[action*="MoveImage"] >> nth=0 >> button');
    await go(anon, '/');
    check(JSON.stringify(await hrefs()) === JSON.stringify(['/Products?onSale=true', '/Products/Details/1']), 'moving a picture up changes the order');
    const bannerId = A.url().match(/Edit\/(\d+)/)[1];
    const looks = { 1: 'BigPlate', 2: 'PhotoStrip', 3: 'Panels', 5: 'RoundRow' };
    const sel = { 1: '.bn-a-hero, .bn-a-dot', 2: '.bn-b-row a', 3: '.bn-c-panel', 5: '.bn-e-item' };
    const letter = { 1: 'A', 2: 'B', 3: 'C', 5: 'E' };
    for (const v of [1, 2, 3, 5]) {
      await go(A, '/Admin/Banners/Edit/' + bannerId);
      await A.check(`input[name=Style][value="${v}"]`);
      await click(A, '.js-banner-save');
      await go(anon, '/');
      check(await anon.locator(`.js-banner-styled[data-style="${letter[v]}"]`).count() === 1 && await anon.locator(sel[v]).count() === 2, `style ${letter[v]} (${looks[v]}) shows its 2 pictures`);
    }
    await go(A, '/Admin/Banners');
    check(await A.locator('.js-banner-style').innerText() === 'RoundRow', 'the banner list shows the chosen style');
    await go(A, '/Admin/Banners/Edit/' + bannerId);
    await click(A, '.js-banner-picture >> nth=0 >> .js-picture-delete');
    await go(anon, '/');
    check(await anon.locator('.js-banner-styled').count() === 0, 'removing a picture (1 left) hides the banner again');
    await go(A, '/Admin/Banners');
    await click(A, '.js-banner-delete >> nth=0');
    check(await A.locator('.js-banner').count() === 0, 'the banner and its pictures are removed');
  });

  console.log('\n== Sellers ask for a banner place (several products, with a fee), the admin answers ==');
  await step('banner requests', async () => {
    const path = require('path');
    const img = f => path.join(__dirname, '..', 'files', f);
    const click = (p, sel) => Promise.all([p.waitForLoadState('load'), p.click(sel)]);
    const tick = async (n, pic) => {
      const box = S.locator('.js-promo-product').nth(n);
      await box.locator('input[name=productIds]').check();
      if (pic) await box.locator('input[type=file]').setInputFiles(img(pic));
    };
    await go(A, '/Admin/Settings');
    await A.fill('#bannerFeePerProduct', '2'); await click(A, '.js-banner-fee-save');
    check(/fee saved/i.test(await flash(A)), 'admin set the banner fee to $2 per product');

    await go(A, '/Admin/Banners/Create');
    await A.fill('#Title', 'Seller picks'); await A.check('input[name=Style][value="5"]');
    await click(A, '.js-banner-save');
    await A.setInputFiles('.js-banner-add-picture input[name=Image]', img('p1.png'));
    await click(A, '.js-picture-add');
    await go(anon, '/');
    check(await anon.locator('.js-banner-styled').count() === 0, 'a banner with 1 picture is not shown yet');

    await go(S, '/Seller/Promotions');
    check(await S.locator('.js-promo-form').count() === 1 && await S.locator('.js-no-promos').count() === 1, 'seller sees the request form and no requests yet');
    check(await S.locator('.js-promo-fee').count() === 1 && /\$2\.00/.test(await S.locator('.js-promo-fee').innerText()), 'seller is told the fee before sending');
    check(await S.locator('.js-promo-product').count() >= 2, 'seller can tick among their products');
    await click(S, '.js-promo-send');
    check(/at least one product/i.test(await flash(S)), 'sending with no product ticked is refused');
    await tick(0, 'p3.png'); await tick(1, 'p2.png'); await S.fill('#note', 'Fresh stock this week');
    await click(S, '.js-promo-send');
    check(/request was sent/i.test(await flash(S)) && await S.locator('.js-promo-row[data-status="Pending"]').count() === 1, 'ONE request with two products sent and waiting');
    check(/\$4\.00/.test(await S.locator('.js-promo-row').first().innerText()), 'the row shows the fee if approved ($4.00 for two products)');
    await tick(0, 'p3.png');
    await click(S, '.js-promo-send');
    check(/already asked/i.test(await flash(S)) && await S.locator('.js-promo-row').count() === 1, 'a product already waiting cannot be asked twice');
    { const s = await go(B, '/Seller/Promotions'); check(s !== 200 || !B.url().includes('/Seller/Promotions'), 'a buyer cannot open the seller promotion page'); }

    await go(A, '/Admin/BannerRequests');
    check(await A.locator('.js-request[data-status="Pending"]').count() === 1 && await A.locator('.js-request').first().getAttribute('data-items') === '2', 'admin sees one waiting request with two products');
    check(await A.locator('.js-request-fee').inputValue() === '4.00', 'the fee box starts at $4.00');
    await click(A, '.js-request-approve');
    check(/Approved/i.test(await flash(A)), 'admin approved it into the banner');
    await go(anon, '/');
    check(await anon.locator('.js-banner-styled[data-style="E"]').count() === 1 && await anon.locator('.bn-e-item').count() === 3, 'the banner now shows with both seller products added (3 pictures)');
    { const r = await anon.context().request.get(BASE + await anon.locator('.bn-e-item >> nth=2').getAttribute('href'), { maxRedirects: 0 });
      check((r.headers()['location'] || '').startsWith('/Products/Details/'), 'the new pictures open the seller products'); }
    await go(S, '/Seller/Promotions');
    const row = await S.locator('.js-promo-row').first().innerText();
    check(/showing in a banner now/i.test(row) && /taken off your next payout/i.test(row), 'seller sees it is showing and the fee is waiting to be taken off a payout');
    await go(S, '/Seller/Earnings');
    check(await S.locator('.js-banner-fees').count() === 1, 'the seller earnings page tells that $4.00 of banner fees are taken off');

    await go(S, '/Seller/Promotions');
    await tick(0, 'p2.png');
    await click(S, '.js-promo-send');
    await go(A, '/Admin/BannerRequests');
    await click(A, '.js-request-reject');
    check(/write why/i.test(await flash(A)), 'rejecting without a reason is refused');
    await A.fill('.js-request form[action*="Reject"] input[name=note]', 'Please use a clearer picture');
    await click(A, '.js-request-reject');
    check(/rejected/i.test(await flash(A)), 'rejected with a reason');
    await go(S, '/Seller/Promotions');
    check((await S.locator('.js-promo-row[data-status="Rejected"]').first().innerText()).includes('Please use a clearer picture'), 'seller sees the reason');

    await tick(1, 'p2.png');
    await click(S, '.js-promo-send');
    await click(S, '.js-promo-cancel');
    check(await S.locator('.js-promo-row[data-status="Cancelled"]').count() === 1 && await S.locator('.js-promo-row[data-status="Pending"]').count() === 0, 'seller can cancel a waiting request');

    await go(A, '/Admin/Banners');
    await click(A, '.js-banner-delete >> nth=0');
    await go(S, '/Seller/Promotions');
    check(await S.locator('.js-promo-row[data-status="Approved"]').count() === 1 && !/showing in a banner now/i.test(await S.locator('.js-promo-row[data-status="Approved"]').innerText()), 'after the banner is removed the request shows as finished');
  });

  console.log('\n== Banner views and clicks are counted and reported ==');
  await step('banner stats', async () => {
    const path = require('path');
    const img = f => path.join(__dirname, '..', 'files', f);
    const click = (p, sel) => Promise.all([p.waitForLoadState('load'), p.click(sel)]);
    await go(S, '/Seller/Promotions');
    const myProduct = await S.locator('.js-promo-product input[name=productIds]').first().getAttribute('value');
    await go(A, '/Admin/Banners/Create');
    await A.fill('#Title', 'Counted banner'); await A.check('input[name=Style][value="5"]');
    await click(A, '.js-banner-save');
    for (const [file, title, product, link] of [['p1.png', 'Mine', myProduct, ''], ['p2.png', 'Sale', '', '/Products?onSale=true']]) {
      await A.setInputFiles('.js-banner-add-picture input[name=Image]', img(file));
      await A.fill('.js-banner-add-picture input[name=Title]', title);
      if (product) await A.fill('.js-banner-add-picture input[name=ProductId]', String(product));
      if (link) await A.fill('.js-banner-add-picture input[name=LinkUrl]', link);
      await click(A, '.js-picture-add');
    }
    await go(A, '/Admin/BannerResults');
    check(await A.locator('.js-result-banner[data-title="Counted banner"]').getAttribute('data-views') === '0', 'a new banner starts with 0 views');
    await go(anon, '/');
    await anon.waitForTimeout(1500);                       // the page reports the view in the background
    await go(A, '/Admin/BannerResults');
    const row = A.locator('.js-result-banner[data-title="Counted banner"]');
    check(await row.getAttribute('data-views') === '1' && await row.getAttribute('data-clicks') === '0', 'one visit counts one view and no click');
    check(await A.locator('.js-result-picture[data-product="Sale"], .js-result-picture').count() >= 1, 'the pictures are listed under the banner');
    await go(anon, '/');
    await anon.waitForTimeout(1500);
    await Promise.all([anon.waitForURL(/\/Products\/Details\//), anon.locator('.js-banner-styled[data-style="E"] .bn-e-item >> nth=0').click()]);
    check(/\/Products\/Details\/\d+/.test(anon.url()), 'clicking a picture opens the product page');
    await go(A, '/Admin/BannerResults');
    check(await row.getAttribute('data-views') === '2' && await row.getAttribute('data-clicks') === '1', 'two visits and one click are counted');
    check(await A.locator('.js-result-store').count() >= 1, 'the report lists the store whose product was clicked');
    await A.click('.js-results-days >> nth=0');
    check(A.url().includes('days=7') && await A.locator('.js-result-banner[data-title="Counted banner"]').count() === 1, 'the 7-day view works');
    await go(S, '/Seller/Promotions');
    check(await S.locator('.js-my-result').count() >= 1 && /Mine|./.test(await S.locator('.js-my-results').innerText()), 'the seller sees how their product did');
    await go(B, '/Seller/Promotions');
    await go(anon, '/b/go/999999');
    check(new URL(anon.url()).pathname === '/', 'a banner link that does not exist goes to the home page');
    await go(A, '/Admin/Banners');
    await click(A, '.js-banner-delete >> nth=0');
  });

  console.log('\n== Admin security check page ==');
  await step('security check', async () => {
    await go(A, '/Admin/SecurityCheck');
    check(await A.locator('.js-security-verdict').count() === 1 && await A.locator('.js-security-item').count() >= 15, 'admin sees the verdict and a list of checks');
    const level = async key => A.locator(`.js-security-item[data-key="${key}"]`).getAttribute('data-level');
    check(await level('env') === 'Bad', 'running in Development mode is shown red');
    check(await level('weakpw') === 'Warn', 'the demo accounts with the setup passwords are found (yellow on a developer PC)');
    check(['Good', 'Bad'].includes(await level('ratelimit')), 'the rate limit state is reported (the test site runs with limits switched off, so red is right here)');
    check(await A.locator('.js-security-manual li').count() >= 4, 'the by-hand checklist is shown');
    const text = await A.locator('main, body').first().innerText();
    check(!text.includes('Dev_Passw0rd') && !text.includes('Admin@12345'), 'no password or key is printed on the page');
    check(await A.locator('.js-nav-security').count() === 1, 'the menu has the Security check entry');
    { const s = await go(S, '/Admin/SecurityCheck'); check(s !== 200 || !S.url().includes('/Admin/SecurityCheck'), 'a seller cannot open the security check'); }
    { const s = await go(anon, '/Admin/SecurityCheck'); check(s !== 200 || !anon.url().includes('/Admin/SecurityCheck'), 'a visitor cannot open the security check'); }
  });

  console.log('\n== Every page of every role loads without errors ==');
  await step('sweep', async () => {
    const pages = {
      guest: ['/', '/Products', '/Products/Details/1', '/Charity', '/Account/Login', '/Account/Register', '/privacy', '/terms'],
      buyer: ['/Cart', '/Orders', '/GiftCards', '/Charity/Mine', '/Points', '/Wishlist', '/Account/Profile', '/Charity/Details/' + campaignId],
      seller: ['/Seller/Promotions', '/Seller/Earnings', '/Seller/Dashboard', '/Seller/Products', '/Seller/Products/Create', '/Seller/Bundles', '/Seller/Vat', '/Seller/Orders', '/Seller/Coupons'],
      admin: ['/Admin/SecurityCheck', '/Admin/BannerRequests', '/Admin/Dashboard', '/Admin/Settings', '/Admin/Charity', '/Admin/GiftCards', '/Admin/GiftCards/Purchases', '/Admin/Vat', '/Admin/Orders', '/Admin/Users/Buyers', '/Admin/Users/Sellers', '/Admin/Payouts']
    };
    const who = { guest: anon, buyer: B, seller: S, admin: A };
    for (const [role, urls] of Object.entries(pages)) for (const u of urls) { const s = await go(who[role], u); check(s === 200, `${role} ${u} -> ${s}`); }
    for (const lang of ['km', 'zh-Hans']) {      // the new pages in the other two languages
      const ctx = await b.newContext({ locale: lang === 'km' ? 'km-KH' : 'zh-CN', extraHTTPHeaders: {} }); const p = await ctx.newPage(); watch(p, 'guest-' + lang);
      await p.goto(BASE + '/Language/Set?culture=' + lang + '&returnUrl=%2F').catch(() => {});
      const r = await p.goto(BASE + '/Charity'); check(r.status() === 200, `Charity page in ${lang}`);
      await p.goto(BASE + '/'); check(/Poppins|Kantumruy|Noto/.test(await p.locator('body').evaluate(e => getComputedStyle(e).fontFamily)), `${lang} home page has a font stack`);
      await ctx.close();
    }
  });

  console.log('\n== Nothing the browser complained about ==');
  check(problems.length === 0, problems.length ? 'browser problems:\n    ' + [...new Set(problems)].slice(0, 12).join('\n    ') : 'no script errors, console errors or 5xx responses on any page');

  await b.close();
  summary();
})();
