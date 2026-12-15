// Dashboard charts (Chart.js). Data comes from the page's data-chart-url and is reloaded on live events.
(() => {
    const root = document.querySelector(".js-charts");
    if (!root || !window.Chart) return;
    const money = v => "$" + Number(v).toLocaleString("en-US", { minimumFractionDigits: 2, maximumFractionDigits: 2 });
    const charts = {};
    let days = parseInt(root.dataset.days || "30", 10);

    const draw = (id, config) => {
        const el = document.getElementById(id);
        if (!el) return;
        if (charts[id]) { charts[id].data = config.data; charts[id].update(); return; }
        charts[id] = new Chart(el, config);
    };

    const load = async () => {
        let d;
        try { d = await (await fetch(`${root.dataset.chartUrl}?days=${days}`, { headers: { Accept: "application/json" } })).json(); } catch { return; }
        root.dataset.loaded = "true";
        // Horizontal bars: names on the y axis, values on the x axis.
        const hbar = isMoney => ({
            responsive: true, maintainAspectRatio: false, indexAxis: "y", plugins: { legend: { display: false },
                tooltip: { callbacks: { label: c => isMoney ? money(c.raw) : c.raw } } },
            scales: { x: { beginAtZero: true, ticks: { callback: v => isMoney ? money(v) : v, precision: 0 } }, y: { ticks: { autoSkip: false } } }
        });
        const opts = (y1Money, y2) => ({
            responsive: true, maintainAspectRatio: false, interaction: { mode: "index", intersect: false },
            plugins: { legend: { position: "bottom" }, tooltip: { callbacks: { label: c => `${c.dataset.label}: ${c.dataset.yAxisID === "y2" ? c.raw : (y1Money ? money(c.raw) : c.raw)}` } } },
            scales: { y: { beginAtZero: true, ticks: { callback: v => y1Money ? money(v) : v } }, ...(y2 ? { y2: { beginAtZero: true, position: "right", grid: { drawOnChartArea: false }, ticks: { precision: 0 } } } : {}) }
        });
        if (root.dataset.kind === "admin") {
            draw("chartSales", { type: "line", options: opts(true, true), data: { labels: d.labels, datasets: [
                { label: d.text.sales, data: d.sales, borderColor: "#198754", backgroundColor: "rgba(25,135,84,.12)", fill: true, tension: .3, cubicInterpolationMode: "monotone" },
                { label: d.text.online, data: d.online, borderColor: "#e1232e", borderDash: [4, 3], tension: .3, cubicInterpolationMode: "monotone", pointRadius: 0 },
                { label: d.text.orders, data: d.orders, type: "bar", yAxisID: "y2", backgroundColor: "rgba(13,110,253,.25)" }] } });
            draw("chartCommission", { type: "bar", options: { ...opts(true, false), plugins: { legend: { display: false } } }, data: { labels: d.commission.labels, datasets: [
                { label: d.text.commission, data: d.commission.values, backgroundColor: "#20c997" }] } });
            draw("chartProvince", { type: "bar", options: hbar(false), data: { labels: d.provinces.labels, datasets: [
                { label: d.text.provinceOrders, data: d.provinces.values, backgroundColor: "#6f42c1" }] } });
            draw("chartTop", { type: "bar", options: hbar(true), data: { labels: d.top.labels, datasets: [
                { label: d.text.revenue, data: d.top.values, backgroundColor: "#fd7e14" }] } });
        } else {
            draw("chartSales", { type: "line", options: opts(true, false), data: { labels: d.labels, datasets: [
                { label: d.text.sales, data: d.sales, borderColor: "#0d6efd", backgroundColor: "rgba(13,110,253,.1)", fill: true, tension: .3, cubicInterpolationMode: "monotone" },
                { label: d.text.earnings, data: d.earnings, borderColor: "#198754", tension: .3, cubicInterpolationMode: "monotone" }] } });
            draw("chartTop", { type: "bar", options: hbar(false), data: { labels: d.top.labels, datasets: [
                { label: d.text.units, data: d.top.values, backgroundColor: "#fd7e14" }] } });
        }
        draw("chartStatus", { type: "doughnut", options: { responsive: true, maintainAspectRatio: false, plugins: { legend: { position: "bottom" } } },
            data: { labels: d.status.labels, datasets: [{ data: d.status.counts, backgroundColor: d.status.colors }] } });
        root.dataset.version = String((parseInt(root.dataset.version || "0", 10) + 1));
    };

    document.querySelectorAll(".js-chart-days").forEach(b => b.addEventListener("click", () => {
        days = parseInt(b.dataset.days, 10);
        document.querySelectorAll(".js-chart-days").forEach(x => x.classList.toggle("active", x === b));
        load();
    }));
    let t = null;
    const later = () => { clearTimeout(t); t = setTimeout(load, 600); };
    document.addEventListener("live:dashboard", later);
    document.addEventListener("live:reconnected", later);
    load();
})();
