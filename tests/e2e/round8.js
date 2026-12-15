// Round 8: saved addresses, delivery time slot, report a product.
const { chromium, BASE, login, check, summary } = require('./lib');
const { execSync } = require('child_process');
const fs = require('fs'), path = require('path');
const sql = q => execSync(`${__dirname}/sql.sh "${q}"`).toString().trim();
const sleep = ms => new Promise(r => setTimeout(r, ms));
const submit = (p, sel) => Promise.all([p.waitForLoadState('load'), p.click(sel)]);
const alertText = async p => (await p.locator('.alert').allInnerTexts()).join(' | ');
const MAIL = process.env.MAIL_DIR || path.join(__dirname, '../../App_Data/mail');
// Dev e-mails are .eml files with a base64 HTML body: return subject + decoded text of each.
const readMails = () => fs.existsSync(MAIL) ? fs.readdirSync(MAIL).map(f => {
  const raw = fs.readFileSync(path.join(MAIL, f), 'utf8'); const [head, ...body] = raw.split(/\r?\n\r?\n/);
  const text = /base64/i.test(head) ? Buffer.from(body.join('').replace(/\s+/g, ''), 'base64').toString('utf8') : body.join('\n');
  return head + '\n' + text.replace(/<[^>]+>/g, ' ').replace(/&quot;/g, '"').replace(/&#x([0-9a-f]+);/gi, (m, h) => String.fromCodePoint(parseInt(h, 16)));
}).join('\n') : '';
const BUYER = "(SELECT Id FROM AspNetUsers WHERE Email='buyer@onlinestore.local')";

async function addToCart(P, id) {
  await P.goto(BASE + '/Products/Details/' + id); await P.click('.js-add-to-cart button.btn-warning'); await sleep(800);
}
async function placeOrder(P) {
  await P.check('#payCod'); await P.check('#Confirm');
  await Promise.all([P.waitForURL(/Orders\/Details/), P.click('main form button[type=submit].btn-warning')]);
  return P.url().match(/Details\/(\d+)/)[1];
}

(async () => {
  const b = await chromium.launch();
  sql("UPDATE AspNetUsers SET SellerGuideWatched=99, DriverGuideWatched=99, BuyerGuideWatched=99");
  const buyer = await login(b, 'buyer'); const BP = buyer.page; BP.on('dialog', d => d.accept());

  console.log('1. Saved addresses and delivery time');
  await BP.goto(BASE + '/Addresses');
  check(await BP.locator('.js-no-addresses').count() === 1, 'no saved addresses at first');
  await addToCart(BP, 2);
  await BP.goto(BASE + '/Checkout');
  check(await BP.locator('.js-saved-addresses').count() === 0, 'no address picker on the first order');
  check(await BP.locator('.js-save-address').isChecked(), '"save this address" is ticked on the first order');
  await BP.selectOption('select[name=Province]', 'Phnom Penh');
  await BP.fill('.js-save-address-label', 'Home');
  await BP.click('label[for=slot-Evening]');
  const o1 = await placeOrder(BP);
  check(sql(`SELECT DeliverySlot FROM Orders WHERE OrderId=${o1}`) === '3', 'evening slot saved on the order');
  check((await BP.locator('.js-delivery-slot-info').innerText()).includes('Evening'), 'buyer order page shows the time');
  await BP.goto(BASE + '/Addresses');
  check(await BP.locator('.js-address').count() === 1 && (await BP.locator('.js-address-label').innerText()) === 'Home', 'address "Home" saved from checkout');
  check(await BP.locator('.js-address-default').count() === 1, 'first address is the default');
  // Add a second one by hand
  await BP.click('.js-address-add');
  await BP.fill('#Label', 'Work'); await BP.fill('#ShippingAddress', 'Office 5, Street 2004, Kandal');
  await BP.selectOption('#Province', 'Kandal');
  await submit(BP, '.js-address-save');
  check((await alertText(BP)).includes('saved') && await BP.locator('.js-address').count() === 2, 'second address added');
  // Checkout offers both
  await addToCart(BP, 2);
  await BP.goto(BASE + '/Checkout');
  check(await BP.locator('.js-address-pick').count() === 3, 'checkout shows 2 saved addresses + "new"');
  check(await BP.locator('.js-save-address-box.d-none').count() === 1, 'save box hidden when a saved address is used');
  const workId = sql(`SELECT SavedAddressId FROM SavedAddresses WHERE Label='Work'`);
  await BP.click(`label[for=addr-${workId}]`);
  await sleep(800);
  check(await BP.inputValue('select[name=Province]') === 'Kandal' && (await BP.inputValue('[name=ShippingAddress]')).includes('Office 5'), 'picking "Work" fills the form');
  await BP.click('label[for=addr-new]');
  check(await BP.inputValue('[name=ShippingAddress]') === '' && await BP.locator('.js-save-address-box:not(.d-none)').count() === 1, '"new address" clears the address and shows the save box');
  await BP.click(`label[for=addr-${workId}]`); await sleep(800);
  const o2 = await placeOrder(BP);
  check(sql(`SELECT Province FROM Orders WHERE OrderId=${o2}`) === 'Kandal' && sql(`SELECT DeliverySlot FROM Orders WHERE OrderId=${o2}`) === '0', 'order uses the picked address, any time');
  check(await BP.locator('.js-delivery-slot-info').count() === 0, '"any time" is not shown');
  check(sql(`SELECT COUNT(*) FROM SavedAddresses WHERE UserId=${BUYER}`) === '2', 'no duplicate address saved');
  // Default and delete
  await BP.goto(BASE + '/Addresses');
  await submit(BP, `.js-address[data-id="${workId}"] .js-address-make-default`);
  check((await BP.locator('.js-address').first().innerText()).includes('Work'), '"Work" is now first');
  await addToCart(BP, 2);
  await BP.goto(BASE + '/Checkout');
  check(await BP.locator(`#addr-${workId}`).isChecked() && await BP.inputValue('select[name=Province]') === 'Kandal', 'checkout starts with the default address');
  await BP.goto(BASE + '/Addresses');
  await submit(BP, `.js-address[data-id="${workId}"] .js-address-delete`);
  check(await BP.locator('.js-address').count() === 1 && await BP.locator('.js-address-default').count() === 1, 'after deleting the default, "Home" becomes default');
  const homeId = sql(`SELECT SavedAddressId FROM SavedAddresses WHERE Label='Home'`);
  const other = await login(b, 'greenmarket');
  const r404 = await other.page.goto(BASE + `/Addresses/Edit/${homeId}`);
  check(r404.status() !== 200 || other.page.url().includes('AccessDenied'), 'others cannot open the address');
  for (let i = 0; i < 9; i++) sql(`INSERT INTO SavedAddresses (UserId, Label, RecipientName, Phone, ShippingAddress, Province, IsDefault, CreatedAtUtc) VALUES (${BUYER}, 'Extra ${i}', 'A', '012', 'X', 'Phnom Penh', 0, SYSUTCDATETIME())`);
  await BP.goto(BASE + '/Addresses');
  check(await BP.locator('.js-address-add').count() === 0, 'no "add" button at 10 addresses');
  await BP.goto(BASE + '/Addresses/Create');
  check((await alertText(BP)).includes('up to 10'), 'the 11th address is refused');
  sql(`DELETE FROM SavedAddresses WHERE Label LIKE 'Extra%'`);

  console.log('2. Seller, driver and invoice see the time');
  const seller = await login(b, 'seller'); const SP = seller.page;
  await SP.goto(BASE + '/Seller/Orders/Details/' + o1);
  check((await SP.locator('.js-delivery-slot-info').innerText()).includes('Evening'), 'seller order page shows the time');
  await SP.goto(BASE + `/Seller/Orders/Invoice/${o1}`);
  const inv = await SP.content();
  check(inv.includes('Evening') || await SP.locator('.js-invoice-slot').count() === 1, 'packing slip shows the time');
  await SP.goto(BASE + '/Seller/Orders/Details/' + o1); await submit(SP, '.js-request-driver');
  const driver = await login(b, 'driver'); const DP = driver.page; DP.on('dialog', d => d.accept());
  await DP.goto(BASE + '/Driver/Jobs');
  if (await DP.locator('.js-online-toggle.btn-success').count()) await submit(DP, '.js-online-toggle');
  check((await DP.locator('.js-available-job .js-delivery-slot-info').first().innerText()).includes('Evening'), 'driver sees the time on the job offer');
  await submit(DP, '.js-accept');
  check(await DP.locator('.js-my-job .js-delivery-slot-info').count() === 1, 'driver sees the time on the accepted job');
  const mails = readMails();
  check(/Delivery time.{0,40}Evening/s.test(mails), 'new-order e-mail to the seller has the time');

  console.log('3. Report a product');
  await BP.goto(BASE + '/Products/Details/4');
  await BP.click('.js-report-open');
  await BP.check('#rr-5'); // Other problem without details
  await submit(BP, '.js-report-send');
  check((await alertText(BP)).includes('what is wrong'), '"Other problem" needs details');
  await BP.click('.js-report-open'); await BP.check('#rr-1');
  await BP.fill('.js-report-form textarea', 'Looks like a copy of a famous brand');
  await submit(BP, '.js-report-send');
  check((await alertText(BP)).includes('Our team will check') && await BP.locator('.js-reported').count() === 1, 'report sent');
  const tok = await BP.locator('input[name=__RequestVerificationToken]').first().getAttribute('value');
  await BP.request.post(BASE + '/Reports/Create', { form: { productId: '4', reason: 'WrongInfo', __RequestVerificationToken: tok } });
  check(sql('SELECT COUNT(*) FROM ProductReports WHERE ProductId=4') === '1', 'only one report per buyer and product');
  await BP.goto(BASE + '/Products/Details/3');
  await BP.click('.js-report-open'); await BP.check('#rr-2'); await submit(BP, '.js-report-send');
  const admin = await login(b, 'admin'); const A = admin.page; A.on('dialog', d => d.accept());
  await A.goto(BASE + '/Admin/Dashboard');
  check((await A.locator('.js-reports-badge').innerText()) === '2', 'admin menu badge shows 2 products');
  await A.goto(BASE + '/Admin/Reports');
  check(await A.locator('.js-reported-product').count() === 2 && (await A.content()).includes('famous brand'), 'admin sees both products and the details');
  await submit(A, '.js-reported-product[data-product="3"] .js-report-dismiss');
  check((await alertText(A)).includes('dismissed') && sql('SELECT CAST(IsActive AS int) FROM Products WHERE ProductId=3') === '1', 'dismiss keeps the product listed');
  await A.fill('.js-reported-product[data-product="4"] input[name=note]', 'Fake brand logo');
  await submit(A, '.js-reported-product[data-product="4"] .js-report-hide');
  check((await alertText(A)).includes('hidden'), 'product hidden');
  check(sql('SELECT CAST(IsActive AS int) + 10*CAST(HiddenByAdmin AS int) FROM Products WHERE ProductId=4') === '10', 'product 4 unlisted and locked');
  await A.click('.js-reports-handled'); await A.waitForLoadState('load');
  check(await A.locator('.js-handled-table tbody tr').count() === 2, 'handled list shows both reports');
  await sleep(1500);
  const m2 = readMails();
  check(m2.includes('Your product was hidden') && m2.includes('Fake brand logo'), 'seller e-mailed with the reason');
  const anon = await (await b.newContext()).newPage();
  const gone = await anon.goto(BASE + '/Products/Details/4');
  check(gone.status() === 404, 'buyers cannot open the hidden product');
  await SP.goto(BASE + '/Seller/Products?stock=all');
  await SP.goto(BASE + '/Seller/Products');
  check(await SP.locator('.js-hidden-by-admin').count() >= 1, 'seller sees "Hidden by the marketplace"');
  await SP.goto(BASE + '/Seller/Products/Edit/4');
  check(await SP.locator('.js-hidden-by-admin').count() === 1, 'edit page explains it');
  await SP.check('#IsActive'); await submit(SP, 'main form button.btn-primary');
  check(sql('SELECT CAST(IsActive AS int) FROM Products WHERE ProductId=4') === '0', 'seller cannot list it by editing');
  const t3 = await SP.locator('input[name=__RequestVerificationToken]').first().getAttribute('value');
  await SP.request.post(BASE + '/Seller/Products/ToggleListed/4', { form: { __RequestVerificationToken: t3 } });
  check(sql('SELECT CAST(IsActive AS int) FROM Products WHERE ProductId=4') === '0', 'seller cannot list it with the button');
  await A.goto(BASE + '/Admin/Products?listed=false');
  await submit(A, 'form[action*="ToggleListed/4"] button');
  check(sql('SELECT CAST(IsActive AS int) + 10*CAST(HiddenByAdmin AS int) FROM Products WHERE ProductId=4') === '1', 'admin can list it again');
  await A.goto(BASE + '/Admin/Dashboard');
  check(await A.locator('.js-reports-badge').count() === 0, 'badge gone when nothing is open');
  // Khmer
  await buyer.ctx.addCookies([{ name: '.AspNetCore.Culture', value: 'c=km|uic=km', url: BASE }]);
  await BP.goto(BASE + '/Products/Details/5');
  check((await BP.locator('.js-report-open').innerText()).includes('រាយការណ៍'), 'report link in Khmer');
  await BP.goto(BASE + '/Addresses');
  check((await BP.locator('h1').innerText()).includes('អាសយដ្ឋាន'), 'addresses page in Khmer');
  await b.close(); summary();
})().catch(e => { console.error(e); process.exit(1); });
