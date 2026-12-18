// Buyer: the order page shows where the driver is while the delivery is on the way. Positions arrive live (SignalR) and the
// page also asks the server every 15 seconds, so it still works when the live connection drops. Text is set with textContent only.
(() => {
    const box = document.querySelector(".js-driver-map");
    if (!box || typeof L === "undefined") return;
    const d = box.dataset;
    const mapEl = box.querySelector(".js-dm-map"), lines = box.querySelector(".js-dm-lines");
    const fmt = (s, ...a) => s.replace(/\{(\d+)\}/g, (_, i) => a[+i] ?? "");
    const STALE_MS = 120000;
    const dest = d.lat && d.lng ? [parseFloat(d.lat), parseFloat(d.lng)] : null;
    const drivers = new Map();               // jobId -> { marker, lat, lng, at, name, store }
    let map = null;

    const meters = (a, b) => {               // straight-line distance (haversine)
        const r = Math.PI / 180, R = 6371000;
        const x = Math.sin((b[0] - a[0]) * r / 2) ** 2 + Math.cos(a[0] * r) * Math.cos(b[0] * r) * Math.sin((b[1] - a[1]) * r / 2) ** 2;
        return 2 * R * Math.asin(Math.sqrt(x));
    };
    const distance = m => m < 950 ? Math.max(10, Math.round(m / 10) * 10) + " m" : (m / 1000).toFixed(1) + " km";
    const icon = (emoji) => L.divIcon({ className: "driver-marker", html: emoji, iconSize: [32, 32], iconAnchor: [16, 16] });

    function ensureMap() {
        if (map) return;
        map = L.map(mapEl, { scrollWheelZoom: false }).setView(dest || [11.5564, 104.9282], dest ? 15 : 12);
        L.tileLayer(d.tiles, { maxZoom: 19, attribution: d.attribution }).addTo(map);
        if (dest) L.marker(dest, { icon: icon("🏠"), title: d.tHome }).addTo(map);
    }

    function remove(id) { drivers.get(id)?.marker?.remove(); drivers.delete(id); }

    function apply(j) {
        if (![j.lat, j.lng].every(Number.isFinite)) return;
        box.classList.remove("d-none");
        ensureMap();
        const e = drivers.get(j.jobId) || {};
        e.lat = j.lat; e.lng = j.lng; e.at = Date.now() - (j.ageSeconds || 0) * 1000;
        if (j.driverName !== undefined) e.name = j.driverName;
        if (j.store !== undefined) e.store = j.store;
        if (!e.marker) { e.marker = L.marker([e.lat, e.lng], { icon: icon("🛵"), title: d.tDriver, zIndexOffset: 500 }).addTo(map); drivers.set(j.jobId, e); fit(true); }
        else { e.marker.setLatLng([e.lat, e.lng]); fit(false); }
        render();
    }

    function fit(force) {                    // keep the driver (and the delivery spot) in view; do not fight a buyer who moves the map
        const pts = [...drivers.values()].map(e => [e.lat, e.lng]); if (dest) pts.push(dest);
        if (!pts.length) return;
        if (force || !map.getBounds().contains(pts[0])) map.fitBounds(L.latLngBounds(pts).pad(0.3), { maxZoom: 17 });
    }

    function render() {
        const now = Date.now();
        for (const [id, e] of drivers) if (now - e.at > STALE_MS) remove(id);
        lines.replaceChildren();
        if (!drivers.size) {
            const p = document.createElement("div"); p.className = "text-muted"; p.textContent = d.tWaiting; lines.appendChild(p); return;
        }
        for (const e of drivers.values()) {
            const age = Math.max(0, Math.round((now - e.at) / 1000));
            const head = document.createElement("div"); head.className = "fw-semibold";
            head.textContent = (e.store ? e.store + " · " : "") + (e.name || d.tDriver) + (dest ? " · " + fmt(d.tAway, distance(meters([e.lat, e.lng], dest))) : "");
            const small = document.createElement("div"); small.className = "small text-muted";
            small.textContent = age < 60 ? fmt(d.tUpdatedS, age) : fmt(d.tUpdatedM, Math.floor(age / 60));
            lines.append(head, small);
        }
    }

    async function poll() {
        try {
            const res = await fetch(d.url, { headers: { "Accept": "application/json" }, credentials: "same-origin" });
            if (!res.ok) return;
            const jobs = (await res.json()).jobs || [];
            const ids = new Set(jobs.map(j => j.jobId));
            for (const id of [...drivers.keys()]) if (!ids.has(id)) remove(id);
            jobs.forEach(j => apply({ jobId: j.jobId, lat: j.latitude, lng: j.longitude, ageSeconds: j.ageSeconds, driverName: j.driverName, store: j.store }));
            if (!drivers.size) { box.classList.add("d-none"); }
            else render();
        } catch { /* try again in 15 seconds */ }
    }

    document.addEventListener("live:driverLocation", e => { if (+e.detail.orderId === +d.orderId) apply({ jobId: e.detail.jobId, lat: e.detail.lat, lng: e.detail.lng, ageSeconds: e.detail.ageSeconds }); });
    document.addEventListener("live:reconnected", poll);
    document.addEventListener("live:dashboard", e => { if (e.detail && e.detail.orderId === +d.orderId) poll(); });   // delivered, cancelled …
    setInterval(poll, 15000);
    setInterval(render, 5000);
    poll();
})();
