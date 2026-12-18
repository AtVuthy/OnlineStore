const { chromium } = require('playwright'); const http = require('http'); const fs = require('fs'); const path = require('path');
// Browser check of the two live-tracking scripts with the real Leaflet and the real files from wwwroot (no database, no site needed):
//   cd tests/e2e/driver-tracking && node run.js        (needs the "playwright" package, as the other tests here)
const wwwroot = path.join(__dirname, '..', '..', '..', 'wwwroot');
const resolve = url => { const u = url.split('?')[0]; return (u === '/site.css') ? path.join(wwwroot, 'css', 'site.css') : (u.startsWith('/js/') || u.startsWith('/lib/')) ? path.join(wwwroot, u) : path.join(__dirname, u); };
const srv = http.createServer((q, r) => { const f = resolve(q.url); if (fs.existsSync(f) && fs.statSync(f).isFile()) { r.writeHead(200, {'Content-Type': (f.endsWith('.js') ? 'text/javascript' : f.endsWith('.css') ? 'text/css' : 'text/html') + '; charset=utf-8'}); r.end(fs.readFileSync(f)); } else { r.writeHead(404); r.end(); } }).listen(8766);
const ok = (c, m) => { console.log((c ? 'PASS ' : 'FAIL ') + m); if (!c) process.exitCode = 1; };
(async () => {
  const b = await chromium.launch();
  // ---------------- buyer map
  { const ctx = await b.newContext(); const page = await ctx.newPage(); const errors = []; page.on('pageerror', e => errors.push(String(e)));
    let jobs = [{ jobId: 3, store: 'TechHub', driverName: 'Vannak', latitude: 11.5654, longitude: 104.9282, accuracyMeters: 8, ageSeconds: 5 }];
    await page.route('**/tile/**', r => r.abort());
    await page.route('**/Orders/DriverLocation/7', r => r.fulfill({ contentType: 'application/json', body: JSON.stringify({ jobs }) }));
    await page.goto('http://localhost:8766/buyer.html');
    await page.waitForSelector('.js-driver-map:not(.d-none)');
    ok(true, 'buyer: map card appears once a position is known');
    ok(await page.locator('.driver-marker').count() === 2, 'buyer: driver and home markers on the map');
    let text = await page.textContent('.js-dm-lines'); console.log('   text:', text);
    ok(/TechHub · Vannak · About 1\.0 km from your delivery spot/.test(text), 'buyer: store, driver name and distance (about 1.0 km)');
    ok(/Updated \d+ s ago/.test(text), 'buyer: age shown');
    await page.evaluate(() => document.dispatchEvent(new CustomEvent('live:driverLocation', { detail: { orderId: 7, jobId: 3, lat: 11.5574, lng: 104.9282, ageSeconds: 0 } })));
    text = await page.textContent('.js-dm-lines'); console.log('   after live event:', text);
    ok(/About 1[0-9]0 m from your delivery spot/.test(text), 'buyer: live event moves the driver (about 110 m away)');
    await page.evaluate(() => document.dispatchEvent(new CustomEvent('live:driverLocation', { detail: { orderId: 99, jobId: 3, lat: 11.9, lng: 104.9, ageSeconds: 0 } })));
    ok(/110 m|1[0-9]0 m/.test(await page.textContent('.js-dm-lines')), 'buyer: an event for another order is ignored');
    jobs = [];
    await page.evaluate(() => document.dispatchEvent(new CustomEvent('live:reconnected')));
    await page.waitForSelector('.js-driver-map.d-none', { state: 'attached' });
    ok(true, 'buyer: card hides again when the delivery is no longer on the way');
    ok(errors.length === 0, 'buyer: no JavaScript errors ' + errors.join('|'));
    await ctx.close(); }
  // ---------------- driver sharing
  { const ctx = await b.newContext({ geolocation: { latitude: 11.5564, longitude: 104.9282, accuracy: 12 }, permissions: ['geolocation'] }); const page = await ctx.newPage(); const errors = []; page.on('pageerror', e => errors.push(String(e)));
    const posts = []; let reply = { status: 200, body: { jobs: 1 } };
    await page.route('**/Driver/Jobs/Location', r => { posts.push({ body: r.request().postData(), token: r.request().headers()['requestverificationtoken'] }); r.fulfill({ status: reply.status, contentType: 'application/json', body: JSON.stringify(reply.body) }); });
    await page.goto('http://localhost:8766/driver.html');
    ok(await page.textContent('.js-share-status') === 'Location sharing is off.', 'driver: starts off');
    await page.click('.js-share-toggle');
    await page.waitForFunction(() => /Sharing your location with 1 buyer/.test(document.querySelector('.js-share-status').textContent));
    ok(true, 'driver: shows "Sharing with 1 buyer"');
    ok(posts.length >= 1, 'driver: position posted');
    const p = new URLSearchParams(posts[0].body);
    ok(p.get('lat') === '11.556400' && p.get('lng') === '104.928200' && p.get('accuracy') === '12', 'driver: lat/lng/accuracy sent: ' + posts[0].body);
    ok(posts[0].token === 'TOKEN123', 'driver: anti-forgery token header sent');
    ok(await page.textContent('.js-share-toggle') === 'Stop sharing', 'driver: button says Stop sharing');
    reply = { status: 200, body: { jobs: 0 } }; await page.waitForFunction(() => /nothing is shared yet/.test(document.querySelector('.js-share-status').textContent), null, { timeout: 15000 });
    ok(true, 'driver: says nothing is shared when no delivery is on the way');
    await page.click('.js-share-toggle');
    ok(await page.textContent('.js-share-status') === 'Location sharing is off.', 'driver: stop works');
    ok(await page.evaluate(() => localStorage.getItem('os.shareLocation')) === null, 'driver: choice forgotten after stop');
    ok(errors.length === 0, 'driver: no JavaScript errors ' + errors.join('|'));
    await ctx.close(); }
  { const ctx = await b.newContext(); const page = await ctx.newPage();   // no geolocation permission
    await ctx.grantPermissions([]); await ctx.setGeolocation(null).catch(() => {});
    await page.addInitScript(() => { navigator.geolocation.watchPosition = (ok, err) => { setTimeout(() => err({ code: 1 }), 50); return 1; }; navigator.geolocation.clearWatch = () => {}; });
    await page.goto('http://localhost:8766/driver.html'); await page.click('.js-share-toggle');
    await page.waitForFunction(() => /blocked/.test(document.querySelector('.js-share-status').textContent));
    ok(await page.textContent('.js-share-toggle') === 'Share my location', 'driver: permission denied -> message and button back to "Share my location"');
    await ctx.close(); }
  { const ctx = await b.newContext({ geolocation: { latitude: 11.5564, longitude: 104.9282 }, permissions: ['geolocation'] }); const page = await ctx.newPage();
    await page.route('**/Driver/Jobs/Location', r => r.fulfill({ status: 404, body: '' }));
    await page.goto('http://localhost:8766/driver.html'); await page.click('.js-share-toggle');
    await page.waitForFunction(() => /not available right now/.test(document.querySelector('.js-share-status').textContent));
    ok(await page.textContent('.js-share-toggle') === 'Share my location', 'driver: shop switched tracking off -> stops sharing');
    await ctx.close(); }
  await b.close(); srv.close();
})();
