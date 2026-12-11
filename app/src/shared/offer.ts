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
  return rows
    .filter((r) => r.project_id === projectId)
    .reduce((s, r) => s + (r.active_ms ?? 0), 0) / 60000;
}

/** 派工顺序：主线未达周底线 → 自由/Maybe → 无事可做 */
export async function pickOffer(
  projects: Project[],
  today: string,
  lastNote: (id: number) => Promise<string | null>
): Promise<Offer | null> {
  if (projects.length === 0) return null;

  const mainline = projects.find((p) => p.category === "mainline");
  if (mainline && mainline.weekly_floor) {
    const done = await weekMinutes(mainline.id, today);
    const floor = mainline.weekly_floor * 60;
    if (done < floor) {
      const left = Math.max(1, Math.round(floor - done));
      return {
        project: mainline,
        step: (await lastNote(mainline.id)) ?? "先挑一处今天愿意动手的地方",
        reason: `这周还差 ${fmtMin(left)}，到你自己定的底线`,
        estimate: mainline.default_min ?? 40,
      };
    }
  }

  const others = projects.filter((p) => p.category !== "mainline");
  if (others.length) {
    const pick = others[0];
    return {
      project: pick,
      step: (await lastNote(pick.id)) ?? "先挑一处今天愿意动手的地方",
      reason: "你把它放进了想做的事里",
      estimate: pick.default_min ?? 20,
    };
  }

  return null;
}
