// Installable web app: registers the service worker and shows an "Install the app" link when the browser allows it.
(function () {
    if ('serviceWorker' in navigator && (location.protocol === 'https:' || location.hostname === 'localhost')) {
        window.addEventListener('load', function () { navigator.serviceWorker.register('/sw.js').catch(function () { /* the shop works without it */ }); });
    }

    var deferred = null;
    var link = document.getElementById('installApp');
    window.addEventListener('beforeinstallprompt', function (e) {
        e.preventDefault();
        deferred = e;
        if (link) link.classList.remove('d-none');
    });
    if (link) link.addEventListener('click', function (e) {
        e.preventDefault();
        if (!deferred) return;
        deferred.prompt();
        deferred.userChoice.finally(function () { deferred = null; link.classList.add('d-none'); });
    });
    window.addEventListener('appinstalled', function () { if (link) link.classList.add('d-none'); });
})();
