'use strict';
// Breakaway — prototype engine for a 64x64 LED panel. Pure logic + a pixel renderer;
// the DOM bootstrap at the bottom only runs in a browser. Written to be ported to C#.
(function (root) {
const W = 64, H = 64, SEG = 4, ROADW = 5.5, LAPS = 3, G = 32, VMAX = 50, VBOOST = 68, DT = 1 / 60;
const DRAW = 100, CURVE = 0.02, THICK = 1.4;

const cX = c => c.x * ROADW + (c.gx || 0);
const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
const lerp = (a, b, t) => a + (b - a) * t;
const hash = n => { const s = Math.sin(n * 127.1 + 311.7) * 43758.5453; return s - Math.floor(s); };

// ---------------------------------------------------------------- track
function buildTrack(track) {
  const segs = [], groups = [];
  let y = 0, bm = 1;   // bm scales how hard curves bank
  const ease = (a, b, t) => a + (b - a) * (0.5 - Math.cos(t * Math.PI) / 2);
  const push = (curve, y0, y1, f) => {
    const s = Object.assign({ i: segs.length, curve, y0, y1, fallL: 0, fallR: 0, vL: 0, vR: 0, grp: -1,
      bank: clamp(curve * 0.055 * bm, -0.42, 0.42) }, f || {});
    segs.push(s); return s;
  };
  function road(enter, hold, leave, curve, rise, f) {
    const n = enter + hold + leave, y0 = y, y1 = y + rise;
    for (let i = 0; i < n; i++) {
      const c = i < enter ? ease(0, curve, (i + 1) / enter)
        : i < enter + hold ? curve : ease(curve, 0, (i - enter - hold + 1) / leave);
      push(c, ease(y0, y1, i / n), ease(y0, y1, (i + 1) / n), f ? f(i, n) : null);
    }
    y = y1;
  }
  function group(side, n, curve, tower) {
    groups.push({ side, start: segs.length, n, state: 'armed', t: 0, k: 0,
      tower: tower ? { side: tower, seg: segs.length + 2, n: 3, x0: ROADW + 2.5, w: 9, hgt: 34, th: 0, drop: 0, vd: 0, hitT: -1 } : null });
    const gi = groups.length - 1;
    road(0, n, 0, curve || 0, 0, () => ({ grp: gi }));
  }
  function ramp() { const b = y; for (let i = 0; i < 5; i++) push(0, b + i * 0.8, b + (i + 1) * 0.8, { ramp: 1 }); y = b; }
  function cliff(drop) { road(0, 3, 0, 0, 0, () => ({ edge: 1 })); y -= drop; }
  function boost(curve) { road(0, 10, 0, curve || 0, 0, i => (i >= 3 && i < 6 ? { boost: 1 } : null)); }
  // a straight that rolls the world through a full turn; dir picks the way it spins
  function cork(n, dir) { road(0, n, 0, 0, 0, i => ({ cork: dir * Math.PI * 2 * (0.5 - Math.cos((i + 0.5) / n * Math.PI) / 2), ring: i % 3 === 1 })); }
  // a slab run that isn't there until a car is close: it flies up from the abyss
  function build(n) {
    groups.push({ side: 'A', start: segs.length, n, state: 'armed', t: 0, k: 0, tower: null });
    const gi = groups.length - 1;
    road(0, n, 0, 0, 0, () => ({ grp: gi, fallL: 90, fallR: 90 }));
  }
  // a straight bored through a tower
  function tunnel(lead, n, tail) { road(0, lead, 0, 0, 0); road(0, n, 0, 0, 0, i => ({ tun: i === 0 ? 2 : 1 })); road(0, tail, 0, 0, 0); }
  const cranes = [], maglevs = [], sky = [];
  // a fork around a tower: left branch has boost pads but no outer rail, right is safe
  const GAP = 6.5;
  function fork(hold) {
    const g = (i, n) => GAP * (0.5 - Math.cos(i / n * Math.PI) / 2);
    road(0, 7, 0, 0, 0, i => ({ g0: g(i, 7), g1: g(i + 1, 7), split: 1 }));
    road(0, hold, 0, 0, 0, i => ({ g0: GAP, g1: GAP, split: 2, noRailL: 1, boostL: i % 8 >= 2 && i % 8 < 4, tw: i === 0 }));
    road(0, 7, 0, 0, 0, i => ({ g0: g(7 - i, 7), g1: g(6 - i, 7), split: 1 }));
  }

  if (track === 'storm') {
    // Stormline: steeper banking, a tower that falls across the road, two breakaway lanes
    bm = 1.3;
    sky.push({ kind: 'heli' });
    tunnel(10, 14, 6);
    road(12, 30, 12, 3.0, 14);
    boost();
    road(10, 20, 10, -3.6, 0);
    road(0, 6, 0, 0, 0);
    group('R', 18);
    road(8, 10, 8, 0, -6);
    cliff(8);
    road(0, 12, 0, 0, 0);
    bm = 1.7; road(14, 34, 14, -2.8, 10); bm = 1.3;
    boost();
    ramp(); group('B', 8, 0, -1);
    road(0, 20, 0, 0, 0);
    road(10, 20, 10, 4, -8);
    road(0, 4, 0, 0, 0);
    fork(18);
    road(0, 6, 0, 0, 0);
    group('L', 18);
    road(10, 30, 10, -2.4, -y);
    cranes.push({ seg: segs.length + 12, ph: 0.7 });
    road(0, 24, 0, 0, 0);
  } else {
    maglevs.push({ seg: 22 });
    road(0, 36, 0, 0, 0);
    road(10, 30, 10, 2.6, 10);
    sky.push({ kind: 'blimp', seg: segs.length + 30, x: -32, y: 24 });
    road(0, 4, 0, 0, 0);
    fork(20);
    road(0, 4, 0, 0, 0);
    boost();
    road(8, 22, 8, -3.2, 0);
    road(0, 6, 0, 0, 0);
    group('L', 20);
    road(10, 18, 10, 3.4, -12);
    boost();
    ramp(); group('B', 7);
    road(0, 14, 0, 0, 0);
    cork(18, 1);
    bm = 1.6; road(14, 30, 14, -2.2, 16); bm = 1;
    cliff(9);
    road(0, 10, 0, 0, 0);
    build(14);
    road(8, 4, 0, 2.6, 0); group('R', 18, 2.6); road(0, 4, 8, 2.6, 0);
    road(10, 12, 10, -4, -4);
    boost();
    ramp(); group('B', 8, 0, 1);
    road(10, 40, 10, 1.8, -y);
    cranes.push({ seg: segs.length + 12, ph: 2.1 });
    road(0, 24, 0, 0, 0);
  }
  // towers rising out of the abyss beside the highway; some close enough to race between
  const blds = segs.map(() => []);
  const nearTower = i => groups.some(g => g.tower && i > g.start - 10 && i < g.start + g.n + 6)
    || segs.slice(Math.max(0, i - 2), i + 6).some(q => q.tun || q.cork || q.split) || cranes.some(c => Math.abs(c.seg - i) < 5);
  for (let i = 6; i < segs.length - 24;) {
    if (nearTower(i)) { i += 3; continue; }
    const put1 = side => {
      const q = i * 1.7 + side;
      blds[i].push({ id: i * 2 + (side > 0 ? 1 : 0), side, x0: ROADW + 2.5 + hash(q * 3.7) ** 2 * 24, w: 5 + hash(q * 5.3) * 9,
        n: 2 + Math.floor(hash(q * 6.1) * 3), top: segs[i].y0 - 6 + hash(q * 7.9) * 42,
        warm: hash(q * 8.3) < 0.55, sign: hash(q * 9.1) > 0.75 });
    };
    const side = hash(i * 2.11) > 0.5 ? 1 : -1;
    put1(side);
    if (hash(i * 4.4) > 0.65) put1(-side);
    i += 5 + Math.floor(hash(i * 9.7) * 9);
  }
  for (const c of cranes) segs[c.seg].crane = c;
  for (const m of maglevs) { segs[m.seg].mag = m; m.x = -200; m.k = -1; }
  return { segs, groups, blds, cranes, maglevs, sky, N: segs.length, len: segs.length * SEG };
}

function segAt(T, d) {
  const z = ((d % T.len) + T.len) % T.len;
  const s = T.segs[Math.floor(z / SEG) % T.N];
  return s;
}
function baseY(T, d) {
  const z = ((d % T.len) + T.len) % T.len;
  const s = T.segs[Math.floor(z / SEG) % T.N];
  const t = (z - s.i * SEG) / SEG;
  return s.y0 + (s.y1 - s.y0) * t;
}
// A car straddling the centre line stays up while it is mostly over an intact half.
function fallUnder(s, x) {
  if (x < -0.1) return s.fallL;
  if (x > 0.1) return s.fallR;
  return Math.min(s.fallL, s.fallR);
}
function groundY(T, d, x) {
  const s = segAt(T, d), f = fallUnder(s, x);
  if (f > 1.2) return null;
  return baseY(T, d) - f;
}
function gapAt(T, d) {
  const s = segAt(T, d);
  if (!s.split) return 0;
  const z = ((d % T.len) + T.len) % T.len, t = (z - s.i * SEG) / SEG;
  return s.g0 + (s.g1 - s.g0) * t;
}
function doomed(T, s, side) {
  if (s.grp < 0) return false;
  const g = T.groups[s.grp];
  if (g.side === 'A') return false;
  return g.state !== 'armed' && (g.side === 'B' || g.side === side);
}

// ---------------------------------------------------------------- cars and power-ups
// stats shown on the pick screen are 1..5: speed, grip, hit (how hard to wreck)
const KINDS = [
  { name: 'BOLT', top: 1, steer: 1, grip: 1, drift: 1, nitro: 1, armor: 9, boost: VBOOST, mass: 1, st: [3, 3, 3],
    spr: ['....gwwwwwwg....', '...gggggggggg...', '..HHHHHHHHHHHH..', '.bBBBBBBBBBBBBb.', 'brrrBBBBBBBBrrrb', 'bBBBBDDDDDDBBBBb', '.DDDDDDDDDDDDDD.', '.KKk........kKK.'] },
  { name: 'TANK', top: 0.97, steer: 0.9, grip: 0.95, drift: 0.9, nitro: 1, armor: 15, boost: VBOOST - 2, mass: 1.6, st: [2, 2, 5],
    spr: ['...gwwwwwwwwg...', '..gggggggggggg..', '.HHHHHHHHHHHHHH.', 'bBBBBBBBBBBBBBBb', 'brrrBBBBBBBBrrrb', 'bBBBDDDDDDDDBBBb', 'DDDDDDDDDDDDDDDD', 'KKKk........kKKK'] },
  { name: 'SPARK', top: 1, steer: 1.15, grip: 0.9, drift: 1.4, nitro: 1, armor: 6, boost: VBOOST, mass: 0.7, st: [3, 5, 1],
    spr: ['.....gwwwwg.....', '....gggggggg....', '...HHHHHHHHHH...', '..bBBBBBBBBBBb..', '..rrBBBBBBBBrr..', '..bBBBDDDDBBBb..', '...DDDDDDDDDD...', '..KKk......kKK..'] },
  { name: 'JET', top: 1, steer: 1, grip: 1.1, drift: 1, nitro: 1.6, armor: 9, boost: VBOOST + 6, mass: 1, st: [5, 2, 3],
    spr: ['HHHHHHHHHHHHHHHH', '.b..gwwwwwwg..b.', '..HHHHHHHHHHHH..', '.bBBBBBBBBBBBBb.', 'brrrBBBBBBBBrrrb', 'bBBBBDDDDDDBBBBb', '.DDDDDDDDDDDDDD.', '.KKk........kKK.'] }];
const POWERS = [
  { name: 'SHIELD', key: 'shield', rate: 1 / 14, tip: 'UNWRECKABLE', col: [90, 220, 255],
    icon: ['.ccccccc.', 'cwwwwwwwc', 'cwwcccwwc', 'cwwcccwwc', '.cwwcwwc.', '.cwwwwwc.', '..cwwwc..', '...cwc...', '....c....'] },
  { name: 'ROCKET', key: 'rocket', rate: 1 / 18, tip: 'HOMING', col: [255, 120, 50],
    icon: ['....w....', '...www...', '...wcw...', '...www...', '...www...', '..rwwwr..', '.rr.o.rr.', '....o....', '...o.o...'] },
  { name: 'SHOCK', key: 'shock', rate: 1 / 16, tip: 'BLAST RING', col: [190, 120, 255],
    icon: ['..ccccc..', '.c.....c.', 'c..ccc..c', 'c.c.w.c.c', 'c.cwwwc.c', 'c.c.w.c.c', 'c..ccc..c', '.c.....c.', '..ccccc..'] },
  { name: 'HOVER', key: 'hover', rate: 1 / 15, tip: 'FLY GAPS', col: [80, 255, 160],
    icon: ['....w....', '...www...', '..w.w.w..', '....w....', '.ccccccc.', 'ccccccccc', '.........', '.o.o.o.o.', 'o.o.o.o.o'] }];
function setKind(c, ki, pi) {
  c.ki = ki; c.kind = KINDS[ki]; c.spr = c.kind.spr; c.pi = pi; c.pw = POWERS[pi];
}

// ---------------------------------------------------------------- race
const COL = { p1: [255, 110, 30], p2: [40, 190, 255],
  bots: [[255, 215, 60], [80, 240, 120], [215, 215, 235], [180, 110, 255], [255, 90, 170]] };

function makeCar(id, name, color, d, x, skill) {
  return { id, name, color, d, x, y: 0, vy: 0, gvy: 0, air: false, airT: 0, speed: 0, drift: 0, dDir: 0, charge: 0,
    boostT: 0, nitro: 0.3, falling: 0, inv: 0, skill, band: 1, lane: x, finished: false, finishT: 0, finishPlace: 0,
    place: 0, msg: '', msgT: 0, lean: 0, scrape: 0, land: 0, shadowY: null, human: false, player: -1, brake: false,
    crash: 0, spin: 0, spinV: 0, vx: 0, boom: false, wrecks: 0, takedowns: 0,
    ki: 0, kind: KINDS[0], spr: KINDS[0].spr, pi: 0, pw: POWERS[0], pc: 0.5, pa: 0, spinT: 0 };
}

function makeView(oy, h, hy, F, camH, back) {
  return { oy, h, hy, F, camH, back, camY: null, camD: 0, camX: 0, bg: 0, shake: 0, sparks: [],
    X: new Float32Array(DRAW + 2), bk: Array.from({ length: DRAW + 1 }, () => []), ownX: 32, ownY: 50, ownW: 12 };
}

function createRace(mode, humans, track, picks) {
  track = track === 'storm' ? 'storm' : 'neon';
  applyTheme(track);
  const T = buildTrack(track);
  const players = mode === '2p' ? 2 : 1;
  const grid = [];
  for (let i = 0; i < 6; i++) grid.push({ d: -6 - Math.floor(i / 2) * 9, x: i % 2 ? 0.45 : -0.45 });
  const back = grid.splice(grid.length - players, players);
  const cars = [];
  for (let p = 0; p < players; p++) {
    const c = makeCar(p, p ? 'P2' : 'P1', p ? COL.p2 : COL.p1, back[p].d, back[p].x, 1);
    c.player = p; c.human = !!(humans && humans[p]); cars.push(c);
  }
  grid.forEach((s, i) => cars.push(makeCar(cars.length, 'CPU', COL.bots[i % 5], s.d, s.x, 0.94 + i * 0.012)));
  for (const c of cars) {
    c.y = groundY(T, c.d, c.x) || 0;
    const r = Math.random();
    setKind(c, Math.floor(r * 4), Math.floor(hash(r * 97 + c.id) * 4));
  }
  // each human seat picks a car and a power-up before the countdown
  const pick = [];
  for (let p = 0; p < players; p++) if (cars[p].human) {
    const pr = picks && picks[p] ? picks[p] : { ki: 0, pi: 0 };
    setKind(cars[p], pr.ki, pr.pi);
    pick[p] = { stage: 0, ki: pr.ki, pi: pr.pi, ps: 0, pd: true };
  }
  const views = players === 2
    ? [makeView(0, 31, 7, 34, 3.6, 6.5), makeView(33, 31, 7, 34, 3.6, 6.5)]
    : [makeView(0, 64, 18, 54, 4, 7)];
  return { T, track, cars, mode, players, pick, rockets: [], lapOf: c => Math.floor(c.d / T.len) * 100000, phase: pick.length ? 'pick' : 'count', t: 0, raceT: 0, frame: 0, debris: [], lights: [], views, finishedCount: 0, doneT: 0, slow: 0 };
}

function say(c, text) { c.msg = text; c.msgT = 1.1; }

function botInput(R, c) {
  const T = R.T;
  let target = c.lane, lo = -0.8, hi = 0.8;
  for (let k = 0; k < 36; k++) {
    const s = segAt(T, c.d + 2 + k * SEG);
    if (s.ramp) { lo = -0.3; hi = 0.3; break; }
    if (s.split) {
      const key = s.i + R.lapOf(c);
      if (c.fkI === undefined || Math.abs(c.fkI - key) > 40) { c.fkI = key; c.route = hash(c.id * 7.7 + key * 0.013) < 0.25 ? -1 : 1; }
      const r = c.side || c.route;
      if (r < 0) { lo = -0.8; hi = -0.25; } else { lo = 0.25; hi = 0.85; }
      break;
    }
    if (s.crane) {
      if (k > 18) break;
      // pick a side once, from where the girder will be on arrival, then keep clear of it
      const t = (k * SEG) / Math.max(10, c.speed), gx = Math.sin((R.t + t) * 1.15 + s.crane.ph) * ROADW * 0.58;
      if (c.crI !== s.i + R.lapOf(c)) { c.crI = s.i + R.lapOf(c); c.crSide = gx > 0 ? -1 : 1; }
      if (c.crSide < 0) hi = Math.max(-0.95, Math.min(hi, (gx - CR_HALF - 2.1) / ROADW));
      else lo = Math.min(0.95, Math.max(lo, (gx + CR_HALF + 2.1) / ROADW));
      break;
    }
    if (s.grp >= 0 && T.groups[s.grp].side !== 'A') {
      const g = T.groups[s.grp];
      if (g.side === 'L') lo = 0.4; else if (g.side === 'R') hi = -0.4; else { lo = -0.3; hi = 0.3; }
      break;
    }
  }
  for (const o of R.cars) {
    if (o === c || o.falling) continue;
    const dz = o.d - c.d;
    if (dz > 0 && dz < 14 && Math.abs(o.x - target) < 0.35) target = o.x + (o.x > 0 ? -0.55 : 0.55);
  }
  target = clamp(target, lo, hi);
  const s = segAt(T, c.d);
  const sp = c.speed / VMAX;
  const steer = clamp((target - c.x) * 3 + s.curve * sp * sp * 0.24 / 1.5, -1, 1);
  return { steer, drift: false, brake: false, boost: c.nitro > 0.95 && hash(R.frame + c.id) < 0.02, power: botPower(R, c) };
}
function botPower(R, c) {
  if (c.pc < 1 || R.phase !== 'race' || Math.random() > 0.05) return false;
  const k = c.pw.key;
  let near = 0, behindFast = false, ahead = false;
  for (const o of R.cars) {
    if (o === c || o.falling || o.crash) continue;
    const dd = o.d - c.d;
    if (Math.abs(dd) < 18) near++;
    if (dd < 0 && dd > -14 && o.speed > c.speed + 4) behindFast = true;
    if (dd > 25 && dd < 140) ahead = true;
  }
  if (k === 'rocket') return ahead && Math.random() < 0.3;
  if (k === 'shield') return behindFast;
  if (k === 'shock') return near >= 2;
  if (k === 'hover') { for (let j = 2; j < 12; j++) { const s = segAt(R.T, c.d + j * SEG); if (s.grp >= 0 && R.T.groups[s.grp].state === 'fall') return true; } }
  return false;
}

function respawn(R, c) {
  const T = R.T;
  let d = Math.floor(c.d / SEG) * SEG + SEG * 0.5;
  for (let k = 0; k < 120; k++, d += SEG) {
    let okL = true, okR = true;
    for (let j = 0; j < 5; j++) {
      const s = segAt(T, d + j * SEG);
      if (s.ramp || s.edge || s.split || s.cork) { okL = okR = false; break; }
      if (s.fallL > 0.05 || doomed(T, s, 'L')) okL = false;
      if (s.fallR > 0.05 || doomed(T, s, 'R')) okR = false;
    }
    if (okL || okR) {
      c.d = d; c.x = okL && okR ? 0 : okL ? -0.5 : 0.5; c.side = 0; c.gx = 0;
      c.y = groundY(T, d, c.x) || 0; c.vy = 0; c.gvy = 0; c.air = false; c.falling = 0;
      c.speed = VMAX * 0.55; c.inv = 1.5; c.drift = 0; c.boostT = 0; c.charge = 0;
      return;
    }
  }
}

function stepCar(R, c, inp) {
  const T = R.T;
  c.brake = !!inp.brake;
  if (c.inv > 0) c.inv -= DT;
  if (c.msgT > 0) c.msgT -= DT;
  if (c.scrape > 0) c.scrape -= DT;
  if (c.land > 0) c.land -= DT;
  if (c.falling > 0) {
    c.falling += DT; c.vy -= G * DT; c.y += c.vy * DT; c.d += c.speed * 0.5 * DT; c.spin += 7 * DT;
    if (c.falling > 0.8 && !c.boom) { c.boom = true; explode(R, c, 0.7); }
    if (c.falling > 1.0) { c.boom = false; c.spin = 0; respawn(R, c); }
    return;
  }
  if (c.crash > 0) {
    c.crash -= DT; c.vy -= G * DT; c.y += c.vy * DT; c.spin += c.spinV * DT; c.spinV *= 1 - 0.6 * DT;
    c.speed *= 1 - 1.1 * DT; c.d += c.speed * DT; c.x = clamp(c.x + c.vx * DT, -0.95, 0.95);
    const gy = groundY(T, c.d, c.x);
    if (gy === null) { if (c.y < baseY(T, c.d) - 3) { c.crash = 0; c.falling = 0.001; } }
    else if (c.y < gy) {
      c.y = gy;
      if (c.vy < -4) { c.vy = -c.vy * 0.4; burst(R, c.d + 2, cX(c), gy, [255, 200, 120], 6, 5, 0.35, 1.6); }
      else c.vy = 0;
    }
    if (c.crash < 0.45 && !c.boom) { c.boom = true; explode(R, c, 1); }
    if (c.crash <= 0) {
      c.boom = false; c.spin = 0; c.crash = 0; c.air = false; c.y = gy === null ? c.y : gy; c.gvy = 0;
      c.speed = VMAX * 0.5; c.inv = 1.5; c.x = clamp(c.x, -0.7, 0.7);
      if (gy === null) respawn(R, c);
    }
    return;
  }
  const s = segAt(T, c.d);
  const sp = c.speed / VMAX;
  if (inp.drift && inp.steer !== 0 && sp > 0.55 && !c.air && !c.drift) { c.drift = 1; c.dDir = Math.sign(inp.steer); c.charge = 0; }
  if (c.drift && (!inp.drift || sp < 0.45)) {
    const tier = c.charge > 2.1 ? 3 : c.charge > 1.2 ? 2 : c.charge > 0.5 ? 1 : 0;
    if (tier) { c.boostT = Math.max(c.boostT, 0.35 + tier * 0.35); c.nitro = Math.min(1, c.nitro + 0.08 * tier); say(c, ['', 'BOOST', 'BOOST!', 'MEGA!'][tier]); }
    c.drift = 0;
  }
  if (c.drift && !c.air) c.charge += DT * c.kind.drift;
  if (inp.boost && c.nitro >= 0.25 && c.boostT <= 0.2 && R.phase !== 'count') {
    c.boostT = 0.6 + c.nitro * 1.4; c.nitro = 0; say(c, 'NITRO');
  }
  if (R.phase === 'race') c.pc = Math.min(1, c.pc + c.pw.rate * DT * (c.player >= 0 ? 1 : 0.6));
  if (c.pa > 0) c.pa -= DT;
  if (inp.power && c.pc >= 1 && R.phase === 'race') usePower(R, c);
  const hover = c.pa > 0 && c.pw.key === 'hover';
  let target = VMAX * c.skill * c.band * c.kind.top + (hover ? 4 : 0);
  if (c.boostT > 0) { target = c.kind.boost; c.boostT -= DT; }
  if (c.spinT > 0) { c.spinT -= DT; target *= 0.6; inp = { steer: Math.sin(c.spinT * 25), drift: false, brake: false }; }
  if (inp.brake) target = Math.min(target, 22);
  if (R.phase === 'count') target = 0;
  c.speed += (target - c.speed) * DT * (c.speed < target ? (c.speed < 20 ? 1.6 : 0.8) : 2.0);
  if (R.phase !== 'count') {
    const steer = (inp.steer * (c.drift ? 1.25 : 1) + (c.drift ? c.dDir * 0.45 : 0)) * c.kind.steer;
    c.x += steer * 1.5 * DT * Math.min(1, sp * 1.4 + 0.1);
    c.x -= s.curve * sp * sp * DT * 0.24 * (c.drift ? 0.5 : 1) * (c.human ? 0.8 : 1) * (1 - Math.min(0.5, Math.abs(s.bank) * 1.6)) * c.kind.grip;
  }
  c.lean += ((inp.steer + (c.drift ? c.dDir : 0)) * 0.7 - c.lean) * Math.min(1, DT * 10);
  if (!c.air && (s.boost || (s.boostL && c.x < -0.2)) && c.boostT < 1.1) { if (c.boostT <= 0) say(c, 'BOOST'); c.boostT = 1.1; }
  if (!c.air && s.ramp) c.speed = Math.max(c.speed, 50);
  c.d += c.speed * DT;

  const s2 = segAt(T, c.d), by = baseY(T, c.d), gp = gapAt(T, c.d);
  if (gp > 0.25 && !c.falling) {
    if (!c.side) c.side = c.x < 0 ? -1 : 1;
    if (c.x * c.side < 0.03) { c.x = 0.03 * c.side; c.scrape = 0.12; c.speed *= 0.996; }
  } else if (gp <= 0.25) c.side = 0;
  c.gx = (c.side || (c.x < 0 ? -1 : 1)) * gp;
  if (Math.abs(c.x) > 1 && !(c.x < 0 && s2.noRailL)) {
    const outer = c.x < 0 ? s2.fallL : s2.fallR;
    if (outer < 0.3) { c.x = Math.sign(c.x); c.speed *= 0.992; c.scrape = 0.12; }
  }
  const offEdge = Math.abs(c.x) > 1.04 && !(c.pa > 0 && c.pw.key === 'hover');
  const f = fallUnder(s2, c.x), gy = offEdge ? null : hover ? (f > 1.2 ? by : by - f) : f > 1.2 ? null : by - f;
  c.shadowY = gy;
  if (c.air) {
    c.vy -= G * DT; c.y += c.vy * DT; c.airT += DT; c.nitro = Math.min(1, c.nitro + 0.22 * DT * c.kind.nitro);
    if (gy !== null && c.y <= gy && c.y > gy - 2.5) {
      c.air = false; c.y = gy; c.gvy = 0;
      if (c.airT > 0.35) { c.land = 0.25; if (c.airT > 0.7) say(c, 'BIG AIR'); }
    } else if (c.y < by - 3) { c.falling = 0.001; c.drift = 0; say(c, 'OOPS'); }
  } else if (gy === null || gy < c.y - 0.5) {
    c.air = true; c.vy = c.gvy; c.airT = 0;
  } else {
    c.gvy = clamp((gy - c.y) / DT, -30, 20); c.y = gy;
  }
}

const apart = (a, b) => a.side && b.side && a.side !== b.side;
function collide(R) {
  const cs = R.cars;
  for (let i = 0; i < cs.length; i++) for (let j = i + 1; j < cs.length; j++) {
    const a = cs[i], b = cs[j];
    if (a.falling || b.falling || a.inv > 0 || b.inv > 0 || a.crash > 0 || b.crash > 0) continue;
    const dz = b.d - a.d;
    if (Math.abs(dz) > 3 || Math.abs(a.y - b.y) > 1.5) continue;
    if (apart(a, b)) continue;
    const dx = (b.x - a.x) * ROADW;
    if (Math.abs(dx) > 1.9) continue;
    const push = (1.9 - Math.abs(dx)) / ROADW * (dx >= 0 ? 1 : -1), mt = a.kind.mass + b.kind.mass;
    a.x -= push * b.kind.mass / mt; b.x += push * a.kind.mass / mt;
    const behind = dz > 0 ? a : b, front = behind === a ? b : a;
    const rs = behind.speed - front.speed;
    const sh = o => o.pa > 0 && o.pw.key === 'shield';
    if (R.phase === 'race' && !a.crash && !b.crash) {
      // a shielded car wrecks whatever it touches and can't be wrecked itself
      if (sh(a) !== sh(b)) { wreck(R, sh(a) ? b : a, sh(a) ? a : b); continue; }
      const arm = front.kind.armor / behind.kind.mass;
      if (!sh(front) && (rs > arm || (rs > arm * 0.45 && behind.boostT > 0))) { wreck(R, front, behind); continue; }
    }
    behind.speed *= 0.97;
    a.scrape = b.scrape = 0.1;
  }
}

// Slabs rise out of the abyss one after another, each landing with a flash, well before the leader arrives.
function buildStep(R, g, gs, ge, maxD, minD, v) {
  const T = R.T;
  if (g.state === 'armed') {
    if (R.phase !== 'count' && maxD >= gs - (30 + v * 1.5)) {
      g.state = 'build'; g.t = 0;
      for (const c of R.cars) if (c.player >= 0 && gs - c.d < 200) say(c, 'BUILDING');
    }
    return;
  }
  g.t += DT;
  if (g.state === 'build') {
    let done = true;
    for (let j = 0; j < g.n; j++) {
      const s = T.segs[g.start + j], p = clamp((g.t - j * 0.04) / 0.7, 0, 1);
      const was = s.fallL;
      s.fallL = s.fallR = 90 * (1 - p) ** 2.2;
      if (p < 1) done = false;
      if (p > 0 && p < 1 && (R.frame & 3) === j % 4) for (const sx of [-0.8, 0.8]) R.debris.push({ d: gs + j * SEG + SEG / 2, x: sx * ROADW, y: s.y1 - s.fallL - 1, vx: 0, vd: 0, vy: -6, life: 0.5, max: 0.5, size: 0.5, c: [120, 220, 255], e: 1.8, shrink: true });
      else if (was > 0) {
        const d = gs + j * SEG + SEG / 2;
        burst(R, d, -ROADW * 0.95, s.y1, [255, 200, 110], 3, 3, 0.35, 1.8);
        burst(R, d, ROADW * 0.95, s.y1, [255, 200, 110], 3, 3, 0.35, 1.8);
        R.lights.push({ d, x: 0, y: s.y1 + 0.5, p: 1.2, life: 0.25, max: 0.25 });
      }
    }
    if (done) g.state = 'built';
  }
  if (minD >= ge + 10) {
    g.state = 'armed'; g.k++; g.t = 0;
    for (let j = 0; j < g.n; j++) { const s = T.segs[g.start + j]; s.fallL = s.fallR = 90; s.vL = s.vR = 0; }
  }
}

function updateGroups(R) {
  const T = R.T;
  let maxD = -1e9, minD = 1e9, lead = R.cars[0];
  for (const c of R.cars) { if (c.d > maxD) { maxD = c.d; lead = c; } minD = Math.min(minD, c.d); }
  const v = Math.max(30, lead.speed);
  for (const g of T.groups) {
    const gs = g.k * T.len + g.start * SEG, ge = gs + g.n * SEG;
    if (g.side === 'A') { buildStep(R, g, gs, ge, maxD, minD, v); continue; }
    if (g.state === 'armed') {
      // warn for 1.4 s, drop when the leader is ~20 m away; a tower starts earlier so its fall is seen
      const reach = g.tower ? 20 + v * 2.4 : 20 + v * 1.4;
      if (R.phase !== 'count' && maxD >= gs - reach) {
        g.state = 'warn'; g.t = 0;
        if (g.tower) for (const c of R.cars) if (c.player >= 0 && gs - c.d < 260) say(c, 'TOWER!');
      }
      continue;
    }
    g.t += DT;
    if (g.tower) towerStep(R, g, gs);
    if (g.state === 'warn' && g.t > 1.4) { g.state = 'fall'; g.t = 0; for (const v of R.views) v.rumble = 0.6; }
    if (g.state === 'fall') {
      for (let j = 0; j < g.n; j++) {
        const s = T.segs[g.start + j];
        if (g.tower ? g.tower.hitT < 0 || g.t - g.tower.hitT < j * 0.02 : g.t < j * 0.05) continue;
        for (const side of ['L', 'R']) {
          if (g.side !== 'B' && g.side !== side) continue;
          const fk = 'fall' + side, vk = 'v' + side;
          if (s[fk] > 300) continue;
          if (s[fk] === 0) spawnDebris(R, gs + j * SEG + SEG / 2, side, s);
          s[vk] += G * 0.75 * DT; s[fk] += s[vk] * DT;
        }
      }
    }
    if (minD >= ge + 10) {
      g.state = 'armed'; g.k++; g.t = 0;
      if (g.tower) Object.assign(g.tower, { th: 0, drop: 0, vd: 0, hitT: -1 });
      for (let j = 0; j < g.n; j++) { const s = T.segs[g.start + j]; s.fallL = s.fallR = s.vL = s.vR = 0; }
    }
  }
}

const craneX = (R, c) => Math.sin(R.t * 1.15 + c.ph) * ROADW * 0.58;
const CR_HALF = 1.7, CR_Y0 = 0.35, CR_Y1 = 1.35;
function updateHazards(R) {
  const T = R.T;
  for (const cr of T.cranes) {
    const cd = cr.seg * SEG + SEG / 2, gx = craneX(R, cr);
    for (const c of R.cars) {
      if (c.crash || c.falling || c.inv > 0 || R.phase !== 'race') continue;
      const z = ((c.d % T.len) + T.len) % T.len;
      const ahead = cd - z;
      if (c.player >= 0 && ahead > 60 && ahead < 62.5 && c.speed > 10) say(c, 'CRANE!');
      if (Math.abs(ahead - 2) > 1.4 || c.y - baseY(T, c.d) > CR_Y1 + 0.2) continue;
      if (Math.abs(cX(c) - gx) > CR_HALF + 0.85) continue;
      if (c.pa > 0 && c.pw.key === 'shield') { burst(R, c.d + 2, gx, c.y + 1, [255, 200, 60], 10, 5, 0.5, 1.6); continue; }
      wreck(R, c, null);
      burst(R, c.d + 2, gx, c.y + 1, [255, 160, 40], 12, 6, 0.7, 1.4);
    }
  }
  // the maglev crosses overhead just ahead of the leading player, once a lap
  let lead = R.cars[0];
  for (const c of R.cars) if (c.player >= 0 && c.d > lead.d) lead = c;
  for (const m of T.maglevs) {
    const md = m.seg * SEG, lap = Math.floor((lead.d + 150) / T.len), z = ((lead.d % T.len) + T.len) % T.len;
    let ahead = md - z; if (ahead < -T.len / 2) ahead += T.len;
    // launch so the train is over the road just as the player arrives
    if (m.k !== lap && ahead > 0 && ahead / Math.max(15, lead.speed) < 1.6 && R.phase === 'race') { m.k = lap; m.x = 23 - 80 * 1.25; m.lap = lap; }
    if (m.x < 200) {
      m.x += 80 * DT;
      if (Math.abs(m.x - 20) < 40) for (const V of R.views) { V.rumble = Math.max(V.rumble || 0, 0.1); }
    }
  }
}

// ---------------------------------------------------------------- wrecks
function burst(R, d, x, y, col, n, up, life, glow) {
  for (let i = 0; i < n && R.debris.length < 320; i++) {
    const r = Math.random(), q = Math.random();
    R.debris.push({ d: d + (r - 0.5) * 2, x: x + (q - 0.5) * 2, y, vx: (Math.random() - 0.5) * 8, vy: up * (0.4 + Math.random()),
      vd: (Math.random() - 0.3) * 10, life, max: life, size: 0.25 + Math.random() * 0.35, c: col, e: glow || 0, shrink: true });
  }
}
function usePower(R, c) {
  c.pc = 0;
  const k = c.pw.key, X = cX(c);
  if (c.player >= 0) say(c, c.pw.name);
  if (k === 'shield') c.pa = 3;
  else if (k === 'hover') c.pa = 2.5;
  else if (k === 'shock') {
    for (let i = 0; i < 28; i++) {
      const a = i / 28 * Math.PI * 2;
      R.debris.push({ d: c.d + 2, x: X, y: c.y + 0.5, vx: Math.cos(a) * 26, vd: Math.sin(a) * 26 + c.speed, vy: 1, life: 0.45, max: 0.45,
        size: 0.6, c: [170, 110, 255], e: 2.2, shrink: true });
    }
    R.lights.push({ d: c.d + 2, x: X, y: c.y + 1, p: 3.5, life: 0.5, max: 0.5, c: [0.6, 0.45, 1] });
    shakeNear(R, c, 0.3);
    for (const o of R.cars) {
      if (o === c || o.falling || o.crash || o.inv > 0 || (o.pa > 0 && o.pw.key === 'shield')) continue;
      const dd = Math.abs(o.d - c.d);
      if (dd < 9) wreck(R, o, c);
      else if (dd < 24) { o.spinT = 0.8; o.speed *= 0.75; if (o.player >= 0) say(o, 'SPUN'); }
    }
  } else if (k === 'rocket') {
    let tgt = null;
    for (const o of R.cars) if (o !== c && !o.falling && !o.crash && !o.finished && o.d > c.d + 4 && o.d < c.d + 220 && (!tgt || o.d < tgt.d)) tgt = o;
    R.rockets.push({ d: c.d + 3, x: X, y: c.y + 1, owner: c, tgt, t: 0, v: c.speed + 38 });
  }
}
function updateRockets(R) {
  for (const r of R.rockets) {
    r.t += DT; r.d += r.v * DT;
    const t = r.tgt;
    if (t && !t.crash && !t.falling) {
      r.x += clamp(cX(t) - r.x, -12 * DT, 12 * DT);
      r.y += clamp(t.y + 0.8 - r.y, -10 * DT, 10 * DT);
      if (Math.abs(t.d + 2 - r.d) < 2.5 && Math.abs(cX(t) - r.x) < 1.8) {
        r.dead = true;
        burst(R, r.d, r.x, r.y, [255, 200, 90], 14, 7, 0.5, 2);
        if (t.pa > 0 && t.pw.key === 'shield') { R.lights.push({ d: r.d, x: r.x, y: r.y, p: 2, life: 0.3, max: 0.3 }); if (t.player >= 0) say(t, 'BLOCKED'); }
        else wreck(R, t, r.owner);
      }
    } else r.y += 2 * DT;
    if ((R.frame & 1) === 0) {
      R.debris.push({ d: r.d - 1, x: r.x, y: r.y, vx: 0, vd: 0, vy: 0.5, life: 0.6, max: 0.6, size: 0.7, c: [80, 74, 90], e: 0, shrink: true });
      R.debris.push({ d: r.d - 0.5, x: r.x, y: r.y, vx: 0, vd: 0, vy: 0, life: 0.15, max: 0.15, size: 0.6, c: [255, 150, 50], e: 2, shrink: true });
    }
    if (r.t > 3.5 && !r.dead) { r.dead = true; burst(R, r.d, r.x, r.y, [255, 170, 60], 12, 6, 0.6, 2); }
  }
  R.rockets = R.rockets.filter(r => !r.dead);
}
function wreck(R, c, by) {
  c.crash = 1.5; c.boom = false; c.vy = 8 + Math.random() * 4; c.spinV = (Math.random() < 0.5 ? -1 : 1) * (9 + Math.random() * 5);
  c.vx = (by ? (c.x > by.x ? 1 : -1) : (Math.random() < 0.5 ? 1 : -1)) * 1.3; c.drift = 0; c.boostT = 0; c.air = true; c.wrecks++;
  if (by) {
    by.chain = R.t - (by.lastTD === undefined ? -9 : by.lastTD) < 4 ? (by.chain || 1) + 1 : 1; by.lastTD = R.t;
    by.speed *= 0.9; by.takedowns++; by.nitro = Math.min(1, by.nitro + 0.3 + 0.15 * (by.chain - 1));
    if (by.player >= 0) say(by, by.chain >= 3 ? 'TRIPLE!' : by.chain === 2 ? 'DOUBLE!' : 'TAKEDOWN');
    // 1P: a slow-motion side camera on the victim while the car drives itself
    if (by.player >= 0 && R.players === 1 && !R.tcam && !by.finished) { R.tcam = { v: c, t: 0.85, side: Math.random() < 0.5 ? -1 : 1 }; R.slow = Math.max(R.slow, 0.85); }
  }
  if (c.player >= 0) { say(c, 'WRECKED'); if (R.players === 1) R.slow = 0.7; }
  const X = cX(c);
  burst(R, c.d + 2, X, c.y + 0.8, c.color, 8, 7, 1.4, 0);
  burst(R, c.d + 2, X, c.y + 1, [150, 185, 235], 6, 6, 1.0, 0);
  burst(R, c.d + 1, X, c.y + 0.5, [255, 210, 120], 10, 5, 0.4, 1.8);
  R.lights.push({ d: c.d + 2, x: X, y: c.y + 1, p: 2.2, life: 0.3, max: 0.3 });
  shakeNear(R, c, 0.35);
}
function explode(R, c, size) {
  const X = cX(c);
  burst(R, c.d + 2, X, c.y + 0.6, [255, 170, 60], Math.round(16 * size), 8 * size, 0.7, 2.2);
  burst(R, c.d + 2, X, c.y + 0.6, [255, 90, 30], Math.round(10 * size), 5 * size, 0.9, 2.0);
  burst(R, c.d + 2, X, c.y + 1.2, [70, 62, 80], Math.round(8 * size), 4, 1.4, 0);
  R.lights.push({ d: c.d + 2, x: X, y: c.y + 1, p: 4 * size, life: 0.7, max: 0.7 });
  shakeNear(R, c, 0.4 * size);
  for (let i = 0; i < R.views.length; i++) if (R.cars[i] === c) R.views[i].flash = 0.22;
}
function shakeNear(R, c, t) {
  R.views.forEach((v, i) => { if (Math.abs(c.d - R.cars[i].d) < 40) v.shake = Math.max(v.shake, t); });
}

// The tower creaks over during the warning, then falls across the deck. On impact the deck under it
// gives way and tower and slabs drop into the abyss together; the ramp before it clears the hole.
function towerStep(R, g, gs) {
  const tw = g.tower, d = gs + (tw.seg - g.start) * SEG + 6, X = tw.side * tw.x0, base = R.T.segs[tw.seg].y0 - 2;
  if (g.state === 'warn') {
    tw.th = 0.1 * (g.t / 1.4) ** 2 + Math.sin(g.t * 40) * 0.004;
    if ((R.frame & 3) === 0) burst(R, d, X, base + 2, [255, 200, 120], 2, 4, 0.4, 1.6);
    return;
  }
  if (g.state !== 'fall') return;
  tw.th = Math.min(1.85, 0.1 + 1.4 * g.t * g.t);
  if (tw.hitT < 0 && tw.th >= 1.35) {
    tw.hitT = g.t; tw.vd = 9;
    burst(R, d, X - tw.side * 8, base + 3, [110, 105, 125], 30, 9, 1.6, 0);
    burst(R, d, X - tw.side * 8, base + 4, [255, 190, 110], 12, 7, 1.0, 1.5);
    burst(R, d, X - tw.side * 8, base + 2, [70, 66, 84], 14, 4, 1.8, 0);
    R.lights.push({ d, x: X - tw.side * 8, y: base + 3, p: 5, life: 0.8, max: 0.8 });
    R.views.forEach((v, i) => { if (Math.abs(gs - R.cars[i].d) < 220) { v.shake = Math.max(v.shake, 0.6); if (R.cars[i].d < gs) say(R.cars[i], 'JUMP!'); } });
  }
  if (tw.hitT >= 0) { tw.vd += G * DT; tw.drop += tw.vd * DT; }
}

const DEB = [[255, 120, 40], [255, 60, 150], [120, 100, 150], [255, 190, 80], [90, 80, 120]];
function spawnDebris(R, d, side, s) {
  if (R.debris.length > 220) return;
  const sx = side === 'L' ? -1 : 1;
  for (let i = 0; i < 6; i++) {
    const r = hash(d * 3.1 + i * 7.7 + R.frame), q = hash(r * 91);
    R.debris.push({ d: d + (r - 0.5) * 3, x: sx * ROADW * (0.1 + r * 0.85), y: s.y0, vx: sx * (1 + r * 4), vy: 3 + q * 6,
      life: 2.2, size: 0.7 + q * 1.1, c: DEB[i % 5] });
  }
}

function pickStep(R, inputs) {
  let all = true;
  R.pick.forEach((pk, p) => {
    if (!pk) return;
    const inp = inputs && inputs[p] || { steer: 0 }, c = R.cars[p];
    const st = Math.sign(inp.steer || 0), ok = !!(inp.drift || inp.boost || inp.power);
    if (pk.stage < 2 && st && st !== pk.ps) {
      if (pk.stage === 0) pk.ki = (pk.ki + st + 4) % 4; else pk.pi = (pk.pi + st + 4) % 4;
      setKind(c, pk.ki, pk.pi);
    }
    if (ok && !pk.pd && pk.stage < 2) pk.stage++;
    pk.ps = st; pk.pd = ok;
    if (pk.stage < 2) all = false;
  });
  if (all || R.t > 30) { R.phase = 'count'; R.t = 0; R.pick.forEach(pk => { if (pk) pk.stage = 2; }); }
}

function update(R, inputs) {
  R.frame++; R.t += DT;
  if (R.phase === 'pick') { pickStep(R, inputs); R.views.forEach((v, i) => { v.camD = R.cars[i].d - v.back; }); return; }
  if (R.phase === 'count' && R.t >= 3.2) R.phase = 'race';
  if (R.phase !== 'count') R.raceT += DT;
  if (R.phase === 'done') R.doneT += DT;
  // catch-up
  const humans = R.cars.filter(c => c.player >= 0);
  const lead = Math.max(...humans.map(c => c.d));
  for (const c of R.cars) {
    if (c.player >= 0) c.band = 1 + clamp((lead - c.d) / 2500, 0, 0.06);
    else { const gap = c.d - lead; c.band = gap < -40 ? 1.05 : gap > 60 ? 0.93 : 1; }
  }
  for (const c of R.cars) {
    const inp = c.human && !c.finished && !R.tcam && inputs && inputs[c.player] ? inputs[c.player] : botInput(R, c);
    stepCar(R, c, inp);
    if (!c.finished && c.d >= LAPS * R.T.len) {
      c.finished = true; c.finishT = R.raceT; c.finishPlace = ++R.finishedCount;
      if (c.player >= 0) say(c, 'FINISH');
    }
  }
  collide(R);
  updateRockets(R);
  updateHazards(R);
  for (const c of R.cars) if (c.pa > 0 && c.pw.key === 'hover') R.lights.push({ d: c.d + 2, x: cX(c), y: c.y, p: 1.4, life: DT * 1.5, max: DT * 1.5, c: [0.3, 1, 0.6] });
  updateGroups(R);
  updateJet(R, humans);
  for (const b of R.debris) { b.vy -= G * 0.6 * DT; b.y += b.vy * DT; b.x += b.vx * DT; b.d += (b.vd || 0) * DT; b.life -= DT; }
  R.debris = R.debris.filter(b => b.life > 0);
  for (const l of R.lights) l.life -= DT;
  R.lights = R.lights.filter(l => l.life > 0);
  if (R.slow > 0) R.slow -= DT;
  if (R.tcam) { R.tcam.t -= DT; if (R.tcam.t <= 0) { R.tcam = null; const p = R.cars[0]; p.inv = Math.max(p.inv, 0.4); } }
  updateSky(R);
  if (TH.storm) {
    R.boltT = (R.boltT === undefined ? 2 : R.boltT) - DT;
    if (R.bolt) { R.bolt.t -= DT; if (R.bolt.t <= 0) R.bolt = null; }
    if (R.boltT <= 0) { R.bolt = { t: 0.3, x: 0.15 + Math.random() * 0.7, seed: Math.random() * 1000 }; R.boltT = 2.5 + Math.random() * 4; }
  }
  const order = R.cars.slice().sort((a, b) =>
    (a.finished && b.finished) ? a.finishPlace - b.finishPlace : a.finished ? -1 : b.finished ? 1 : b.d - a.d);
  order.forEach((c, i) => {
    if (c.player >= 0 && c.place && i + 1 < c.place && R.phase === 'race') c.nitro = Math.min(1, c.nitro + 0.08);
    c.place = i + 1;
  });
  if (R.phase === 'race' && humans.every(c => c.finished)) { R.phase = 'done'; R.doneT = 0; }
  R.views.forEach((v, i) => updateView(R, v, R.cars[i]));
}

// Now and then a jet comes in low from behind, overtakes the field along the highway and climbs away.
function updateJet(R, humans) {
  if (R.phase !== 'race') return;
  R.jetT = (R.jetT === undefined ? 6 : R.jetT) - DT;
  if (!R.jet && R.jetT <= 0) {
    const back = Math.min(...humans.map(c => c.d));
    R.jet = { d: back - 45, x: (hash(R.frame * 0.37) - 0.5) * 6, y: baseY(R.T, back - 45) + 12, t: 0 };
    R.jetT = 22 + hash(R.frame * 1.3) * 10;
  }
  const j = R.jet;
  if (!j) return;
  j.t += DT; j.d += (VMAX + 30) * DT;
  const alt = 12 + Math.max(0, j.t - 2.4) ** 2 * 1.4;
  j.y += (baseY(R.T, j.d) + alt - j.y) * 0.05;
  for (const v of R.views) if (Math.abs(j.d - v.camD) < 9) v.rumble = Math.max(v.rumble || 0, 0.2);
  if (j.t > 14) R.jet = null;
}

function updateView(R, V, c) {
  if (V.shake > 0) V.shake -= DT;
  if (V.rumble > 0) V.rumble -= DT;
  if (V.flash > 0) V.flash -= DT;
  if (c.land > 0.2) V.shake = 0.25;
  const sp = V.sparks;
  for (const p of sp) { p.x += p.vx; p.y += p.vy; p.vy += 0.05; p.life -= DT; }
  V.sparks = sp.filter(p => p.life > 0 && p.y < V.h + 2);
  const k = V.ownW / 12, bx = V.ownX, by = V.ownY;
  const emit = (x, y, col, n, spread) => {
    for (let i = 0; i < n && V.sparks.length < 90; i++) {
      const r = Math.random();
      V.sparks.push({ x, y, vx: (Math.random() - 0.5) * spread, vy: -Math.random() * spread * 0.8, life: 0.15 + r * 0.25, c: col });
    }
  };
  if (c.falling || c.crash > 0) return;
  if (c.drift && !c.air) {
    const tier = c.charge > 2.1 ? 3 : c.charge > 1.2 ? 2 : c.charge > 0.5 ? 1 : 0;
    const col = [[255, 235, 180], [80, 160, 255], [255, 140, 30], [220, 80, 255]][tier];
    emit(bx - 5 * k, by - 0.5, col, 1 + tier, 1.2);
    emit(bx + 5 * k, by - 0.5, col, 1 + tier, 1.2);
  }
  if (c.scrape > 0) emit(c.x < 0 ? bx - 6 * k : bx + 6 * k, by - 2, [255, 220, 120], 2, 1.6);
  if (c.land > 0.2) { emit(bx - 5 * k, by, [255, 200, 120], 6, 2.4); emit(bx + 5 * k, by, [255, 200, 120], 6, 2.4); }
  V.bg += segAt(R.T, c.d).curve * (c.speed / VMAX) * DT * 3;
}

// ---------------------------------------------------------------- rendering
const ROAD_A = [58, 52, 80], ROAD_B = [48, 43, 68], DASH = [150, 150, 175];
const EDGE_A = [255, 40, 140], EDGE_B = [40, 200, 255];
const RAMP_A = [190, 145, 30], RAMP_B = [40, 30, 12], WARN_A = [255, 120, 20];
const BOOST = [70, 235, 255], RED = [230, 25, 40], CRACK = [255, 120, 40], CRACK_DIM = [150, 60, 25];
const SLAB = [48, 22, 64], SLAB_TOP = [96, 52, 120], PYLON = [24, 13, 36], FOG = [64, 22, 70];
const SKY0 = [5, 3, 18], SKY1 = [70, 22, 72], ABYSS0 = [46, 15, 52], ABYSS1 = [4, 3, 10];
const THEMES = {
  neon: { sky0: [5, 3, 18], sky1: [70, 22, 72], abyss0: [46, 15, 52], abyss1: [4, 3, 10], fog: [64, 22, 70],
    edgeA: [255, 40, 140], edgeB: [40, 200, 255], storm: false, fogNear: 24, fogFar: DRAW * SEG, exp: 0.9 },
  storm: { sky0: [3, 5, 10], sky1: [30, 36, 54], abyss0: [26, 30, 44], abyss1: [3, 4, 8], fog: [30, 34, 50],
    edgeA: [255, 175, 40], edgeB: [215, 220, 235], storm: true, fogNear: 14, fogFar: DRAW * SEG * 0.8, exp: 0.73 } };
let TH = THEMES.neon, LF = 0;   // LF: lightning flash, 0..1
const AMB0 = [0.26, 0.2, 0.36];
function applyTheme(name) {
  TH = THEMES[name] || THEMES.neon;
  const cp = (dst, src) => { dst[0] = src[0]; dst[1] = src[1]; dst[2] = src[2]; };
  cp(SKY0, TH.sky0); cp(SKY1, TH.sky1); cp(ABYSS0, TH.abyss0); cp(ABYSS1, TH.abyss1); cp(FOG, TH.fog); cp(EDGE_A, TH.edgeA); cp(EDGE_B, TH.edgeB);
}
const vnoise = (x, y) => {
  const xi = Math.floor(x), yi = Math.floor(y), fx = x - xi, fy = y - yi;
  const a = hash(xi * 12.9 + yi * 78.2), b = hash((xi + 1) * 12.9 + yi * 78.2), c = hash(xi * 12.9 + (yi + 1) * 78.2), d = hash((xi + 1) * 12.9 + (yi + 1) * 78.2);
  const sx = fx * fx * (3 - 2 * fx), sy = fy * fy * (3 - 2 * fy);
  return lerp(lerp(a, b, sx), lerp(c, d, sx), sy);
};

// Lit mode draws into a float buffer (1.0 = full LED) so lights can add up past white; post()
// then blooms what is over the knee, tone-maps it to the panel and dithers it. HUD text is drawn after.
let LIT = true, TO_FB = false;
const FB = new Float32Array(W * H * 3), BL = new Float32Array(W * H * 3), BT = new Float32Array(W * H * 3);
const T3 = [0, 0, 0];
const MASK = new Uint8Array(W * H);   // 1 where the last write was wet road (for reflections)
const AMB = [0.26, 0.2, 0.36], KEY = [0.44, 0.46, 0.56], LAMP = [1.0, 0.72, 0.45];
const BAYER = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];
function put(P, x, y, c, a, fog) {
  if (x < 0 || x >= W || y < 0 || y >= H) return;
  const f = fog || 0, m = a === undefined ? 1 : a;
  if (TO_FB) {
    const j = (y * W + x) * 3;
    MASK[y * W + x] = 0;
    FB[j] = ((c[0] * m) * (1 - f) + FOG[0] * f) / 255;
    FB[j + 1] = ((c[1] * m) * (1 - f) + FOG[1] * f) / 255;
    FB[j + 2] = ((c[2] * m) * (1 - f) + FOG[2] * f) / 255;
    return;
  }
  const i = (y * W + x) * 4;
  P[i] = (c[0] * m) * (1 - f) + FOG[0] * f;
  P[i + 1] = (c[1] * m) * (1 - f) + FOG[1] * f;
  P[i + 2] = (c[2] * m) * (1 - f) + FOG[2] * f;
  P[i + 3] = 255;
}
function add(P, x, y, c, a) {
  if (x < 0 || x >= W || y < 0 || y >= H) return;
  if (TO_FB) { const j = (y * W + x) * 3; FB[j] += c[0] * a / 255; FB[j + 1] += c[1] * a / 255; FB[j + 2] += c[2] * a / 255; return; }
  const i = (y * W + x) * 4;
  P[i] += c[0] * a; P[i + 1] += c[1] * a; P[i + 2] += c[2] * a;
}
function mulPx(x, y, m) { if (x < 0 || x >= W || y < 0 || y >= H) return; const j = (y * W + x) * 3; FB[j] *= m; FB[j + 1] *= m; FB[j + 2] *= m; }

function blur(src, dst, dx, dy) {
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    let r = 0, g = 0, b = 0;
    for (let t = -2; t <= 2; t++) {
      const xx = clamp(x + t * dx, 0, W - 1), yy = clamp(y + t * dy, 0, H - 1), j = (yy * W + xx) * 3, wt = [1, 4, 6, 4, 1][t + 2];
      r += src[j] * wt; g += src[j + 1] * wt; b += src[j + 2] * wt;
    }
    const o = (y * W + x) * 3; dst[o] = r / 16; dst[o + 1] = g / 16; dst[o + 2] = b / 16;
  }
}
function post(P) {
  for (let i = 0; i < W * H * 3; i++) { const v = FB[i] - 0.72; BL[i] = v > 0 ? v : 0; }
  for (let k = 0; k < 2; k++) { blur(BL, BT, 1, 0); blur(BT, BL, 0, 1); }
  for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) {
    const p = y * W + x, j = p * 3, i = p * 4, dth = (BAYER[(y & 3) * 4 + (x & 3)] - 7.5) / 16 * 2.2;
    for (let ch = 0; ch < 3; ch++) {
      let v = (FB[j + ch] + BL[j + ch] * 0.9) * TH.exp;
      if (v > 0.78) v = 0.78 + 0.22 * (1 - Math.exp(-(v - 0.78) * 2.8));
      P[i + ch] = v * 255 + dth;
    }
    P[i + 3] = 255;
  }
}
// Sodium lamps stand every 12 segments, alternating sides, wherever the deck is solid.
const lampOk = (T, s) => s.grp < 0 && !s.ramp && !s.edge && !s.tun && !s.cork && !s.split && s.i < T.N - 8;
function lampAt(T, pd, wx) {
  const zt = ((pd % T.len) + T.len) % T.len, sp = 12 * SEG;
  const k = Math.round((zt - 6 * SEG) / sp), i = k * 12 + 6;
  if (i < 0 || i >= T.N || !lampOk(T, T.segs[i])) return 0;
  const dz = zt - i * SEG, dx = wx - (k & 1 ? 1 : -1) * 1.15 * ROADW;
  return 3.0 / (1 + (dx * dx + dz * dz + 30) / 18);
}

function drawSky(R, P, V, hy) {
  const { oy, h } = V;
  for (let r = 0; r < h; r++) {
    let c;
    if (r <= hy) { const t = clamp(r / Math.max(1, hy), 0, 1); c = [lerp(SKY0[0], SKY1[0], t * t), lerp(SKY0[1], SKY1[1], t * t), lerp(SKY0[2], SKY1[2], t * t)]; }
    else { const t = clamp((r - hy) / (h - hy), 0, 1); const e = Math.sqrt(t); c = [lerp(ABYSS0[0], ABYSS1[0], e), lerp(ABYSS0[1], ABYSS1[1], e), lerp(ABYSS0[2], ABYSS1[2], e)]; }
    for (let x = 0; x < W; x++) put(P, x, r + oy, c);
  }
  const bg = V.bg;
  if (TH.storm) { V.sunX = -999; stormSky(R, P, V, hy); return; }
  // stars
  for (let i = 0; i < 26; i++) {
    const y = Math.floor(hash(i * 3.3) * (hy - 2));
    if (y < 0) continue;
    const x = Math.floor(((hash(i * 7.1) * W * 2 - bg * 4) % W + W) % W);
    const tw = 0.35 + 0.4 * hash(i + Math.floor(R.frame / 9));
    put(P, x, y + oy, [200, 200, 255], tw);
  }
  // sun with synthwave cuts
  const sx = ((W / 2 - bg * 10) % (W * 2) + W * 2) % (W * 2) - W / 2;
  const rad = V.h > 40 ? 9 : 6;
  V.sunX = sx;
  for (let dy = -rad; dy <= 0; dy++) {
    const yy = Math.round(hy + dy);
    if (yy < 0) continue;
    if (dy > -rad * 0.55 && ((dy + 40) % 3 === 0)) continue;
    const half = Math.sqrt(rad * rad - dy * dy);
    const t = (dy + rad) / rad;
    const col = [255, lerp(170, 50, t), lerp(90, 120, t)];
    for (let x = Math.ceil(sx - half); x <= sx + half; x++) put(P, x, yy + oy, col, LIT ? 1.5 : 0.75);
  }
  // skyline
  for (let x = 0; x < W; x++) {
    const n = Math.floor(x + bg * 14);
    const bh = Math.floor(hash(Math.floor(n / 3)) * (V.h > 40 ? 5 : 3));
    for (let k = 0; k < bh; k++) {
      const yy = Math.round(hy) - k;
      if (yy < 0) continue;
      const lit = hash(n * 5.3 + k * 1.7) > 0.86;
      put(P, x, yy + oy, lit ? [160, 100, 50] : [20, 9, 30]);
    }
  }
  // far city lights in the abyss
  for (let i = 0; i < 40; i++) {
    const y = Math.round(hy + 2 + hash(i * 1.9) * (h - hy - 2));
    if (y >= h) continue;
    const x = Math.floor(((hash(i * 4.7) * W * 3 - bg * 7) % W + W) % W);
    const c = hash(i * 9.1) > 0.5 ? [255, 170, 70] : [70, 200, 255];
    put(P, x, y + oy, c, 0.25 + 0.2 * hash(i + Math.floor(R.frame / 14)));
  }
}

// Storm: churning cloud deck overhead, a sea of cloud below rushing at the camera, lightning.
function stormSky(R, P, V, hy) {
  const { oy, h } = V, bg = V.bg, f = R.frame;
  for (let r = 0; r < h; r++) for (let x = 0; x < W; x++) {
    let base, n, cc;
    if (r <= hy) {
      const t = clamp(r / Math.max(1, hy), 0, 1);
      base = [lerp(SKY0[0], SKY1[0], t), lerp(SKY0[1], SKY1[1], t), lerp(SKY0[2], SKY1[2], t)];
      n = vnoise(x / 9 + bg * 2 + f * 0.006, r / 3) * 0.65 + vnoise(x / 4 - f * 0.01, r / 1.6) * 0.35;
      cc = [44, 50, 74];
    } else {
      const dz = 40 / (r - hy + 0.7);
      base = [lerp(ABYSS0[0], ABYSS1[0], Math.sqrt((r - hy) / (h - hy))), lerp(ABYSS0[1], ABYSS1[1], Math.sqrt((r - hy) / (h - hy))), lerp(ABYSS0[2], ABYSS1[2], Math.sqrt((r - hy) / (h - hy)))];
      n = vnoise((x - W / 2) / (r - hy + 2) * 6 + bg * 3, dz + f * 0.05);
      cc = [36, 40, 60];
    }
    const k = n * n, fl = LF * (0.6 + n);
    T3[0] = lerp(base[0], cc[0], k) + 150 * fl * k; T3[1] = lerp(base[1], cc[1], k) + 160 * fl * k; T3[2] = lerp(base[2], cc[2], k) + 210 * fl * k;
    put(P, x, r + oy, T3);
  }
  // distant skyline in silhouette
  for (let x = 0; x < W; x++) {
    const n = Math.floor(x + bg * 14), bh = Math.floor(hash(Math.floor(n / 3)) * (h > 40 ? 5 : 3));
    for (let k = 0; k < bh; k++) { const yy = Math.round(hy) - k; if (yy >= 0) put(P, x, yy + oy, hash(n * 5.3 + k * 1.7) > 0.9 ? [120, 110, 80] : [10, 12, 20]); }
  }
  // lightning bolt
  const b = R.bolt;
  if (b && b.t > 0.1) {
    let x = b.x * W;
    const end = Math.round(hy + 3), hot = LIT ? [900, 950, 1300] : [255, 255, 255];
    for (let y = 0; y <= end && y < h; y++) {
      x += (hash(b.seed + y * 1.7) - 0.5) * 3;
      put(P, Math.round(x), y + oy, hot);
      if (Math.abs(hash(b.seed * 3 + y) - 0.5) < 0.04) {
        let bx = x; const dir = hash(b.seed + y) > 0.5 ? 1 : -1;
        for (let q = 1; q < 7 && y + q < h; q++) { bx += dir * (0.6 + hash(b.seed + q + y) * 0.9); put(P, Math.round(bx), y + q + oy, hot, 0.6); }
      }
    }
  }
}

const SPR = ['...wwwwww...', '..BggggggB..', '.BBBBBBBBBB.', 'BrrBBBBBBrrB', 'BdBBBBBBBBdB', 'KK........KK'];

function drawCar(R, P, V, c, z, Xz, hy, own) {
  const k = V.F / z, oy = V.oy, h = V.h;
  const sx = W / 2 + (Xz + cX(c) - V.camX) * k;
  const sy = hy - (c.y + (c.pa > 0 && c.pw && c.pw.key === 'hover' ? 0.7 : 0) - V.camY) * k;
  const pxw = 2.2 * k;
  const fog = clamp((z - 24) / (DRAW * SEG - 24), 0, 1) ** 1.2 * 0.85;
  const inRow = y => y >= 0 && y < h;
  if (own) { V.ownX = sx; V.ownY = sy; V.ownW = pxw; }
  if (c.inv > 0 && (R.frame >> 2) & 1) return;
  const label = top => {
    if (!own && c.player >= 0 && z < 60 && top - 6 >= 0 && top - 1 <= h) text(P, c.name, Math.round(sx) - 3, top - 6 + oy, c.color, 1);
  };
  if (c.crash > 0 || c.falling > 0) { if (!(c.boom && c.crash > 0)) tumble(R, P, V, c, sx, sy, pxw, fog); return; }
  if (LIT) { label(litCar(R, P, V, c, sx, sy, pxw, fog)); return; }
  if (c.air && !c.falling && c.shadowY !== null) {
    const gy = Math.round(hy - (c.shadowY - V.camY) * k);
    if (inRow(gy)) for (let x = Math.round(sx - pxw * 0.4); x <= sx + pxw * 0.4; x++) {
      if (x < 0 || x >= W) continue;
      const i = ((gy + oy) * W + x) * 4; P[i] *= 0.4; P[i + 1] *= 0.4; P[i + 2] *= 0.4;
    }
  }
  if (pxw < 3) {
    const y = Math.round(sy) - 1, x = Math.round(sx);
    if (inRow(y)) { put(P, x - 1, y + oy, [255, 30, 50], 1, fog); put(P, x + 1, y + oy, [255, 30, 50], 1, fog); put(P, x, y + oy, c.color, 1, fog); }
    return;
  }
  const dw = Math.max(4, Math.round(pxw)), dh = Math.max(2, Math.round(pxw / 2));
  const x0 = Math.round(sx - dw / 2), y0 = Math.round(sy - dh);
  const body = c.color, dark = c.color.map(v => v * 0.5);
  const tail = c.brake ? [255, 70, 70] : [230, 20, 40];
  for (let yy = 0; yy < dh; yy++) {
    const y = y0 + yy;
    if (!inRow(y)) continue;
    const srow = Math.min(5, Math.floor(yy * 6 / dh));
    const shift = srow < 2 ? Math.round(c.lean * dw / 12) : 0;
    for (let xx = 0; xx < dw; xx++) {
      const ch = SPR[srow][Math.min(11, Math.floor(xx * 12 / dw))];
      if (ch === '.') continue;
      const col = ch === 'B' ? body : ch === 'd' ? dark : ch === 'g' ? [18, 22, 40] : ch === 'w' ? [140, 180, 225]
        : ch === 'r' ? tail : [12, 12, 16];
      put(P, x0 + xx + shift, y + oy, col, 1, fog);
    }
  }
  if (c.boostT > 0 && pxw > 6) {
    const fy = y0 + dh - 1;
    if (inRow(fy)) {
      const fl = (R.frame >> 1) & 1;
      put(P, Math.round(sx) - 2, fy + oy, fl ? [255, 170, 50] : [120, 180, 255]);
      put(P, Math.round(sx) + 1, fy + oy, fl ? [120, 180, 255] : [255, 170, 50]);
      if (inRow(fy + 1)) put(P, Math.round(sx) - 1 + fl, fy + 1 + oy, [255, 90, 30], 0.8);
    }
  }
  label(y0);
}

// Rear view, 16x8: glass with a sky reflection, a lit shoulder line, flanks in shade, glowing tail
// lights, a dark diffuser and tyres. Lit by the sky and by the nearest street lamp.
const SPR2 = ['....gwwwwwwg....', '...gggggggggg...', '..HHHHHHHHHHHH..', '.bBBBBBBBBBBBBb.',
  'brrrBBBBBBBBrrrb', 'bBBBBDDDDDDBBBBb', '.DDDDDDDDDDDDDD.', '.KKk........kKK.'];
function litCar(R, P, V, c, sx, sy, pxw, fog) {
  const oy = V.oy, h = V.h;
  const lamp = lampAt(R.T, c.d + 2, cX(c)) * 0.7;
  const L = [AMB[0] + KEY[0] * 0.85 + lamp * LAMP[0], AMB[1] + KEY[1] * 0.85 + lamp * LAMP[1], AMB[2] + KEY[2] * 0.85 + lamp * LAMP[2]];
  const tail = c.brake ? [820, 150, 150] : [560, 50, 70];
  if (pxw < 3) {
    const y = Math.round(sy) - 1, x = Math.round(sx);
    if (y >= 0 && y < h) { put(P, x - 1, y + oy, tail, 1, fog); put(P, x + 1, y + oy, tail, 1, fog); T3[0] = c.color[0] * L[0]; T3[1] = c.color[1] * L[1]; T3[2] = c.color[2] * L[2]; put(P, x, y + oy, T3, 1, fog); }
    return y;
  }
  const dw = Math.max(5, Math.round(pxw * 1.05)), dh = Math.max(3, Math.round(pxw / 2));
  const x0 = Math.round(sx - dw / 2), y0 = Math.round(sy - dh), b = c.color;
  for (let yy = 0; yy < dh; yy++) {
    const y = y0 + yy;
    if (y < 0 || y >= h) continue;
    const sr = Math.min(7, Math.floor(yy * 8 / dh));
    const shift = sr < 3 ? Math.round(c.lean * dw / 14) : 0;
    for (let xx = 0; xx < dw; xx++) {
      const sc = Math.min(15, Math.floor(xx * 16 / dw)), ch = (c.spr || SPR2)[sr][sc];
      if (ch === '.') continue;
      let m = 1;
      switch (ch) {
        case 'w': { const st = (sc + sr * 2) % 7 < 2 ? 1.5 : 1; T3[0] = 120 * st; T3[1] = 135 * st; T3[2] = 190 * st; m = 0; break; }
        case 'g': T3[0] = 22; T3[1] = 26; T3[2] = 46; break;
        case 'H': T3[0] = b[0] * 1.15 + 40; T3[1] = b[1] * 1.15 + 40; T3[2] = b[2] * 1.15 + 45; break;
        case 'B': { const f = 0.98 - (sr - 3) * 0.1 - Math.abs(sc - 7.5) / 7.5 * 0.12; T3[0] = b[0] * f; T3[1] = b[1] * f; T3[2] = b[2] * f; break; }
        case 'b': T3[0] = b[0] * 0.45; T3[1] = b[1] * 0.45; T3[2] = b[2] * 0.45; break;
        case 'r': T3[0] = tail[0]; T3[1] = tail[1]; T3[2] = tail[2]; m = 0; break;
        case 'D': T3[0] = 16; T3[1] = 14; T3[2] = 22; break;
        case 'K': T3[0] = 8; T3[1] = 8; T3[2] = 11; break;
        default: T3[0] = 70; T3[1] = 70; T3[2] = 84;
      }
      if (m) { T3[0] *= L[0]; T3[1] *= L[1]; T3[2] *= L[2]; }
      put(P, x0 + xx + shift, y + oy, T3, 1, fog);
    }
  }
  if (c.pa > 0 && c.pw && (c.pw.key === 'shield' || c.pw.key === 'hover')) {
    const col = c.pw.key === 'shield' ? [90, 220, 255] : [80, 255, 160], em = LIT ? 1.8 : 1, pulse = 0.6 + 0.4 * Math.sin(R.frame * 0.5);
    T3[0] = col[0] * em * pulse; T3[1] = col[1] * em * pulse; T3[2] = col[2] * em * pulse;
    if (c.pw.key === 'shield') {
      const rx = dw * 0.68, ry = dh * 0.95, cx = sx, cy = y0 + dh / 2;
      for (let a = 0; a < 48; a++) { const t = a / 48 * Math.PI * 2, y = Math.round(cy + Math.sin(t) * ry); if (y >= 0 && y < h) put(P, Math.round(cx + Math.cos(t) * rx), y + oy, T3, 1, fog * 0.5); }
    } else for (let x = x0 + 1; x < x0 + dw - 1; x++) if ((x + R.frame) % 3) { const y = y0 + dh; if (y >= 0 && y < h) put(P, x, y + oy, T3, 1, fog * 0.5); }
  }
  if (V.em && pxw > 4) {
    const tl = Math.round(dw * 2.5 / 16);
    V.em.push({ x: x0 + tl, y: y0 + dh, len: Math.round(dh * 1.3), c: tail, i: 0.35 * (1 - fog) });
    V.em.push({ x: x0 + dw - 1 - tl, y: y0 + dh, len: Math.round(dh * 1.3), c: tail, i: 0.35 * (1 - fog) });
  }
  if (c.boostT > 0 && pxw > 6) {
    const fy = y0 + dh - 2, fl = (R.frame >> 1) & 1;
    put(P, Math.round(sx) - 2, fy + oy, fl ? [700, 420, 120] : [260, 380, 700]);
    put(P, Math.round(sx) + 1, fy + oy, fl ? [260, 380, 700] : [700, 420, 120]);
    put(P, Math.round(sx) - 1 + fl, fy + 1 + oy, [600, 200, 60]);
  }
  return y0;
}

// A wrecked or falling car, rolling: the rear-view sprite turned about its centre.
function tumble(R, P, V, c, sx, sy, pxw, fog) {
  const oy = V.oy, h = V.h, dw = Math.max(4, Math.round(pxw * 1.05)), dh = Math.max(2, Math.round(pxw / 2));
  const s = dw / 16, cx = sx, cy = sy - dh / 2, ca = Math.cos(-c.spin), sa = Math.sin(-c.spin), rad = Math.ceil(dw / 2) + 1;
  const b = c.color, L = LIT ? 0.75 : 1;
  for (let dy = -rad; dy <= rad; dy++) {
    const y = Math.round(cy + dy);
    if (y < 0 || y >= h) continue;
    for (let dx = -rad; dx <= rad; dx++) {
      const u = (dx * ca - dy * sa) / s + 8, v = (dx * sa + dy * ca) / (dh / 8) + 4;
      if (u < 0 || u >= 16 || v < 0 || v >= 8) continue;
      const ch = (c.spr || SPR2)[v | 0][u | 0];
      if (ch === '.') continue;
      if (ch === 'r') { T3[0] = LIT ? 560 : 255; T3[1] = 40; T3[2] = 60; }
      else if (ch === 'w' || ch === 'g') { T3[0] = 60; T3[1] = 70; T3[2] = 100; }
      else if (ch === 'K' || ch === 'D') { T3[0] = 12; T3[1] = 12; T3[2] = 16; }
      else { const f = (ch === 'H' ? 1.2 : ch === 'b' ? 0.5 : 0.9) * L; T3[0] = b[0] * f; T3[1] = b[1] * f; T3[2] = b[2] * f; }
      put(P, Math.round(cx + dx), y + oy, T3, 1, fog);
    }
  }
  if (c.crash > 0 && (R.frame & 1)) put(P, Math.round(cx), Math.round(cy) - Math.round(dh / 2) - 1 + oy, LIT ? [700, 300, 80] : [255, 150, 50], 1, fog);
}

// A jet seen from below and behind, 20x7 over a 16 m wingspan, with engine glow and nav lights.
const JET = ['.........FF.........', '.........FF.........', '....HHHHHBBHHHHH....', '.........BB.........',
  'WWWWWWWWBBBBWWWWWWWW', 'G.....EE.BB.EE.....R', '......ee....ee......'];
function drawJet(R, P, V, j, z, Xz, hy, fog) {
  const k = V.F / z, oy = V.oy, h = V.h;
  const sx = W / 2 + (Xz + j.x - V.camX) * k, sy = hy - (j.y - V.camY) * k, pxw = 16 * k;
  const blink = (R.frame >> 4) & 1, strobe = R.frame % 50 < 3;
  const glow = LIT ? [900, 420, 140] : [255, 170, 60];
  if (pxw < 4) {
    const y = Math.round(sy), x = Math.round(sx);
    if (y >= 0 && y < h) { put(P, x, y + oy, glow, 1, fog * 0.5); if (blink) { put(P, x - 1, y + oy, [255, 40, 40]); put(P, x + 1, y + oy, [40, 255, 80]); } }
    return;
  }
  const dw = Math.round(pxw), dh = Math.max(3, Math.round(pxw * 7 / 20));
  const x0 = Math.round(sx - dw / 2), y0 = Math.round(sy - dh / 2);
  const lit = LIT ? 0.9 : 1;
  for (let yy = 0; yy < dh; yy++) {
    const y = y0 + yy;
    if (y < 0 || y >= h) continue;
    const sr = Math.min(6, Math.floor(yy * 7 / dh));
    for (let xx = 0; xx < dw; xx++) {
      const sc = Math.min(19, Math.floor(xx * 20 / dw)), ch = JET[sr][sc];
      let c = null;
      if (ch === 'W') c = [82, 86, 104];
      else if (ch === 'B') c = [118, 122, 140];
      else if (ch === 'H' || ch === 'F') c = [96, 100, 120];
      else if (ch === 'E') c = [50, 50, 60];
      else if (ch === 'e') c = glow;
      else if (ch === 'G') c = blink ? [60, 255, 110] : [20, 50, 30];
      else if (ch === 'R') c = blink ? [255, 50, 50] : [60, 15, 15];
      if (!c) continue;
      if (ch === 'F' && strobe) c = LIT ? [900, 900, 900] : [255, 255, 255];
      put(P, x0 + xx, y + oy, c, ch === 'e' || ch === 'G' || ch === 'R' ? 1 : lit, fog);
    }
  }
}

function fillPoly(pts, h, fn) {
  let y0 = Infinity, y1 = -Infinity;
  for (const p of pts) { if (p[1] < y0) y0 = p[1]; if (p[1] > y1) y1 = p[1]; }
  const r0 = Math.max(0, Math.ceil(y0 - 0.5)), r1 = Math.min(h - 1, Math.floor(y1 - 0.5));
  for (let r = r0; r <= r1; r++) {
    const yc = r + 0.5; let xa = Infinity, xb = -Infinity;
    for (let i = 0; i < pts.length; i++) {
      const a = pts[i], b = pts[(i + 1) % pts.length];
      if ((a[1] <= yc && b[1] > yc) || (b[1] <= yc && a[1] > yc)) {
        const x = a[0] + (yc - a[1]) * (b[0] - a[0]) / (b[1] - a[1]);
        if (x < xa) xa = x; if (x > xb) xb = x;
      }
    }
    if (xa > xb) continue;
    for (let px = Math.max(0, Math.ceil(xa - 0.5)); px <= Math.min(W - 1, Math.floor(xb - 0.5)); px++) fn(px, r);
  }
}

// The toppling tower: a box hinged on its inner base edge, rotating about the track direction.
// Faces are filled far to near; the front face carries the windows, found by undoing the rotation.
function drawFallingTower(R, P, V, tw, zn, zf, xn, xf, hy, fogAt, roadY) {
  const base = roadY - 2, c = Math.cos(tw.th), sn = Math.sin(tw.th), F = V.F, oy = V.oy, h = V.h;
  drawTower(R, P, V, { id: 900 + tw.seg, side: tw.side, x0: tw.x0, w: tw.w, top: base, warm: true, sign: false }, zn, zf, xn, xf, hy, fogAt, roadY);
  const pt = (u, v, far) => {
    const uu = u * c - v * sn, vv = u * sn + v * c, z = far ? zf : zn, k = F / z;
    const X = (far ? xf : xn) + tw.side * (tw.x0 + uu), Y = base + vv - tw.drop;
    return [W / 2 + (X - V.camX) * k, hy - (Y - V.camY) * k, z, X, Y];
  };
  const q = [[0, 0], [tw.w, 0], [tw.w, tw.hgt], [0, tw.hgt]];
  const nr = q.map(([u, v]) => pt(u, v, false)), fr = q.map(([u, v]) => pt(u, v, true));
  const faces = [
    { p: [nr[0], nr[3], fr[3], fr[0]], up: -sn },          // inner face
    { p: [nr[1], nr[2], fr[2], fr[1]], up: sn },           // outer face
    { p: [nr[3], nr[2], fr[2], fr[3]], up: c },            // roof
    { p: [nr[0], nr[1], fr[1], fr[0]], up: -c },           // underside
    { p: nr, up: 0.3, front: true }];
  for (const f of faces) f.dist = f.p.reduce((a, q2) => a + q2[2] * q2[2] + (q2[3] - V.camX) ** 2 + (q2[4] - V.camY) ** 2, 0);
  faces.sort((a, b) => b.dist - a.dist);
  const fog = fogAt(zn), k1 = F / zn;
  for (const f of faces) {
    const sh = 0.4 + 0.75 * clamp(f.up * 0.8 + 0.25, 0, 1);
    let r = 84 * sh, g = 78 * sh, b = 104 * sh;
    if (LIT) { r *= (AMB[0] + KEY[0] * 0.5) * 1.7; g *= (AMB[1] + KEY[1] * 0.5) * 1.7; b *= (AMB[2] + KEY[2] * 0.5) * 1.7; }
    fillPoly(f.p.map(q2 => [q2[0], q2[1]]), h, (px, row) => {
      T3[0] = r; T3[1] = g; T3[2] = b;
      if (f.front) {
        const X = V.camX + (px + 0.5 - W / 2) / k1 - xn, Y = V.camY + (hy - row - 0.5) / k1;
        const uu = tw.side * X - tw.x0, vv = Y - base + tw.drop;
        const u = uu * c + vv * sn, v = -uu * sn + vv * c;
        const cx = Math.floor(u / 1.8), cy = Math.floor(v / 2.4), fx = u / 1.8 - cx, fy = v / 2.4 - cy;
        const em = LIT ? 1.2 : 1;
        if (k1 <= 1.3) { const a = 0.22 + 0.12 * hash(tw.seg + cy); T3[0] = lerp(r, 255 * em, a); T3[1] = lerp(g, 185 * em, a); T3[2] = lerp(b, 110 * em, a); }
        else if (fx > 0.25 && fx < 0.8 && fy > 0.2 && fy < 0.75 && hash(tw.seg * 7.7 + cx * 7.3 + cy * 13.1) > 0.5) { T3[0] = 255 * em * 0.85; T3[1] = 185 * em * 0.85; T3[2] = 110 * em * 0.85; }
        if (v > tw.hgt - 1.2) { T3[0] *= 1.4; T3[1] *= 1.4; T3[2] *= 1.4; }
      }
      put(P, px, row + oy, T3, 1, fog);
    });
  }
  const top = pt(tw.w / 2, tw.hgt + 0.8, false);
  if ((R.frame >> 3) & 1 && top[1] >= 0 && top[1] < h) put(P, Math.round(top[0]), Math.round(top[1]) + oy, LIT ? [900, 70, 70] : [255, 40, 40]);
}

// A tower beside the deck: its face towards the road, then its front face, windows lit at random.
function drawTower(R, P, V, b, zn, zf, xn, xf, hy, fogAt, roadY) {
  const F = V.F, oy = V.oy, h = V.h, sg = b.side;
  const inner = sg * b.x0, outer = sg * (b.x0 + b.w);
  const k1 = F / zn, k2 = F / zf;
  const winC = b.warm ? [255, 185, 110] : [120, 205, 255];
  const em = LIT ? 1.25 : 1;
  const shade = (wy, lx, side, z, px, row, fog) => {
    // lx: metres along the face; wy: world height
    const below = clamp((roadY - wy) / 45, 0, 1);
    let r = 38, g = 34, bl = 56;
    if (LIT) { const f = side ? 0.55 : 0.95; r *= (AMB[0] + KEY[0] * 0.5) * f * 1.6; g *= (AMB[1] + KEY[1] * 0.5) * f * 1.6; bl *= (AMB[2] + KEY[2] * 0.5) * f * 1.6; }
    else if (side) { r *= 0.7; g *= 0.7; bl *= 0.7; }
    const cell = F / z;
    const cx = Math.floor(lx / 1.8), cy = Math.floor((b.top - wy) / 2.4);
    const on = hash(b.id * 31.7 + cx * 7.3 + cy * 13.1) > 0.58;
    if (cell < 1.3) {
      const a = 0.16 * (hash(b.id * 3.1 + cy) * 0.6 + 0.4);
      r = lerp(r, winC[0] * em, a); g = lerp(g, winC[1] * em, a); bl = lerp(bl, winC[2] * em, a);
    } else {
      const fx = lx / 1.8 - cx, fy = (b.top - wy) / 2.4 - cy;
      if (on && fx > 0.25 && fx < 0.8 && fy > 0.3 && fy < 0.85) { r = winC[0] * em * 0.85; g = winC[1] * em * 0.85; bl = winC[2] * em * 0.85; }
    }
    if (b.sign && !side && lx > 0.4 && lx < 1.3 && wy < b.top - 2 && wy > b.top - 14) { r = LIT ? 520 : 255; g = 60; bl = LIT ? 300 : 170; }
    if (wy > b.top - 0.6) { r *= 1.35; g *= 1.35; bl *= 1.35; }
    const d = below * 0.85;
    T3[0] = lerp(r, ABYSS1[0], d); T3[1] = lerp(g, ABYSS1[1], d); T3[2] = lerp(bl, ABYSS1[2], d);
    put(P, px, row + oy, T3, 1, fog);
  };
  // side face: columns between the near and far inner edges
  const sxN = W / 2 + (xn + inner - V.camX) * k1, sxF = W / 2 + (xf + inner - V.camX) * k2;
  if (Math.abs(sxN - sxF) >= 0.5) {
    const a = Math.min(sxN, sxF), c2 = Math.max(sxN, sxF);
    for (let px = Math.max(0, Math.ceil(a - 0.5)); px <= Math.min(W - 1, Math.floor(c2 - 0.5)); px++) {
      const t = clamp((px + 0.5 - sxN) / (sxF - sxN), 0, 1), z = 1 / lerp(1 / zn, 1 / zf, t), k = F / z, fog = fogAt(z);
      const top = Math.max(0, Math.ceil(hy - (b.top - V.camY) * k));
      for (let row = top; row < h; row++) shade(V.camY + (hy - row - 0.5) / k, z - zn, true, z, px, row, fog);
    }
  }
  // front face
  const fa = W / 2 + (xn + Math.min(inner, outer) - V.camX) * k1, fb = W / 2 + (xn + Math.max(inner, outer) - V.camX) * k1;
  const top = Math.max(0, Math.ceil(hy - (b.top - V.camY) * k1)), fog = fogAt(zn);
  for (let px = Math.max(0, Math.ceil(fa - 0.5)); px <= Math.min(W - 1, Math.floor(fb - 0.5)); px++) {
    const wx = V.camX + (px + 0.5 - W / 2) / k1 - xn, lx = sg * wx - b.x0;
    for (let row = top; row < h; row++) shade(V.camY + (hy - row - 0.5) / k1, lx, false, zn, px, row, fog);
  }
  // rooftop beacon
  if ((R.frame >> 5) & 1) {
    const bx = Math.round((fa + fb) / 2), by = Math.round(hy - (b.top + 0.6 - V.camY) * k1);
    if (by >= 0 && by < h) put(P, bx, by + oy, LIT ? [800, 60, 60] : [255, 40, 40], 1, fog * 0.6);
  }
}

// ---------------------------------------------------------------- sky traffic
// Neon Strait: a blimp with a scrolling LED sign. Stormline: a helicopter that keeps a searchlight on the leading player.
function updateSky(R) {
  const T = R.T;
  if (!R.skyObjs) R.skyObjs = T.sky.map(o => ({ kind: o.kind, d: o.kind === 'blimp' ? o.seg * SEG : 80, x: o.x || 0, y: o.y || 14, base: (o.seg || 0) * SEG, bx: o.x || 0, msg: '' }));
  let lead = R.cars[0];
  for (const c of R.cars) if (c.player >= 0 && c.d > lead.d) lead = c;
  for (const o of R.skyObjs) {
    if (o.kind === 'blimp') {
      const lap = Math.max(0, Math.floor((lead.d - o.base + T.len / 2) / T.len));
      o.d = o.base + lap * T.len; o.x = o.bx + Math.sin(R.t * 0.1) * 4; o.y = 24 + Math.sin(R.t * 0.3);
      let leader = R.cars[0];
      for (const c of R.cars) if ((c.place || 9) < (leader.place || 9)) leader = c;
      o.msg = '   BREAKAWAY   ' + (leader.player >= 0 ? leader.name + ' LEADS' : 'LAP ' + Math.min(LAPS, Math.floor(Math.max(0, lead.d) / T.len) + 1) + ' OF ' + LAPS) + '   ';
    } else {
      const td = lead.d + 38 + Math.sin(R.t * 0.4) * 8;
      o.d += (td - o.d) * Math.min(1, DT * 1.5);
      o.x = Math.sin(R.t * 0.27) * 6; o.y = baseY(T, o.d) + 12 + Math.sin(R.t * 0.9) * 0.6;
      o.spot = lead;
      if (R.phase !== 'pick' && !lead.falling) R.lights.push({ d: lead.d + 2, x: cX(lead), y: lead.y + 0.6, p: 0.9, r: 3, life: DT * 1.5, max: DT * 1.5, c: [0.85, 0.9, 1] });
    }
  }
}
function drawSkyObj(R, P, V, it, hy, fogAt) {
  const o = it.o, X = lerp(V.X[it.n], V.X[it.n + 1], it.vz), k = V.F / it.z, fog = fogAt(it.z) * 0.8, oy = V.oy, h = V.h;
  const sx = W / 2 + (X + o.x - V.camX) * k, sy = hy - (o.y - V.camY) * k;
  if (o.kind === 'blimp') {
    const rx = 13 * k, ry = 4.2 * k;
    for (let r = Math.max(0, Math.floor(sy - ry * 1.3)); r <= Math.min(h - 1, Math.ceil(sy + ry * 1.3)); r++) {
      for (let x = Math.max(0, Math.floor(sx - rx)); x <= Math.min(W - 1, Math.ceil(sx + rx * 1.1)); x++) {
        const nx = (x + 0.5 - sx) / rx, ny = (r + 0.5 - sy) / ry, q = nx * nx + ny * ny;
        const fin = nx > 0.75 && nx < 1.1 && Math.abs(ny) < 1.3 && Math.abs(ny) > 0.5;
        if (q > 1 && !fin) continue;
        // LED sign along the flank, text scrolling from the right
        const wx = (x + 0.5 - sx) / k, wy = (sy - r - 0.5) / k;
        if (Math.abs(wx) < 9 && wy < 1.6 && wy > -2.3) {
          const gc = Math.floor((wx + 9 + R.t * 4) / 0.8), ch = o.msg[Math.floor(gc / 4) % o.msg.length], col = gc % 4, row = Math.floor((1.6 - wy) / 0.78);
          const g = FONT[ch] || FONT[' '], on = col < 3 && row >= 0 && row < 5 && g[row * 3 + col] === '1';
          put(P, x, r + oy, on ? (LIT ? [700, 420, 120] : [255, 180, 60]) : [24, 16, 30], 1, fog * 0.5);
          continue;
        }
        const lt = 0.45 + 0.6 * clamp(-ny * 0.7 + 0.3, 0, 1);
        put(P, x, r + oy, [150, 140, 175], lt * (LIT ? 0.8 : 0.9), fog);
      }
    }
    if ((R.frame >> 4) & 1) { const y = Math.round(sy + ry); if (y >= 0 && y < h) put(P, Math.round(sx), y + oy, LIT ? [900, 80, 80] : [255, 40, 40], 1, fog * 0.4); }
    return;
  }
  // helicopter: body, tail, rotor blur, blinking light; the beam is drawn after the road
  const bw = Math.max(2, 2.2 * k), bh = Math.max(1, 1.3 * k);
  for (let r = Math.max(0, Math.floor(sy - bh / 2)); r <= Math.min(h - 1, Math.ceil(sy + bh / 2)); r++)
    for (let x = Math.max(0, Math.floor(sx - bw / 2)); x <= Math.min(W - 1, Math.ceil(sx + bw / 2)); x++) put(P, x, r + oy, r < sy ? [60, 56, 74] : [34, 30, 44], 1, fog);
  const ry = Math.round(sy - bh / 2 - Math.max(1, 0.4 * k)), rw = Math.max(1, 4.5 * k * Math.abs(Math.cos(R.frame * 0.9)));
  if (ry >= 0 && ry < h) for (let x = Math.round(sx - rw); x <= Math.round(sx + rw); x++) put(P, x, ry + oy, [140, 140, 160], 0.7, fog);
  for (let q = 1; q < 2.4 * k; q++) { const y = Math.round(sy - q * 0.15); if (y >= 0 && y < h) put(P, Math.round(sx + bw / 2 + q * 0.6), y + oy, [50, 46, 62], 1, fog); }
  if ((R.frame >> 3) & 1) { const y = Math.round(sy + bh / 2); if (y >= 0 && y < h) put(P, Math.round(sx), y + oy, LIT ? [900, 80, 80] : [255, 40, 40], 1, fog * 0.4); }
  if (o.spot) {
    const t = o.spot, zr = t.d + 2 - V.camD;
    if (zr > 1) {
      const n = clamp(Math.floor(zr / SEG), 0, DRAW - 1), Xt = V.X[n];
      V.beam = { x0: sx, y0: sy + bh / 2, x1: W / 2 + (Xt + cX(t) - V.camX) * V.F / zr, y1: hy - (t.y - V.camY) * V.F / zr, w0: 0.6, w1: 2.4 * V.F / zr };
    }
  }
}
function drawBeam(P, V) {
  const b = V.beam, n = Math.ceil(Math.hypot(b.x1 - b.x0, b.y1 - b.y0));
  for (let i = 0; i <= n; i++) {
    const t = i / Math.max(1, n), x = lerp(b.x0, b.x1, t), y = Math.round(lerp(b.y0, b.y1, t)), w = lerp(b.w0, b.w1, t);
    if (y < 0 || y >= V.h) continue;
    for (let q = Math.round(x - w); q <= Math.round(x + w); q++) add(P, q, y + V.oy, [200, 215, 255], 0.05 * (1 - Math.abs(q - x) / (w + 1)));
  }
}
// The tower between the fork's branches: its two inner faces, one slice at a time, and its nose at the first slice.
const GAP_T = 6.0;
function drawForkTower(R, P, V, s, zn, zf, xn, xf, yn, yf, hy, fogAt) {
  const oy = V.oy, h = V.h, fog = fogAt(zn), gi = GAP_T;
  for (const sd of [-1, 1]) {
    if ((V.camX - (xn + sd * gi)) * sd > 0) continue;   // only faces turned toward the camera
    const a = proj(V, hy, zn, xn + sd * gi, yn - 18), b = proj(V, hy, zn, xn + sd * gi, yn + 30), c = proj(V, hy, zf, xf + sd * gi, yf + 30), d = proj(V, hy, zf, xf + sd * gi, yf - 18);
    fillPoly([a, b, c, d], h, (x, r) => {
      const wy = (hy - r - 0.5) * zn / V.F + V.camY - yn, fy = ((wy % 3) + 3) % 3;
      const win = fy > 1 && fy < 2.2 && hash(s.i * 3.1 + Math.floor(wy / 3) * 7.7 + sd) > 0.45;
      if (win) put(P, x, r + oy, hash(s.i + Math.floor(wy / 3)) > 0.5 ? [255, 190, 110] : [120, 200, 255], LIT ? 1.1 : 0.75, fog);
      else put(P, x, r + oy, [70, 64, 88], (sd < 0 ? 0.95 : 0.75) * (LIT ? 0.8 : 1), fog);
    });
  }
  if (!s.tw || zn < 1.5) return;
  const a = proj(V, hy, zn, xn - gi, yn - 18), b = proj(V, hy, zn, xn + gi, yn + 30);
  for (let r = Math.max(0, Math.floor(b[1])); r < Math.min(h, Math.ceil(a[1])); r++) for (let x = Math.max(0, Math.floor(a[0])); x <= Math.min(W - 1, Math.ceil(b[0])); x++) {
    const wy = (hy - r - 0.5) * zn / V.F + V.camY - yn, chev = Math.abs(wy) < 1.6 && ((Math.floor((x - a[0]) / 2) + (wy > 0 ? 0 : 1)) & 1);
    put(P, x, r + oy, chev ? [255, 200, 40] : [84, 78, 104], LIT ? (chev ? 1.4 : 0.85) : 1, fog);
  }
}

// ---------------------------------------------------------------- set pieces
const proj = (V, hy, z, x, y) => [W / 2 + (x - V.camX) * V.F / z, hy - (y - V.camY) * V.F / z];
// Tunnel: walls and ceiling for one slice; the first slice adds the tower's face around the portal.
const TUN_W = ROADW + 0.5, TUN_H = 4.8;
function drawTunnel(R, P, V, s, zn, zf, xn, xf, yn, yf, hy, fogAt) {
  const oy = V.oy, h = V.h, fog = fogAt(zn), lit = (s.i & 1) === 0;
  const nL = proj(V, hy, zn, xn - TUN_W, yn), nLt = proj(V, hy, zn, xn - TUN_W, yn + TUN_H), fL = proj(V, hy, zf, xf - TUN_W, yf), fLt = proj(V, hy, zf, xf - TUN_W, yf + TUN_H);
  const nR = proj(V, hy, zn, xn + TUN_W, yn), nRt = proj(V, hy, zn, xn + TUN_W, yn + TUN_H), fR = proj(V, hy, zf, xf + TUN_W, yf), fRt = proj(V, hy, zf, xf + TUN_W, yf + TUN_H);
  const wall = [62, 58, 74], ceil = [44, 40, 56];
  const wf = LIT ? 0.7 : 1;
  const paint = (pts, col, f, band) => fillPoly(pts, h, (x, r) => {
    let m = f;
    if (band) { const t = (r - pts[1][1]) / Math.max(1, pts[0][1] - pts[1][1]); if (t > 0.38 && t < 0.5) { T3[0] = 255 * (LIT ? 1.6 : 0.8); T3[1] = 150 * (LIT ? 1.6 : 0.8); T3[2] = 50 * (LIT ? 1.6 : 0.8); put(P, x, r + oy, T3, 1, fog); return; } }
    put(P, x, r + oy, col, m, fog);
  });
  paint([nL, nLt, fLt, fL], wall, wf * (lit ? 1.1 : 0.85), true);
  paint([nR, nRt, fRt, fR], wall, wf * (lit ? 1 : 0.78), true);
  fillPoly([nLt, nRt, fRt, fLt], h, (x, r) => {
    const u = (x + 0.5 - (nLt[0] + nRt[0]) / 2) / Math.max(1, (nRt[0] - nLt[0]) / 2);
    if (lit && Math.abs(u) < 0.12) { T3[0] = 255 * (LIT ? 2.2 : 1); T3[1] = 225 * (LIT ? 2.2 : 1); T3[2] = 170 * (LIT ? 2.2 : 1); put(P, x, r + oy, T3, 1, fog * 0.5); }
    else put(P, x, r + oy, ceil, wf, fog);
  });
  if (s.tun !== 2 || zn < 2) return;
  // the tower around the portal: a wide lit face from the abyss up past the top of the view
  const k = V.F / zn, cx = W / 2 + (xn - V.camX) * k;
  const yTop = hy - (yn + 46 - V.camY) * k, yBot = hy - (yn - 16 - V.camY) * k;
  const hx0 = cx - TUN_W * k, hx1 = cx + TUN_W * k, hTop = hy - (yn + TUN_H - V.camY) * k, hBot = hy - (yn - THICK - V.camY) * k;
  for (let r = Math.max(0, Math.floor(yTop)); r < Math.min(h, Math.ceil(yBot)); r++) {
    for (let x = Math.max(0, Math.floor(cx - 26 * k)); x <= Math.min(W - 1, Math.ceil(cx + 26 * k)); x++) {
      if (x + 0.5 > hx0 && x + 0.5 < hx1 && r + 0.5 > hTop && r + 0.5 < hBot) continue;
      const wx = (x + 0.5 - cx) / k, wy = (hy - r - 0.5) / k + V.camY - yn;
      const fy = ((wy % 3.2) + 3.2) % 3.2, fx = ((wx % 2.6) + 2.6) % 2.6;
      const arch = Math.abs(wx) < TUN_W + 0.9 && wy < TUN_H + 0.9 && wy > -THICK;
      let c = [70, 64, 88], m = LIT ? 0.8 : 1;
      if (arch) { c = EDGE_A; m = LIT ? 1.6 : 1; }
      else if (fy > 1.0 && fy < 2.4 && fx > 0.7 && fx < 2.0 && hash(Math.floor(wx / 2.6) * 7.1 + Math.floor(wy / 3.2) * 3.3) > 0.4) {
        c = hash(Math.floor(wx / 2.6) * 1.3 + Math.floor(wy / 3.2) * 9.1) > 0.5 ? [255, 190, 110] : [120, 200, 255]; m = LIT ? 1.1 : 0.7;
      }
      put(P, x, r + oy, c, m, fog);
    }
  }
}
// Neon hoops around the corkscrew, one every few slices.
function drawRing(R, P, V, s, zn, xn, yn, hy, fogAt) {
  const k = V.F / zn, fog = fogAt(zn), rad = ROADW + 1.3, cy = yn + 2.2, col = (s.i >> 1) & 1 ? EDGE_A : EDGE_B;
  const n = Math.max(24, Math.round(rad * k * 7)), th = Math.max(1, Math.round(0.25 * k));
  T3[0] = col[0] * (LIT ? 1.8 : 1); T3[1] = col[1] * (LIT ? 1.8 : 1); T3[2] = col[2] * (LIT ? 1.8 : 1);
  for (let i = 0; i < n; i++) {
    const a = i / n * Math.PI * 2, sn = Math.sin(a);
    if (sn < -0.32) continue;
    const x = Math.round(W / 2 + (xn + Math.cos(a) * rad - V.camX) * k), y = Math.round(hy - (cy + sn * rad - V.camY) * k);
    for (let q = 0; q < th; q++) for (let w = 0; w < th; w++) if (y + q >= 0 && y + q < V.h) put(P, x + w, y + q + V.oy, T3, 1, fog * 0.6);
  }
}
// Crane: a mast beside the road, an arm over it, a cable and a swinging girder in hazard stripes.
function drawCrane(R, P, V, cr, zn, xn, yn, hy, fogAt) {
  const oy = V.oy, h = V.h, k = V.F / zn, fog = fogAt(zn), gx = craneX(R, cr);
  const mast = W / 2 + (xn + ROADW + 3.5 - V.camX) * k, top = hy - (yn + 14 - V.camY) * k, bot = hy - (yn - 20 - V.camY) * k;
  const steel = LIT ? [70, 62, 90] : [90, 80, 110], mw = Math.max(1, Math.round(0.8 * k));
  for (let r = Math.max(0, Math.round(top)); r < Math.min(h, Math.round(bot)); r++) for (let q = 0; q < mw; q++) put(P, Math.round(mast) - q, r + oy, ((r + q) & 3) ? steel : [255, 190, 40], (r + q) & 3 ? 1 : 0.5, fog);
  const armL = W / 2 + (xn - ROADW - 2 - V.camX) * k, ar = Math.round(top);
  if (ar >= 0 && ar < h) for (let x = Math.max(0, Math.round(armL)); x <= Math.min(W - 1, Math.round(mast)); x++) { put(P, x, ar + oy, steel, 1, fog); if (k > 3 && ar + 1 < h) put(P, x, ar + 1 + oy, steel, 0.6, fog); }
  const cx = W / 2 + (xn + gx - V.camX) * k, gt = hy - (yn + CR_Y1 - V.camY) * k, gb = hy - (yn + CR_Y0 - V.camY) * k;
  for (let r = Math.max(0, ar); r < Math.min(h, Math.round(gt)); r++) put(P, Math.round(cx), r + oy, [40, 36, 50], 1, fog);
  const x0 = cx - CR_HALF * k, x1 = cx + CR_HALF * k;
  for (let r = Math.max(0, Math.floor(gt)); r < Math.min(h, Math.ceil(gb)); r++) for (let x = Math.max(0, Math.floor(x0)); x <= Math.min(W - 1, Math.ceil(x1)); x++) {
    const st = Math.floor((x - x0 + r) / Math.max(1, 0.5 * k)) & 1;
    const c = r === Math.floor(gt) ? [255, 220, 120] : st ? [255, 170, 30] : [30, 26, 34];
    put(P, x, r + oy, c, LIT ? (st ? 1.3 : 1) : 1, fog);
  }
  if ((R.frame >> 3) & 1) {
    const lx = Math.round(cx), ly = Math.round(gt) - 1;
    if (ly >= 0 && ly < h) put(P, lx, ly + oy, LIT ? [900, 300, 60] : [255, 120, 40], 1, fog * 0.5);
  }
}
// Maglev: a rail beam across the highway and a train that streaks along it.
function drawMaglev(R, P, V, m, zn, xn, yn, hy, fogAt) {
  const oy = V.oy, h = V.h, k = V.F / zn, fog = fogAt(zn);
  const by0 = hy - (yn + 7.8 - V.camY) * k, by1 = hy - (yn + 7 - V.camY) * k;
  const beam = LIT ? [64, 56, 84] : [86, 76, 108];
  for (let r = Math.max(0, Math.floor(by0)); r < Math.min(h, Math.ceil(by1)); r++) for (let x = 0; x < W; x++) put(P, x, r + oy, beam, r === Math.floor(by0) ? 1.3 : 1, fog);
  for (const side of [-1, 1]) {
    const px = Math.round(W / 2 + (xn + side * (ROADW + 6) - V.camX) * k), pw = Math.max(1, Math.round(0.9 * k));
    for (let r = Math.max(0, Math.ceil(by1)); r < h; r++) for (let q = 0; q < pw; q++) put(P, px + q, r + oy, beam, 0.8, fog);
  }
  if (m.x > 180) return;
  const t0 = hy - (yn + 10.6 - V.camY) * k;
  const xa = W / 2 + (xn + m.x - 46 - V.camX) * k, xb = W / 2 + (xn + m.x - V.camX) * k;
  for (let r = Math.max(0, Math.floor(t0)); r < Math.min(h, Math.ceil(by0)); r++) {
    const v = (r - t0) / Math.max(1, by0 - t0);
    for (let x = Math.max(0, Math.floor(xa)); x <= Math.min(W - 1, Math.ceil(xb)); x++) {
      const nose = (xb - x) / k;
      if (nose < 2.4 && v < 1 - nose / 2.4) continue;
      let c = [200, 205, 225], mm = LIT ? 0.9 : 0.85;
      if (v > 0.3 && v < 0.55) { c = (Math.floor((x - xa) / Math.max(1, k * 0.9)) & 1) ? [120, 230, 255] : [40, 60, 90]; mm = LIT ? 1.8 : 1; }
      else if (v > 0.85) c = [255, 60, 140];
      put(P, x, r + oy, c, mm, fog * 0.8);
    }
  }
}

// The camera rolls with the banked road: turn the view about a point between horizon and car.
const ROLLP = new Float32Array(W * H * 3);
function rollView(P, V) {
  const a = V.roll || 0;
  if (Math.abs(a) < 0.004) return;
  const cw = V.cw || 0, ca = Math.cos(a), sa = Math.sin(a);
  const px = lerp(W / 2, V.ownX, cw), py = lerp(V.oy + V.hy + (V.h - V.hy) * 0.45, V.oy + V.ownY - V.ownW * 0.2, cw), y0 = V.oy, y1 = V.oy + V.h - 1;
  if (LIT) {
    ROLLP.set(FB.subarray(y0 * W * 3, (y1 + 1) * W * 3), y0 * W * 3);
    for (let y = y0; y <= y1; y++) for (let x = 0; x < W; x++) {
      const dx = x + 0.5 - px, dy = y + 0.5 - py;
      const rx = px + dx * ca - dy * sa - 0.5, ry = py + dx * sa + dy * ca - 0.5;
      if (cw > 0.05 && (rx < -1.5 || rx > W + 0.5 || ry < y0 - 1.5 || ry > y1 + 1.5)) {
        const o = (y * W + x) * 3; FB[o] = FOG[0] / 600; FB[o + 1] = FOG[1] / 600; FB[o + 2] = FOG[2] / 600; continue;
      }
      const sx = clamp(rx, 0, W - 1.001), sy = clamp(ry, y0, y1 - 0.001);
      const ix = Math.floor(sx), iy = Math.floor(sy), fx = sx - ix, fy = sy - iy, ix1 = Math.min(W - 1, ix + 1), iy1 = Math.min(y1, iy + 1);
      const o = (y * W + x) * 3;
      for (let ch = 0; ch < 3; ch++) {
        const a00 = ROLLP[(iy * W + ix) * 3 + ch], a10 = ROLLP[(iy * W + ix1) * 3 + ch], a01 = ROLLP[(iy1 * W + ix) * 3 + ch], a11 = ROLLP[(iy1 * W + ix1) * 3 + ch];
        FB[o + ch] = lerp(lerp(a00, a10, fx), lerp(a01, a11, fx), fy);
      }
    }
  } else {
    const src = P.slice(y0 * W * 4, (y1 + 1) * W * 4);
    for (let y = y0; y <= y1; y++) for (let x = 0; x < W; x++) {
      const dx = x + 0.5 - px, dy = y + 0.5 - py;
      const rx = px + dx * ca - dy * sa - 0.5, ry = py + dx * sa + dy * ca - 0.5, o = (y * W + x) * 4;
      if (cw > 0.05 && (rx < -1.5 || rx > W + 0.5 || ry < y0 - 1.5 || ry > y1 + 1.5)) { P[o] = FOG[0] * 0.4; P[o + 1] = FOG[1] * 0.4; P[o + 2] = FOG[2] * 0.4; P[o + 3] = 255; continue; }
      const sx = Math.round(clamp(rx, 0, W - 1)), sy = Math.round(clamp(ry, y0, y1));
      const s4 = ((sy - y0) * W + sx) * 4;
      P[o] = src[s4]; P[o + 1] = src[s4 + 1]; P[o + 2] = src[s4 + 2]; P[o + 3] = 255;
    }
  }
}

// The pick screen: the race scene dimmed behind a car on a lit turntable, or the power-up's icon.
function drawIcon(P, icon, col, x, y, sc, oy, h, em) {
  for (let r = 0; r < 9; r++) for (let q = 0; q < 9; q++) {
    const ch = icon[r][q];
    if (ch === '.') continue;
    const c = ch === 'c' ? col : ch === 'w' ? [235, 235, 245] : ch === 'r' ? [230, 40, 50] : [255, 150, 40];
    T3[0] = c[0] * em; T3[1] = c[1] * em; T3[2] = c[2] * em;
    for (let a = 0; a < sc; a++) for (let b = 0; b < sc; b++) { const yy = y + r * sc + b; if (yy >= 0 && yy < h) put(P, x + q * sc + a, yy + oy, T3); }
  }
}
function pickScene(R, P, V, c, pk) {
  const { oy, h } = V;
  for (let y = oy; y < oy + h; y++) for (let x = 0; x < W; x++) {
    if (LIT) { const j = (y * W + x) * 3; FB[j] *= 0.3; FB[j + 1] *= 0.3; FB[j + 2] *= 0.3; }
    else { const i = (y * W + x) * 4; P[i] *= 0.3; P[i + 1] *= 0.3; P[i + 2] *= 0.3; }
  }
  const big = h > 40, cy = big ? 40 : 21;
  if (pk.stage === 0) {
    const pw = big ? 40 : 24;
    for (let x = -pw * 0.7; x <= pw * 0.7; x++) for (let q = 0; q < 2; q++) {
      const a = 1 - Math.abs(x) / (pw * 0.7);
      add(P, Math.round(W / 2 + x), cy + q + oy, [255, 120, 200], (LIT ? 0.9 : 0.4) * a * (q ? 0.4 : 1));
    }
    const fake = { d: c.d, x: 0, color: c.color, brake: false, lean: Math.sin(R.frame * 0.05) * 0.7, boostT: 0, spr: c.spr, pa: 0, pw: c.pw };
    const em = V.em; V.em = null;
    litCar(R, P, V, fake, W / 2, cy, pw, 0);
    V.em = em;
  } else if (pk.stage === 1) {
    const sc = big ? 3 : 2, sz = 9 * sc;
    drawIcon(P, c.pw.icon, c.pw.col, Math.round(W / 2 - sz / 2), cy - sz + (big ? 4 : 2), sc, oy, h, LIT ? 1.6 : 1);
  }
}

function render(R, P) {
  LF = 0;
  if (R.bolt) { const t = R.bolt.t; LF = t > 0.22 ? 1 : t > 0.16 ? 0.25 : t > 0.1 ? 0.8 : t > 0.04 ? 0.15 : 0; }
  for (let i = 0; i < 3; i++) AMB[i] = AMB0[i] + LF * [1.3, 1.4, 1.8][i];
  P.fill(0);
  if (LIT) FB.fill(0);
  TO_FB = LIT;
  R.views.forEach((V, i) => {
    renderView(R, P, V, R.cars[i]); rollView(P, V);
    const pk = R.phase === 'pick' && R.pick[i];
    if (pk) pickScene(R, P, V, R.cars[i], pk);
  });
  if (!LIT && LF > 0) for (let i = 0; i < W * H * 4; i += 4) { P[i] += 70 * LF; P[i + 1] += 75 * LF; P[i + 2] += 95 * LF; }
  if (LIT) post(P);
  TO_FB = false;
  R.views.forEach(V => {
    if (!(V.flash > 0)) return;
    const a = V.flash / 0.22;
    for (let y = V.oy; y < V.oy + V.h; y++) for (let x = 0; x < W; x++) {
      const i = (y * W + x) * 4, edge = Math.max(Math.abs(x - 31.5) / 32, Math.abs(y - V.oy - V.h / 2) / (V.h / 2));
      P[i] += 255 * a * 0.55 + 120 * a * edge; P[i + 1] += 230 * a * 0.55; P[i + 2] += 200 * a * 0.55;
    }
  });
  R.views.forEach((V, i) => drawHud(R, P, V, R.cars[i]));
  if (R.views.length === 2) drawStrip(R, P);
}

function drawStrip(R, P) {
  for (let y = 31; y < 33; y++) for (let x = 0; x < W; x++) put(P, x, y, [10, 6, 18]);
  const total = LAPS * R.T.len;
  for (const c of R.cars) {
    const x = Math.round(1 + clamp(c.d / total, 0, 1) * 61);
    if (c.player < 0) put(P, x, 32, [90, 80, 110]);
  }
  for (const c of R.cars) if (c.player >= 0) {
    const x = Math.round(1 + clamp(c.d / total, 0, 1) * 61);
    put(P, x, 31, c.color); put(P, x, 32, c.color);
  }
}

function renderView(R, P, V, car) {
  const T = R.T, N = T.N, segs = T.segs, oy = V.oy, h = V.h, F = V.F;
  const tc = R.tcam && V === R.views[0] ? R.tcam : null;
  if (tc) {
    const v = tc.v;
    V.camD = v.d - 5.5; V.camX = cX(v) + tc.side * 5.5;
    const ty = baseY(T, v.d) + 2.2;
    V.camY = V.camY === null ? ty : V.camY + (ty - V.camY) * 0.3;
    V.roll = (V.roll || 0) + (tc.side * 0.12 - (V.roll || 0)) * 0.2; V.cw = 0;
  } else if (!car.falling) {
    V.camD = car.d - V.back; V.camX = car.x * ROADW * 0.75 + (car.gx || 0);
    const ty = car.y + V.camH;
    if (V.camY === null) V.camY = ty;
    V.camY += (ty - V.camY) * (car.air ? 0.12 : 0.35);
    V.camY = clamp(V.camY, ty - 1.2, ty + 0.3);   // keep the car in its view through jumps and drops
    const cs = segAt(T, car.d + 2);
    const tb = cs.bank + car.lean * 0.02 + (cs.cork || 0);
    let r0 = V.roll || 0;
    while (tb - r0 > Math.PI) r0 += Math.PI * 2;
    while (tb - r0 < -Math.PI) r0 -= Math.PI * 2;
    V.roll = r0 + (tb - r0) * (cs.cork !== undefined ? 0.3 : 0.08);
    V.cw = (V.cw || 0) + ((cs.cork !== undefined ? 1 : 0) - (V.cw || 0)) * 0.1;
    V.inTun = !!segAt(T, car.d - V.back + 1).tun;
  }
  const sh = V.shake > 0 ? Math.round(Math.sin(R.frame * 1.9) * Math.min(2, V.shake * 8))
    : V.rumble > 0 ? ((R.frame >> 1) & 1) : 0;
  const hy = V.hy + sh;
  drawSky(R, P, V, hy);
  const camD = V.camD, camX = V.camX, camY = V.camY, len = T.len;
  const z0 = ((camD % len) + len) % len, bi = Math.floor(z0 / SEG) % N, frac = (z0 - bi * SEG) / SEG;
  const X = V.X;
  X[0] = 0; let dx = -segs[bi].curve * CURVE * frac;
  for (let n = 0; n <= DRAW; n++) { X[n + 1] = X[n] + dx; dx += segs[(bi + n) % N].curve * CURVE; }
  for (const b of V.bk) b.length = 0;
  const rel = d => { let r = (d - camD) % len; if (r < -len / 2) r += len; if (r > len / 2) r -= len; return r; };
  for (const c of R.cars) {
    const zr = rel(c.d);
    if (zr > V.back * 0.55 && zr < DRAW * SEG - SEG) V.bk[Math.floor((zr + frac * SEG) / SEG)].push({ c, z: zr });
  }
  for (const rk of R.rockets) {
    const zr = rel(rk.d);
    if (zr > 1 && zr < DRAW * SEG - SEG) V.bk[Math.floor((zr + frac * SEG) / SEG)].push({ b: { x: rk.x, y: rk.y, size: 1.1, c: [255, 235, 170], e: 2.6, life: 1, max: 1 }, z: zr });
  }
  for (const b of R.debris) {
    const zr = rel(b.d);
    if (zr > 1 && zr < DRAW * SEG - SEG) V.bk[Math.floor((zr + frac * SEG) / SEG)].push({ b, z: zr });
  }
  const fogAt = z => clamp((z - TH.fogNear) / (TH.fogFar - TH.fogNear), 0, 1) ** 1.2 * 0.85;
  V.em = [];
  const jet = R.jet;
  if (jet) {
    const zr = rel(jet.d);
    if (zr > 2.5 && zr < DRAW * SEG - SEG) V.bk[Math.floor((zr + frac * SEG) / SEG)].push({ j: jet, z: zr });
  }
  const lc = R.cars.filter(c => !c.falling);
  V.sky = V.sky || [];
  V.sky.length = 0;
  V.beam = null;
  for (const o of R.skyObjs || []) {
    const zr = rel(o.d);
    if (zr > 3 && zr < DRAW * SEG - SEG) { const n = Math.floor((zr + frac * SEG) / SEG); (V.sky[n] = V.sky[n] || []).push({ o, z: zr, n, vz: (zr + frac * SEG - n * SEG) / SEG }); }
  }

  for (let n = DRAW - 1; n >= 0; n--) {
    const s = segs[(bi + n) % N];
    let zn = n * SEG - frac * SEG; const zf = zn + SEG;
    if (zf <= 0.7) continue;
    let xn = X[n], yn = s.y0;
    const xf = X[n + 1], yf = s.y1;
    if (zn < 0.7) { const t = (0.7 - zn) / SEG; xn = lerp(xn, xf, t); yn = lerp(yn, yf, t); zn = 0.7; }
    const prev = n > 0 ? segs[(bi + n - 1) % N] : null;
    // pylons under the deck
    if (s.i % 8 === 4 && zn > 2 && !s.split) {
      const k = F / zn, top = Math.max(0, Math.round(hy - (s.y0 - THICK - camY) * k));
      const fog = fogAt(zn);
      for (const side of [-1, 1]) {
        if ((side < 0 ? s.fallL : s.fallR) > 0.5) continue;
        const cx = W / 2 + (xn + side * 0.55 * ROADW - camX) * k, hw = Math.max(0.5, 0.45 * k);
        for (let r = top; r < h; r++) for (let x = Math.ceil(cx - hw - 0.5); x <= Math.floor(cx + hw - 0.5); x++) {
          if (!LIT) { put(P, x, r + oy, PYLON, 1, fog); continue; }
          const t = clamp((x + 0.5 - cx) / hw, -1, 1), f = (0.35 + 1.1 * clamp(0.55 - t * 0.5, 0, 1)) * (1 - 0.8 * clamp((r - top) / (h - top + 1), 0, 1));
          T3[0] = 40 * f; T3[1] = 24 * f; T3[2] = 60 * f; put(P, x, r + oy, T3, 1, fog);
        }
      }
    }
    // towers that start at this slice
    const tw = T.blds[s.i];
    if (tw.length && n + 4 <= DRAW && zn > 1) for (const b of tw) {
      const n2 = Math.min(DRAW, n + b.n), zf2 = n2 * SEG - frac * SEG;
      drawTower(R, P, V, b, zn, zf2, xn, X[n2], hy, fogAt, s.y0);
    }
    const sl = (yf - yn) / SEG, ndl = clamp((0.8 + 0.5 * sl) / Math.sqrt(1 + sl * sl), 0, 1);
    const gN = s.split ? lerp(s.g0, s.g1, clamp((zn - (n * SEG - frac * SEG)) / SEG, 0, 1)) : 0, gF = s.split ? s.g1 : 0;
    const quad = (u0, u1, fall, side, shN, shF) => {
      shN = shN || 0; shF = shF || 0;
      if (fall > 80) return;
      const pf = !prev ? 0 : side === 'L' ? prev.fallL : side === 'R' ? prev.fallR : Math.max(prev.fallL, prev.fallR);
      const exposed = n > 0 && (pf > 1.2 || prev.y1 - pf < yn - fall - 0.3);
      const k1 = F / zn, k2 = F / zf;
      const sx1 = W / 2 + (xn + shN - camX) * k1, sy1 = hy - (yn - fall - camY) * k1, w1 = ROADW * k1;
      const sx2 = W / 2 + (xf + shF - camX) * k2, sy2 = hy - (yf - fall - camY) * k2, w2 = ROADW * k2;
      const fog1 = fogAt(zn);
      const bld = s.grp >= 0 && T.groups[s.grp].side === 'A' && fall > 0;
      const dark = bld ? 1 : fall > 0 ? clamp(1 - fall / 14, 0.25, 1) : 1;
      if (exposed) {
        const r0 = Math.max(0, Math.ceil(sy1)), r1 = Math.min(h - 1, Math.ceil(sy1 + THICK * k1) - 1);
        const xa = Math.max(0, Math.ceil(sx1 + u0 * w1 - 0.5)), xb = Math.min(W - 1, Math.floor(sx1 + u1 * w1 - 0.5));
        for (let r = r0; r <= r1; r++) for (let x = xa; x <= xb; x++) {
          if (!LIT) { put(P, x, r + oy, r === r0 ? SLAB_TOP : SLAB, dark, fog1); continue; }
          const f = r === r0 ? 1.5 : 1.15 - 0.6 * (r - r0) / Math.max(1, r1 - r0);
          T3[0] = SLAB[0] * f; T3[1] = SLAB[1] * f; T3[2] = SLAB[2] * f; put(P, x, r + oy, T3, dark, fog1);
        }
      }
      if (sy2 >= sy1) return;
      const r0 = Math.max(0, Math.ceil(sy2)), r1 = Math.min(h - 1, Math.ceil(sy1) - 1);
      if (r0 > r1) return;
      const g = s.grp >= 0 ? T.groups[s.grp] : null;
      const dL = g && (g.side === 'B' || g.side === 'L'), dR = g && (g.side === 'B' || g.side === 'R');
      const warn = g && (g.state === 'warn' || (g.state === 'fall' && fall === 0));
      const flash = warn && ((R.frame >> 2) & 1);
      const alt = (s.i >> 1) & 1;
      for (let r = r0; r <= r1; r++) {
        const t = clamp((r + 0.5 - sy1) / (sy2 - sy1), 0, 1);
        const z = 1 / lerp(1 / zn, 1 / zf, t), v = clamp((z - zn) / (zf - zn), 0, 1);
        const cx = lerp(sx1, sx2, t), hw = lerp(w1, w2, t);
        const xa = Math.max(0, Math.ceil(cx + u0 * hw - 0.5)), xb = Math.min(W - 1, Math.floor(cx + u1 * hw - 0.5));
        const fog = fogAt(z), pd = camD + z, wy = lerp(yn, yf, v) - fall;
        for (let px = xa; px <= xb; px++) {
          const u = (px + 0.5 - cx) / hw, au = Math.abs(u);
          let c, e = 0;
          if (au > 0.88) { c = s.noRailL && u < 0 ? (alt ? RED : [235, 235, 245]) : alt ? EDGE_A : EDGE_B; e = 1.3; }
          else if (s.split === 2 && au < 0.1) { c = alt ? EDGE_B : EDGE_A; e = 1.3; }
          else if (s.boostL && u < -0.2 && u > -0.8 && (((v * 2 + au * 1.6 - R.frame * 0.07) % 1) + 1) % 1 < 0.45) { c = BOOST; e = 1.4; }
          else if (s.ramp) c = v < 0.5 ? RAMP_A : RAMP_B;
          else if (s.edge) c = (s.i + (v < 0.5 ? 1 : 0)) & 1 ? WARN_A : ROAD_A;
          else if (s.boost && au < 0.6 && (((v * 2 + au * 1.6 - R.frame * 0.07) % 1) + 1) % 1 < 0.45) { c = BOOST; e = 1.4; }
          else if (au > 0.31 && au < 0.37 && !alt) c = DASH;
          else c = alt ? ROAD_A : ROAD_B;
          if (g && g.state === 'fall' && fall === 0 && side !== 'B' && au < 0.12) { c = CRACK; e = 1.6; }
          else if (bld) { c = [lerp(c[0], 120, 0.5), lerp(c[1], 220, 0.5), lerp(c[2], 255, 0.5)]; e = 1 + Math.min(1, fall / 20); }
          else if (fall > 0) c = [lerp(c[0], 255, 0.35), lerp(c[1], 90, 0.35), lerp(c[2], 30, 0.35)];
          else if (g && au <= 0.88 && (u < 0 ? dL : dR)) {
            if (flash) { c = RED; e = 1.7; }
            else if (hash(Math.floor(u * 9) * 3.7 + s.i * 13.1 + Math.floor(v * 3) * 7.3) > 0.8) { c = g.state === 'armed' ? CRACK_DIM : CRACK; e = 1.4; }
          }
          if (!LIT) { put(P, px, r + oy, c, dark, fog); continue; }
          if (e) { T3[0] = c[0] * e; T3[1] = c[1] * e; T3[2] = c[2] * e; put(P, px, r + oy, T3, dark, fog); continue; }
          // lit asphalt: sky + key light by slope, lamp pools, headlights, tail-light spill, soft shadows
          const wx = u * ROADW + lerp(shN, shF, v);
          const tx = z < 30 && !s.ramp ? lerp(0.86 + 0.24 * hash(Math.floor(u * 10) * 17.3 + Math.floor(pd * 1.3)), 1, z / 30) : 1;
          let lr = AMB[0] + KEY[0] * ndl, lg = AMB[1] + KEY[1] * ndl, lb = AMB[2] + KEY[2] * ndl;
          if (s.tun) {
            const q = ((pd % 8) + 8) % 8 - 4, pool = Math.exp(-q * q / 5) * (1 - wx * wx / 60) * 1.5;
            lr = AMB0[0] * 0.5 + pool; lg = AMB0[1] * 0.5 + pool * 0.85; lb = AMB0[2] * 0.5 + pool * 0.6;
          }
          const ll = lampAt(T, pd, wx);
          lr += ll * LAMP[0]; lg += ll * LAMP[1]; lb += ll * LAMP[2];
          let sh = 1;
          for (const o of lc) {
            const dd = pd - o.d;
            if (dd < -3 || dd > 22) continue;
            const adx = Math.abs(wx - cX(o));
            if (dd > 4) {
              const w = 0.9 + (dd - 4) * 0.2;
              if (adx < w && !o.air) { const a = (1 - adx / w) * (1 - (dd - 4) / 18) * 1.4; lr += a; lg += a * 0.95; lb += a * 0.8; }
            } else if (dd < 0.2 && adx < 1.3) { const a = (1 - adx / 1.3) * (1 + dd / 3) * (o.brake ? 1.6 : 0.6); lr += a; lg += a * 0.08; lb += a * 0.1; }
            const hg = Math.max(0, o.y - wy), sp = 1 + hg * 0.12, fd = 1 / (1 + hg * 0.3);
            if (adx < 1.25 * sp && dd > -0.4 * sp && dd < 4.3 * sp) {
              const ex = Math.min(1, (1.25 * sp - adx) * 1.5, (dd + 0.4 * sp) * 1.2, (4.3 * sp - dd) * 1.2);
              sh = Math.min(sh, 1 - 0.78 * fd * ex);
            }
          }
          for (const l of R.lights) {
            const dd = pd - l.d, dx = wx - l.x, dy = l.y - wy;
            const a = l.p * (l.life / l.max) / (1 + (dd * dd + dx * dx + dy * dy) / (l.r || 14));
            const lc2 = l.c || [1, 0.55, 0.2]; lr += a * lc2[0]; lg += a * lc2[1]; lb += a * lc2[2];
          }
          if (jet && jet.t < 5) {
            const jd = Math.abs(pd - jet.d - 2), jx = Math.abs(wx - jet.x);
            if (jd < 6 && jx < 8) sh *= 1 - 0.5 * (1 - jd / 6) * (1 - jx / 8);
          }
          const kk = tx * sh * dark / 255;
          let rr = c[0] * kk * lr, gg = c[1] * kk * lg, bb = c[2] * kk * lb;
          const st = s.tun ? 0 : Math.exp(-(((px - V.sunX) / 2.6) ** 2)) * clamp((z - 6) / 50, 0, 1) * 0.3 * sh;
          rr += st; gg += st * 0.42; bb += st * 0.38;
          if (au > 0.55) { const spl = ((au - 0.55) / 0.33) ** 2 * 0.24, ec = alt ? EDGE_A : EDGE_B; rr += ec[0] / 255 * spl; gg += ec[1] / 255 * spl; bb += ec[2] / 255 * spl; }
          if (TH.storm) { const fr = clamp(z / 60, 0.15, 1) * 0.35 * LF; rr += fr * 0.8; gg += fr * 0.85; bb += fr; }
          T3[0] = rr * 255; T3[1] = gg * 255; T3[2] = bb * 255;
          put(P, px, r + oy, T3, 1, fog);
          MASK[(r + oy) * W + px] = 1;
        }
      }
    };
    if (s.split) { quad(-1, 0, s.fallL, 'L', -gN, -gF); quad(0, 1, s.fallR, 'R', gN, gF); if (s.split === 2) drawForkTower(R, P, V, s, zn, zf, xn, xf, yn, yf, hy, fogAt); }
    else if (s.fallL === s.fallR) quad(-1, 1, s.fallL, 'B');
    else { quad(-1, 0, s.fallL, 'L'); quad(0, 1, s.fallR, 'R'); }
    if (V.sky[n]) for (const o of V.sky[n]) drawSkyObj(R, P, V, o, hy, fogAt);
    if (s.tun) drawTunnel(R, P, V, s, zn, zf, xn, xf, yn, yf, hy, fogAt);
    if (s.ring && zn > 1.2) drawRing(R, P, V, s, zn, xn, yn, hy, fogAt);
    if (s.mag && zn > 1.2) drawMaglev(R, P, V, s.mag, zn, xn, yn, hy, fogAt);
    if (s.crane && zn > 1.2) drawCrane(R, P, V, s.crane, zn, xn, yn, hy, fogAt);
    if (s.grp >= 0 && T.groups[s.grp].tower && T.groups[s.grp].tower.seg === s.i && zn > 1.5 && n + 3 <= DRAW) {
      const tw = T.groups[s.grp].tower, n2 = n + tw.n;
      if (tw.drop < 120) drawFallingTower(R, P, V, tw, zn, n2 * SEG - frac * SEG, xn, X[n2], hy, fogAt, s.y0);
    }
    // gates
    if (s.i % 24 === 0 && !s.tun && !s.cork && !s.split && s.fallL < 1 && s.fallR < 1 && zn > 1.5) {
      const k = F / zn, fog = fogAt(zn);
      const by = hy - (s.y0 - camY) * k, ty = hy - (s.y0 + 5.2 - camY) * k;
      const cx = W / 2 + (xn - camX) * k, hw = ROADW * 1.12 * k, th = Math.max(1, Math.round(0.4 * k));
      const start = s.i === 0, col = start ? [235, 235, 245] : (s.i / 24) & 1 ? EDGE_A : EDGE_B;
      const bar = start ? Math.max(2, Math.round(1.2 * k)) : th;
      for (let r = Math.max(0, Math.round(ty)); r < Math.min(h, Math.round(by)); r++) {
        for (let q = 0; q < th; q++) { put(P, Math.round(cx - hw) + q, r + oy, col, 0.9, fog); put(P, Math.round(cx + hw) - q, r + oy, col, 0.9, fog); }
      }
      for (let r = Math.max(0, Math.round(ty)); r < Math.min(h, Math.round(ty) + bar); r++) {
        for (let x = Math.max(0, Math.round(cx - hw)); x <= Math.min(W - 1, Math.round(cx + hw)); x++) {
          const chk = start && ((x + r) & 1);
          put(P, x, r + oy, chk ? [20, 20, 30] : col, 0.9, fog);
        }
      }
    }
    // street lamp: pole on the outer edge, arm over the road, glowing head
    if (s.i % 12 === 6 && lampOk(T, s) && s.fallL < 0.5 && s.fallR < 0.5 && zn > 1.5) {
      const k = F / zn, fog = fogAt(zn), sd = ((s.i - 6) / 12) & 1 ? 1 : -1;
      const bx = Math.round(W / 2 + (xn + sd * 1.2 * ROADW - camX) * k), hx = Math.round(W / 2 + (xn + sd * 0.8 * ROADW - camX) * k);
      const by = Math.round(hy - (s.y0 - camY) * k), ty = Math.round(hy - (s.y0 + 5.6 - camY) * k), th = Math.max(1, Math.round(0.18 * k));
      const pole = LIT ? [50, 44, 66] : [70, 60, 90];
      for (let r = Math.max(0, ty); r < Math.min(h, by); r++) for (let q = 0; q < th; q++) put(P, bx - sd * q, r + oy, pole, 1, fog);
      if (ty >= 0 && ty < h) for (let x = Math.min(bx, hx); x <= Math.max(bx, hx); x++) put(P, x, ty + oy, pole, 1, fog);
      if (ty + 1 >= 0 && ty + 1 < h) {
        const lamp = LIT ? [1000, 720, 420] : [255, 210, 150];
        put(P, hx, ty + 1 + oy, lamp, 1, fog * 0.5);
        V.em.push({ x: hx, y: by, len: Math.round(5.6 * k * 0.9), c: lamp, i: 0.4 * (1 - fog) });
        if (k > 5) put(P, hx - sd, ty + 1 + oy, lamp, 1, fog * 0.5);
      }
    }
    // sprites in this slice
    const bk = V.bk[n];
    if (bk.length) {
      bk.sort((a, b) => b.z - a.z);
      for (const it of bk) {
        const vz = (it.z + frac * SEG - n * SEG) / SEG;
        const Xz = lerp(X[n], X[n + 1], vz);
        if (it.c) drawCar(R, P, V, it.c, it.z, Xz, hy, it.c === car);
        else if (it.j) drawJet(R, P, V, it.j, it.z, Xz, hy, fogAt(it.z));
        else {
          const b = it.b, k = F / it.z, sc = b.shrink ? b.life / b.max : 1;
          const sx = W / 2 + (Xz + b.x - camX) * k, sy = hy - (b.y - camY) * k, sz = Math.max(1, Math.round(b.size * k * 0.5 * (0.4 + 0.6 * sc)));
          if (b.e) { const a = (LIT ? b.e : 1) * (0.3 + 0.7 * sc); for (let yy = 0; yy < sz; yy++) for (let xx = 0; xx < sz; xx++) { const y = Math.round(sy) + yy; if (y >= 0 && y < h) put(P, Math.round(sx) + xx, y + oy, b.c, a, fogAt(it.z) * 0.5); } continue; }
          for (let yy = 0; yy < sz; yy++) for (let xx = 0; xx < sz; xx++) {
            const y = Math.round(sy) + yy;
            if (y >= 0 && y < h) put(P, Math.round(sx) + xx, y + oy, b.c, LIT ? (b.c[0] > 200 && b.c[2] < 100 ? 1.5 : 0.8) * (yy === 0 ? 1.2 : 0.85) : 0.85, fogAt(it.z));
          }
        }
      }
    }
  }
  if (V.beam) drawBeam(P, V);
  // wet road: streaked reflections of lamps and tail lights, only on road pixels
  if (LIT && TH.storm) for (const e of V.em) for (let r = 1; r <= e.len; r++) {
    const y = e.y + r;
    if (y < 0 || y >= h) continue;
    const rip = hash(y * 1.7 + Math.floor(R.frame / 3)) > 0.75 ? (hash(y * 3.1) > 0.5 ? 1 : -1) : 0, x = e.x + rip;
    if (x < 0 || x >= W) continue;
    const p = (y + oy) * W + x;
    if (!MASK[p]) continue;
    const a = e.i * (1 - r / (e.len + 1)) ** 1.3 / 255;
    FB[p * 3] += e.c[0] * a; FB[p * 3 + 1] += e.c[1] * a; FB[p * 3 + 2] += e.c[2] * a;
  }
  // screen-space effects
  for (const p of V.sparks) {
    const y = Math.round(p.y);
    if (y >= 0 && y < h) add(P, Math.round(p.x), y + oy, p.c, Math.min(1, p.life * 4));
  }
  if (TH.storm && !V.inTun) {
    const n = h > 40 ? 70 : 40;
    for (let i = 0; i < n; i++) {
      const sp = 2.2 + hash(i * 1.3) * 1.4, y = (hash(i * 3.1) * h * 3 + R.frame * sp) % (h + 4) - 2;
      const x = ((hash(i * 5.7) * W * 2 - y * 0.35 - V.bg * 20) % W + W) % W;
      for (let q = 0; q < 3; q++) { const yy = Math.round(y + q); if (yy >= 0 && yy < h) add(P, Math.round(x - q * 0.35), yy + oy, [130, 140, 185], 0.22 + LF * 0.3); }
    }
  }
  if (car.boostT > 0 && !car.falling) {
    for (let i = 0; i < 7; i++) {
      const a = Math.random() * Math.PI * 2, r0 = (h > 40 ? 26 : 20) + Math.random() * 8;
      for (let q = 0; q < 4; q++) {
        const x = Math.round(W / 2 + Math.cos(a) * (r0 + q)), y = Math.round(hy + 4 + Math.sin(a) * (r0 + q) * 0.6);
        if (y >= 0 && y < h) add(P, x, y + oy, [140, 200, 255], 0.35);
      }
    }
  }
}

// ---------------------------------------------------------------- text + HUD
const FONT = {
  '0': '111101101101111', '1': '010110010010111', '2': '111001111100111', '3': '111001111001111', '4': '101101111001001',
  '5': '111100111001111', '6': '111100111101111', '7': '111001010010010', '8': '111101111101111', '9': '111101111001111',
  A: '010101111101101', B: '110101110101110', C: '011100100100011', D: '110101101101110', E: '111100110100111',
  F: '111100110100100', G: '011100101101011', H: '101101111101101', I: '111010010010111', J: '001001001101010',
  K: '101101110101101', L: '100100100100111', M: '101111111101101', N: '110101101101101', O: '010101101101010',
  P: '110101110100100', Q: '010101101110011', R: '110101110101101', S: '011100010001110', T: '111010010010010',
  U: '101101101101111', V: '101101101101010', W: '101101111111101', X: '101101010101101', Y: '101101010010010',
  Z: '111001010100111', '!': '010010010000010', '/': '001001010100100', '-': '000000111000000', ':': '000010000010000',
  '.': '000000000000010', ' ': '000000000000000' };
function text(P, str, x, y, col, sc, shadow) {
  sc = sc || 1;
  for (let pass = shadow === false ? 1 : 0; pass < 2; pass++) {
    let cx = x;
    for (const ch of str) {
      const g = FONT[ch] || FONT[' '];
      for (let i = 0; i < 15; i++) if (g[i] === '1') {
        for (let a = 0; a < sc; a++) for (let b = 0; b < sc; b++) {
          const px = cx + (i % 3) * sc + a, py = y + Math.floor(i / 3) * sc + b;
          if (pass === 0) { put(P, px + 1, py + 1, [0, 0, 0]); put(P, px + 1, py, [0, 0, 0]); }
          else put(P, px, py, col);
        }
      }
      cx += 4 * sc;
    }
  }
}
const textW = (s, sc) => s.length * 4 * (sc || 1) - (sc || 1);
const ORD = ['1ST', '2ND', '3RD', '4TH', '5TH', '6TH'];

function drawHud(R, P, V, c) {
  const oy = V.oy, h = V.h, big = h > 40;
  if (R.tcam && V === R.views[0]) {
    for (let x = 0; x < W; x++) for (let r = 0; r < 4; r++) { put(P, x, oy + r, [0, 0, 0]); put(P, x, oy + h - 1 - r, [0, 0, 0]); }
    if ((R.frame >> 3) & 1) { put(P, 2, oy + 6, [255, 40, 40]); put(P, 3, oy + 6, [255, 40, 40]); put(P, 2, oy + 7, [255, 40, 40]); put(P, 3, oy + 7, [255, 40, 40]); }
    text(P, 'REPLAY', 6, oy + 5, [235, 235, 245]);
    if (c.msgT > 0) text(P, c.msg, Math.round(W / 2 - textW(c.msg) / 2), oy + h - 13, [255, 215, 60]);
    return;
  }
  const gold = [255, 215, 60], white = [235, 235, 245], dim = [170, 160, 190];
  if (R.phase === 'pick') {
    const pk = R.pick[c.player];
    if (!pk) { text(P, 'WAIT', Math.round(W / 2 - textW('WAIT') / 2), oy + Math.round(h / 2) - 2, dim); return; }
    if (pk.stage === 2) { text(P, 'READY', Math.round(W / 2 - textW('READY') / 2), oy + Math.round(h / 2) - 2, [80, 255, 140]); return; }
    const name = pk.stage === 0 ? c.kind.name : c.pw.name, blink = (R.frame >> 4) & 1;
    text(P, name, Math.round(W / 2 - textW(name) / 2), oy + 1, pk.stage === 0 ? white : c.pw.col);
    if (blink) { text(P, '<', 1, oy + Math.round(h * 0.45), dim); text(P, '>', W - 4, oy + Math.round(h * 0.45), dim); }
    if (pk.stage === 0) {
      const lab = ['S', 'G', 'H'], y = oy + h - 6;
      c.kind.st.forEach((v, j) => {
        const x = 2 + j * 21;
        text(P, lab[j], x, y, dim, 1, false);
        for (let q = 0; q < 5; q++) for (let r = 1; r < 4; r++) for (let w = 0; w < 2; w++) put(P, x + 4 + q * 3 + w, y + r, q < v ? [255, 200, 60] : [50, 40, 60]);
      });
    } else {
      const tip = c.pw.tip;
      text(P, tip, Math.round(W / 2 - textW(tip) / 2), oy + h - 6, dim);
    }
    return;
  }
  if (R.phase === 'count') {
    const n = Math.ceil(3.2 - R.t - 0.2);
    const s = n > 0 ? String(n) : 'GO!';
    text(P, s, Math.round(W / 2 - textW(s, 2) / 2), oy + Math.round(h * 0.3) - 5, n > 0 ? white : [80, 255, 140], 2);
    return;
  }
  if (R.raceT < 0.8) { const s = 'GO!'; text(P, s, Math.round(W / 2 - textW(s, 2) / 2), oy + Math.round(h * 0.3) - 5, [80, 255, 140], 2); }
  text(P, ORD[c.place - 1] || '', 1, oy + 1, c.place === 1 ? gold : white);
  const lap = clamp(Math.floor(c.d / R.T.len) + 1, 1, LAPS);
  const ls = c.finished ? 'END' : lap + '/' + LAPS;
  text(P, ls, W - textW(ls) - 1, oy + 1, lap === LAPS && !c.finished ? [255, 140, 60] : dim);
  // nitro bar
  const by = oy + h - 2, ready = c.nitro >= 0.25;
  for (let x = 0; x < 14; x++) {
    const on = x < Math.round(c.nitro * 14);
    put(P, 1 + x, by, on ? (ready ? [255, 200, 40] : [120, 90, 30]) : [30, 24, 40]);
  }
  // power-up: letter and charge bar, bottom right; blinks when ready
  {
    const pw = c.pw, rdy = c.pc >= 1, x = W - 16, on = !rdy || (R.frame >> 3) & 1;
    if (on) text(P, pw.name[0], x, oy + h - 7, rdy ? pw.col : [90, 80, 110], 1, false);
    for (let q = 0; q < 10; q++) put(P, x + 5 + q, by, q < Math.round(c.pc * 10) ? (rdy ? pw.col : pw.col.map(v => v * 0.45)) : [30, 24, 40]);
  }
  if (c.finished) {
    const s = ORD[c.finishPlace - 1] || '';
    text(P, s, Math.round(W / 2 - textW(s, 2) / 2), oy + Math.round(h * 0.28) - 4, c.finishPlace === 1 ? gold : white, 2);
    if (c.finishPlace === 1 && (R.frame >> 3) & 1) text(P, 'WIN', Math.round(W / 2 - textW('WIN') / 2), oy + Math.round(h * 0.28) + 8, gold);
    return;
  }
  if (c.msgT > 0) {
    const s = c.msg;
    text(P, s, Math.round(W / 2 - textW(s) / 2), oy + (big ? 9 : 8), s === 'OOPS' || s === 'WRECKED' || s === 'SPUN' ? [255, 90, 90] : s === 'TAKEDOWN' || s === 'DOUBLE!' || s === 'TRIPLE!' ? [255, 215, 60] : c.pw && s === c.pw.name ? c.pw.col : [120, 230, 255]);
  }
}

function brightness(P) {
  let s = 0;
  for (let i = 0; i < W * H * 4; i += 4) s += P[i] + P[i + 1] + P[i + 2];
  return s / (W * H * 3 * 255);
}

const api = { W, H, DT, LAPS, KINDS, POWERS, createRace, update, render, brightness, buildTrack, setLit: v => { LIT = !!v; }, isLit: () => LIT };
root.Breakaway = api;
if (typeof module !== 'undefined') module.exports = api;
})(typeof window !== 'undefined' ? window : globalThis);
