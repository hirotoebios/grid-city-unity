// TS 版エンドレスボットを、操作記録つきで動かす。
import { findServingPole } from '../src/sim/power';
// ヘッドレスのボットでストーリーを STAGE 1 から最後まで遊ぶ
import { FACILITIES, type FacilityKind } from '../src/config';
import { applyUpgrade, autoConnectAdjacent, autoConnectTarget, canConnect, canPlace, connect, layFiber, linkBetween, placeFacility, planFiber } from './recorder';
import { tileAt, facDist, type Facility, type GameState } from '../src/state';
import { createEndlessGame } from '../src/sim/endless';
import { MISSIONS } from '../src/sim/missions';
import { refresh, tick, ops, snapshot } from './recorder';
import { careerNavi } from '../src/sim/tutorial';

(globalThis as any).localStorage = { getItem: () => null, setItem: () => {}, removeItem: () => {} };

const seed = Number(process.argv[2] ?? 12345);
const verbose = process.argv.includes('-v');
const s: GameState = createEndlessGame(seed);
ops.push(['gen', seed, 'endless']);
ops.push(['snap', snapshot(s)]);
const facs = () => [...s.facilities.values()];
const log: string[] = [];
const note = (m: string) => {
  log.push(`[d${Math.floor(s.hour / 24)} h${s.hour % 24} st${s.stage + 1}] ${m}`);
  if (verbose) console.log(log[log.length - 1]);
};

let lastPlaced: number | null = null;
/** UI と同じ手順で建てる */
function build(kind: FacilityKind, x: number, z: number, maxR = 4): Facility | null {
  for (let r = 0; r <= maxR; r++)
    for (let dz = -r; dz <= r; dz++)
      for (let dx = -r; dx <= r; dx++) {
        if (Math.max(Math.abs(dx), Math.abs(dz)) !== r) continue;
        if (!canPlace(s, kind, x + dx, z + dz).ok) continue;
        const nf = placeFacility(s, kind, x + dx, z + dz)!;
        const t = autoConnectTarget(s, nf, lastPlaced);
        if (t) connect(s, nf, t);
        autoConnectAdjacent(s, nf);
        lastPlaced = nf.id;
        return nf;
      }
  return null;
}

/** 鉄塔を並べて a から b へ送電線を引く */
function hvChain(a: Facility, b: Facility): boolean {
  lastPlaced = a.id;
  let cur = a;
  for (let guard = 0; guard < 40; guard++) {
    if (canConnect(s, cur, b).ok) {
      connect(s, cur, b);
      return true;
    }
    if (linkBetween(s, cur.id, b.id, 'hv')) return true;
    const cx = cur.x, cz = cur.z;
    const d = facDist(cur, b);
    const step = Math.min(8, d - 1);
    const tx = Math.round(cx + ((b.x - cx) * step) / d);
    const tz = Math.round(cz + ((b.z - cz) * step) / d);
    lastPlaced = cur.id;
    const t = build('tower', tx, tz, 2);
    if (!t) {
      note(`鉄塔を置けない ${tx},${tz} money=${s.money}`);
      return false;
    }
    if (!linkBetween(s, t.id, cur.id, 'hv')) connect(s, cur, t);
    cur = t;
  }
  return false;
}

/** 電柱網を広げて未接続の建物を覆う */
function extendPoles(budget: number): number {
  let placed = 0;
  const poles = () => facs().filter((f) => f.kind === 'pole' && f.energized);
  for (let iter = 0; iter < 200 && placed < budget; iter++) {
    const uncovered = [...s.buildings.values()].filter((b) => !b.covered);
    if (!uncovered.length) break;
    const ps = poles();
    if (!ps.length) break;
    // 既存電柱に最も近い未接続の建物
    let best: { b: (typeof uncovered)[0]; p: Facility; d: number } | null = null;
    for (const b of uncovered)
      for (const p of ps) {
        const d = Math.max(Math.abs(b.x - p.x), Math.abs(b.z - p.z));
        if (!best || d < best.d) best = { b, p, d };
      }
    if (!best) break;
    const { b, p } = best;
    // p から b に向かって電柱を4マスずつ
    const d = Math.hypot(b.x - p.x, b.z - p.z);
    const step = Math.min(4, Math.max(1, d - 1.5));
    const tx = Math.round(p.x + ((b.x - p.x) * step) / d);
    const tz = Math.round(p.z + ((b.z - p.z) * step) / d);
    lastPlaced = p.id;
    let np: Facility | null = null;
    for (let r = 0; r <= 1 && !np; r++)
      for (let dz = -r; dz <= r && !np; dz++)
        for (let dx = -r; dx <= r && !np; dx++) {
          const x = tx + dx, z = tz + dz;
          if (!canPlace(s, 'pole', x, z).ok) continue;
          const tmp = { x, z, w: 1, h: 1 } as Facility;
          if (facDist(tmp, p) > 5) continue;
          np = placeFacility(s, 'pole', x, z)!;
          connect(s, np, p);
          autoConnectAdjacent(s, np);
        }
    if (!np) {
      b.covered = true; // 諦め（この反復では）
      continue;
    }
    placed++;
    refresh(s);
  }
  return placed;
}

const gens = () => facs().filter((f) => FACILITIES[f.kind].gen);
const subs = () => facs().filter((f) => FACILITIES[f.kind].category === 'sub');
const genCap = () => gens().reduce((a, f) => a + (FACILITIES[f.kind].capacity ?? 0) * (f.kind === 'solar' || f.kind === 'wind' ? 0 : 1), 0);

function nearestOf(list: Facility[], x: number, z: number): Facility | null {
  let best: Facility | null = null;
  let bd = Infinity;
  for (const f of list) {
    const d = Math.hypot(f.x - x, f.z - z);
    if (d < bd) {
      bd = d;
      best = f;
    }
  }
  return best;
}

/** 都市 ci の中に変電所を新設して送電線と配電線をつなぐ */
function newSubIn(ci: number, kind: 'substation' | 'substation_l', offx = 0, offz = 0): Facility | null {
  const c = s.cities[ci];
  const sub = build(kind, Math.round(c.x + offx), Math.round(c.z + offz), 6);
  if (!sub) return null;
  const src = nearestOf(
    facs().filter((f) => f.id !== sub.id && (FACILITIES[f.kind].category === 'sub' || f.kind === 'tower' || FACILITIES[f.kind].gen) && f.energized),
    sub.x,
    sub.z,
  );
  if (src) hvChain(src, sub);
  note(`${FACILITIES[kind].short}#${sub.id} を ${c.name}(${sub.x},${sub.z}) に新設`);
  // 配電線の起点
  if (![...s.links.values()].some((l) => l.type === 'mv' && (l.a === sub.id || l.b === sub.id))) {
    lastPlaced = sub.id;
    const p = build('pole', sub.x + sub.w + 1, sub.z, 3);
    if (p && !linkBetween(s, p.id, sub.id, 'mv')) connect(s, sub, p);
  }
  return sub;
}

function fiber(a: Facility, b: Facility): boolean {
  const p = planFiber(s, a, b);
  if (!p.ok) {
    if (verbose) note(`光ファイバ不可 ${a.kind}#${a.id}→${b.kind}#${b.id}: ${p.reason}`);
    return false;
  }
  layFiber(s, p);
  return true;
}

// ---------------- 戦略 ----------------

const stageStart: number[] = [];
let lastStage = -1;
function stagePlay(): void {
  refresh(s);
  const st = s.stats;
  const c0 = s.cities[0];
  // 共通: 供給力
  const peak = Math.max(st.demand, st.peakServed) * 1.0;
  // STAGE 1
  if (!gens().length || !subs().length || !facs().some((f) => f.kind === 'pole')) {
    if (!gens().length) build('gt', c0.x - 12, c0.z - 1);
    if (!subs().length) build('substation', c0.x - 3, c0.z - 3);
    const sub = subs()[0];
    if (!sub.energized && !linkBetween(s, gens()[0].id, sub.id, 'hv')) hvChain(gens()[0], sub);
    if (!facs().some((f) => f.kind === 'pole')) {
      lastPlaced = sub.id;
      build('pole', sub.x + 3, sub.z, 2);
    }
    refresh(s);
    extendPoles(60);
    return;
  }
  // 供給力: 予備率 30%
  if (genCap() < peak * 1.3 + 5) {
    const kind: FacilityKind = s.money > 26000 ? 'lng' : 'gt';
    if (s.money > FACILITIES[kind].cost + 500) {
      const g0 = gens()[0];
      const g = build(kind, g0.x + 2, g0.z + (kind === 'lng' ? 6 : 4), 14);
      if (!g) note(`${kind} を置けない`);
      if (g) {
        const sub = nearestOf(subs(), g.x, g.z)!;
        if (!facs().some((f) => f.energized && linkBetween(s, f.id, g.id, 'hv'))) hvChain(g, sub);
        note(`${FACILITIES[kind].short} 増設 (cap ${genCap()} / peak ${peak.toFixed(1)})`);
      }
    }
  }
  // 変電所容量（都市ごと）
  for (const [ci, c] of s.cities.entries()) {
    if (!c.active) continue;
    const cs = subs().filter((f) => Math.hypot(f.x - c.x, f.z - c.z) < c.maxR + 4);
    const over = cs.some((f) => f.overload || f.output > (FACILITIES[f.kind].capacity ?? 0) * 0.85);
    if ((cs.length === 0 || over) && s.money > 3500) {
      const big = s.stage >= 2 && s.money > 14000;
      const k = cs.length;
      newSubIn(ci, big ? 'substation_l' : 'substation', [4, -5, 5, -4, 8, -8][k % 6], [4, 5, -5, -4, 0, 2][k % 6]);
    }
  }
  if (s.money > 600) extendPoles(Math.min(80, Math.floor(s.money / 100)));

  // STAGE 2〜: 駐在所
  if (!facs().some((f) => f.kind === 'office') && s.money > 3500) build('office', c0.x - 6, c0.z + 6, 6);

  if (s.stage >= 2) commPlay();
  if (s.stage >= 3) protPlay();
  if (s.stage >= 4) bigCommPlay();
  if (s.stage >= 5) stage6Play();
  if (s.stage >= 6 && process.argv.includes('-mesh')) {
    let n = 0;
    const ps = facs().filter((f) => f.kind === 'pole');
    for (let i = 0; i < ps.length; i++) for (let j = i + 1; j < ps.length; j++) {
      const a = ps[i], b = ps[j];
      if (Math.abs(a.x - b.x) + Math.abs(a.z - b.z) > 4) continue;
      if (linkBetween(s, a.id, b.id, 'mv')) continue;
      if (connect(s, a, b)) n++;
    }
    for (const [ci, c] of s.cities.entries()) if (c.active && !facs().some((f) => f.kind === 'office' && Math.hypot(f.x - c.x, f.z - c.z) < 8)) { const o = build('office', c.x + 3, c.z - 3, 8); if (o) { const ctrl = facs().find((f) => f.kind === 'control')!; fiber(ctrl, o); note('駐在所 ' + c.name); } }
    if (n) note(`配電線ループ ${n}本`);
  }
}

function commPlay(): void {
  const c0 = s.cities[0];
  let ctrl = facs().find((f) => f.kind === 'control');
  if (!ctrl && s.money > 9000) {
    ctrl = build('control', c0.x - 8, c0.z - 6, 6) ?? undefined;
    if (ctrl) note(`指令所 #${ctrl.id} (${ctrl.x},${ctrl.z})`);
  }
  if (!ctrl) return;
  // 指令所・駐在所から最寄りの電柱/設備へ光
  for (const f of facs().filter((f) => f.kind === 'control' || f.kind === 'office' || f.kind === 'microwave' || f.kind === 'satellite')) {
    if ([...s.links.values()].some((l) => l.type === 'fiber' && (l.a === f.id || l.b === f.id))) continue;
    if (process.argv.includes('-new') && f.kind !== 'control') {
      const sub = nearestOf(subs(), f.x, f.z);
      if (sub && fiber(ctrl, f)) { note(`${f.kind}#${f.id} 指令所から直接光`); continue; }
    }
    const cands = facs().filter((o) => o.id !== f.id && (o.kind === 'pole' || FACILITIES[o.kind].category === 'sub') && facDist(f, o) <= 6.5);
    const o = nearestOf(cands, f.x, f.z);
    if (o) {
      if (fiber(f, o)) note(`${f.kind}#${f.id} → ${o.kind}#${o.id} 光`);
      if (o.kind === 'pole' && !process.argv.includes('-new')) {
        const sub = nearestOf(subs(), o.x, o.z);
        if (sub) fiber(o, sub);
      }
    } else note(`${f.kind}#${f.id} の6マス以内に光の接続先なし`);
  }
  // 未監視の変電所・発電所へ OPGW
  for (const f of facs().filter((f) => (FACILITIES[f.kind].category === 'sub' || FACILITIES[f.kind].gen) && !f.monitored)) {
    if (!fiber(ctrl, f)) {
      // 監視中の設備から
      const mon = facs().filter((o) => o.monitored && o.id !== f.id);
      const o = nearestOf(mon, f.x, f.z);
      if (o) fiber(o, f);
    }
  }
}

function protPlay(): void {
  refresh(s);
  // 分散型電源
  const ren = facs().filter((f) => f.kind === 'solar' || f.kind === 'wind');
  if (!ren.length && s.money > 5000) {
    const sub = subs()[0];
    const sol = build('solar', sub.x - 8, sub.z + 4, 14);
    if (sol) {
      hvChain(sol, sub);
      note(`太陽光 #${sol.id}`);
    }
  }
  // 保護されていない送電区間 → 区間に沿って光
  for (const l of [...s.links.values()]) {
    if (l.type !== 'hv' || s.lineProt[l.id]) continue;
    if (linkBetween(s, l.a, l.b, 'fiber')) continue;
    const p = planFiber(s, s.facilities.get(l.a)!, s.facilities.get(l.b)!);
    if (p.ok && p.hops.length === 1) layFiber(s, p);
  }
  // 転送遮断
  for (const f of facs().filter((f) => (f.kind === 'solar' || f.kind === 'wind') && !f.tt && f.ttSub >= 0)) {
    fiber(f, s.facilities.get(f.ttSub)!);
  }
}

function bigCommPlay(): void {
  refresh(s);
  // 山辺町: 反射板 1
  if (s.stage === 4 && !facs().some((f) => f.kind === 'reflector') && s.money > 1000) {
    // 山の上に置く
    const c = s.cities[1];
    for (let x = 50; x < 62; x++) {
      const t = tileAt(s, x, c.z);
      if (t?.t === 'mountain' && canPlace(s, 'reflector', x, c.z).ok) {
        build('reflector', x, c.z, 0);
        note('反射板');
        break;
      }
    }
  }
}

import { gapDist } from '../src/sim/comm';
function stage6Play(): void {
  refresh(s);
  for (const f of facs().filter((f) => (FACILITIES[f.kind].category === 'sub' || FACILITIES[f.kind].gen) && f.monitored && !f.redundant)) {
    if (facs().some((m) => m.kind === 'microwave' && gapDist(m, f) <= 2)) continue;
    if (s.money < 3000) break;
    lastPlaced = null;
    const m = build('microwave', f.x + f.w, f.z + f.h, 2);
    if (m) note(`無線中継所 #${m.id} を ${f.kind}#${f.id} のそばに`);
    else note(`無線中継所を ${f.kind}#${f.id} のそばに置けない`);
  }
  refresh(s);
  // 無線回線がない中継所 → 中継所を並べて指令所側の無線網へ
  for (const m of facs().filter((m) => m.kind === 'microwave')) {
    if (!m.commUp && !m.generator) applyUpgrade(s, m, 'generator');
    const radioNet = new Set(facs().filter((o) => o.kind === 'control').map((o) => o.id));
    for (let k = 0; k < 30; k++) for (const [a, b] of s.radioLinks) { if (radioNet.has(a)) radioNet.add(b); if (radioNet.has(b)) radioNet.add(a); }
    if (radioNet.has(m.id) && s.radioLinks.some(([a, b]) => a === m.id || b === m.id)) continue;
    const net = facs().filter((o) => radioNet.has(o.id) && o.kind !== 'reflector');
    const tgt = nearestOf(net, m.x, m.z);
    if (!tgt || s.money < 5000) continue;
    const d = Math.hypot(tgt.x - m.x, tgt.z - m.z);
    const step = Math.min(18, d / 2);
    lastPlaced = null;
    const r = build('microwave', Math.round(m.x + ((tgt.x - m.x) * step) / d), Math.round(m.z + ((tgt.z - m.z) * step) / d), 3);
    if (r) {
      refresh(s);
      if (!r.commPowered) applyUpgrade(s, r, 'generator');
      note(`中継用の無線中継所 #${r.id} (${r.x},${r.z}) ${tileAt(s, r.x, r.z)?.t}`);
    }
  }
  refresh(s);
  const itvN = facs().filter((f) => f.itv).length;
  if (itvN < 3) {
    const ctrl = facs().find((f) => f.kind === 'control')!;
    const cands = subs().filter((f) => f.monitored && !f.itv).sort((a, b) => facDist(a, ctrl) - facDist(b, ctrl));
    for (const f of cands.slice(0, 3 - itvN)) {
      applyUpgrade(s, f, 'ip');
      applyUpgrade(s, f, 'itv');
      note(`ITV ${f.kind}#${f.id}`);
    }
  }
  refresh(s);
  if (s.stats.itvCount < 3 && process.argv.includes('-wdm')) {
    for (const f of facs()) if ([...s.links.values()].some((l) => l.type === 'fiber' && (l.a === f.id || l.b === f.id)) && !['pole','tower','reflector'].includes(f.kind)) applyUpgrade(s, f, 'wdm');
    note('WDM 全局');
  }
}

// ---------------- 実行 ----------------
const MAX_DAYS = Number(process.argv[3] ?? 60);
const naviSeen = new Set<string>();
const dayFaults: string[] = [];
const cause: Record<string, number> = {};
let logN = 0;
let minHp = 100; let rushes = 0;
while (s.hour < MAX_DAYS * 24 && !s.gameOver) {
  if (s.stage !== lastStage) {
    stageStart[s.stage] = s.hour;
    note(`=== ${MISSIONS[s.stage]?.title ?? 'END'} 開始 money=${Math.round(s.money)}`);
    lastStage = s.stage;
  }
  if (s.hour % 6 === 0) stagePlay();
  if (s.endless && s.endless.outRatio > 0.1) for (const f of facs()) if (f.fault > 2) { const c = Math.ceil(f.fault) * 150; if (s.money > c + 300) { s.money -= c; f.fault = 1; rushes++; ops.push(['rawRush', f.id, c]); } }
  const r = tick(s);
  minHp = Math.min(minHp, s.endless!.hp);
  if (s.endless!.lastDelta < -3) console.log(`  d${Math.floor(s.hour/24)} h${s.hour%24} hp=${s.endless!.hp.toFixed(0)} out=${(s.endless!.outRatio*100).toFixed(0)}% w=${s.weather} dem=${s.stats.demand.toFixed(0)} avail=${s.stats.supplyAvail.toFixed(0)} money=${Math.round(s.money)} over=${facs().filter(f=>f.overload).map(f=>f.kind+'#'+f.id+':'+f.output.toFixed(0)).join(',')} faults=${facs().filter(f=>f.fault>0).map(f=>f.kind+':'+f.fault).join(',')} lfaults=${[...s.links.values()].filter(l=>l.fault>0).map(l=>l.type+':'+l.fault).join(',')} lock=${facs().filter(f=>f.lockout>0||f.trip>0).length}`);
  if (s.hour % 24 === 0) console.log(`DAY ${Math.floor(s.hour/24)} hp=${s.endless!.hp.toFixed(0)} minHp=${minHp.toFixed(0)} lv=${s.endless!.level} next=${s.endless!.nextKind}@${s.endless!.nextAt-s.hour}h scale=${s.demandScale} money=${Math.round(s.money)} dem=${s.stats.demand.toFixed(0)} served=${s.stats.served.toFixed(0)} bld=${s.stats.buildings} relay=${s.stats.relayRatio.toFixed(2)} red=${s.stats.redundantRatio.toFixed(2)}`);
  if (s.stage >= 6) {
    const shortage = s.stats.supplyAvail < s.stats.demand * 0.999;
    const over = facs().some((f) => f.overload);
    for (const b of s.buildings.values()) {
      if (b.powered || !b.everPowered) continue;
      const p = findServingPole(s, b.x, b.z);
      const key = over ? 'overload' : shortage ? 'shortage' : !p ? 'poleFault' : !p.energized ? 'upstream' : 'other';
      cause[key] = (cause[key] ?? 0) + 1;
    }
  }
  for (const e of s.log) if (e.hour === s.hour && (e.level === 'bad' || e.level === 'warn') && !e.msg.includes('🪫') && !e.msg.includes('🔋')) dayFaults.push(e.msg.slice(0, 60));
  if (r.completed) note(`クリア: ${r.completed.title}`);
  const n = careerNavi(s);
  if (n) for (const t of n.tips) { const k = `S${s.stage + 1}: ` + t.replace(/<[^>]+>/g, "").replace(/#\d+/g, "#").replace(/\d+(\.\d+)?/g, "N"); if (!naviSeen.has(k)) naviSeen.add(k); }
  if (s.hour % 24 === 0) {
    const m = MISSIONS[s.stage];
    const goals = m ? m.goals.map((g) => `${g.label}=${g.fmt(g.value(s))}/${g.fmt(g.target)}`).join(' | ') : '';
    const out7 = s.stats.outageHistory.reduce((a, b) => a + b, 0); const cust = s.stats.customerHistory.reduce((a, b) => a + b, 0) / Math.max(1, s.stats.customerHistory.length);
    if (s.stage >= 2) note(`congested=${s.stats.congested} mon=${s.stats.monitoredRatio.toFixed(2)} stations=${facs().filter((f) => FACILITIES[f.kind].category === "sub" || FACILITIES[f.kind].gen).length}`);
    if (s.stage >= 6) note(`SAIDI=${(out7 / Math.max(1, cust) * 60).toFixed(0)}min hist=${s.stats.outageHistory.join(',')} faults: ${dayFaults.join(' / ')}`);
    dayFaults.length = 0;
    note(`money=${Math.round(s.money)} dem=${s.stats.demand.toFixed(1)} served=${s.stats.served.toFixed(1)} bld=${s.stats.buildings} :: ${goals}`);
  }
}
console.log('END rushes='+rushes, s.endless!.ended, s.log.filter(l=>l.msg.startsWith('🏁')).map(l=>l.msg).join(''));
console.log('outage causes (bld-hours, stage7):', JSON.stringify(cause));
refresh(s);
for (const f of facs()) if ((FACILITIES[f.kind].category==='sub'||FACILITIES[f.kind].gen||f.kind==='office') && !f.phone) console.log('no phone', f.kind, f.id, f.x, f.z, 'commUp', f.commUp, 'pow', f.commPowered, 'bat', f.battery);
stageStart[s.stage] = s.hour;
console.log(log.filter((l) => verbose || !l.includes('光ファイバ不可')).join('\n'));
console.log('stage days:', stageStart.map((h, i) => (i ? `S${i}:${((h - stageStart[i - 1]) / 24).toFixed(1)}d` : '')).join(' '));
import { lineSections } from '../src/sim/comm';
if (process.argv.includes('-sec')) {
  refresh(s);
  for (const sec of lineSections(s)) {
    const [a, b] = sec.ends.map((n) => s.facilities.get(n)!);
    console.log('sec', a.kind + '#' + a.id, b.kind + '#' + b.id, 'links', sec.links.length, 'prot', s.lineProt[sec.links[0]]);
  }
}
if (process.argv.includes('-red')) {
  refresh(s);
  for (const f of facs().filter((f) => (FACILITIES[f.kind].category === 'sub' || FACILITIES[f.kind].gen) && !f.redundant)) {
    const ms = facs().filter((m) => m.kind === 'microwave' && gapDist(m, f) <= 2);
    console.log('nonred', f.kind, f.id, f.x, f.z, 'mon', f.monitored, 'mw', ms.map((m) => `${m.id}(${m.x},${m.z}) radio=${s.radioLinks.filter(([a, b]) => a === m.id || b === m.id).length}`).join(','));
  }
}
if (process.argv.includes('-red')) for (const m of facs().filter((m) => m.kind === 'microwave' || m.kind==='control')) console.log('mw', m.id, m.x, m.z, 'up', m.commUp, 'pow', m.commPowered, 'bat', m.battery, m.batteryCap, 'terrain', tileAt(s, m.x, m.z)?.t);
import { buildCommEdges } from '../src/sim/comm';
if (process.argv.includes('-bridge')) {
  refresh(s);
  const { edges } = buildCommEdges(s);
  const roots = facs().filter((f) => f.kind === 'control').map((f) => f.id);
  const reach = (skip: number) => {
    const adj = new Map<number, number[]>();
    for (const e of edges) { if (e.id === skip) continue; (adj.get(e.a) ?? adj.set(e.a, []).get(e.a)!).push(e.b); (adj.get(e.b) ?? adj.set(e.b, []).get(e.b)!).push(e.a); }
    const seen = new Set(roots); const q = [...roots];
    while (q.length) { const v = q.pop()!; for (const n of adj.get(v) ?? []) if (!seen.has(n)) { seen.add(n); q.push(n); } }
    return seen;
  };
  const targets = facs().filter((f) => (FACILITIES[f.kind].category === 'sub' || FACILITIES[f.kind].gen) && f.monitored && !f.redundant);
  for (const e of edges) {
    const r = reach(e.id);
    const cut = targets.filter((f) => !r.has(f.id));
    if (cut.length) {
      const A = s.facilities.get(e.a)!, B = s.facilities.get(e.b)!;
      console.log('bridge', e.kind, `${A.kind}#${A.id}(${A.x},${A.z})`, `${B.kind}#${B.id}(${B.x},${B.z})`, 'cuts', cut.map((f) => f.kind + '#' + f.id).join(','));
    }
  }
}
if (process.argv.includes("-navi")) for (const k of naviSeen) console.log("NAVI", k);

import { writeFileSync } from 'node:fs';
ops.push(['snap', snapshot(s)]);
writeFileSync(process.env.OUT ?? 'golden.json', JSON.stringify({ kind: 'endless', seed, ops }));
