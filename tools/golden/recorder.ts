// ゴールデンデータ記録用: TS 版の操作関数を包み、呼び出しと結果を ops に記録する。
// C# 側（GridCity.Sim.Tests）は ops を同じ順に再生し、結果と状態が一致することを確かめる。
import * as A from '../src/game/actions';
import * as T from '../src/sim/tick';
import type { Facility, GameState } from '../src/state';
import type { UpgradeId } from '../src/config';

export const ops: unknown[] = [];
const planArgs = new WeakMap<object, [number, number]>();

export const placeFacility: typeof A.placeFacility = (s, kind, x, z) => {
  const f = A.placeFacility(s, kind, x, z);
  ops.push(['place', kind, x, z, f ? f.id : null]);
  return f;
};
export const connect: typeof A.connect = (s, a, b) => {
  const l = A.connect(s, a, b);
  ops.push(['connect', a.id, b.id, l ? l.id : null]);
  return l;
};
export const autoConnectAdjacent: typeof A.autoConnectAdjacent = (s, f) => {
  const l = A.autoConnectAdjacent(s, f);
  ops.push(['autoAdj', f.id, l ? l.id : null]);
  return l;
};
export const planFiber: typeof A.planFiber = (s, a, b) => {
  const p = A.planFiber(s, a, b);
  planArgs.set(p, [a.id, b.id]);
  return p;
};
export const layFiber: typeof A.layFiber = (s, p) => {
  const ab = planArgs.get(p);
  if (!ab) throw new Error('layFiber: plan not from planFiber');
  ops.push(['fiber', ab[0], ab[1], p.ok, p.cost, p.hops.length, p.opgw]);
  A.layFiber(s, p);
};
export const applyUpgrade = (s: GameState, f: Facility, id: UpgradeId): boolean => {
  const ok = A.applyUpgrade(s, f, id);
  ops.push(['upgrade', f.id, id, ok]);
  return ok;
};
export const refresh = (s: GameState): void => {
  T.refresh(s);
  ops.push(['refresh']);
};
export const tick = (s: GameState): ReturnType<typeof T.tick> => {
  const r = T.tick(s);
  ops.push(['tick', s.hour, s.seed, s.money, s.stage, r.completed ? r.completed.title : null, r.newDay, r.endlessOver]);
  if (r.newDay || process.env.SNAP_ALL) ops.push(['snap', snapshot(s)]);
  return r;
};
export { autoConnectTarget, canConnect, canPlace, linkBetween } from '../src/game/actions';

/** 比較用の状態ダンプ（C# の Golden.Snapshot と同じ形） */
export function snapshot(s: GameState): unknown {
  // 配列は後で書き換わるので、この時点の値を JSON にして固定する
  return JSON.parse(JSON.stringify(snapshotLive(s)));
}

function snapshotLive(s: GameState): unknown {
  const st = s.stats;
  return {
    hour: s.hour, money: s.money, stage: s.stage, weather: s.weather, weatherHours: s.weatherHours, wind: s.wind,
    seed: s.seed, nextId: s.nextId, gameOver: s.gameOver, devRadius: s.devRadius, demandScale: s.demandScale ?? 1,
    stats: {
      demand: st.demand, served: st.served, supplyAvail: st.supplyAvail, generation: st.generation, buildings: st.buildings,
      coveredBuildings: st.coveredBuildings, poweredBuildings: st.poweredBuildings, incomeToday: st.incomeToday, costToday: st.costToday,
      incomeYesterday: st.incomeYesterday, costYesterday: st.costYesterday, peakServed: st.peakServed, satisfaction: st.satisfaction,
      monitoredRatio: st.monitoredRatio, redundantRatio: st.redundantRatio, phoneRatio: st.phoneRatio, relayRatio: st.relayRatio,
      ttRatio: st.ttRatio, islandings: st.islandings, humanErrors: st.humanErrors, itvCount: st.itvCount, congested: st.congested,
      hvTrips: st.hvTrips, ringOk: st.ringOk,
      outageHistory: st.outageHistory, customerHistory: st.customerHistory, demandHistory: st.demandHistory, servedHistory: st.servedHistory,
      supplyHistory: st.supplyHistory, dailyIncome: st.dailyIncome, dailyCost: st.dailyCost, dailyMonitored: st.dailyMonitored, dailyPhone: st.dailyPhone,
    },
    facilities: [...s.facilities.values()].map((f) => [
      f.id, f.kind, f.x, f.z, f.fault, f.faultCause, f.trip ?? 0, f.lockout ?? 0, f.output, f.avail, f.overload, f.overloadHours,
      f.monitored, f.redundant, f.energized, f.battery, f.batteryCap, f.generator, f.itv, f.commPowered, f.commUp, f.commFault ?? 0,
      f.phone, f.itvOk, f.ip ?? false, f.wdm ?? false, f.tt ?? false, f.ttSub ?? null,
    ]),
    links: [...s.links.values()].map((l) => [l.id, l.a, l.b, l.type, l.fault]),
    buildings: [...s.buildings.values()].map((b) => [
      b.id, b.x, b.z, b.zone, b.level, b.born, b.demand, b.powered, b.covered, b.everPowered, b.outStreak, b.outToday, b.variant, b.city,
    ]),
    cities: s.cities.map((c) => [c.name, c.x, c.z, c.r, c.maxR, c.active]),
    log: s.log.map((e) => [e.hour, e.msg, e.level, e.cat ?? null]),
    radioLinks: s.radioLinks,
    lineProt: Object.entries(s.lineProt ?? {}).map(([k, v]) => [Number(k), v]),
    alarms: (s.alarms?.list ?? []).map((a) => [a.id, a.target, a.tid, a.kind, a.at, a.detected, a.via, a.cleared, a.acked, a.name, a.cause]),
    alarmNext: s.alarms?.nextId ?? null,
    events: s.events
      ? [
          s.events.nextId,
          s.events.trees.map((t) => [t.id, t.a, t.b, t.name, t.at, t.deadline, t.until, t.blocked, t.failedAt ?? null]),
          s.events.cyber ? [s.events.cyber.id, s.events.cyber.at, s.events.cyber.deadline, s.events.cyber.until, s.events.cyber.failedAt ?? null] : null,
          s.events.cyberCooldown ?? null,
          s.events.repair ? [s.events.repair.id, s.events.repair.target, s.events.repair.tid, s.events.repair.name, s.events.repair.at, s.events.repair.contracted] : null,
          s.events.repairCooldown ?? null,
          s.events.repairCount ?? null,
        ]
      : null,
    tiles: s.tiles.map((t) => `${t.t[0]}${t.zone ?? '-'}${t.bld}:${t.fac}`).join(','),
  };
}
