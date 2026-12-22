// "Notifications on this device": asks permission, subscribes this browser at its push service and tells the shop (POST /push/subscribe).
// Works with every element .js-push (see Views/Shared/_PushToggle.cshtml). All texts come from the data-t-* attributes.
(() => {
    const box = document.querySelector(".js-push");
    if (!box) return;
    const d = box.dataset;
    const status = box.querySelector(".js-push-status");
    const toggle = box.querySelector(".js-push-toggle");
    const test = box.querySelector(".js-push-test");
    const token = () => document.querySelector(".js-af input[name=__RequestVerificationToken]")?.value || "";
    const standalone = window.matchMedia?.("(display-mode: standalone)").matches || navigator.standalone === true;
    const isIos = /iphone|ipad|ipod/i.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);

    const say = (text, cls) => { status.textContent = text; status.className = "small mb-2 js-push-status " + (cls || "text-muted"); };
    const post = (url, body) => fetch(url, {
        method: "POST", credentials: "same-origin",
        headers: { "Content-Type": "application/json", "RequestVerificationToken": token(), "Accept": "application/json" },
        body: JSON.stringify(body || {})
    });
    const b64ToBytes = s => { const pad = "=".repeat((4 - s.length % 4) % 4); const raw = atob((s + pad).replace(/-/g, "+").replace(/_/g, "/")); return Uint8Array.from(raw, c => c.charCodeAt(0)); };
    const toB64 = buf => btoa(String.fromCharCode(...new Uint8Array(buf))).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
    const describe = sub => { const j = sub.toJSON ? sub.toJSON() : sub; return { endpoint: sub.endpoint, keys: { p256dh: j.keys?.p256dh || toB64(sub.getKey("p256dh")), auth: j.keys?.auth || toB64(sub.getKey("auth")) } }; };

    const show = (on) => {
        toggle.textContent = on ? d.tTurnOff : d.tTurnOn;
        toggle.classList.toggle("btn-primary", !on); toggle.classList.toggle("btn-outline-danger", on);
        test?.classList.toggle("d-none", !on);
        say(on ? d.tOn : d.tOff, on ? "text-success" : "text-muted");
    };

    async function init() {
        if (!("serviceWorker" in navigator) || !("PushManager" in window) || !("Notification" in window)) {
            // iPhone and iPad only allow notifications for a shop that was added to the Home Screen.
            toggle.classList.add("d-none"); say(isIos && !standalone ? d.tIosHome : d.tUnsupported, "text-muted"); return;
        }
        const config = await (await fetch(d.configUrl, { credentials: "same-origin" })).json().catch(() => ({ enabled: false }));
        if (!config.enabled) { toggle.classList.add("d-none"); say(d.tDisabled); return; }
        box.dataset.publicKey = config.publicKey;
        if (Notification.permission === "denied") { toggle.classList.add("d-none"); say(d.tBlocked, "text-danger"); return; }
        const reg = await navigator.serviceWorker.ready;
        const sub = await reg.pushManager.getSubscription();
        if (sub && Notification.permission === "granted") { show(true); post(d.subscribeUrl, describe(sub)).catch(() => { }); }   // tells the shop it is still there
        else show(false);
    }

    async function turnOn() {
        toggle.disabled = true;
        try {
            const permission = await Notification.requestPermission();
            if (permission !== "granted") { toggle.classList.toggle("d-none", permission === "denied"); say(permission === "denied" ? d.tBlocked : d.tNotAllowed, "text-danger"); return; }
            const reg = await navigator.serviceWorker.ready;
            let sub = await reg.pushManager.getSubscription();
            if (!sub) sub = await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(box.dataset.publicKey) });
            const res = await post(d.subscribeUrl, describe(sub));
            if (!res.ok) { await sub.unsubscribe().catch(() => { }); say(d.tError, "text-danger"); return; }
            show(true);
        } catch (e) { say(d.tError, "text-danger"); }
        finally { toggle.disabled = false; }
    }

    async function turnOff() {
        toggle.disabled = true;
        try {
            const reg = await navigator.serviceWorker.ready;
            const sub = await reg.pushManager.getSubscription();
            if (sub) { await post(d.unsubscribeUrl, { endpoint: sub.endpoint }).catch(() => { }); await sub.unsubscribe(); }
            show(false);
        } catch (e) { say(d.tError, "text-danger"); }
        finally { toggle.disabled = false; }
    }

    toggle.addEventListener("click", async () => {
        const reg = await navigator.serviceWorker.ready;
        (await reg.pushManager.getSubscription()) && Notification.permission === "granted" ? turnOff() : turnOn();
    });
    test?.addEventListener("click", async () => {
        test.disabled = true;
        try { const r = await (await post(d.testUrl)).json(); say(r.devices > 0 ? d.tTestSent : d.tOff, r.devices > 0 ? "text-success" : "text-muted"); }
        catch (e) { say(d.tError, "text-danger"); }
        finally { setTimeout(() => { test.disabled = false; }, 3000); }
    });
    init().catch(() => say(d.tError, "text-danger"));
})();
