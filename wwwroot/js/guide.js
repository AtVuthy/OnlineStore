// Guide video page: the "start" button turns on only when the video has played to the end; seeking ahead is undone.
(() => {
    const video = document.querySelector(".js-guide-video");
    if (!video) return;
    const free = video.dataset.free === "1";
    const bar = document.querySelector(".js-guide-progress");
    const done = document.querySelector(".js-guide-done");
    const dur = document.querySelector(".js-guide-duration");
    let furthest = 0;
    video.addEventListener("loadedmetadata", () => { if (dur) dur.value = Math.round(video.duration || 0); });
    video.addEventListener("timeupdate", () => {
        if (!video.seeking && video.currentTime > furthest && video.currentTime - furthest < 2) furthest = video.currentTime;
        if (bar && video.duration) bar.style.width = Math.min(100, furthest / video.duration * 100) + "%";
    });
    video.addEventListener("seeking", () => {
        if (!free && video.currentTime > furthest + 1) video.currentTime = furthest;   // no skipping ahead
    });
    video.addEventListener("ended", () => {
        furthest = video.duration;
        if (bar) bar.style.width = "100%";
        if (done) { done.disabled = false; done.focus(); document.querySelector(".js-guide-hint")?.classList.add("d-none"); }
    });
})();
