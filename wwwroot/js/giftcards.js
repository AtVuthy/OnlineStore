// "Check" for a gift card code: shows whether it is good and how much is on it. The checkout also tells the buyer what is left to pay.
(function () {
    "use strict";
    document.querySelectorAll(".js-giftcard-box").forEach(function (box) {
        var input = box.querySelector(".js-giftcard-code");
        var button = box.querySelector(".js-giftcard-check");
        var result = box.querySelector(".js-giftcard-result");
        if (!input || !button || !result) return;
        function show(text, good) { result.textContent = text; result.className = "small mt-1 js-giftcard-result " + (good ? "text-success" : "text-danger"); }
        button.addEventListener("click", function () {
            var code = input.value.trim();
            if (!code) { result.textContent = ""; return; }
            var token = (document.querySelector(".js-af input[name=__RequestVerificationToken]") || document.querySelector("input[name=__RequestVerificationToken]") || {}).value || "";
            button.disabled = true;
            fetch(box.dataset.checkUrl, {
                method: "POST",
                headers: { "Content-Type": "application/x-www-form-urlencoded", "RequestVerificationToken": token, "Accept": "application/json" },
                body: "code=" + encodeURIComponent(code)
            }).then(function (r) { return r.json(); }).then(function (d) {
                if (!d.ok) { show(d.message || "", false); return; }
                var total = parseFloat(box.dataset.total || "0");
                var bal = parseFloat(d.balance);
                var text = (box.dataset.tBalance || "Balance") + " " + d.balanceText + " · " + (box.dataset.tValid || "valid until") + " " + d.expires;
                if (total > 0) {
                    var pays = Math.min(bal, total);
                    text += " · " + (box.dataset.tPays || "pays") + " $" + pays.toFixed(2) + " " + (box.dataset.tLeft || "and leaves to pay") + " $" + (total - pays).toFixed(2);
                }
                show(text, true);
            }).catch(function () { show(box.dataset.tError || "Could not check the card. Please try again.", false); })
              .finally(function () { button.disabled = false; });
        });
    });
})();
