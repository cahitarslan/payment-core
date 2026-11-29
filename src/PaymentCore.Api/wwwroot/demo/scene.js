// The 3D stage. It only draws: every outcome it shows is handed to it by app.js
// from a real HTTP response. Three stations, left to right: the customer app
// that sends requests, the idempotency gate, and the ledger with one balanced
// journal entry per time the money really moved.

import * as THREE from "https://cdn.jsdelivr.net/npm/three@0.187.0/build/three.module.min.js";

const COLORS = {
  ground: 0x08120f, grid: 0x1e3029, structure: 0x223a32, edge: 0x4f7466,
  packet: 0xe8f2ee, moved: 0x3fd49a, replayed: 0x8ab4ff, declined: 0xff8a7a, error: 0x6b7f82,
  key: 0xf5c451, debit: 0xc9d6d1, credit: 0x3fd49a, payer: 0x8ab4ff, payee: 0x3fd49a,
};

const X = { client: -6, gate: -0.4, door: 3.4, ledger: 4.9, pillars: 7.9 };
const LANE_SPAN = 4.8, BASE_Y = 1.05, STACK_HEIGHT = 2.3, PILLAR_HEIGHT = 2.6;
const TIME = { fly: 650, stagger: 16, pass: 480, back: 620, drop: 260 };

const ease = x => 1 - Math.pow(1 - Math.min(1, Math.max(0, x)), 3);
const lerp = (a, b, t) => a + (b - a) * t;

export function createScene(canvas, overlay, { onSelect, reduceMotion }) {
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, alpha: true });
  renderer.setPixelRatio(Math.min(2, window.devicePixelRatio || 1));
  renderer.outputColorSpace = THREE.SRGBColorSpace;

  const scene = new THREE.Scene();
  const camera = new THREE.PerspectiveCamera(32, 2, 0.1, 100);
  const target = new THREE.Vector3(0.8, 0.7, 0);
  const view = { yaw: -0.22, pitch: 0.5, radius: 23, minRadius: 14, maxRadius: 35 };

  scene.add(new THREE.HemisphereLight(0xdff5ee, 0x0d1a16, 1.25));
  const sun = new THREE.DirectionalLight(0xffffff, 1.6);
  sun.position.set(-4, 9, 7);
  scene.add(sun);

  const ground = new THREE.Mesh(new THREE.PlaneGeometry(40, 24), new THREE.MeshStandardMaterial({ color: COLORS.ground, roughness: 1 }));
  ground.rotation.x = -Math.PI / 2;
  scene.add(ground);
  const grid = new THREE.GridHelper(32, 32, COLORS.grid, COLORS.grid);
  grid.position.y = 0.002;
  scene.add(grid);

  const solid = color => new THREE.MeshStandardMaterial({ color, roughness: 0.55, metalness: 0.05 });
  const box = (w, h, d, material) => new THREE.Mesh(new THREE.BoxGeometry(w, h, d), material);
  const outline = mesh => {
    const lines = new THREE.LineSegments(new THREE.EdgesGeometry(mesh.geometry), new THREE.LineBasicMaterial({ color: COLORS.edge }));
    mesh.add(lines);
    return mesh;
  };

  // Customer app: a standing panel the requests leave from.
  const client = outline(box(0.28, 2.1, LANE_SPAN + 0.8, solid(COLORS.structure)));
  client.position.set(X.client, BASE_Y, 0);
  scene.add(client);

  // Idempotency gate: two posts, a beam and a membrane that lights up when a key is checked.
  const gate = new THREE.Group();
  const postMaterial = solid(COLORS.structure);
  for (const z of [-(LANE_SPAN / 2 + 0.45), LANE_SPAN / 2 + 0.45]) {
    const post = outline(box(0.22, 2.4, 0.22, postMaterial));
    post.position.set(0, 1.2, z);
    gate.add(post);
  }
  const beam = outline(box(0.26, 0.18, LANE_SPAN + 1.12, postMaterial));
  beam.position.set(0, 2.45, 0);
  gate.add(beam);
  const membraneMaterial = new THREE.MeshBasicMaterial({ color: COLORS.key, transparent: true, opacity: 0.12, side: THREE.DoubleSide, depthWrite: false });
  const membrane = new THREE.Mesh(new THREE.PlaneGeometry(LANE_SPAN + 0.7, 2.3), membraneMaterial);
  membrane.rotation.y = Math.PI / 2;
  membrane.position.y = 1.2;
  gate.add(membrane);
  const stored = outline(box(0.5, 0.34, 0.9, new THREE.MeshStandardMaterial({ color: COLORS.key, roughness: 0.4, emissive: COLORS.key, emissiveIntensity: 0.25 })));
  stored.position.set(0, 2.95, 0);
  stored.visible = false;
  gate.add(stored);
  gate.position.x = X.gate;
  scene.add(gate);

  // Ledger: a plinth the journal entries stack on, and a lock ring for the race scenario.
  const plinth = outline(box(1.7, 0.14, 1.7, solid(COLORS.structure)));
  plinth.position.set(X.ledger, 0.07, 0);
  scene.add(plinth);
  const lock = new THREE.Mesh(new THREE.TorusGeometry(1.25, 0.04, 8, 48), new THREE.MeshBasicMaterial({ color: COLORS.key, transparent: true, opacity: 0 }));
  lock.rotation.x = Math.PI / 2;
  lock.position.set(X.ledger, 0.2, 0);
  scene.add(lock);

  // Balance pillars: their heights are the balances the API reported.
  const pillar = (z, color) => {
    const mesh = outline(box(0.6, 1, 0.6, solid(color)));
    mesh.position.set(X.pillars, 0.5, z);
    scene.add(mesh);
    return mesh;
  };
  const pillars = { payer: pillar(-1.0, COLORS.payer), payee: pillar(1.0, COLORS.payee) };
  const heights = { payer: { from: 0.02, to: 0.02, at: 0 }, payee: { from: 0.02, to: 0.02, at: 0 } };

  // Labels are HTML on top of the canvas, placed at projected world points.
  const labels = {};
  const label = (name, point, className = "") => {
    const el = document.createElement("div");
    el.className = `scene-label ${className}`;
    overlay.append(el);
    labels[name] = { el, point, w: 0, h: 0, x: NaN, y: NaN };
  };
  label("client", new THREE.Vector3(X.client, 2.55, 0));
  label("gate", new THREE.Vector3(X.gate, 3.5, 0), "gate");
  label("ledger", new THREE.Vector3(X.ledger, -0.1, 1.6));
  label("lock", new THREE.Vector3(X.ledger, 0.2, -1.4), "lock");
  label("payer", new THREE.Vector3(X.pillars, 0, -1.0), "value");
  label("payee", new THREE.Vector3(X.pillars, 0, 1.0), "value");

  let mode = "retry", packets = [], slabs = [], selected = -1, storedPulse = 0;
  const packetGroup = new THREE.Group(), slabGroup = new THREE.Group();
  scene.add(packetGroup, slabGroup);
  // Animations run on their own clock, so the speed slider can slow down or
  // speed up everything at once, including what is already in motion.
  let clock = 0, lastReal = performance.now(), speed = 1;
  const now = () => clock;
  function tick() {
    const real = performance.now();
    clock += (real - lastReal) * speed;
    lastReal = real;
  }
  const motion = ms => (reduceMotion ? 0 : ms);

  function laneZ(i, count) {
    return count === 1 ? 0 : -LANE_SPAN / 2 + (LANE_SPAN * i) / (count - 1);
  }

  function setMode(next) {
    mode = next;
    membraneMaterial.opacity = mode === "retry" ? 0.14 : 0.03;
    lock.material.opacity = mode === "race" ? 0.9 : 0;
    overlay.dataset.mode = mode;
    measureAll(); // the lock label only has a size while it is shown
  }

  function clear() {
    for (const p of packets) { packetGroup.remove(p.mesh); p.mesh.geometry.dispose(); p.mesh.material.dispose(); }
    for (const s of slabs) { slabGroup.remove(s.group); s.group.traverse(o => { o.geometry?.dispose(); o.material?.dispose(); }); }
    packets = []; slabs = []; selected = -1;
    stored.visible = false;
  }

  /** Starts `count` packets towards the gate (retry) or the ledger door (the other scenarios). */
  function launch(count) {
    clear();
    const size = Math.min(0.2, (LANE_SPAN / Math.max(1, count - 1)) * 0.62);
    const start = now();
    for (let i = 0; i < count; i++) {
      const mesh = new THREE.Mesh(
        new THREE.BoxGeometry(size, size, size),
        new THREE.MeshStandardMaterial({ color: COLORS.packet, roughness: 0.35, emissive: COLORS.packet, emissiveIntensity: 0.15 }));
      mesh.userData.index = i;
      const z = laneZ(i, count);
      mesh.position.set(X.client + 0.3, BASE_Y, z);
      packetGroup.add(mesh);
      const stopX = mode === "retry" ? X.gate - 0.35 : X.door;
      packets.push({
        mesh, z, outcome: null, settled: false,
        leg: { from: new THREE.Vector3(X.client + 0.3, BASE_Y, z), to: new THREE.Vector3(stopX, BASE_Y, z), t0: start + motion(i * TIME.stagger), dur: motion(TIME.fly), arc: 0.35 },
        arrived: false, onArrive: null,
      });
    }
  }

  function moveTo(p, to, dur, arc, then) {
    p.leg = { from: p.mesh.position.clone(), to, t0: now(), dur: motion(dur), arc };
    p.arrived = false;
    p.onArrive = then;
  }

  /** Applies a real outcome to packet i once it has reached its stop. */
  function settle(i, outcome) {
    const p = packets[i];
    if (!p) return;
    p.outcome = outcome;
    const apply = () => {
      const color = COLORS[outcome] ?? COLORS.error;
      p.mesh.material.color.setHex(color);
      p.mesh.material.emissive.setHex(color);
      if (outcome === "moved") {
        if (mode === "retry") stored.visible = true;
        const top = new THREE.Vector3(X.ledger, stackTop(), 0);
        moveTo(p, top, mode === "retry" ? TIME.pass * 1.6 : TIME.pass, 0.5, () => { p.mesh.visible = false; addSlab(i); });
      } else if (outcome === "replayed") {
        storedPulse = now();
        moveTo(p, new THREE.Vector3(X.client + 0.35, BASE_Y, p.z), TIME.back, 0.25, null);
      } else if (outcome === "declined") {
        moveTo(p, new THREE.Vector3(X.ledger - 1.05, BASE_Y * 0.7, p.z * 0.4), TIME.pass * 0.6, 0.1,
          () => moveTo(p, new THREE.Vector3(X.client + 0.35, BASE_Y, p.z), TIME.back * 1.3, 0.3, null));
      } else {
        moveTo(p, new THREE.Vector3(p.mesh.position.x, 0.12, p.z), TIME.back, 0, null);
      }
      p.settled = true;
    };
    if (p.arrived) apply(); else p.onArrive = apply;
  }

  function slabHeight() {
    return Math.min(0.11, STACK_HEIGHT / Math.max(1, packets.length));
  }

  function stackTop() {
    return 0.14 + (slabs.length + 0.5) * slabHeight();
  }

  /** One journal entry: a debit line (customer) and a credit line (shop) of the same amount. */
  function addSlab(index) {
    const h = slabHeight() * 0.86;
    const group = new THREE.Group();
    const debit = new THREE.Mesh(new THREE.BoxGeometry(1.4, h, 0.62), solid(COLORS.debit));
    const credit = new THREE.Mesh(new THREE.BoxGeometry(1.4, h, 0.62), new THREE.MeshStandardMaterial({ color: COLORS.credit, roughness: 0.5, emissive: COLORS.credit, emissiveIntensity: 0.1 }));
    debit.position.z = -0.33;
    credit.position.z = 0.33;
    debit.userData.index = credit.userData.index = index;
    group.add(debit, credit);
    const y = 0.14 + (slabs.length + 0.5) * slabHeight();
    group.position.set(X.ledger, y + 0.6, 0);
    slabGroup.add(group);
    slabs.push({ group, index, y, t0: now() });
  }

  function setBalances(payer, payee, max) {
    const t = now();
    for (const [name, value] of [["payer", payer], ["payee", payee]]) {
      const current = currentHeight(name, t);
      heights[name] = { from: current, to: Math.max(0.02, (value / max) * PILLAR_HEIGHT), at: t };
    }
  }

  function currentHeight(name, t) {
    const h = heights[name];
    return lerp(h.from, h.to, reduceMotion ? 1 : ease((t - h.at) / 700));
  }

  function setLabels(text) {
    for (const [name, value] of Object.entries(text)) {
      const label = labels[name];
      if (!label || label.el.textContent === value) continue;
      label.el.textContent = value;
      measure(label);
    }
  }

  // Label sizes are measured when their text, the fonts or the layout change,
  // never every frame, so moving labels does not force a layout.
  function measure(label) {
    label.w = label.el.offsetWidth;
    label.h = label.el.offsetHeight;
    label.x = NaN;
  }
  const measureAll = () => Object.values(labels).forEach(measure);
  document.fonts?.ready.then(measureAll);

  function select(index) {
    selected = index;
  }

  // ---- camera control: drag to orbit, wheel or pinch to zoom -------------------

  const pointers = new Map();
  let dragDistance = 0, pinchStart = 0, pinchRadius = 0;
  canvas.addEventListener("pointerdown", e => {
    canvas.setPointerCapture(e.pointerId);
    pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    dragDistance = 0;
    if (pointers.size === 2) {
      const [a, b] = [...pointers.values()];
      pinchStart = Math.hypot(a.x - b.x, a.y - b.y);
      pinchRadius = view.radius;
    }
  });
  canvas.addEventListener("pointermove", e => {
    const last = pointers.get(e.pointerId);
    if (!last) { hover(e); return; }
    const dx = e.clientX - last.x, dy = e.clientY - last.y;
    pointers.set(e.pointerId, { x: e.clientX, y: e.clientY });
    dragDistance += Math.abs(dx) + Math.abs(dy);
    if (pointers.size === 2) {
      const [a, b] = [...pointers.values()];
      const distance = Math.hypot(a.x - b.x, a.y - b.y);
      if (pinchStart > 0) view.radius = clampRadius(pinchRadius * (pinchStart / distance));
      return;
    }
    view.yaw = Math.max(-1.1, Math.min(1.1, view.yaw - dx * 0.006));
    view.pitch = Math.max(0.12, Math.min(1.15, view.pitch + dy * 0.005));
  });
  const release = e => {
    if (pointers.has(e.pointerId) && pointers.size === 1 && dragDistance < 6) pick(e);
    pointers.delete(e.pointerId);
    if (pointers.size < 2) pinchStart = 0;
  };
  canvas.addEventListener("pointerup", release);
  canvas.addEventListener("pointercancel", e => pointers.delete(e.pointerId));
  canvas.addEventListener("wheel", e => {
    e.preventDefault();
    view.radius = clampRadius(view.radius * (1 + Math.sign(e.deltaY) * 0.08));
  }, { passive: false });
  const clampRadius = r => Math.max(view.minRadius, Math.min(view.maxRadius, r));

  const raycaster = new THREE.Raycaster(), pointer = new THREE.Vector2();
  function hit(e) {
    const rect = canvas.getBoundingClientRect();
    pointer.set(((e.clientX - rect.left) / rect.width) * 2 - 1, -((e.clientY - rect.top) / rect.height) * 2 + 1);
    raycaster.setFromCamera(pointer, camera);
    const candidates = [...packets.filter(p => p.mesh.visible).map(p => p.mesh), ...slabs.flatMap(s => s.group.children)];
    return raycaster.intersectObjects(candidates, false)[0]?.object.userData.index;
  }
  function pick(e) {
    const index = hit(e);
    if (index !== undefined) onSelect(index);
  }
  function hover(e) {
    canvas.style.cursor = hit(e) !== undefined ? "pointer" : "grab";
  }

  // ---- frame loop -----------------------------------------------------------

  const projected = new THREE.Vector3();
  let visible = true, width = 0, height = 0;
  new IntersectionObserver(entries => { visible = entries[0].isIntersecting; }).observe(canvas);

  function resize() {
    const w = canvas.clientWidth, h = canvas.clientHeight;
    if (w === width && h === height) return;
    width = w; height = h;
    renderer.setSize(w, h, false);
    camera.aspect = w / h;
    // Fit all three stations: the narrower the view, the further back the camera.
    const narrow = camera.aspect < 1.1;
    const fit = 18.5 * Math.max(1, Math.pow(1.7 / camera.aspect, 0.55));
    // On a portrait screen the stations are seen from the side, so they recede
    // into depth instead of running off the edges.
    view.yaw = narrow ? -0.95 : -0.22;
    view.minRadius = fit * 0.6;
    view.maxRadius = fit * 1.5;
    view.radius = fit;
    camera.updateProjectionMatrix();
    measureAll();
  }

  function frame() {
    requestAnimationFrame(frame);
    tick();
    if (!visible) return;
    resize();
    const t = now();

    camera.position.set(
      target.x + view.radius * Math.cos(view.pitch) * Math.sin(view.yaw),
      target.y + view.radius * Math.sin(view.pitch),
      target.z + view.radius * Math.cos(view.pitch) * Math.cos(view.yaw));
    camera.lookAt(target);
    // lookAt only turns the camera; the view matrix the labels project with is
    // otherwise refreshed inside render(), one frame late, and the labels trail
    // the scene while it is dragged.
    camera.updateMatrixWorld();

    for (const p of packets) {
      const { from, to, t0, dur, arc } = p.leg;
      const k = dur === 0 ? (t >= t0 ? 1 : 0) : ease((t - t0) / dur);
      p.mesh.position.set(lerp(from.x, to.x, k), lerp(from.y, to.y, k) + Math.sin(Math.PI * k) * arc, lerp(from.z, to.z, k));
      if (k >= 1 && !p.arrived) {
        p.arrived = true;
        const then = p.onArrive;
        p.onArrive = null;
        then?.();
      }
      // Waiting requests hover: in the retry scenario they are blocked on the key until the first one commits.
      if (p.arrived && !p.settled && !reduceMotion) p.mesh.position.y += Math.sin(t / 140 + p.z * 3) * 0.04;
      const isSelected = p.mesh.userData.index === selected;
      p.mesh.scale.setScalar(isSelected ? 1.8 : 1);
    }

    for (const s of slabs) {
      const k = reduceMotion ? 1 : ease((t - s.t0) / TIME.drop);
      s.group.position.y = lerp(s.y + 0.6, s.y, k);
      const isSelected = s.index === selected;
      s.group.scale.set(isSelected ? 1.15 : 1, 1, isSelected ? 1.15 : 1);
    }

    const pulse = reduceMotion ? 0 : Math.max(0, 1 - (t - storedPulse) / 300);
    stored.scale.setScalar(1 + pulse * 0.25);

    for (const name of ["payer", "payee"]) {
      const h = currentHeight(name, t);
      pillars[name].scale.y = h;
      pillars[name].position.y = h / 2;
      labels[name].point.y = h + 0.35;
    }

    for (const label of Object.values(labels)) {
      projected.copy(label.point).project(camera);
      // Whole pixels only: text placed on fractional pixels is re-rasterised
      // every frame and shimmers while the camera moves.
      const x = Math.round(((projected.x + 1) / 2) * width - label.w / 2);
      const y = Math.round(((1 - projected.y) / 2) * height - label.h / 2);
      if (x !== label.x || y !== label.y) {
        label.el.style.transform = `translate3d(${x}px, ${y}px, 0)`;
        label.x = x;
        label.y = y;
      }
      const behind = projected.z > 1;
      if (label.el.hidden !== behind) label.el.hidden = behind;
    }

    renderer.render(scene, camera);
  }

  setMode(mode);
  requestAnimationFrame(frame);
  function setSpeed(value) {
    speed = value;
  }

  return { setMode, launch, settle, setBalances, setLabels, select, setSpeed };
}
