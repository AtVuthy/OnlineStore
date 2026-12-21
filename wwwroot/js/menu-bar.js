// Top menu bar (Admin -> Settings -> Top menu bar).
//  - Pinned or hiding bars: tells the page how tall the bar really is, so a link to a #section does not leave the section under the bar.
//  - "Hide it when scrolling down": hides the bar while scrolling down and shows it again while scrolling up.
// A bar that is not pinned (the html has no "nav-pin" class) needs no script.
(() => {
    const root = document.documentElement;
    const header = document.querySelector("header.site-header");
    if (!header || !root.classList.contains("nav-pin")) return;

    // The bar can be taller than usual (a long admin menu that wraps), so measure it: used by "scroll-padding-top" in site.css.
    const measure = () => root.style.setProperty("--nav-offset", (header.offsetHeight + 8) + "px");
    measure();
    window.addEventListener("resize", measure);
    if ("ResizeObserver" in window) new ResizeObserver(measure).observe(header);

    if (!root.classList.contains("nav-autohide")) return;

    const HIDE_AFTER = 80;      // never hide near the top of the page
    const SENSITIVITY = 8;      // ignore tiny movements (a finger resting on the screen)
    let last = window.scrollY, ticking = false;

    // Not on computers or not on phones, as set by the admin: there the bar is not sticky, so there is nothing to hide.
    const sticky = () => getComputedStyle(header).position === "sticky";
    // Keep the bar while it is in use: the folded menu is open, a menu is dropped down, or the search box has the cursor.
    const inUse = () => header.querySelector(".navbar-collapse.show, .dropdown-menu.show") !== null || header.contains(document.activeElement) && document.activeElement.matches("input, textarea, select");

    function update() {
        ticking = false;
        const y = Math.max(0, window.scrollY);
        if (!sticky()) { header.classList.remove("is-hidden"); last = y; return; }
        if (inUse() || y < HIDE_AFTER) { header.classList.remove("is-hidden"); last = y; return; }
        if (Math.abs(y - last) < SENSITIVITY) return;
        header.classList.toggle("is-hidden", y > last);      // down: hide, up: show
        last = y;
    }

    window.addEventListener("scroll", () => { if (!ticking) { ticking = true; requestAnimationFrame(update); } }, { passive: true });
    window.addEventListener("resize", update);
    // Jumping to a #section by a link, or focusing something inside the bar with the keyboard, shows the bar.
    header.addEventListener("focusin", () => header.classList.remove("is-hidden"));
})();
