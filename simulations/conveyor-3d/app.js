import * as THREE from 'three';
import { OrbitControls } from './vendor/OrbitControls.js';
import { ConveyorModel, FAULT_LABELS } from './model.mjs';

const model = new ConveyorModel();
const $ = id => document.getElementById(id);
const formatTime = ms => `${String(Math.floor(ms / 60000)).padStart(2, '0')}:${(ms % 60000 / 1000).toFixed(1).padStart(4, '0')}`;
let running = false, speed = 1, eventVersion = -1, uiAt = 0;
const viewport = $('viewport');
const scene = new THREE.Scene();
scene.background = new THREE.Color('#101d2a');
scene.fog = new THREE.Fog('#101d2a', 55, 95);
const camera = new THREE.PerspectiveCamera(38, 1, .1, 120);
const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
renderer.setPixelRatio(Math.min(window.devicePixelRatio, 1.75));
renderer.shadowMap.enabled = true;
renderer.shadowMap.type = THREE.PCFSoftShadowMap;
renderer.outputColorSpace = THREE.SRGBColorSpace;
renderer.toneMapping = THREE.ACESFilmicToneMapping;
renderer.toneMappingExposure = 1.45;
viewport.prepend(renderer.domElement);
renderer.domElement.setAttribute('aria-label', 'Mô hình 3D hai camera, PLC, bộ loại và hai làn đóng thùng');
renderer.domElement.setAttribute('role', 'img');
const controls = new OrbitControls(camera, renderer.domElement);
controls.enableDamping = true;
controls.dampingFactor = .085;
controls.minDistance = 9; controls.maxDistance = 68;
controls.maxPolarAngle = Math.PI / 2.06;
controls.target.set(.3, .8, .5);

const ambient = new THREE.HemisphereLight('#c2e4ff', '#29413f', 2.3); scene.add(ambient);
const key = new THREE.DirectionalLight('#ffffff', 3.5); key.position.set(-5, 18, 10); key.castShadow = true;
key.shadow.mapSize.set(2048, 2048); key.shadow.camera.left = -20; key.shadow.camera.right = 20;
key.shadow.camera.top = 16; key.shadow.camera.bottom = -16; key.shadow.normalBias = .035; scene.add(key);
const fill = new THREE.DirectionalLight('#5bb8c9', 1.5); fill.position.set(6, 8, -12); scene.add(fill);

const material = (color, metalness = .1, roughness = .65, extra = {}) => new THREE.MeshStandardMaterial({ color, metalness, roughness, ...extra });
const mats = {
  steel: material('#98aeb9', .72, .32), darkSteel: material('#344959', .7, .38), frame: material('#5b7480', .68, .42),
  belt: material('#1c2c32', .25, .7), floor: material('#20333e', .25, .8), dark: material('#142333', .4, .48),
  teal: material('#4ce4bc', .3, .4, { emissive: '#187054', emissiveIntensity: .35 }),
  blue: material('#79b8ff', .35, .38), red: material('#ec6574', .2, .5), amber: material('#e2ad59', .2, .5),
  carton: material('#a7824b', .05, .9), cartonLight: material('#c7a06a', .05, .9),
  tape: material('#e6c588', .05, .8), screen: material('#062b32', .2, .35, { emissive: '#0b6763', emissiveIntensity: .4 }),
  body: material('#bd6721', .1, .24, { transparent: true, opacity: .9 }), label: material('#f7ebcd', .1, .75),
  labelFail: material('#ff8591', .1, .7), cap: material('#c9474a', .2, .35)
};
const shared = {
  box: new THREE.BoxGeometry(1, 1, 1),
  bottleBody: new THREE.CylinderGeometry(.145, .145, .44, 12),
  bottleShoulder: new THREE.CylinderGeometry(.065, .145, .17, 12),
  bottleCap: new THREE.CylinderGeometry(.071, .071, .11, 12),
  bottleLabel: new THREE.CylinderGeometry(.147, .147, .20, 12),
  bottleRing: new THREE.CylinderGeometry(.21, .21, .012, 14)
};
function box(w, h, d, mat, x, y, z, parent = scene) {
  const mesh = new THREE.Mesh(shared.box, mat); mesh.scale.set(w, h, d); mesh.position.set(x, y, z);
  mesh.castShadow = true; mesh.receiveShadow = true; parent.add(mesh); return mesh;
}
function cylinder(r, h, mat, x, y, z, parent = scene, segments = 16) {
  const mesh = new THREE.Mesh(new THREE.CylinderGeometry(r, r, h, segments), mat); mesh.position.set(x, y, z);
  mesh.castShadow = true; mesh.receiveShadow = true; parent.add(mesh); return mesh;
}
function label(text, x, y, z, { color = '#c7e6ed', width = 3.6, height = .52, background = '#182e3c' } = {}) {
  const canvas = document.createElement('canvas'); canvas.width = 768; canvas.height = 112;
  const ctx = canvas.getContext('2d'); ctx.fillStyle = background; ctx.fillRect(0, 0, 768, 112);
  ctx.fillStyle = color; ctx.font = '600 48px "Segoe UI", sans-serif'; ctx.textAlign = 'center'; ctx.textBaseline = 'middle'; ctx.fillText(text, 384, 57, 720);
  const texture = new THREE.CanvasTexture(canvas); texture.colorSpace = THREE.SRGBColorSpace;
  const sprite = new THREE.Sprite(new THREE.SpriteMaterial({ map: texture, depthTest: false }));
  sprite.position.set(x, y, z); sprite.scale.set(width, height, 1); scene.add(sprite); return sprite;
}
function tube(points, color, radius = .025) {
  const curve = new THREE.CatmullRomCurve3(points.map(p => new THREE.Vector3(...p)));
  const mesh = new THREE.Mesh(new THREE.TubeGeometry(curve, 28, radius, 8, false), material(color, .25, .55)); scene.add(mesh); return mesh;
}

// Sàn và vạch an toàn tạo bằng hình học, không dùng ảnh từ bên ngoài.
box(29, .3, 14, mats.floor, 1.5, -.15, .7);
const grid = new THREE.GridHelper(28, 28, '#3a5b64', '#2a4550'); grid.position.set(1.5, .015, .7); grid.material.transparent = true; grid.material.opacity = .45; scene.add(grid);
for (const z of [-4.8, 6.15]) for (let i = 0; i < 20; i++) box(.64, .025, .07, mats.amber, -11.5 + i * 1.38, .03, z);
for (const x of [-12.4, 15.4]) for (let i = 0; i < 9; i++) box(.07, .025, .6, mats.amber, x, .03, -4.25 + i * 1.18);

const beltCanvas = document.createElement('canvas'); beltCanvas.width = 128; beltCanvas.height = 128;
const beltContext = beltCanvas.getContext('2d'); beltContext.fillStyle = '#293d43'; beltContext.fillRect(0, 0, 128, 128);
beltContext.fillStyle = '#3e565b'; beltContext.fillRect(0, 0, 7, 128); beltContext.fillStyle = '#1e3036'; beltContext.fillRect(7, 0, 3, 128);
const beltTexture = new THREE.CanvasTexture(beltCanvas); beltTexture.wrapS = beltTexture.wrapT = THREE.RepeatWrapping; beltTexture.repeat.set(22, 1); beltTexture.colorSpace = THREE.SRGBColorSpace;
const rubber = material('#b4c8c7', .2, .8, { map: beltTexture });
function conveyorSegment(x1, z1, x2, z2, width = 1.08, main = false) {
  const dx = x2 - x1, dz = z2 - z1, length = Math.hypot(dx, dz), group = new THREE.Group(); scene.add(group);
  group.position.set((x1 + x2) / 2, 0, (z1 + z2) / 2); group.rotation.y = -Math.atan2(dz, dx);
  box(length + .13, .3, width + .22, mats.darkSteel, 0, .97, 0, group);
  box(length, .09, width, main ? rubber : mats.belt, 0, 1.165, 0, group);
  for (const z of [-width / 2 - .1, width / 2 + .1]) {
    box(length, .11, .07, mats.steel, 0, 1.39, z, group);
    for (let x = -length / 2 + .3; x < length / 2; x += 1.7) box(.055, .33, .055, mats.frame, x, 1.27, z, group);
  }
  for (let x = -length / 2 + .3; x <= length / 2; x += 2.2) {
    for (const z of [-.42, .42]) { box(.095, .88, .095, mats.frame, x, .44, z, group); box(.3, .04, .22, mats.darkSteel, x, .04, z, group); }
    box(.10, .08, width, mats.frame, x, .35, 0, group);
  }
  for (let x = -length / 2 + .1; x < length / 2; x += .46) { const roll = cylinder(.065, width + .08, mats.steel, x, 1.045, 0, group, 8); roll.rotation.x = Math.PI / 2; }
  return group;
}
conveyorSegment(-10.7, 0, 3.5, 0, 1.08, true);
for (const z of [-2.25, 2.25]) { conveyorSegment(3.5, 0, 6.25, z, .94); conveyorSegment(6.25, z, 9.8, z, .94); }
// Vạch chỉ hướng nhỏ thể hiện chiều chuyển động bên cạnh băng tải.
for (const x of [-9.3, -3.5, 2.5, 7.4]) {
  const arrow = new THREE.Mesh(new THREE.ConeGeometry(.11, .32, 3), mats.teal); arrow.rotation.z = -Math.PI / 2; arrow.rotation.y = Math.PI / 2;
  arrow.position.set(x, .04, -1.05); scene.add(arrow);
}
label('CẤP SẢN PHẨM', -9.65, 1.0, 1.6, { width: 2.6, height: .4 });

function cameraStation(x, title, color) {
  for (const z of [-.88, .88]) { box(.14, 2.55, .14, mats.frame, x, 1.30, z); box(.45, .06, .45, mats.darkSteel, x, .065, z); }
  box(.18, .14, 1.95, mats.steel, x, 2.58, 0);
  box(.47, .27, .52, mats.dark, x, 2.43, 0);
  box(.38, .025, .38, mats.blue, x, 2.277, 0);
  const lens = cylinder(.115, .08, mats.darkSteel, x, 2.24, 0);
  const glowMat = material(color, .1, .4, { emissive: color, emissiveIntensity: .9 });
  cylinder(.065, .022, glowMat, x, 2.192, 0);
  const beam = new THREE.Mesh(new THREE.ConeGeometry(.43, 1.03, 24, 1, true), new THREE.MeshBasicMaterial({ color, transparent: true, opacity: .075, side: THREE.DoubleSide, depthWrite: false }));
  beam.position.set(x, 1.68, 0); scene.add(beam);
  label(title, x, 3.19, 0, { color, width: 3.45, height: .65 });
  box(.42, .23, .1, mats.dark, x, 1.6, -.91);
  tube([[x, 2.5, -.85], [x, .45, -1.05], [x + .5, .1, -1.5], [-1.4, .1, -2.7]], '#416d7a');
  return { lens, beam, glowMat };
}
const mainCamera = cameraStation(-5.8, '01  CAMERA CHÍNH', '#65e1ce');
const subCamera = cameraStation(-2.3, '02  CAMERA PHỤ', '#8bbfff');

// Tủ PLC có màn hình, nút nhấn và đèn báo trạng thái.
box(1.55, 2.1, .74, mats.steel, -.15, 1.08, -3.0);
box(1.37, 1.9, .06, mats.darkSteel, -.15, 1.12, -2.59);
box(.88, .58, .04, mats.screen, -.15, 1.49, -2.54);
for (let i = 0; i < 4; i++) box(.49 - i * .07, .035, .02, mats.teal, -.25, 1.65 - i * .09, -2.51);
for (let i = 0; i < 3; i++) { const button = cylinder(.075, .04, [mats.teal, mats.amber, mats.red][i], -.52 + i * .37, .90, -2.51); button.rotation.x = Math.PI / 2; }
box(.04, .25, .04, mats.steel, .42, 1.15, -2.48);
for (let i = 0; i < 5; i++) box(.7, .02, .025, mats.darkSteel, -.15, .36 + i * .05, -2.58);
cylinder(.045, .56, mats.darkSteel, .35, 2.45, -3);
const towerLights = [mats.red.clone(), mats.amber.clone(), mats.teal.clone()];
for (let i = 0; i < 3; i++) cylinder(.095, .12, towerLights[i], .35, 2.48 + i * .15, -3);
label('03  PLC · HẠN ACK 100 ms', -.15, 3.37, -3, { width: 3.65, color: '#f4c37c' });
tube([[-.15, .15, -2.8], [-.15, .1, -1.6], [1.8, .1, -1.5], [1.8, .8, -.8]], '#b99152', .035);

// Cụm khí nén loại sản phẩm và khay đỏ.
box(.5, .6, .7, mats.darkSteel, 1.75, .95, -.94);
const piston = cylinder(.10, .82, mats.steel, 1.75, 1.4, -.7); piston.rotation.x = Math.PI / 2;
const gatePivot = new THREE.Group(); gatePivot.position.set(1.75, 1.35, -.64); scene.add(gatePivot);
box(.10, .14, .84, mats.amber, 0, 0, .42, gatePivot);
conveyorSegment(1.85, .72, 3.55, 3.95, .6);
box(1.5, .22, 1.25, mats.red, 3.8, .42, 4.5);
for (const z of [3.9, 5.1]) box(1.5, .62, .09, mats.red, 3.8, .68, z);
for (const x of [3.08, 4.52]) box(.08, .62, 1.25, mats.red, x, .68, 4.5);
label('04  KHAY LOẠI', 3.8, 1.80, 4.65, { width: 2.7, height: .44, color: '#ff9ca6' });

function makeBottle(compact = false) {
  const group = new THREE.Group();
  const body = new THREE.Mesh(shared.bottleBody, mats.body); body.position.y = .24; group.add(body);
  const shoulder = new THREE.Mesh(shared.bottleShoulder, mats.body); shoulder.position.y = .545; group.add(shoulder);
  const cap = new THREE.Mesh(shared.bottleCap, mats.cap); cap.position.y = .675; group.add(cap);
  const wrap = new THREE.Mesh(shared.bottleLabel, mats.label); wrap.position.y = .28; group.add(wrap);
  const stripe = box(.13, .12, .012, mats.cap, 0, .28, .147, group);
  if (!compact) { const ring = new THREE.Mesh(shared.bottleRing, mats.amber); ring.position.y = .02; group.add(ring); group.userData.ring = ring; }
  group.userData.wrap = wrap; group.userData.stripe = stripe;
  group.traverse(child => { if (child.isMesh) child.castShadow = !compact; });
  if (compact) group.scale.setScalar(.64);
  return group;
}
function carton(x, z, sealed = false, parent = scene) {
  const group = new THREE.Group(); group.position.set(x, .84, z); parent.add(group);
  box(1.65, .09, 1.32, mats.carton, 0, 0, 0, group);
  for (const side of [-1, 1]) { box(1.65, .56, .045, mats.cartonLight, 0, .31, side * .64, group); box(.045, .56, 1.32, mats.carton, side * .80, .31, 0, group); }
  if (sealed) { box(1.65, .055, 1.32, mats.cartonLight, 0, .61, 0, group); box(.20, .06, 1.33, mats.tape, 0, .65, 0, group); }
  return group;
}
const docks = [], outgoing = [];
for (let lane = 0; lane < 2; lane++) {
  const z = lane ? 2.25 : -2.25;
  box(2.2, .17, 1.85, mats.darkSteel, 10.35, .74, z);
  for (const dx of [-.85, .85]) for (const dz of [-.65, .65]) box(.10, .68, .10, mats.frame, 10.35 + dx, .35, z + dz);
  const open = carton(10.35, z), slots = [];
  for (let row = 0; row < 4; row++) for (let col = 0; col < 6; col++) {
    const bottle = makeBottle(true); bottle.position.set(-.63 + col * .25, .07, -.43 + row * .28); bottle.visible = false; open.add(bottle); slots.push(bottle);
  }
  docks.push({ slots });
  const closed = carton(12.7, z, true); outgoing.push(closed);
  label(`05  LÀN ${lane ? 'B' : 'A'} · 24 CHAI`, 10.25, 2.50, z, { width: 3.25, height: .45, color: lane ? '#9bc8ff' : '#7be4c4' });
  for (let n = 0; n < 2; n++) carton(13.6, z + (lane ? 1.6 : -1.6), false).position.y = .15 + n * .7;
}
label('KHO VỎ THÙNG', 13.7, 1.85, 4.3, { width: 2.8, height: .45, color: '#cfb88e' });

const bottleMeshes = new Map(), idleBottles = [];
function renderProducts() {
  for (const [id, group] of bottleMeshes) if (!model.products.has(id)) { group.visible = false; bottleMeshes.delete(id); idleBottles.push(group); }
  for (const p of model.products.values()) {
    let group = bottleMeshes.get(p.id);
    if (!group) { group = idleBottles.pop() || makeBottle(); if (!group.parent) scene.add(group); group.visible = true; bottleMeshes.set(p.id, group); }
    const age = model.time - p.born;
    let x = -10 + age * .007, z = 0, y = 1.22;
    if (p.result === 'reject' && age > 1700) {
      const t = Math.min(1, (age - 1700) / 500); x = 1.9 + t * 1.9; z = t * 4.5; y = 1.22 - .7 * t * t;
      group.rotation.z = -t * .35;
    } else if (age > 1900 && p.lane !== null) {
      const t = Math.min(1, (age - 1900) / 1000); x = 3.3 + t * 7.0;
      z = (p.lane ? 1 : -1) * 2.25 * Math.min(1, t * 2.3); y = t > .86 ? 1.22 - (t - .86) * 1.4 : 1.22; group.rotation.z = 0;
    } else group.rotation.z = 0;
    group.position.set(x, y, z);
    group.userData.ring.material = p.result === 'reject' || (p.main && !p.valid) ? mats.red : p.main ? mats.teal : mats.amber;
    group.userData.wrap.material = p.result === 'reject' || (p.main && !p.valid) ? mats.labelFail : mats.label;
  }
  for (let lane = 0; lane < 2; lane++) {
    docks[lane].slots.forEach((slot, i) => { slot.visible = i < model.lanes[lane]; });
    const age = model.time - model.lastCartonAt[lane];
    outgoing[lane].visible = age < 1800;
    outgoing[lane].position.x = 10.35 + Math.min(1, age / 1800) * 3;
  }
  gatePivot.rotation.y = model.time - model.lastRejectAt < 130 ? -.75 : 0;
  mainCamera.beam.material.opacity = model.time - model.lastMainAt < 45 ? .24 : .055;
  subCamera.beam.material.opacity = model.time - model.lastSubAt < 45 ? .21 : .05;
  const pending = model.plcQueue.length + (model.plcActive ? 1 : 0);
  towerLights.forEach((mat, i) => { mat.emissive.copy(mat.color); mat.emissiveIntensity = (pending > 2 ? i === 1 : i === 2) ? 1.8 : .03; });
  beltTexture.offset.x = -(model.time / 1600) % 1;
}

let currentView = 'overview';
function preset(name) {
  const views = {
    overview: { position: [17.8, 19.0, 23.0], target: [.7, .20, .3] },
    top: { position: [1.0, 31.5, .7], target: [1, .4, .4] },
    plc: { position: [7.6, 8.2, 10.3], target: [-.6, 1.0, -1] }
  };
  const view = views[name]; currentView = name;
  controls.target.set(...view.target);
  const offset = new THREE.Vector3(...view.position).sub(controls.target);
  const fit = name === 'plc' ? 1 : Math.max(1, 1.70 / camera.aspect);
  camera.position.copy(controls.target).addScaledVector(offset, fit); controls.update();
  for (const button of document.querySelectorAll('[data-view]')) { const active = button.dataset.view === name; button.classList.toggle('active', active); button.setAttribute('aria-pressed', active); }
}
preset('overview');
document.querySelectorAll('[data-view]').forEach(button => button.addEventListener('click', () => preset(button.dataset.view)));
controls.addEventListener('start', () => { currentView = null; document.querySelectorAll('[data-view]').forEach(button => { button.classList.remove('active'); button.setAttribute('aria-pressed', 'false'); }); });
const resize = () => { const w = viewport.clientWidth, h = viewport.clientHeight; renderer.setSize(w, h); camera.aspect = w / h; camera.updateProjectionMatrix(); if (currentView) preset(currentView); };
new ResizeObserver(resize).observe(viewport); resize();

function updateUI() {
  const s = model.snapshot();
  updateSettings();
  for (const [id, key] of Object.entries({ produced: 'produced', 'main-pass': 'mainPass', 'sub-pass': 'subPass', rejects: 'rejects', cartons: 'cartons', pending: 'pending', late: 'late', inflight: 'inflight' })) $(id).textContent = s[key].toLocaleString('vi-VN');
  $('sim-time').textContent = formatTime(s.time);
  for (let lane = 0; lane < 2; lane++) { const letter = lane ? 'b' : 'a'; $(`lane-${letter}`).textContent = s.laneFills[lane]; $(`cartons-${letter}`).textContent = s.laneCartons[lane]; $(`progress-${letter}`).style.width = `${s.laneFills[lane] / 24 * 100}%`; }
  $('toggle-run').innerHTML = running ? '<span>Ⅱ</span> Tạm dừng' : '<span>▶</span> Chạy mô phỏng';
  $('toggle-run').classList.toggle('paused', running);
  $('run-status').textContent = running ? 'Đang vận hành' : 'Đang tạm dừng'; $('run-status').classList.toggle('running', running);
  $('backlog-banner').hidden = s.pending < 3;
  $('scene-state').textContent = s.time === 0 ? 'Sẵn sàng cấp sản phẩm' : `${s.inflight} chai trên tuyến · ${s.placed} chai đã vào thùng`;
  $('fault-queue').textContent = s.faults.length ? `Đã lên lịch (${s.faults.length}): ${s.faults.map(k => FAULT_LABELS[k]).join(' → ')}` : 'Chưa có lỗi được lên lịch';
  $('fault-queue').classList.toggle('has-fault', !!s.faults.length);
  if (eventVersion !== model.eventId) {
    eventVersion = model.eventId; $('events').replaceChildren(...model.events.map(event => {
      const li = document.createElement('li'); li.className = event.level;
      const time = document.createElement('time'); time.textContent = formatTime(event.time);
      const dot = document.createElement('span'); dot.className = 'event-dot';
      const text = document.createElement('span'); text.textContent = event.text;
      li.append(time, dot, text); return li;
    }));
  }
}
function updateSettings() {
  $('interval-value').textContent = `${model.interval} ms`; $('throughput').textContent = `${Math.round(60000 / model.interval).toLocaleString('vi-VN')} chai / phút`;
  $('latency-value').textContent = `${model.latency} ms`;
  const backlog = model.plcQueue.length + (model.plcActive ? 1 : 0) > 2;
  const warning = model.latency > 100 || model.latency > model.interval || backlog;
  $('plc-note').textContent = warning ? 'PLC chậm hoặc còn hàng chờ. ACK phải về trong 100 ms; chai hết hạn được loại an toàn.' : 'PLC đáp ứng trong hạn. Hàng đợi được xử lý lần lượt.';
  $('plc-note').classList.toggle('warning', warning);
}
$('toggle-run').addEventListener('click', () => { running = !running; model.log(running ? 'Bắt đầu vận hành mô phỏng.' : 'Đã tạm dừng · Đồng hồ và hàng đợi cùng dừng.'); updateUI(); });
$('reset').addEventListener('click', () => { running = false; speed = 1; model.reset(); $('interval').value = 100; $('latency').value = 30; $('speed').value = 1; updateSettings(); renderProducts(); updateUI(); });
$('interval').addEventListener('input', event => { model.setInterval(event.target.value); updateSettings(); });
$('latency').addEventListener('input', event => { model.setLatency(event.target.value); updateSettings(); });
$('speed').addEventListener('change', event => { speed = Number(event.target.value); });
document.querySelectorAll('[data-fault]').forEach(button => button.addEventListener('click', () => { model.inject(button.dataset.fault); updateUI(); }));
document.addEventListener('visibilitychange', () => { if (document.hidden && running) { running = false; model.log('Tự tạm dừng khi tab bị ẩn.'); updateUI(); } });
window.conveyorDemo = Object.freeze({ snapshot: () => model.snapshot(), threeVersion: THREE.REVISION, cameraPosition: () => camera.position.toArray(), rendererInfo: () => ({ calls: renderer.info.render.calls, triangles: renderer.info.render.triangles }) });
$('loading').remove(); updateSettings(); updateUI();
let previousFrame = performance.now();
function animate(now) {
  const elapsed = Math.max(0, Math.min(100, now - previousFrame)); previousFrame = now;
  if (running) model.advance(elapsed * speed);
  controls.update(); renderProducts(); renderer.render(scene, camera);
  if (now - uiAt > 80) { updateUI(); uiAt = now; }
  requestAnimationFrame(animate);
}
requestAnimationFrame(animate);
