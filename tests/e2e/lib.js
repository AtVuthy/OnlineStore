const { chromium } = require('playwright');
const BASE = process.env.BASE || 'http://localhost:5090';
const PW = { admin: 'Admin@12345', seller: 'Seller@12345', greenmarket: 'Seller@12345', buyer: 'Buyer@12345', driver: 'Driver@12345' };
async function login(browser, who, opts = {}) {
  const ctx = await browser.newContext({ viewport: { width: 1280, height: 720 }, ...opts });
  const page = await ctx.newPage();
  await page.goto(BASE + '/Account/Login');
  await page.fill('input[name=Email]', `${who}@onlinestore.local`);
  await page.fill('input[name=Password]', PW[who]);
  await Promise.all([page.waitForLoadState('load'), page.click('main button[type=submit]:not([name=provider])')]);
  return { ctx, page };
}
let failures = 0, passes = 0;
function check(cond, name) { if (cond) { passes++; console.log('  ✔ ' + name); } else { failures++; console.log('  ✘ ' + name); } }
function summary() { console.log(`\n${passes} passed, ${failures} failed`); process.exitCode = failures ? 1 : 0; }
module.exports = { chromium, BASE, login, check, summary };
