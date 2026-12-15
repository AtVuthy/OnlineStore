// Chat page: send with fetch, receive through the live connection (live.js), keep the list and unread state in step.
(() => {
    const chat = document.querySelector(".js-chat");
    const box = chat?.querySelector(".js-chat-messages");
    const me = chat?.dataset.me;
    // Admin support page: every admin's message is "ours" (the marketplace answers as a team).
    const team = chat?.dataset.side === "support" || (!chat && document.querySelector(".js-chat-list[data-side=support]"));
    const isMine = m => team ? !!m.fromSupport : m.senderId === me;
    const fmt = iso => {
        const d = new Date(iso);
        return d.toLocaleDateString(document.documentElement.lang || undefined, { day: "2-digit", month: "short", year: "numeric" }) + " " + d.toTimeString().slice(0, 5);
    };
    const mmss = s => Math.floor(s / 60) + ":" + String(s % 60).padStart(2, "0");
    const voiceLabel = "🎤 " + (chat?.dataset.voiceLabel || "Voice message");
    const scroll = () => { if (box) box.scrollTop = box.scrollHeight; };

    // Build a bubble with textContent only (user text is never parsed as HTML).
    const bubble = m => {
        const row = document.createElement("div"); row.className = "d-flex mb-2 js-msg"; row.dataset.id = m.id;
        const b = document.createElement("div"); b.className = "chat-bubble " + (isMine(m) ? "chat-mine" : "chat-theirs");
        if (team) { const n = document.createElement("div"); n.className = "small fw-semibold"; n.textContent = m.fromSupport ? (m.teamMember || m.senderName) : m.senderName; b.appendChild(n); }
        const ctx = (icon, text, href) => {
            const c = document.createElement("div"); c.className = "chat-context mb-1";
            const i = document.createElement("i"); i.className = "bi " + icon; c.append(i, " ");
            if (href) { const a = document.createElement("a"); a.href = href; a.textContent = text; c.appendChild(a); } else c.append(text);
            b.appendChild(c);
        };
        if (m.product) ctx("bi-box-seam", m.product.name, "/Products/Details/" + m.product.id);
        if (m.order) ctx("bi-receipt", "#" + m.order.number);
        if (m.audio) {
            const v = document.createElement("div"); v.className = "js-voice-msg d-flex align-items-center gap-2";
            const i = document.createElement("i"); i.className = "bi bi-mic-fill";
            const a = document.createElement("audio"); a.controls = true; a.preload = "none"; a.src = chat?.dataset.voiceBase ? chat.dataset.voiceBase + m.id : m.audio.url;
            const len = document.createElement("span"); len.className = "small"; len.textContent = mmss(m.audio.seconds);
            v.append(i, a, len); b.appendChild(v);
        } else {
            const body = document.createElement("div"); body.className = "js-body"; body.textContent = m.body; b.appendChild(body);
        }
        const time = document.createElement("div"); time.className = "chat-time text-end"; time.textContent = fmt(m.sentAt); b.appendChild(time);
        row.appendChild(b); return row;
    };
    const append = m => {
        if (!box || box.querySelector(`.js-msg[data-id="${m.id}"]`)) return;   // already shown (own send + live echo)
        box.querySelector(".js-empty")?.remove();
        box.appendChild(bubble(m)); scroll();
    };
    // Local times for server-rendered bubbles
    box?.querySelectorAll(".chat-time[data-utc]").forEach(t => t.textContent = fmt(t.dataset.utc));
    scroll();

    // Conversation list: move the chat to the top, update preview and unread dot.
    const touchList = m => {
        const item = document.querySelector(`.js-conv[data-conversation-id="${m.conversationId}"]`);
        if (!item) return;
        item.querySelector(".js-conv-last").textContent = m.audio ? voiceLabel : m.body;
        const isOpen = chat && String(m.conversationId) === chat.dataset.conversationId;
        item.querySelector(".js-conv-dot")?.classList.toggle("d-none", isOpen || isMine(m));
        item.parentElement.prepend(item);
    };

    document.addEventListener("live:chat", e => {
        const m = e.detail;
        touchList(m);
        if (chat && String(m.conversationId) === chat.dataset.conversationId) {
            append(m);
            if (!isMine(m)) {
                const token = chat.querySelector("input[name=__RequestVerificationToken]")?.value;
                fetch(chat.dataset.readUrl, { method: "POST", headers: { "Content-Type": "application/x-www-form-urlencoded", "RequestVerificationToken": token || "" }, body: new URLSearchParams({ conversationId: m.conversationId }) });
            }
        }
    });

    const form = chat?.querySelector(".js-chat-form");
    if (!form) return;
    const input = form.querySelector(".js-chat-input"), err = form.querySelector(".js-chat-error"), send = form.querySelector(".js-chat-send");
    form.querySelector(".js-context-remove")?.addEventListener("click", () => form.querySelector(".js-context")?.remove());
    input.addEventListener("keydown", e => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); form.requestSubmit(); } });
    input.addEventListener("input", () => { input.style.height = "auto"; input.style.height = Math.min(input.scrollHeight, 160) + "px"; });
    form.addEventListener("submit", async e => {
        e.preventDefault();
        if (!input.value.trim()) return;
        send.disabled = true; err.classList.add("d-none");
        try {
            const r = await fetch(form.action, { method: "POST", body: new FormData(form), headers: { Accept: "application/json" } });
            const j = await r.json();
            if (j.ok) {
                append(j.message); touchList(j.message);
                input.value = ""; input.style.height = "auto";
                form.querySelector(".js-context")?.remove();     // the context goes with the first message only
            } else { err.textContent = j.error; err.classList.remove("d-none"); }
        } catch { err.textContent = (window.i18n || {}).reconnecting || "Error"; err.classList.remove("d-none"); }
        finally { send.disabled = false; input.focus(); }
    });
    input.focus();

    // ---- Voice messages: tap the microphone, talk (up to 2 minutes), then send or cancel.
    // Needs a secure page (HTTPS) and MediaRecorder; otherwise the button stays hidden.
    const startBtn = form.querySelector(".js-voice-start"), bar = form.querySelector(".js-voice-bar");
    if (!startBtn || !bar || !window.isSecureContext || !navigator.mediaDevices?.getUserMedia || !window.MediaRecorder) return;
    startBtn.classList.remove("d-none");
    const timeEl = bar.querySelector(".js-voice-time"), max = +bar.dataset.max || 120;
    const type = ["audio/webm;codecs=opus", "audio/webm", "audio/mp4", "audio/ogg;codecs=opus"].find(t => MediaRecorder.isTypeSupported(t)) || "";
    let rec = null, chunks = [], started = 0, tick = null, sendAfterStop = false;
    const showBar = on => { bar.classList.toggle("d-none", !on); bar.classList.toggle("d-flex", on); startBtn.disabled = on; input.disabled = on; };
    const stopAll = () => { clearInterval(tick); rec?.stream.getTracks().forEach(t => t.stop()); };
    const showError = text => { err.textContent = text; err.classList.remove("d-none"); };

    startBtn.addEventListener("click", async () => {
        err.classList.add("d-none");
        let stream;
        try { stream = await navigator.mediaDevices.getUserMedia({ audio: true }); }
        catch { showError(chat.dataset.micError || "Microphone not available."); return; }
        chunks = []; sendAfterStop = false;
        rec = new MediaRecorder(stream, type ? { mimeType: type } : undefined);
        rec.ondataavailable = e => { if (e.data.size) chunks.push(e.data); };
        rec.onstop = async () => {
            stopAll(); showBar(false);
            if (!sendAfterStop || !chunks.length) return;
            const seconds = Math.max(1, Math.round((Date.now() - started) / 1000));
            const blob = new Blob(chunks, { type: (rec.mimeType || type || "audio/webm").split(";")[0] });
            const fd = new FormData();
            fd.append("conversationId", form.querySelector("input[name=conversationId]").value);
            fd.append("seconds", Math.min(seconds, max));
            const ctxP = form.querySelector(".js-context input[name=productId]"), ctxO = form.querySelector(".js-context input[name=orderId]");
            if (ctxP) fd.append("productId", ctxP.value);
            if (ctxO) fd.append("orderId", ctxO.value);
            fd.append("audio", blob, "voice" + (blob.type.includes("mp4") ? ".m4a" : blob.type.includes("ogg") ? ".ogg" : ".webm"));
            fd.append("__RequestVerificationToken", form.querySelector("input[name=__RequestVerificationToken]").value);
            send.disabled = true;
            try {
                const j = await (await fetch(bar.dataset.url, { method: "POST", body: fd, headers: { Accept: "application/json" } })).json();
                if (j.ok) { append(j.message); touchList(j.message); form.querySelector(".js-context")?.remove(); }
                else showError(j.error);
            } catch { showError((window.i18n || {}).reconnecting || "Error"); }
            finally { send.disabled = false; }
        };
        rec.start(1000);
        started = Date.now(); timeEl.textContent = "0:00"; showBar(true);
        tick = setInterval(() => {
            const s = Math.floor((Date.now() - started) / 1000);
            timeEl.textContent = mmss(s);
            if (s >= max) { sendAfterStop = true; rec.stop(); }   // stops and sends by itself at the limit
        }, 250);
    });
    bar.querySelector(".js-voice-send").addEventListener("click", () => { sendAfterStop = true; rec?.state !== "inactive" && rec.stop(); });
    bar.querySelector(".js-voice-cancel").addEventListener("click", () => { sendAfterStop = false; rec?.state !== "inactive" && rec.stop(); });
})();
