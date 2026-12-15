// Map pin picker (Leaflet). Each .js-map-picker fills its hidden .js-lat / .js-lng inputs.
// Other scripts can move the pin with: element.mapPin.set(lat, lng) or element.mapPin.clear().
(function () {
    const PHNOM_PENH = [11.5564, 104.9282];
    const inCambodia = (lat, lng) => lat >= 9.5 && lat <= 14.8 && lng >= 102.2 && lng <= 107.8;

    function init(box) {
        if (box.mapPin || typeof L === "undefined") return;
        const lat = box.querySelector(".js-lat"), lng = box.querySelector(".js-lng"), ok = box.querySelector(".js-pin-set");
        const has = lat.value !== "" && lng.value !== "";
        const map = L.map(box.querySelector(".js-map"), { scrollWheelZoom: false }).setView(has ? [+lat.value, +lng.value] : PHNOM_PENH, has ? 16 : 12);
        L.tileLayer(box.dataset.tiles, { maxZoom: 19, attribution: box.dataset.attribution }).addTo(map);
        let pin = null;
        const show = on => ok?.classList.toggle("d-none", !on);
        const put = (ll, zoom) => {
            if (!inCambodia(ll.lat, ll.lng)) { alert(box.dataset.outside); return; }
            if (!pin) {
                pin = L.marker(ll, { draggable: true }).addTo(map);
                pin.on("dragend", () => put(pin.getLatLng()));
            }
            pin.setLatLng(ll);
            lat.value = ll.lat.toFixed(6); lng.value = ll.lng.toFixed(6);
            if (zoom) map.setView(ll, zoom);
            show(true);
        };
        const clear = () => { pin?.remove(); pin = null; lat.value = lng.value = ""; show(false); };
        if (has) put(L.latLng(+lat.value, +lng.value));
        map.on("click", e => put(e.latlng));
        box.querySelector(".js-locate")?.addEventListener("click", () => {
            if (!navigator.geolocation) { alert(box.dataset.locateError); return; }
            navigator.geolocation.getCurrentPosition(p => put(L.latLng(p.coords.latitude, p.coords.longitude), 17),
                () => alert(box.dataset.locateError), { enableHighAccuracy: true, timeout: 10000 });
        });
        box.querySelector(".js-pin-clear")?.addEventListener("click", clear);
        box.mapPin = {
            set: (a, b) => (a === "" || a == null || b === "" || b == null) ? clear() : put(L.latLng(+a, +b), 16),
            clear,
            map
        };
        // A map drawn while hidden (e.g. in a collapsed card) needs a resize once it shows.
        setTimeout(() => map.invalidateSize(), 200);
    }
    const run = () => document.querySelectorAll(".js-map-picker").forEach(init);
    if (document.readyState === "loading") document.addEventListener("DOMContentLoaded", run); else run();
})();
