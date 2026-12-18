// Driver: "Share my live location with buyers". While a delivery is on the way, the phone sends its position every few seconds
// and the server shows it to that buyer. Nothing is stored: only the latest position, in memory, for a few minutes.
// The page must stay open (phones stop web pages that are in the background); the screen is kept awake while sharing.
(() => {
    const panel = document.querySelector(".js-share-panel");
    if (!panel) return;
    const d = panel.dataset;
    const toggle = panel.querySelector(".js-share-toggle");
    const status = panel.querySelector(".js-share-status");
    const token = panel.querySelector("input[name=__RequestVerificationToken]")?.value || "";
    const KEY = "os.shareLocation";
    const SEND_EVERY_MS = 8000;
    const fmt = (s, ...a) => s.replace(/\{(\d+)\}/g, (_, i) => a[+i] ?? "");

    let watchId = null, timer = null, wake = null, latest = null, lastSentAt = 0, buyers = null, failed = false;

    const say = (text, cls) => { status.textContent = text; status.className = "small mt-1 js-share-status " + (cls || "text-muted"); };
    const paint = () => {
        const on = watchId !== null;
        toggle.textContent = on ? d.tStop : d.tStart;
        toggle.classList.toggle("btn-outline-primary", !on);
        toggle.classList.toggle("btn-outline-danger", on);
        if (!on) return;
        if (failed) say(d.tError, "text-danger");
        else if (!latest) say(d.tWaiting);
        else if (buyers === 0) say(d.tNone);
        else if (buyers > 0) say(fmt(d.tSharing, buyers, Math.max(0, Math.round((Date.now() - lastSentAt) / 1000))), "text-success");
        else say(d.tWaiting);
    };

    const send = async () => {
        if (!latest || Date.now() - latest.at > 60000) return;     // no fresh position (tunnel, indoors): do not repeat an old one
        const body = new URLSearchParams({ lat: latest.lat, lng: latest.lng });
        if (latest.accuracy != null) body.set("accuracy", latest.accuracy);
        try {
            const res = await fetch(d.url, { method: "POST", headers: { "RequestVerificationToken": token, "Accept": "application/json" }, body, credentials: "same-origin" });
            if (res.status === 404) { stop(); say(d.tOffAll); return; }            // sharing was switched off by the shop
            if (!res.ok) throw new Error(String(res.status));
            buyers = (await res.json()).jobs; lastSentAt = Date.now(); failed = false;
        } catch { failed = true; }
        paint();
    };

    const holdScreen = async () => { try { if ("wakeLock" in navigator && !wake) { wake = await navigator.wakeLock.request("screen"); wake.addEventListener("release", () => { wake = null; }); } } catch { /* optional */ } };
    document.addEventListener("visibilitychange", () => { if (document.visibilityState === "visible" && watchId !== null) holdScreen(); });

    function start() {
        if (!navigator.geolocation) { say(d.tUnsupported, "text-danger"); return; }
        localStorage.setItem(KEY, "1");
        failed = false; buyers = null; latest = null;
        watchId = navigator.geolocation.watchPosition(p => {
            const first = !latest;
            latest = { lat: p.coords.latitude.toFixed(6), lng: p.coords.longitude.toFixed(6), accuracy: p.coords.accuracy != null ? Math.round(p.coords.accuracy) : null, at: Date.now() };
            if (first) send();
        }, err => {
            if (err.code === 1) { stop(); say(d.tDenied, "text-danger"); }          // the driver said no (or the browser blocks it)
            else { latest = null; paint(); }
        }, { enableHighAccuracy: true, maximumAge: 5000, timeout: 20000 });
        // check every second: send on the slower rhythm, repaint on the faster one
        timer = setInterval(() => { if (Date.now() - lastSentAt >= SEND_EVERY_MS - 500) send(); else paint(); }, 1000);
        holdScreen(); paint();
    }

    function stop() {
        if (watchId !== null) navigator.geolocation.clearWatch(watchId);
        watchId = null; clearInterval(timer); timer = null; latest = null; buyers = null;
        wake?.release().catch(() => { }); wake = null;
        localStorage.removeItem(KEY);
        toggle.textContent = d.tStart; toggle.classList.add("btn-outline-primary"); toggle.classList.remove("btn-outline-danger");
        say(d.tOff);
    }

    toggle.addEventListener("click", () => (watchId === null ? start() : stop()));
    panel.addEventListener("submit", e => e.preventDefault());

    say(d.tOff);
    // Pick up where the driver left off, but only when the browser already allows location (no surprise permission pop-up).
    if (localStorage.getItem(KEY) === "1" && navigator.permissions?.query) {
        navigator.permissions.query({ name: "geolocation" }).then(r => { if (r.state === "granted") start(); else localStorage.removeItem(KEY); }).catch(() => { });
    }
})();
