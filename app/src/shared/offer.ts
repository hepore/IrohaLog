import { mondayOf, segmentsBetween, type Project } from "./db";

export interface Offer {
  project: Project;
  step: string;
  reason: string;
  estimate: number;
}

function fmtMin(min: number): string {
  if (min < 60) return `${Math.round(min)} 分钟`;
  const h = Math.floor(min / 60);
  const m = Math.round(min % 60);
  return m ? `${h} 小时 ${m} 分` : `${h} 小时`;
}

/** 本周主线的已投分钟数 */
async function weekMinutes(projectId: number, today: string): Promise<number> {
  const rows = await segmentsBetween(mondayOf(today), today);
  return (
    rows
      .filter((r) => r.project_id === projectId)
      .reduce((s, r) => s + (r.active_ms ?? 0), 0) / 60000
  );
}

/**
 * 候选池：
 * - 主线只有"这周还没到周底线"才进池；达标就退出
 * - 自由项目全部进池
 * - 池空时才翻 Maybe
 */
export async function offerPool(
  projects: Project[],
  today: string
): Promise<{ pool: Project[]; mainline: Project | undefined; mainlineLeft: number }> {
  const mainline = projects.find((p) => p.category === "mainline");
  let mainlineLeft = 0;
  if (mainline && mainline.weekly_floor) {
    const done = await weekMinutes(mainline.id, today);
    mainlineLeft = Math.max(0, mainline.weekly_floor * 60 - done);
  }
  const eligible = !!(mainline && mainline.weekly_floor && mainlineLeft > 0);

  let pool = projects.filter((p) => p.category === "free");
  if (mainline && eligible) pool = [mainline, ...pool];
  if (pool.length === 0) pool = projects.filter((p) => p.category === "maybe");
  return { pool, mainline, mainlineLeft };
}

export function reasonFor(
  p: Project,
  lastDone: Record<number, string>,
  mainline: Project | undefined,
  mainlineLeft: number
): string {
  if (mainline && p.id === mainline.id && mainlineLeft > 0) {
    return `这周还差 ${fmtMin(mainlineLeft)}，到你自己定的底线`;
  }
  const iso = lastDone[p.id];
  if (!iso) return "还没开始过；你把它放进了想做的事里";
  const days = (Date.now() - new Date(iso).getTime()) / 86400000;
  if (days < 1) return "刚刚才做过一小段";
  return `上次做它是 ${Math.floor(days)} 天前`;
}

/**
 * 派工：按最近一段时间的记录来挑，而不是"主线永远优先"。
 *
 * 1. 主线只有这周没到周底线才在候选里；达标就完全不出现
 * 2. 主线没达标时，按"多久没做主线"决定它出现的概率：
 *    刚做过 ≈ 0.05，做过 1 天 ≈ 0.11，一周以上 ≈ 0.8
 *    从没做过按 7 天算
 * 3. 剩下的概率在自由项目里按新鲜度挑（越久没做权重越高，没做过按 7 天）
 * 4. 自由池空时才翻 Maybe
 */
export async function pickOffer(
  projects: Project[],
  today: string,
  lastNote: (id: number) => Promise<string | null>,
  lastDone: Record<number, string>
): Promise<Offer | null> {
  if (projects.length === 0) return null;

  const { pool, mainline, mainlineLeft } = await offerPool(projects, today);
  if (pool.length === 0) return null;

  const now = Date.now();
  const daysOf = (id: number): number => {
    const iso = lastDone[id];
    if (!iso) return 7;
    return Math.max(0, (now - new Date(iso).getTime()) / 86400000);
  };

  let chosen: Project;
  if (mainline && pool.includes(mainline)) {
    const freePool = pool.filter((p) => p.id !== mainline.id);
    const d = Math.min(7, daysOf(mainline.id));
    const pMain = freePool.length === 0 ? 1 : Math.min(0.8, Math.max(0.05, (d / 7) * 0.8));
    if (Math.random() < pMain) {
      chosen = mainline;
    } else {
      chosen = weightedPick(freePool.length ? freePool : pool, daysOf);
    }
  } else {
    chosen = weightedPick(pool, daysOf);
  }

  return {
    project: chosen,
    step: (await lastNote(chosen.id)) ?? "先挑一处今天愿意动手的地方",
    reason: reasonFor(chosen, lastDone, mainline, mainlineLeft),
    estimate: chosen.default_min ?? 20,
  };
}

function weightedPick(list: Project[], daysOf: (id: number) => number): Project {
  const items = list.map((p) => ({
    p,
    w: Math.min(7, Math.max(0.2, daysOf(p.id))),
  }));
  const total = items.reduce((s, x) => s + x.w, 0);
  let r = Math.random() * total;
  for (const x of items) {
    r -= x.w;
    if (r <= 0) return x.p;
  }
  return items[items.length - 1].p;
}
