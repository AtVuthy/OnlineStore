# Security review (December 2026)

**Question:** is the shop safe to publish on the internet?

**Short answer:** the foundations are good (no SQL injection, strong log-in protection, careful webhooks, people cannot read each other's data), and the review found **one real hole and a few weak spots, all fixed**. It is **not a guarantee**: nobody can promise a site is unhackable, and this was done by reading the code and attacking a copy of the site, not by an outside security company. Before real money and real customer data are involved, see "Before you go live".

## How it was checked

1. **Read the code** for the usual problems: raw SQL, unescaped output, open redirects, who may call which page, file uploads and downloads, webhooks, defaults.
2. **Attacked a running copy** (a real SQL Server and a real browser) as an outsider, as another customer and as another seller would. The attacks are now tests that run on **every change** in GitHub:
   - `tests/e2e/site/security.js` (59 checks, development copy)
   - `tests/e2e/site/security-production.js` (33 checks, live-mode copy)
   - `tests/OnlineStore.Tests/SecurityTests.cs` (unit tests)
3. **Scanned the libraries** for known problems (`dotnet list package --vulnerable`) and checked the versions of the bundled JavaScript libraries.

Every check that says "cannot" also has a **control** (the owner *can*, the hostile text *was* saved), so a passing test cannot be an empty one, and the new tests were shown to **fail when the fix is taken out**.

## What was found and fixed

| # | Problem | Risk | Fix |
|---|---|---|---|
| 1 | **Script injection through a store name.** A seller could put script in their store name. The "add to cart" message contains the store name and was inserted into the page as HTML, so the script **ran in the buyer's browser with the buyer's session** (when a store goes on holiday while a buyer has its product page open). | **High** (seller attacks buyers) | The message is now shown as text; store names cannot contain `<` or `>`. Both layers tested; the test fails with the old code. |
| 2 | **Default passwords on a live server.** If the live site was started without its own `Seed` settings, it created an administrator with the well-known password `Admin@12345` (and demo accounts with known passwords). The settings shipped in the package contained those passwords. | **High** if a live site is started with incomplete settings (the installer sets random passwords, so installer users were not affected) | A live server now **refuses to start** without its own administrator password (clear message), never uses the known passwords or the example placeholders, and demo data is **off by default** outside development. Tested, including "the site really refuses to start". |
| 3 | **A long search word caused a server error (HTTP 500)** that anyone could trigger. | Low (error and wasted work, no data leak) | Search words are limited in length. |
| 4 | **Uploads were checked only by file name and the type the browser says**, both set by the uploader. A web page, an SVG or a program could be saved with a `.jpg` name. (Served with a fixed picture type and `nosniff`, so it did not run, but it should not be accepted.) | Low to medium | The real content (first bytes) must match: JPG, PNG, WEBP (product photos, return photos), plus PDF (driver documents). Tested on the real site. |
| 5 | **A library had a known moderate vulnerability** (`Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.14, advisory GHSA-47j5-f64q-w7xc). | Moderate | All .NET packages updated to the 10.0.16 patch release; the scan is clean. **Dependabot** is switched on, so you get a pull request when another fix appears. |
| 6 | The anti-forgery cookie was not marked Secure behind an HTTPS proxy. | Low | Follows the connection now; the live test checks that every cookie is Secure and HttpOnly. |
| 7 | A missing page was a blank page (found by the browser tests). | Cosmetic | Friendly "page not found" page. |

## What was checked and is fine

- **No SQL injection:** no raw SQL anywhere; all queries go through Entity Framework.
- **People cannot read each other's data:** orders, invoices, chats, saved addresses, driver position, voice messages, return photos, ID documents. Tried as another buyer, another seller, a guest. Cancelling, paying, deleting and shipping someone else's order or item is refused.
- **Areas are closed:** buyers and sellers cannot open the admin area; guests are sent to log in. The admin and sellers need **two-step login** (default), checked on the live copy.
- **Log-in:** one generic message for wrong e-mail or password (no way to find who is registered); **lockout** after 5 wrong passwords (the right password is refused while locked); log-in, SMS and sign-up forms are **rate limited per visitor** (and per real visitor behind Cloudflare, see `DEPLOY-WINDOWS.md`). Sign-up can only create buyer, seller or driver, never an administrator. Password reset gives the same answer for any address.
- **Forms:** anti-forgery token required on every form post (a post without it is refused). Log-in cannot redirect to another website.
- **Other people's text never runs as script:** product names and descriptions, reviews, questions, chat, charity messages, search terms, in every role's view.
- **Server files cannot be downloaded:** settings, keys, program files, the uploads folder has no listing; keys and uploads live outside the public folder.
- **Webhooks:** the payment webhook never trusts what it is sent and asks the bank for the real status; the Telegram webhook checks its secret in constant time; a fake "simulator" confirmation is refused on a live server.
- **Developer features are off on a live server:** the fake Google/Facebook sign-in, the payment simulator and the demo SMS.
- **Errors tell nothing:** odd and broken addresses, malformed bodies and a 40 MB form give clean errors, never technical details. The public health page shows no secrets.
- **Headers:** HSTS, `nosniff`, Referrer-Policy, frame protection, a Content-Security-Policy; no server version shown.
- **Spreadsheet exports** neutralise cells that start with `=`, `+`, `-` or `@`.
- **Libraries:** jQuery 3.7.1, Bootstrap 5.3.3, Leaflet 1.9.4, Chart.js 4.4.7, jQuery Validation 1.21.0 have no known serious problems.

## Not fixed, on purpose: please know about these

1. **The Content-Security-Policy only reports, it does not block.** That is the biggest remaining protection to add: it limits the damage of any future script-injection bug. It needs the many small inline scripts of the pages to be reworked first (a bigger job). Ask for it when you want it.
2. **Staff search boxes** (admin and seller lists) can still give an error for a very long text. Only logged-in staff can reach them; no data leaks.
3. **Passwords need 8 characters, one capital and one digit.** Consider 10 or more for a live shop.
4. **The website's database login is `db_owner`** (needed so it can upgrade its own tables). Acceptable for a small shop; a bigger company would use a separate account for upgrades.
5. **Backups contain customers' personal data:** keep them off the web server, encrypted or in a locked place.
6. The review looked at the site as built. It did **not** test your server, Windows, IIS, SQL Server settings, firewall or Cloudflare setup: they matter as much as the code.

## Before you go live

- Run the installer (it makes random admin and database passwords) or set `Seed:AdminPassword` yourself; set `"SampleData": false`.
- Put the site behind **Cloudflare** (free plan) with HTTPS; use the matching `Proxy` setting from `DEPLOY-WINDOWS.md`.
- Turn on **Windows updates**, open only ports 80 and 443, keep SQL Server **not reachable from the internet**.
- Schedule the **backups** and **practise a restore**.
- Keep **Dependabot** pull requests merged (libraries get security fixes).
- For real money and real customers, ask a **security professional for a penetration test** (a few days of work). This review is a good base for it, not a replacement.
