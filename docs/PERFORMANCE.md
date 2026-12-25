# Performance: what happens when the shop gets big

This was **measured**, not guessed. A copy of the database was grown to **50,000 products, 20,000 buyers, 500 sellers, 200,000 orders
and 400,000 order lines** (about 1 GB), the site was run in Release / Production mode, and pages were timed alone and with
20 people at the same time. (Test machine: 4 CPU cores, SQL Server limited to 4 GB, the site, SQL Server and the test tool all on the
same machine, so real servers should do at least as well.)

## Results (one visitor, warm)

| Page | Before | After |
|---|---|---|
| Home page | 6.4 – 7.3 s | **0.01 – 0.09 s** |
| Product list (also page 100, sorted, by category) | 0.9 – 1.0 s | **0.02 s** |
| Search that finds products (first time) | 0.9 – 1.5 s | **0.13 – 0.27 s** (repeat: ~0.005 s) |
| Search box suggestions (each key) | 0.8 s | **0.13 s** (repeat: ~0.001 s) |
| Product page | 0.25 s (1.8 s with 20 people) | **0.015 s** (0.05 s with 20 people) |

With 20 people at the same time, the home page went from "many seconds / no answer" to a median of **18 ms**.

## What was slow, and what was done

1. **"Popular right now" on the home page** added up every sale of every product again on every visit (400,000 order lines, ~5 s).
   It now adds them up once, in one pass, using a small index, and the home page blocks (popular, deals, new arrivals, category counts)
   are shared by all visitors for 45 seconds.
2. **Product list**: SQL Server started from the 500 sellers and read every product before sorting (800 ms). The list now says
   "not these (few) unapproved stores" instead of joining the sellers, and a new index lets it read just the newest 12 products.
   The short list of unapproved stores is remembered for 30 seconds. (A store approved or suspended shows up in the list within 30 seconds;
   product pages, the cart and checkout still use the exact rule.)
3. **Search**: names, stores and categories are searched first, and the long product descriptions only when that finds fewer than
   12 products. Stores and categories that contain the word are looked up first (tiny tables) instead of joining them to every product.
   The same search / the same typed start is remembered for 30 / 60 seconds.
4. **New indexes** (migration `PerformanceIndexes`): products by (active, approved, newest), the same per category, order lines by product and status, orders by date.

All of this is covered by `tests/OnlineStore.Tests/SearchAndSpeedTests.cs` (the faster rules must give exactly the same answers as the exact rules).

## Still slow at this size (not fixed yet)

* **Admin pages that add up everything**: dashboard ~1 s, sellers list ~4 s, VAT report ~4 s, payouts ~0.1–2 s. Only admins see these, and
  they slow down with the number of orders. Next step if it hurts: summaries kept per day / per month instead of adding up all orders every time.
* **A search that finds nothing** (with the "did you mean" spelling help) takes ~2 s the first time. It is then remembered for 30 seconds.
* **Under many people at the same time, the admin dashboard** is slow (7 s with 20 admins at once - normally there are only a few).

## Limits to know about when you host it

* **SQL Server Express** (free): database size limit **10 GB**, uses at most **1.4 GB of memory** and **1 CPU socket (4 cores)**. The test above
  was run with a 1 GB database; Express is fine for a small / medium shop, and a paid edition (Standard) removes the limits.
* **One server only**: chat/notifications (SignalR) and the short-time memory caches live inside one site. Running two copies behind a load balancer needs
  extra work (a Redis backplane for SignalR; the caches would just be per copy).
* Pictures are stored as files on the server: keep them on a fast disk and let the browser cache them (already done).
* Keep **database backups and the log files** from filling the disk.
