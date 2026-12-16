# Automated tests (xUnit)

Fast tests of the business rules, with no browser and no SQL Server. They use the real services and the real
database model on an in-memory SQLite database, so they run anywhere in a few seconds:

```bash
dotnet test tests/OnlineStore.Tests
```

GitHub runs them on every push and pull request (`.github/workflows/tests.yml`).

| File | What it checks |
|---|---|
| `MoneyMathTests.cs` | Commission, seller earning, delivery and points split over lines, points limits |
| `CheckoutTests.cs` | Totals, delivery per store and province, free delivery, server prices, sale prices, stock, coupons (store and marketplace), loyalty points |
| `OrderLifecycleTests.cs` | Ship / deliver / cancel, cash on delivery paid on delivery, refunds due after cancelling or a seller discount, points given back |
| `RateLimitTests.cs` | Login, sign-up, SMS and form limits per visitor |
| `CaptchaTests.cs` | Turnstile check, failing open when Cloudflare is down |
| `PhoneLoginTests.cs` | Phone numbers (`012 345 678` → `+85512345678`), SMS codes (one use, 5 tries, expiry, wait, daily limit), accounts with e-mail or phone |
| `RefundTests.cs` | Automatic refunds through the payment gateway |

`Support/Shop.cs` builds a small marketplace for each test (a buyer, two stores, three products).
Add a test there when you change a money rule.

What these tests can't show: two checkouts at the same moment (serializable transactions and row versions need SQL Server).
The browser tests in `tests/e2e` still cover the pages.
