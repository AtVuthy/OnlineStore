// OnlineStore front-end interactions (vanilla JS + Bootstrap 5)
(function () {
    "use strict";
    const money = new Intl.NumberFormat("en-US", { style: "currency", currency: "USD" });

    // 1. Add to cart without leaving the product page (falls back to a normal POST without JS).
    document.querySelectorAll("form.js-add-to-cart").forEach(form => {
        form.addEventListener("submit", async e => {
            e.preventDefault();
            const button = form.querySelector("button");
            button.disabled = true;
            try {
                const res = await fetch(form.action, { method: "POST", body: new FormData(form), headers: { "Accept": "application/json" } });
                if (!res.ok) { form.submit(); return; }
                const data = await res.json();
                const badge = document.querySelector(".js-cart-count");
                if (badge && data.ok) { badge.textContent = data.count; badge.classList.remove("d-none"); }
                const note = document.querySelector(".js-in-cart");
                if (note) {
                    note.classList.remove("d-none", "text-success", "text-danger");
                    note.classList.add(data.ok ? "text-success" : "text-danger");
                    if (data.ok) {
                        note.innerHTML = '<i class="bi bi-check-circle"></i> ' + (window.i18n?.added || 'Added to cart') + ' &middot; <a href="/Cart">' + (window.i18n?.viewCart || 'View cart') + '</a>';
                    } else {
                        // The message can contain a name typed by a seller (their store name): it is TEXT, never HTML.
                        const icon = document.createElement("i"); icon.className = "bi bi-exclamation-triangle";
                        note.replaceChildren(icon, " ", document.createTextNode(data.message ?? ""));
                    }
                }
            } finally {
                button.disabled = false;
            }
        });
    });

    // 2. Cart quantity inputs submit on change.
    document.querySelectorAll(".js-qty").forEach(input => input.addEventListener("change", () => input.form.submit()));

    // 3. Registration: show store fields only for sellers.
    const sellerFields = document.querySelector(".js-seller-fields"), driverFields = document.querySelector(".js-driver-fields");
    document.querySelectorAll(".js-account-type").forEach(r => r.addEventListener("change", () => {
        sellerFields?.classList.toggle("d-none", document.getElementById("typeSeller")?.checked !== true);
        driverFields?.classList.toggle("d-none", document.getElementById("typeDriver")?.checked !== true);
    }));

    // 4. Checkout: show bank transfer details only when selected.
    const bank = document.querySelector(".js-bank-fields");
    document.querySelectorAll(".js-payment").forEach(r => r.addEventListener("change", () => {
        bank?.classList.toggle("d-none", document.getElementById("payBank")?.checked !== true);
    }));

    // 5. Confirmation prompts for destructive actions.
    document.querySelectorAll("form.js-confirm").forEach(form => form.addEventListener("submit", e => {
        if (!confirm(form.dataset.confirm || window.i18n?.confirm || "Are you sure?")) e.preventDefault();
    }));

    // 6. Product photo preview before upload.
    document.querySelectorAll(".js-image-input").forEach(input => {
        const preview = input.closest("form").querySelector(".js-image-preview");
        input.addEventListener("change", () => {
            const file = input.files?.[0];
            if (!file || !preview) return;
            preview.src = URL.createObjectURL(file);
            preview.classList.remove("d-none");
        });
    });

    // 7. Product gallery: click a thumbnail to show it large.
    const main = document.querySelector(".js-gallery-main");
    document.querySelectorAll(".js-gallery-thumb").forEach(btn => btn.addEventListener("click", () => {
        main.src = btn.dataset.src;
        document.querySelectorAll(".js-gallery-thumb").forEach(b => b.classList.toggle("active", b === btn));
    }));

    // 8. Several photos at once: preview them before upload. The store's photo limit (set by the admin) is checked here too.
    document.querySelectorAll(".js-images-input").forEach(input => {
        const box = document.querySelector(input.dataset.preview);
        const err = input.parentElement.querySelector(".js-images-error");
        const kept = () => [...document.querySelectorAll("input[name=RemoveImageIds]")].filter(c => !c.checked).length;
        input.addEventListener("change", () => {
            const limit = +input.dataset.limit || 8;
            const tooMany = input.files.length > 0 && kept() + input.files.length > limit;
            if (err) { err.textContent = tooMany ? input.dataset.limitError : ""; err.classList.toggle("d-none", !tooMany); }
            if (tooMany) input.value = "";
            if (!box) return;
            box.innerHTML = "";
            [...input.files].forEach(f => {
                const img = document.createElement("img");
                img.src = URL.createObjectURL(f);
                img.className = "img-thumbnail";
                img.style.cssText = "width:90px;height:90px;object-fit:cover";
                box.appendChild(img);
            });
        });
    });

    // 9. Product options (size, colour …): show the chosen option's price and stock, limit the quantity.
    document.querySelectorAll(".js-variant").forEach(r => r.addEventListener("change", () => {
        const price = document.querySelector(".js-price"), stock = document.querySelector(".js-stock");
        const qty = document.getElementById("quantity"), hint = document.querySelector(".js-variant-hint");
        if (price) price.textContent = r.dataset.price;
        const riel = document.querySelector(".js-riel-main");
        if (riel && r.dataset.usd) riel.textContent = "≈ " + (Math.round(+r.dataset.usd * +riel.dataset.rate / 100) * 100).toLocaleString("en-US") + " ៛";
        const n = +r.dataset.stock;
        if (stock) stock.innerHTML = n <= 5
            ? '<span class="badge text-bg-warning fs-6">' + (window.i18n?.onlyLeft || "Only {0} left").replace("{0}", n) + "</span>"
            : '<span class="badge text-bg-success fs-6">' + (window.i18n?.inStock || "In stock") + "</span>";
        if (qty) { qty.max = r.dataset.max; if (+qty.value > +qty.max) qty.value = qty.max; }
        hint?.classList.add("d-none");
    }));

    // 10. Seller product form: option rows (add, remove, make all size × colour combinations).
    const opts = document.querySelector(".js-options");
    if (opts) {
        const body = opts.querySelector(".js-opt-table tbody"), tpl = opts.querySelector(".js-opt-template");
        const renumber = () => body.querySelectorAll(".js-opt-row").forEach((row, k) =>
            row.querySelectorAll("[data-field]").forEach(i => i.name = `Options[${k}].${i.dataset.field}`));
        const add = name => {
            const row = tpl.content.firstElementChild.cloneNode(true);
            if (name) row.querySelector('[data-field="Name"]').value = name;
            body.appendChild(row); renumber(); return row;
        };
        opts.querySelector(".js-opt-add").addEventListener("click", () => add("").querySelector('[data-field="Name"]').focus());
        body.addEventListener("click", e => { if (e.target.closest(".js-opt-remove")) { e.target.closest(".js-opt-row").remove(); renumber(); } });
        opts.querySelector(".js-opt-generate").addEventListener("click", () => {
            const split = s => s.split(",").map(x => x.trim()).filter(Boolean);
            const sizes = split(opts.querySelector(".js-opt-sizes").value), colours = split(opts.querySelector(".js-opt-colours").value);
            const names = sizes.length && colours.length ? sizes.flatMap(s => colours.map(c => `${s} / ${c}`)) : [...sizes, ...colours];
            const have = new Set([...body.querySelectorAll('[data-field="Name"]')].map(i => i.value.trim().toLowerCase()));
            names.filter(n => !have.has(n.toLowerCase())).forEach(n => add(n));
            const label = opts.querySelector("#VariantLabel");
            if (label && !label.value) label.value = sizes.length && colours.length ? `${opts.querySelector('label[for=optSizes]').textContent} / ${opts.querySelector('label[for=optColours]').textContent}`
                : sizes.length ? opts.querySelector('label[for=optSizes]').textContent : opts.querySelector('label[for=optColours]').textContent;
        });
        // With options, the product's stock is their total: show it, read-only.
        const stockBox = document.getElementById("Stock");
        const syncStock = () => {
            const rows = [...body.querySelectorAll(".js-opt-row")].filter(r => r.querySelector('[data-field="Name"]').value.trim());
            if (!stockBox) return;
            stockBox.readOnly = rows.length > 0;
            if (rows.length) stockBox.value = rows.reduce((t, r) => t + (+r.querySelector('[data-field="Stock"]').value || 0), 0);
        };
        opts.addEventListener("input", syncStock); opts.addEventListener("click", () => setTimeout(syncStock)); syncStock();
        opts.closest("form").addEventListener("submit", renumber);
    }

    // 11. Wishlist hearts: filled for saved products; clicking saves or removes without leaving the page.
    const mode = document.body.dataset.wishlist, hearts = document.querySelectorAll(".js-wish");
    const paint = (btn, on) => {
        btn.setAttribute("aria-pressed", on ? "true" : "false");
        btn.classList.toggle("is-saved", on);
        const icon = btn.querySelector("i"); if (icon) icon.className = on ? "bi bi-heart-fill" : "bi bi-heart";
        const label = btn.querySelector("span"); if (label && btn.dataset.save) label.textContent = on ? btn.dataset.saved : btn.dataset.save;
    };
    if (hearts.length && mode === "buyer") {
        fetch(document.body.dataset.wishIds, { headers: { "Accept": "application/json" } }).then(r => r.ok ? r.json() : []).then(ids => {
            const set = new Set(ids.map(String)); hearts.forEach(b => paint(b, set.has(b.dataset.id)));
        }).catch(() => { });
    }
    hearts.forEach(btn => btn.addEventListener("click", async e => {
        e.preventDefault(); e.stopPropagation();
        if (mode !== "buyer") { location.href = document.body.dataset.loginUrl + "?returnUrl=" + encodeURIComponent(location.pathname + location.search); return; }
        const token = document.querySelector(".js-af input[name=__RequestVerificationToken]")?.value || "";
        btn.disabled = true;
        try {
            const res = await fetch(document.body.dataset.wishToggle, { method: "POST", headers: { "Accept": "application/json", "RequestVerificationToken": token, "Content-Type": "application/x-www-form-urlencoded" }, body: new URLSearchParams({ productId: btn.dataset.id }) });
            if (!res.ok) return;
            const data = await res.json();
            document.querySelectorAll(`.js-wish[data-id="${btn.dataset.id}"]`).forEach(b => paint(b, data.saved));
            const badge = document.querySelector(".js-wish-count");
            if (badge) { badge.textContent = data.count; badge.classList.toggle("d-none", data.count === 0); }
        } finally { btn.disabled = false; }
    }));

    // 12. Countdowns (flash sales): any element with data-countdown="ISO time" shows the time left, e.g. "2d 04:13:09".
    const timers = document.querySelectorAll("[data-countdown]");
    if (timers.length) {
        const tick = () => timers.forEach(el => {
            let s = Math.max(0, Math.floor((new Date(el.dataset.countdown) - Date.now()) / 1000));
            const d = Math.floor(s / 86400); s %= 86400;
            const pad = n => String(n).padStart(2, "0");
            el.textContent = (d > 0 ? d + "d " : "") + pad(Math.floor(s / 3600)) + ":" + pad(Math.floor(s % 3600 / 60)) + ":" + pad(s % 60);
        });
        tick(); setInterval(tick, 1000);
    }

    // 13. Search suggestions while typing (products with picture and price, stores, categories; "did you mean" for typos).
    const sForm = document.querySelector(".js-search-form");
    if (sForm) {
        const input = sForm.querySelector(".js-search-input"), box = sForm.querySelector(".js-suggest");
        let timer = 0, last = "", active = -1, ctrl = null;
        const esc = t => String(t ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
        const hide = () => { box.classList.add("d-none"); input.setAttribute("aria-expanded", "false"); active = -1; };
        const items = () => [...box.querySelectorAll("a.list-group-item")];
        const mark = () => items().forEach((a, i) => a.classList.toggle("active", i === active));
        const head = t => `<div class="list-group-item small text-muted fw-semibold bg-body-tertiary py-1">${esc(t)}</div>`;
        const show = (q, d) => {
            let h = "";
            if (d.didYouMean) h += `<a class="list-group-item list-group-item-action js-suggest-mean" href="${esc(d.didYouMeanUrl)}">${esc(sForm.dataset.lMean)}: <strong>${esc(d.didYouMean)}</strong>?</a>`;
            if (d.products.length) {
                h += head(sForm.dataset.lProducts);
                d.products.forEach(p => h += `<a class="list-group-item list-group-item-action d-flex align-items-center gap-2 js-suggest-product" href="${esc(p.url)}">` +
                    (p.image ? `<img src="${esc(p.image)}" alt="" class="rounded">` : `<i class="bi bi-box-seam fs-4 text-muted"></i>`) +
                    `<span class="flex-grow-1 text-truncate">${esc(p.name)}<span class="d-block small text-muted text-truncate">${esc(p.store)}</span></span>` +
                    `<span class="small fw-semibold ${p.oldPrice ? "text-danger" : ""}">${esc(p.price)}${p.oldPrice ? ` <s class="text-muted fw-normal">${esc(p.oldPrice)}</s>` : ""}</span></a>`);
            }
            if (d.stores.length) { h += head(sForm.dataset.lStores); d.stores.forEach(s => h += `<a class="list-group-item list-group-item-action js-suggest-store" href="${esc(s.url)}"><i class="bi bi-shop-window"></i> ${esc(s.name)}</a>`); }
            if (d.categories.length) { h += head(sForm.dataset.lCategories); d.categories.forEach(c => h += `<a class="list-group-item list-group-item-action js-suggest-category" href="${esc(c.url)}"><i class="bi bi-tag"></i> ${esc(c.name)}</a>`); }
            if (!h) h = `<div class="list-group-item small text-muted js-suggest-none">${esc(sForm.dataset.lNone)}</div>`;
            else h += `<a class="list-group-item list-group-item-action small text-primary js-suggest-all" href="${esc(sForm.action + "?search=" + encodeURIComponent(q))}">${esc(sForm.dataset.lAll)} <i class="bi bi-arrow-right"></i></a>`;
            box.innerHTML = h; box.classList.remove("d-none"); input.setAttribute("aria-expanded", "true"); active = -1;
        };
        input.addEventListener("input", () => {
            clearTimeout(timer);
            const q = input.value.trim();
            if (q.length < 2) { hide(); last = ""; return; }
            timer = setTimeout(async () => {
                if (q === last) return; last = q;
                ctrl?.abort(); ctrl = new AbortController();
                try {
                    const r = await fetch(sForm.dataset.suggest + "?q=" + encodeURIComponent(q), { headers: { "Accept": "application/json" }, signal: ctrl.signal });
                    if (r.ok && input.value.trim() === q) show(q, await r.json());
                } catch { }
            }, 250);
        });
        input.addEventListener("keydown", e => {
            const list = items();
            if (box.classList.contains("d-none") || !list.length) return;
            if (e.key === "ArrowDown") { active = (active + 1) % list.length; mark(); e.preventDefault(); }
            else if (e.key === "ArrowUp") { active = (active - 1 + list.length) % list.length; mark(); e.preventDefault(); }
            else if (e.key === "Enter" && active >= 0) { location.href = list[active].href; e.preventDefault(); }
            else if (e.key === "Escape") hide();
        });
        document.addEventListener("click", e => { if (!sForm.contains(e.target)) hide(); });
    }

    // 14. Copy buttons (e.g. the invite link on My points).
    document.querySelectorAll(".js-copy").forEach(btn => btn.addEventListener("click", async () => {
        const field = document.querySelector(btn.dataset.copyTarget);
        if (!field) return;
        try { await navigator.clipboard.writeText(field.value); } catch { field.select(); document.execCommand("copy"); }
        const old = btn.innerHTML; btn.textContent = btn.dataset.copied || "OK";
        setTimeout(() => btn.innerHTML = old, 2000);
    }));

    // Home page banners: tell the shop once per visit that a banner was seen (no cookie, nothing personal).
    (() => {
        const slides = document.querySelectorAll('.js-banner-slide[data-banner-id]');
        if (!slides.length || !navigator.sendBeacon) return;
        const seen = new Set();
        const send = () => {
            if (document.visibilityState !== 'visible') return;
            const id = document.querySelector('.js-banner-slide.active[data-banner-id]')?.dataset.bannerId;
            if (!id || seen.has(id)) return;
            seen.add(id);
            navigator.sendBeacon(document.getElementById('homeBanners').dataset.viewUrl, new URLSearchParams({ bannerId: id }));
        };
        send();
        document.addEventListener('visibilitychange', send);
        document.getElementById('homeBanners')?.addEventListener('slid.bs.carousel', send);
    })();

    window.OnlineStore = { money };
})();
