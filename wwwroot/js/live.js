// Real-time updates over SignalR: dashboards, unread-message badge and chat. Loaded only for signed-in users.
(() => {
    if (!window.signalR) return;
    const t = window.i18n || {};
    const me = document.body.dataset.userId;
    const conn = new signalR.HubConnectionBuilder().withUrl("/hubs/live").withAutomaticReconnect([0, 2000, 5000, 10000, 30000]).build();
    window.live = { connection: conn };

    // ---- connection status pill (shown on pages that have .js-live-status)
    const setStatus = (state) => document.querySelectorAll(".js-live-status").forEach(el => {
        el.classList.toggle("text-bg-success", state === "on");
        el.classList.toggle("text-bg-secondary", state !== "on");
        el.textContent = state === "on" ? "● " + (t.live || "Live") : "○ " + (t.reconnecting || "Reconnecting…");
    });

    // ---- small pop-up notices
    const toast = (text, href) => {
        let box = document.querySelector(".js-toasts");
        if (!box) { box = document.createElement("div"); box.className = "toast-container position-fixed bottom-0 end-0 p-3 js-toasts"; document.body.appendChild(box); }
        const el = document.createElement("div");
        el.className = "toast align-items-center text-bg-dark border-0 js-live-toast";
        el.setAttribute("role", "status");
        const row = document.createElement("div"); row.className = "d-flex";
        const body = document.createElement(href ? "a" : "div");
        body.className = "toast-body text-white text-decoration-none flex-grow-1";
        body.textContent = text;                       // never innerHTML: messages are user text
        if (href) body.href = href;
        const close = document.createElement("button");
        close.type = "button"; close.className = "btn-close btn-close-white me-2 m-auto"; close.setAttribute("data-bs-dismiss", "toast"); close.setAttribute("aria-label", "Close");
        row.append(body, close); el.appendChild(row); box.appendChild(el);
        new bootstrap.Toast(el, { delay: 6000 }).show();
        el.addEventListener("hidden.bs.toast", () => el.remove());
    };
    window.live.toast = toast;

    // ---- refresh the parts of the page marked data-live-region="name" (numbers, tables)
    let timer = null;
    const refreshRegions = () => {
        if (!document.querySelector("[data-live-region]")) return;
        clearTimeout(timer);
        timer = setTimeout(async () => {
            try {
                const html = await (await fetch(location.href, { headers: { "X-Requested-With": "live" } })).text();
                const doc = new DOMParser().parseFromString(html, "text/html");
                document.querySelectorAll("[data-live-region]").forEach(el => {
                    const fresh = doc.querySelector(`[data-live-region="${el.dataset.liveRegion}"]`);
                    if (fresh) { el.innerHTML = fresh.innerHTML; el.classList.remove("live-flash"); void el.offsetWidth; el.classList.add("live-flash"); }
                });
            } catch { /* next event will try again */ }
        }, 700);
    };

    conn.on("dashboard", e => {
        document.dispatchEvent(new CustomEvent("live:dashboard", { detail: e }));
        refreshRegions();
        if (!document.querySelector("[data-live-region]")) return;
        const words = { placed: t.orderPlaced, paid: t.orderPaid, shipped: t.orderShipped, delivered: t.orderDelivered, cancelled: t.orderCancelled, "item-cancelled": t.orderCancelled, job: t.jobUpdate, discount: t.orderUpdated };
        if (e.kind === "job" && !e.order) { toast(t.jobUpdate || "Deliveries updated"); return; }
        if (e.order && words[e.kind]) toast(`${words[e.kind]} · ${e.order}`);
    });

    // A driver on the way moved: the buyer's order page moves the driver on its map (see driver-map.js).
    conn.on("driverLocation", m => document.dispatchEvent(new CustomEvent("live:driverLocation", { detail: m })));

    conn.on("unread", n => document.querySelectorAll(".js-unread").forEach(b => { b.textContent = n; b.classList.toggle("d-none", !n); }));
    // Admins: unanswered messages from sellers and drivers (support chat).
    conn.on("supportUnread", n => document.querySelectorAll(".js-support-unread").forEach(b => { b.textContent = n; b.classList.toggle("d-none", !n); }));

    const isAdmin = document.body.dataset.admin === "1";
    conn.on("chat", m => {
        document.dispatchEvent(new CustomEvent("live:chat", { detail: m }));
        const open = document.querySelector(`.js-chat[data-conversation-id="${m.conversationId}"]`);
        const asTeam = m.support && isAdmin && m.senderId !== me && !m.fromSupport ? true : false;
        const mine = m.support && isAdmin ? m.fromSupport : m.senderId === me;
        const link = asTeam ? `/Admin/Support/Index/${m.conversationId}` : `/Messages/Index/${m.conversationId}`;
        if (!mine && !open) toast(`${t.newMessage || "New message"} · ${m.senderName}: ${(m.body || "🎤").slice(0, 80)}`, link);
    });

    conn.onreconnecting(() => setStatus("off"));
    conn.onreconnected(() => { setStatus("on"); refreshRegions(); document.dispatchEvent(new CustomEvent("live:reconnected")); });
    conn.onclose(() => setStatus("off"));
    conn.start().then(() => setStatus("on")).catch(() => setStatus("off"));
})();
