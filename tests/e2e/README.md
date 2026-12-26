# End-to-end tests (Playwright)

Browser tests against a running development site with the sample data.

1. Start SQL Server in Docker (container `mssql`, sa password `Dev_Passw0rd!`, or set `SQL_CONTAINER` / `SA_PASSWORD`).
2. Start the site on a **new, empty** database (the tests change data):
   ```
   ConnectionStrings__DefaultConnection="Server=localhost,1433;Database=OnlineStoreNew;User Id=sa;Password=Dev_Passw0rd!;TrustServerCertificate=True;MultipleActiveResultSets=true" \
   ASPNETCORE_ENVIRONMENT=Development Account__RequireConfirmedEmail=false dotnet run --no-launch-profile --urls http://localhost:5090
   ```
3. Install Playwright once (`npm i playwright && npx playwright install chromium`), then run one suite per fresh database:
   ```
   # round7.js: start the site with StockAlerts__IntervalSeconds=5 added
   # round10.js: start the site with Loyalty__IntervalSeconds=3 added
   # round11.js: start the site with Giveaways__IntervalSeconds=3 added
   # round12.js: start the site with CartReminders__IntervalSeconds=3 added
   # round14.js: start the site with ShopperAlerts__IntervalSeconds=3 added
   node tests/e2e/round12.js    # product approval, questions and answers, cart reminders (66 checks)
   node tests/e2e/round13.js    # prices in Riel, recently viewed, store holiday (56 checks)
   node tests/e2e/round14.js    # follow a store, price-drop e-mails, buy again (46 checks)
   node tests/e2e/round11.js    # store games: lucky draws, prize wheels, prizes, approval (76 checks)
   node tests/e2e/round10.js    # activity log, banners, flash sales, search, loyalty points and invites (76 checks)
   node tests/e2e/round9.js     # sale prices, staff roles, map pins (49 checks)
   node tests/e2e/round8.js     # saved addresses, delivery time, report a product (45 checks)
   node tests/e2e/round7.js     # share previews, back-in-stock alerts, driver ratings (37 checks)
   node tests/e2e/round6.js     # photo limit, payment methods per store, support chat, guide videos (62 checks)
   node tests/e2e/regress.js    # buyer–seller chat and the main pages of every role in all three languages
   node tests/e2e/smoke.js      # quick check of the new pages
   ```
**Security attack tests** (also run by GitHub): `node tests/e2e/site/security.js` on a **new, empty** development database (another customer's or seller's data, closed areas, downloadable files, script injection, uploads, forms and redirects), and `node tests/e2e/site/security-production.js` against a site started like a live one (see the comment at the top of that file: Production mode, own admin password, Proxy settings, on `PROD_BASE`, default `http://localhost:5091`).

**Also run by GitHub on every push** (job *browser* in `.github/workflows/tests.yml`: SQL Server in a container, the site with its sample data, then Playwright):
```
node tests/e2e/site/new-features.js   # pre-orders, bundles, gift cards, charity, VAT, the DailyGo look, app icons, every page of every role (120 checks)
```
It uses only the website (no database access), so it runs the same on a laptop and in GitHub. Start the site on a **new, empty** database first (step 2 above); it needs the sample users and products.

Set `BASE` for another address. Each script prints ✔ / ✘ per check and exits with 1 if any check failed.
