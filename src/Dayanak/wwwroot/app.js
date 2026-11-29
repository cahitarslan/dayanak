// Dayanak UI: no framework, no build step. Talks to /api only.
const $ = (sel) => document.querySelector(sel);
const providerNames = { Ollama: "Yerel model", Anthropic: "Claude", OpenAI: "OpenAI" };
let info = null;
let lastSources = [];

const escapeHtml = (s) => s.replace(/[&<>"']/g, (c) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));

async function api(path, init) {
  const res = await fetch(path, init);
  if (!res.ok) {
    const body = await res.json().catch(() => null);
    throw new Error(body?.detail || body?.title || (res.status === 429 ? "Çok fazla soru soruldu, biraz bekleyin." : `Hata ${res.status}`));
  }
  return res.status === 204 ? null : res.json();
}

// ---------- info, providers, privacy note ----------
async function loadInfo() {
  info = await api("/api/info");
  const select = $("#provider");
  select.innerHTML = info.providers
    .map((p) => `<option value="${p.kind}" ${p.kind === info.defaultProvider ? "selected" : ""}>${providerNames[p.kind] ?? p.kind} · ${escapeHtml(p.model)}</option>`)
    .join("");
  select.disabled = info.providers.length < 2;
  $("#demo-banner").hidden = !info.demoMode;
  $("#upload").hidden = !info.uploadsEnabled;
  $("#admin-key").hidden = !info.adminKeyRequired;
  $("#admin-key").value = sessionStorage.getItem("dayanak-admin-key") ?? "";
  $("#question").maxLength = info.maxQuestionChars;
  updatePrivacy();
}

function updatePrivacy() {
  const kind = $("#provider").value;
  $("#privacy-text").textContent = kind === "Ollama"
    ? "Belgeler, sorular ve cevaplar bu sunucudan çıkmaz. Model de burada çalışıyor."
    : `Belgeler bu sunucuda kalır. Soru ve bulunan kaynak parçaları cevap için ${providerNames[kind]} API'sine gönderilir.`;
}

// ---------- documents ----------
let pollTimer = null;
async function loadDocuments() {
  const docs = await api("/api/documents");
  $("#doc-count").textContent = `${docs.filter((d) => d.status === "Ready").length} hazır`;
  const statusText = { Ready: "hazır", Pending: "sırada", Processing: "işleniyor", Failed: "hata" };
  $("#doc-list").innerHTML = docs.map((d) => {
    const ext = d.fileName.split(".").pop().toLowerCase();
    const detail = d.status === "Failed" ? escapeHtml(d.error ?? "") : d.status === "Ready" ? `${d.chunkCount} parça` : "";
    return `<li>
      <span class="icon ${ext}">${ext.toUpperCase()}</span>
      <a class="name" href="/api/documents/${d.id}/file" target="_blank" rel="noopener">${escapeHtml(d.title)}<small>${detail}</small></a>
      <span>${info?.uploadsEnabled ? `<button class="del" data-id="${d.id}" title="Sil" aria-label="${escapeHtml(d.title)} belgesini sil">×</button>` : ""}
      <span class="status ${d.status}">${statusText[d.status]}</span></span>
    </li>`;
  }).join("") || `<li class="muted small">Henüz belge yok. Bir PDF ya da Word dosyası yükleyin.</li>`;

  clearTimeout(pollTimer);
  if (docs.some((d) => d.status === "Pending" || d.status === "Processing")) pollTimer = setTimeout(loadDocuments, 1500);
}

function adminHeaders() {
  const key = $("#admin-key").value.trim();
  if (key) sessionStorage.setItem("dayanak-admin-key", key);
  return key ? { "X-Admin-Key": key } : {};
}

async function upload(files) {
  for (const file of files) {
    $("#upload-msg").textContent = `${file.name} yükleniyor…`;
    const form = new FormData();
    form.append("file", file);
    try {
      await api("/api/documents", { method: "POST", body: form, headers: adminHeaders() });
      $("#upload-msg").textContent = `${file.name} sıraya alındı, işleniyor.`;
    } catch (e) {
      $("#upload-msg").textContent = `${file.name}: ${e.message}`;
    }
    await loadDocuments();
  }
}

$("#file").addEventListener("change", (e) => { upload([...e.target.files]); e.target.value = ""; });
const zone = $("#upload");
["dragenter", "dragover"].forEach((t) => zone.addEventListener(t, (e) => { e.preventDefault(); zone.classList.add("over"); }));
["dragleave", "drop"].forEach((t) => zone.addEventListener(t, () => zone.classList.remove("over")));
zone.addEventListener("drop", (e) => { e.preventDefault(); upload([...e.dataTransfer.files]); });

$("#doc-list").addEventListener("click", async (e) => {
  const button = e.target.closest(".del");
  if (!button) return;
  try {
    await api(`/api/documents/${button.dataset.id}`, { method: "DELETE", headers: adminHeaders() });
  } catch (err) {
    $("#upload-msg").textContent = err.message;
  }
  loadDocuments();
});

// ---------- asking ----------
function renderAnswer(text) {
  // Tiny, safe formatting: escape first, then bullets, bold and [n] citations.
  const html = escapeHtml(text)
    .replace(/\*\*(.+?)\*\*/g, "<b>$1</b>")
    .replace(/\[(\d+(?:\s*,\s*\d+)*)\]/g, (_, nums) =>
      nums.split(",").map((n) => `<button class="cite" data-n="${n.trim()}" aria-label="Kaynak ${n.trim()}">${n.trim()}</button>`).join(""));
  const blocks = [];
  let list = null;
  for (const line of html.split("\n")) {
    const item = line.match(/^\s*[-*•]\s+(.*)/);
    if (item) { (list ??= []).push(`<li>${item[1]}</li>`); continue; }
    if (list) { blocks.push(`<ul>${list.join("")}</ul>`); list = null; }
    if (line.trim()) blocks.push(`<p>${line}</p>`);
  }
  if (list) blocks.push(`<ul>${list.join("")}</ul>`);
  return blocks.join("");
}

function renderSources(sources, cited = null) {
  lastSources = sources;
  $("#sources").hidden = sources.length === 0;
  $("#source-list").innerHTML = sources.map((s) => {
    const used = cited ? (cited.includes(s.no) ? "used" : "unused") : "";
    const where = [s.page ? `sayfa ${s.page}` : null, s.heading].filter(Boolean).map(escapeHtml).join(" · ");
    return `<li id="src-${s.no}" class="source ${used}">
      <header><span class="no">${s.no}</span><b>${escapeHtml(s.document)}</b><span class="where">${where}</span></header>
      <p>${escapeHtml(s.text)}</p>
      <button class="more" type="button">Tamamını göster</button>
    </li>`;
  }).join("");
}

$("#source-list").addEventListener("click", (e) => {
  if (e.target.matches(".more")) {
    const li = e.target.closest(".source");
    li.classList.toggle("open");
    e.target.textContent = li.classList.contains("open") ? "Kısalt" : "Tamamını göster";
  }
});

$("#answer-text").addEventListener("click", (e) => {
  const n = e.target.closest(".cite")?.dataset.n;
  const el = n && document.getElementById(`src-${n}`);
  if (!el) return;
  el.scrollIntoView({ behavior: "smooth", block: "center" });
  el.classList.add("flash", "open");
  setTimeout(() => el.classList.remove("flash"), 1600);
});

function setState(text, cls = "") {
  const pill = $("#answer-state");
  pill.textContent = text;
  pill.className = `pill ${cls}`;
}

async function ask(question) {
  const button = $("#ask-button");
  button.disabled = true;
  $("#answer").hidden = false;
  $("#answer-meta").textContent = "";
  const out = $("#answer-text");
  out.innerHTML = "";
  out.classList.add("streaming");
  renderSources([]);
  setState("Kaynaklar aranıyor…");

  let text = "";
  try {
    const res = await fetch("/api/ask", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ question, provider: $("#provider").value || null }),
    });
    if (!res.ok) {
      const body = await res.json().catch(() => null);
      throw new Error(body?.detail || (res.status === 429 ? "Çok fazla soru soruldu, biraz bekleyip tekrar deneyin." : `Hata ${res.status}`));
    }

    // Server-sent events over a POST response: parse "event:" / "data:" frames by hand.
    const reader = res.body.pipeThrough(new TextDecoderStream()).getReader();
    let buffer = "";
    for (;;) {
      const { value, done } = await reader.read();
      if (done) break;
      buffer += value;
      let cut;
      while ((cut = buffer.indexOf("\n\n")) >= 0) {
        const frame = buffer.slice(0, cut);
        buffer = buffer.slice(cut + 2);
        const event = frame.match(/^event: (.*)$/m)?.[1];
        const data = frame.match(/^data: (.*)$/m)?.[1];
        if (!event || !data) continue;
        const payload = JSON.parse(data);

        if (event === "sources") {
          renderSources(payload.sources);
          setState(payload.sources.length ? `${payload.sources.length} parça bulundu, cevap yazılıyor…` : "Eşleşen parça yok");
        } else if (event === "delta") {
          text += payload.text;
          out.innerHTML = renderAnswer(text);
        } else if (event === "done") {
          renderSources(lastSources, payload.cited);
          setState(payload.answered ? `${payload.cited.length} kaynağa dayanıyor` : "Belgelerde yok", payload.answered ? "ok" : "none");
          const secs = (ms) => (ms / 1000).toLocaleString("tr-TR", { maximumFractionDigits: 1 });
          $("#answer-meta").textContent = `${providerNames[payload.provider] ?? payload.provider} · ${payload.model} · ilk kelime ${secs(payload.firstTokenMs)} sn · toplam ${secs(payload.totalMs)} sn`;
        } else if (event === "error") {
          throw new Error(payload.message);
        }
      }
    }
  } catch (e) {
    setState("Hata", "err");
    out.innerHTML = `<p>${escapeHtml(e.message)}</p>`;
  } finally {
    out.classList.remove("streaming");
    button.disabled = false;
  }
}

const q = $("#question");
q.addEventListener("input", () => { $("#char-count").textContent = `${q.value.length} / ${q.maxLength}`; });
q.addEventListener("keydown", (e) => { if (e.key === "Enter" && !e.shiftKey) { e.preventDefault(); $("#ask-form").requestSubmit(); } });
$("#ask-form").addEventListener("submit", (e) => { e.preventDefault(); if (q.value.trim().length >= 3) ask(q.value.trim()); });
$("#examples").addEventListener("click", (e) => {
  if (e.target.tagName !== "BUTTON") return;
  q.value = e.target.textContent;
  q.dispatchEvent(new Event("input"));
  ask(q.value);
});
$("#provider").addEventListener("change", updatePrivacy);

loadInfo().then(loadDocuments).catch((e) => { $("#upload-msg").textContent = e.message; });
