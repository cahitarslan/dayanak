// Interactive walkthrough of Dayanak's pipeline. The search part is not faked: vector ranks are real
// distances in this scene, keyword ranks come from term matches, and the fusion uses the same RRF formula
// (k = 60) as the server.
import * as THREE from "./vendor/three/three.module.min.js";

const $ = (s) => document.querySelector(s);
const canvas = $("#scene");
const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
renderer.setPixelRatio(Math.min(devicePixelRatio, 2));
const scene = new THREE.Scene();
const camera = new THREE.PerspectiveCamera(45, 1, 0.1, 100);
camera.position.set(0, 1.5, 13);
camera.lookAt(0, -0.3, 0);
const world = new THREE.Group();
scene.add(world);
scene.add(new THREE.AmbientLight(0xffffff, 0.75));
const sun = new THREE.DirectionalLight(0xffffff, 1.4);
sun.position.set(4, 6, 8);
scene.add(sun);

const COLORS = [0xe0a43a, 0x5aa9e6, 0xc96f53, 0x8fbf6a, 0xb48ad6];
const DOCS = ["Personel Yönetmeliği", "Masraf Politikası", "Bilgi Güvenliği", "İade Prosedürü", "KVKK Metni"];
const SHORT = ["Personel", "Masraf", "Güvenlik", "İade", "KVKK"];
const PER_DOC = 12;
const rand = mulberry32(7);

// ---------- documents and their chunks ----------
const docGroups = DOCS.map((_, d) => {
  const slab = new THREE.Mesh(new THREE.BoxGeometry(1.5, 2, 0.12), new THREE.MeshStandardMaterial({ color: COLORS[d], roughness: 0.6 }));
  slab.position.set(-4 + d * 2, 0, 0);
  world.add(slab);
  return slab;
});

const centers = DOCS.map((_, d) => {
  const a = (d / DOCS.length) * Math.PI * 2 + 0.4;
  return new THREE.Vector3(Math.cos(a) * 3.2, Math.sin(d * 1.7) * 1.4, Math.sin(a) * 3.2);
});

// Chunk 0 and 1 of the first document are the passages about annual leave; a few others share words with the question.
const keywordHits = new Set([0, 1, 3, 14, 40]);
const chunks = [];
DOCS.forEach((_, d) => {
  for (let i = 0; i < PER_DOC; i++) {
    const id = d * PER_DOC + i;
    const mesh = new THREE.Mesh(new THREE.BoxGeometry(0.34, 0.22, 0.04), new THREE.MeshStandardMaterial({ color: COLORS[d], roughness: 0.5, emissive: 0x000000 }));
    const onSlab = new THREE.Vector3(-4 + d * 2 + ((i % 3) - 1) * 0.42, 0.75 - Math.floor(i / 3) * 0.5, 0.08);
    const spread = d === 0 && i < 2 ? 0.35 : 1.1; // the two leave passages sit close to each other
    const inSpace = centers[d].clone().add(new THREE.Vector3((rand() - 0.5) * spread * 2, (rand() - 0.5) * spread * 2, (rand() - 0.5) * spread * 2));
    mesh.position.copy(onSlab);
    mesh.visible = false;
    world.add(mesh);
    chunks.push({ id, doc: d, mesh, onSlab, inSpace, keyword: keywordHits.has(id) });
  }
});

const query = new THREE.Mesh(new THREE.SphereGeometry(0.2, 32, 16), new THREE.MeshStandardMaterial({ color: 0xe0a43a, emissive: 0xe0a43a, emissiveIntensity: 0.7 }));
const queryTarget = centers[0].clone().add(new THREE.Vector3(0.25, 0.15, 0.2));
query.visible = false;
world.add(query);

// The model: a ring core. The server box: a translucent cube around everything when the model runs locally.
const model = new THREE.Mesh(new THREE.TorusKnotGeometry(0.45, 0.14, 120, 16), new THREE.MeshStandardMaterial({ color: 0x2ee6c9, emissive: 0x0b5f55, roughness: 0.3 }));
model.position.set(0, -2.6, 0);
model.visible = false;
world.add(model);
const serverBox = new THREE.LineSegments(new THREE.EdgesGeometry(new THREE.BoxGeometry(10.5, 7.5, 9)), new THREE.LineBasicMaterial({ color: 0x6fc3bb, transparent: true, opacity: 0.35 }));
serverBox.position.y = -0.4;
world.add(serverBox);
const cloud = new THREE.Group();
[[0, 0, 0, 0.7], [0.7, 0.1, 0, 0.55], [-0.7, 0.05, 0, 0.5], [0.3, 0.45, 0, 0.5]].forEach(([x, y, z, r]) => {
  const puff = new THREE.Mesh(new THREE.SphereGeometry(r, 24, 12), new THREE.MeshStandardMaterial({ color: 0xdfe7ec, transparent: true, opacity: 0.85 }));
  puff.position.set(x, y, z);
  cloud.add(puff);
});
cloud.position.set(7.5, 2.8, 0);
cloud.visible = false;
world.add(cloud);

const lines = new THREE.Group();
world.add(lines);

// ---------- the real ranking ----------
function rankings() {
  const vector = [...chunks].sort((a, b) => a.inSpace.distanceTo(queryTarget) - b.inSpace.distanceTo(queryTarget)).slice(0, 6);
  const keyword = chunks.filter((c) => c.keyword).sort((a, b) => a.id - b.id); // ts_rank order; ties by id like the server
  const score = new Map();
  [keyword, vector].forEach((list) => list.forEach((c, r) => score.set(c, (score.get(c) ?? 0) + 1 / (60 + r + 1))));
  const fused = [...score.entries()].sort((a, b) => b[1] - a[1]).slice(0, 4).map(([c]) => c);
  return { vector, keyword, fused, score };
}
const R = rankings();

// ---------- steps ----------
const STEPS = [
  { title: "Belgeler yüklenir", text: "Şirket PDF, Word ya da metin dosyalarını yükler. Dosyanın türü uzantısından değil içeriğinden kontrol edilir; aynı dosya iki kez yüklenemez." },
  { title: "Parçalara bölünür", text: "Her belge yaklaşık bin karakterlik parçalara bölünür. Bir parça hiçbir zaman iki sayfaya ya da iki bölüme yayılmaz, böylece kaynak gösterildiğinde sayfa ve bölüm doğru olur." },
  { title: "Anlam uzayına yerleşir", text: "Bir gömme modeli (yerelde bge-m3) her parçayı bir sayı dizisine çevirir. Aynı konudan bahseden parçalar, farklı kelimeler kullansa bile birbirine yakın düşer. Renkler belgeleri gösteriyor." },
  { title: "Soru gelir", text: "\"Yıllık izin kaç gün?\" sorusu da aynı modelle sayıya çevrilir ve uzayda kendi yerine oturur. Aynı anda Türkçe kurallarla küçük harfe çevrilip kelime köklerine ayrılır: yıllı, izin, gün." },
  { title: "İki arama birleşir", text: "Kelime araması \"14 gün\" gibi tam ifadeleri yakalar, anlam araması \"tatil\" ile \"izin\" gibi eş anlamları. İki sıralama, puanları birbirine benzemediği için sıra numarasıyla birleştirilir (RRF). İki listede de üstte olan parçalar kazanır." },
  { title: "Kaynaklı cevap", text: "Yalnızca seçilen parçalar numaralanıp modele verilir. Model bu metinlerin dışına çıkmaz, her bilginin yanına kaynak numarasını yazar. Cevap belgelerde yoksa uydurmak yerine bunu söyler." },
];

let step = -1;
let t0 = performance.now();
let mode = "local";

function setStep(n) {
  step = Math.max(0, Math.min(STEPS.length - 1, n));
  t0 = performance.now();
  $("#step-title").textContent = STEPS[step].title;
  $("#step-text").textContent = STEPS[step].text;
  document.querySelectorAll("#steps button").forEach((b) => b.classList.toggle("on", Number(b.dataset.step) === step));
  $("#rrf").hidden = step !== 4;
  $("#answer-card").hidden = step !== 5;
  if (step === 4) renderTable();
  drawLines();
}

function renderTable() {
  const rows = [...R.score.entries()].sort((a, b) => b[1] - a[1]).slice(0, 6);
  const rankOf = (list, c) => { const i = list.indexOf(c); return i < 0 ? "—" : i + 1; };
  $("#rrf-body").innerHTML = rows.map(([c, s]) => `<tr class="${R.fused.includes(c) ? "win" : ""}">
    <td>${SHORT[c.doc]} #${(c.id % PER_DOC) + 1}</td><td>${rankOf(R.keyword, c)}</td><td>${rankOf(R.vector, c)}</td><td>${s.toFixed(4)}</td></tr>`).join("");
}

function drawLines() {
  lines.clear();
  if (step < 4) return;
  const mat = new THREE.LineBasicMaterial({ color: 0x6fc3bb, transparent: true, opacity: 0.6 });
  R.vector.forEach((c) => lines.add(new THREE.Line(new THREE.BufferGeometry().setFromPoints([queryTarget, c.inSpace]), mat)));
}

const ease = (x) => (x < 0.5 ? 4 * x * x * x : 1 - Math.pow(-2 * x + 2, 3) / 2);

function update(now) {
  const p = ease(Math.min(1, (now - t0) / 1400));
  const space = step >= 2;
  docGroups.forEach((slab) => {
    slab.visible = step <= 2;
    const target = step === 0 ? 1 : step === 1 ? 0.35 : 1 - p;
    slab.material.opacity = Math.max(0.05, step === 0 ? 1 : step === 1 ? 1 - 0.65 * p : 0.35 * target);
    slab.material.transparent = step > 0;
  });
  chunks.forEach((c, i) => {
    c.mesh.visible = step >= 1;
    const delay = Math.min(1, Math.max(0, p * 1.6 - (i / chunks.length) * 0.6));
    if (step === 1) c.mesh.position.lerpVectors(c.onSlab, c.onSlab.clone().add(new THREE.Vector3(0, 0, 0.6)), delay);
    else if (step === 2) c.mesh.position.lerpVectors(c.onSlab.clone().add(new THREE.Vector3(0, 0, 0.6)), c.inSpace, delay);
    else if (space && step < 5) c.mesh.position.copy(c.inSpace);

    const m = c.mesh.material;
    m.emissive.setHex(0x000000);
    c.mesh.scale.setScalar(1);
    if (step >= 4) {
      if (R.fused.includes(c)) { m.emissive.setHex(0x2ee6c9); m.emissiveIntensity = 0.6 + 0.3 * Math.sin(now / 250); c.mesh.scale.setScalar(1.35); }
      else if (c.keyword) { m.emissive.setHex(0xf1d27a); m.emissiveIntensity = 0.35; }
      else if (R.vector.includes(c)) { m.emissive.setHex(0x6fc3bb); m.emissiveIntensity = 0.3; }
      else m.opacity = 0.35;
      m.transparent = !R.fused.includes(c);
    } else { m.transparent = false; m.opacity = 1; }

    if (step === 5) {
      const rank = R.fused.indexOf(c);
      if (rank >= 0) {
        // Selected passages travel to the model; in cloud mode they continue out of the server box.
        const dest = mode === "local" ? model.position.clone().add(new THREE.Vector3((rank - 1.5) * 0.5, 0.9, 0)) : cloud.position.clone().add(new THREE.Vector3((rank - 1.5) * 0.4, -0.8, 0.4));
        c.mesh.position.lerpVectors(c.inSpace, dest, ease(Math.min(1, (now - t0) / 1600)));
      } else c.mesh.position.copy(c.inSpace);
    }
  });

  query.visible = step >= 3;
  if (step === 3) query.position.lerpVectors(new THREE.Vector3(0, 4.5, 3), queryTarget, p);
  else if (step > 3) query.position.copy(queryTarget);
  query.scale.setScalar(1 + 0.12 * Math.sin(now / 300));

  model.visible = step === 5 && mode === "local";
  model.rotation.x += 0.01; model.rotation.y += 0.015;
  cloud.visible = mode === "cloud";
  serverBox.material.opacity = 0.25 + 0.1 * Math.sin(now / 900);
}

// ---------- interaction ----------
let dragging = false, lastX = 0, lastY = 0, rotY = -0.35, rotX = 0.12, autoSpin = true;
canvas.addEventListener("pointerdown", (e) => { dragging = true; autoSpin = false; lastX = e.clientX; lastY = e.clientY; canvas.setPointerCapture(e.pointerId); });
canvas.addEventListener("pointermove", (e) => {
  if (!dragging) return;
  rotY += (e.clientX - lastX) * 0.006; rotX = Math.max(-0.6, Math.min(0.8, rotX + (e.clientY - lastY) * 0.004));
  lastX = e.clientX; lastY = e.clientY;
});
canvas.addEventListener("pointerup", () => { dragging = false; });

document.querySelectorAll("#steps button").forEach((b) => b.addEventListener("click", () => { stopPlay(); setStep(Number(b.dataset.step)); }));
$("#prev").addEventListener("click", () => { stopPlay(); setStep(step - 1); });
$("#next").addEventListener("click", () => { stopPlay(); setStep(step + 1); });

let playTimer = null;
function stopPlay() { clearInterval(playTimer); playTimer = null; $("#play").textContent = "Oynat"; }
$("#play").addEventListener("click", () => {
  if (playTimer) return stopPlay();
  $("#play").textContent = "Durdur";
  if (step >= STEPS.length - 1) setStep(0);
  playTimer = setInterval(() => (step >= STEPS.length - 1 ? stopPlay() : setStep(step + 1)), 4200);
});

function setMode(m) {
  mode = m;
  $("#mode-local").classList.toggle("on", m === "local");
  $("#mode-cloud").classList.toggle("on", m === "cloud");
  $("#mode-text").textContent = m === "local"
    ? "Model, Ollama ile şirketin kendi sunucusunda çalışır. Belgeler, sorular ve cevaplar kutunun dışına hiç çıkmaz. API anahtarı gerekmez."
    : "Şirket kendi Claude ya da OpenAI anahtarını girer. Belgeler yine sunucuda kalır; yalnızca soru ve seçilen birkaç parça API'ye gider.";
  if (step === 5) t0 = performance.now();
}
$("#mode-local").addEventListener("click", () => setMode("local"));
$("#mode-cloud").addEventListener("click", () => setMode("cloud"));

function resize() {
  const { clientWidth: w, clientHeight: h } = canvas.parentElement;
  renderer.setSize(w, h, false);
  camera.aspect = w / h;
  camera.position.z = w < 600 ? 17 : 13;
  camera.updateProjectionMatrix();
}
addEventListener("resize", resize);

const reduceMotion = matchMedia("(prefers-reduced-motion: reduce)").matches;
function frame(now) {
  if (autoSpin && !reduceMotion) rotY += 0.0015;
  world.rotation.set(rotX, rotY, 0);
  update(reduceMotion ? t0 + 5000 : now);
  renderer.render(scene, camera);
  requestAnimationFrame(frame);
}

function mulberry32(seed) {
  return () => { seed |= 0; seed = (seed + 0x6d2b79f5) | 0; let t = Math.imul(seed ^ (seed >>> 15), 1 | seed); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
}

resize();
setMode("local");
setStep(0);
requestAnimationFrame(frame);
