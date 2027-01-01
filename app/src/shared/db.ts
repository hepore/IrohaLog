import Database from "@tauri-apps/plugin-sql";

export type Category = "mainline" | "free" | "maybe";

export interface Project {
  id: number;
  category: Category;
  name: string;
  color: string;
  priority: number;
  total_hours: number | null;
  weekly_floor: number | null;
  default_min: number | null;
  status: string;
  created_at: string;
  completed_at: string | null;
}

export interface Segment {
  id: number;
  day_key: string;
  project_id: number | null;
  project: string;
  started_at: string;
  ended_at: string | null;
  active_ms: number;
  note: string | null;
  kind: string;
  heartbeat_at?: string | null;
}

let dbPromise: Promise<Database> | null = null;

export function getDb(): Promise<Database> {
  if (!dbPromise) dbPromise = init();
  return dbPromise;
}

async function init(): Promise<Database> {
  const db = await Database.load("sqlite:irohalog.db");

  await db.execute(`CREATE TABLE IF NOT EXISTS project (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    category TEXT NOT NULL,
    name TEXT NOT NULL,
    color TEXT NOT NULL DEFAULT '#FF6B6B',
    priority INTEGER NOT NULL DEFAULT 0,
    total_hours REAL,
    weekly_floor REAL,
    default_min INTEGER,
    status TEXT NOT NULL DEFAULT 'active',
    created_at TEXT NOT NULL
  )`);

  await db.execute(`CREATE TABLE IF NOT EXISTS segment (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    day_key TEXT NOT NULL,
    project_id INTEGER,
    project TEXT NOT NULL,
    started_at TEXT NOT NULL,
    ended_at TEXT,
    active_ms INTEGER NOT NULL DEFAULT 0,
    note TEXT,
    source TEXT NOT NULL DEFAULT 'timer',
    kind TEXT NOT NULL DEFAULT 'free'
  )`);

  await db.execute(`CREATE TABLE IF NOT EXISTS app_state (
    key TEXT PRIMARY KEY,
    value TEXT NOT NULL
  )`);

  await db.execute(`CREATE TABLE IF NOT EXISTS day_note (
    day_key TEXT PRIMARY KEY,
    one_line TEXT
  )`);

  // 老库升级：早期版本没有 project_id
  const cols = await db.select<{ name: string }[]>("PRAGMA table_info(segment)");
  if (!cols.some((c) => c.name === "project_id")) {
    await db.execute("ALTER TABLE segment ADD COLUMN project_id INTEGER");
  }

  // 老库升级：完成时间
  const pcols = await db.select<{ name: string }[]>("PRAGMA table_info(project)");
  if (!pcols.some((c) => c.name === "completed_at")) {
    await db.execute("ALTER TABLE project ADD COLUMN completed_at TEXT");
  }

  // 老库升级：心跳时间（断电/强制关机后用来收尾）
  if (!cols.some((c) => c.name === "heartbeat_at")) {
    await db.execute("ALTER TABLE segment ADD COLUMN heartbeat_at TEXT");
  }

  // 一次性把旧默认调色板里的项目换成新亮色调色板（自定义颜色不动）
  const migrated = await db.select<{ value: string }[]>(
    "SELECT value FROM app_state WHERE key = 'palette_v2'"
  );
  if (migrated.length === 0) {
    for (let i = 0; i < OLD_COLORS.length && i < COLORS.length; i++) {
      await db.execute("UPDATE project SET color = $1 WHERE color = $2", [COLORS[i], OLD_COLORS[i]]);
    }
    await db.execute("INSERT INTO app_state(key, value) VALUES('palette_v2', '1')");
  }

  return db;
}

/* ---------- 项目 ---------- */

const COLORS = ["#FF6B6B", "#4DABF7", "#FFA94D", "#51CF66", "#9775FA", "#F783AC"];

/** 旧（偏暗）调色板 → 新（亮色）调色板，用于一次性迁移 */
const OLD_COLORS = ["#C85F55", "#627F8C", "#B38A58", "#6E8B6A", "#8A6E9C", "#3F4A5A"];

export function colorAt(i: number): string {
  return COLORS[i % COLORS.length];
}

export const PALETTE = COLORS;

export async function listProjects(): Promise<Project[]> {
  const db = await getDb();
  return db.select<Project[]>(
    "SELECT * FROM project WHERE status = 'active' ORDER BY CASE category WHEN 'mainline' THEN 0 WHEN 'free' THEN 1 ELSE 2 END, priority DESC, id"
  );
}

export async function createProject(input: {
  category: Category;
  name: string;
  color?: string;
  total_hours?: number | null;
  weekly_floor?: number | null;
  default_min?: number | null;
}): Promise<void> {
  const db = await getDb();
  await db.execute(
    `INSERT INTO project (category, name, color, total_hours, weekly_floor, default_min, created_at)
     VALUES ($1, $2, $3, $4, $5, $6, $7)`,
    [
      input.category,
      input.name.trim(),
      input.color ?? colorAt(Math.floor(Math.random() * COLORS.length)),
      input.total_hours ?? null,
      input.weekly_floor ?? null,
      input.default_min ?? null,
      new Date().toISOString(),
    ]
  );
}

export async function updateProject(p: Project): Promise<void> {
  const db = await getDb();
  await db.execute(
    `UPDATE project SET name = $1, color = $2, total_hours = $3, weekly_floor = $4, default_min = $5, category = $6 WHERE id = $7`,
    [p.name.trim(), p.color, p.total_hours, p.weekly_floor, p.default_min, p.category, p.id]
  );
}

export async function archiveProject(id: number): Promise<void> {
  const db = await getDb();
  await db.execute("UPDATE project SET status = 'archived' WHERE id = $1", [id]);
}

/** 手动完结：不再参与派工，进「已完成」 */
export async function completeProject(id: number): Promise<void> {
  const db = await getDb();
  await db.execute("UPDATE project SET status = 'done', completed_at = $1 WHERE id = $2", [
    new Date().toISOString(),
    id,
  ]);
}

export async function reopenProject(id: number): Promise<void> {
  const db = await getDb();
  await db.execute("UPDATE project SET status = 'active', completed_at = NULL WHERE id = $1", [id]);
}

export async function listDoneProjects(): Promise<Project[]> {
  const db = await getDb();
  return db.select<Project[]>(
    "SELECT * FROM project WHERE status = 'done' ORDER BY completed_at DESC, id DESC"
  );
}

/** 所有项目（含已完结），主要给日历取颜色用 */
export async function listAllProjects(): Promise<Project[]> {
  const db = await getDb();
  return db.select<Project[]>("SELECT * FROM project ORDER BY id");
}

export async function countActiveMainline(): Promise<number> {
  const db = await getDb();
  const rows = await db.select<{ n: number }[]>(
    "SELECT COUNT(*) AS n FROM project WHERE status = 'active' AND category = 'mainline'"
  );
  return rows.length ? rows[0].n : 0;
}

/* ---------- 状态 ---------- */

export async function getState(key: string): Promise<string | null> {
  const db = await getDb();
  const rows = await db.select<{ value: string }[]>("SELECT value FROM app_state WHERE key = $1", [key]);
  return rows.length ? rows[0].value : null;
}

export async function setState(key: string, value: string): Promise<void> {
  const db = await getDb();
  await db.execute(
    "INSERT INTO app_state(key, value) VALUES ($1, $2) ON CONFLICT(key) DO UPDATE SET value = $2",
    [key, value]
  );
}

export async function getAllState(): Promise<Record<string, string>> {
  const db = await getDb();
  const rows = await db.select<{ key: string; value: string }[]>("SELECT key, value FROM app_state");
  const out: Record<string, string> = {};
  for (const r of rows) out[r.key] = r.value;
  return out;
}

/* ---------- 时段 ---------- */

export async function startSegment(project: Project): Promise<number> {
  const db = await getDb();
  const now = new Date();
  const res = await db.execute(
    `INSERT INTO segment (day_key, project_id, project, started_at, active_ms, kind, source, heartbeat_at)
     VALUES ($1, $2, $3, $4, 0, $5, 'timer', $6)`,
    [dayKey(now), project.id, project.name, now.toISOString(), project.category, now.toISOString()]
  );
  return Number(res.lastInsertId);
}

/** 计时中心跳：把当前净时长和心跳时间写进库，断电/强制关机也不丢 */
export async function heartbeatSegment(id: number, activeMs: number): Promise<void> {
  const db = await getDb();
  await db.execute("UPDATE segment SET active_ms = $1, heartbeat_at = $2 WHERE id = $3", [
    activeMs,
    new Date().toISOString(),
    id,
  ]);
}

export async function finishSegment(id: number, activeMs: number, note: string): Promise<void> {
  const db = await getDb();
  const now = new Date().toISOString();
  await db.execute(
    "UPDATE segment SET ended_at = $1, active_ms = $2, note = $3, heartbeat_at = $1 WHERE id = $4",
    [now, activeMs, note, id]
  );
}

/** 启动时收尾：上次没正常结束的段，用最后的心跳时间作为结束时间，保留已记录的净时长 */
export async function recoverDanglingSegments(): Promise<Segment[]> {
  const db = await getDb();
  const rows = await db.select<Segment[]>("SELECT * FROM segment WHERE ended_at IS NULL");
  for (const r of rows) {
    const end = r.heartbeat_at ?? r.started_at;
    await db.execute("UPDATE segment SET ended_at = $1 WHERE id = $2", [end, r.id]);
  }
  return rows;
}

export async function segmentsBetween(fromDay: string, toDay: string): Promise<Segment[]> {
  const db = await getDb();
  return db.select<Segment[]>(
    "SELECT * FROM segment WHERE day_key >= $1 AND day_key <= $2 ORDER BY started_at",
    [fromDay, toDay]
  );
}

export async function lastNoteOf(projectId: number): Promise<string | null> {
  const db = await getDb();
  const rows = await db.select<{ note: string }[]>(
    "SELECT note FROM segment WHERE project_id = $1 AND note IS NOT NULL AND note <> '' ORDER BY started_at DESC LIMIT 1",
    [projectId]
  );
  return rows.length ? rows[0].note : null;
}

/** 每个项目最近一次被做的开始时间（ISO），没有做过的不出现在表里 */
export async function lastDoneMap(): Promise<Record<number, string>> {
  const db = await getDb();
  const rows = await db.select<{ project_id: number; last: string }[]>(
    "SELECT project_id, MAX(started_at) AS last FROM segment WHERE project_id IS NOT NULL GROUP BY project_id"
  );
  const out: Record<number, string> = {};
  for (const r of rows) out[r.project_id] = r.last;
  return out;
}

/* ---------- 日期 ---------- */

export function ymd(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

export function dayKey(input: Date): string {
  const t = new Date(input);
  if (t.getHours() < 4) t.setDate(t.getDate() - 1);
  return ymd(t);
}

export function addDays(key: string, n: number): string {
  const d = new Date(`${key}T12:00:00`);
  d.setDate(d.getDate() + n);
  return ymd(d);
}

export function mondayOf(key: string): string {
  const d = new Date(`${key}T12:00:00`);
  const dow = (d.getDay() + 6) % 7; // 周一 = 0
  d.setDate(d.getDate() - dow);
  return ymd(d);
}

export function daysBetween(a: string, b: string): number {
  const da = new Date(`${a}T12:00:00`).getTime();
  const db = new Date(`${b}T12:00:00`).getTime();
  return Math.round((db - da) / 86400000);
}
