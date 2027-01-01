<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import {
  addDays,
  dayKey,
  listAllProjects,
  mondayOf,
  segmentsBetween,
  ymd,
  type Project,
  type Segment,
} from "../shared/db";

type Mode = "day" | "week" | "month";

interface Slice {
  key: string;
  name: string;
  color: string;
  ms: number;
}

const mode = ref<Mode>("day");
const cursor = ref(dayKey(new Date()));
const segments = ref<Segment[]>([]);
const projMap = ref<Record<number, Project>>({});
const loading = ref(true);
const error = ref("");

const DOW = ["一", "二", "三", "四", "五", "六", "日"];

async function reload() {
  loading.value = true;
  error.value = "";
  try {
    const projects = await listAllProjects();
    const map: Record<number, Project> = {};
    for (const p of projects) map[p.id] = p;
    projMap.value = map;

    if (mode.value === "day") {
      segments.value = await segmentsBetween(cursor.value, cursor.value);
    } else if (mode.value === "week") {
      const mon = mondayOf(cursor.value);
      segments.value = await segmentsBetween(mon, addDays(mon, 6));
    } else {
      const first = `${cursor.value.slice(0, 7)}-01`;
      const start = mondayOf(first);
      segments.value = await segmentsBetween(start, addDays(start, 41));
    }
  } catch (e) {
    segments.value = [];
    error.value = `日历读取失败：${String((e as Error)?.message ?? e)}`;
  } finally {
    loading.value = false;
  }
}

onMounted(reload);

function setMode(m: Mode) {
  mode.value = m;
  void reload();
}

function shift(n: number) {
  if (mode.value === "day") cursor.value = addDays(cursor.value, n);
  else if (mode.value === "week") cursor.value = addDays(cursor.value, n * 7);
  else {
    const d = new Date(`${cursor.value.slice(0, 7)}-01T12:00:00`);
    d.setMonth(d.getMonth() + n);
    cursor.value = ymd(d);
  }
  void reload();
}

function toToday() {
  cursor.value = dayKey(new Date());
  void reload();
}

/* ---------- 通用 ---------- */

function fmtDur(ms: number): string {
  const min = Math.round(ms / 60000);
  if (min < 1) return "不到 1 分钟";
  if (min < 60) return `${min} 分钟`;
  const h = Math.floor(min / 60);
  const m = min % 60;
  return m ? `${h} 小时 ${m} 分` : `${h} 小时`;
}

function shortDur(ms: number): string {
  const min = Math.round(ms / 60000);
  if (min < 60) return `${min}分`;
  const h = min / 60;
  return `${h >= 10 ? Math.round(h) : h.toFixed(1)}h`;
}

function colorOf(pid: number | null): string {
  if (pid == null) return "#9aa3ad";
  return projMap.value[pid]?.color ?? "#8a867c";
}

function nameOf(s: Segment): string {
  if (s.project_id == null) return "临时";
  return projMap.value[s.project_id]?.name ?? s.project;
}

/** 把一天的时段聚合成"项目 → 时长"，按长的在前 */
function slicesOf(daySegs: Segment[]): Slice[] {
  const map = new Map<string, Slice>();
  for (const s of daySegs) {
    const key = s.project_id == null ? "temp" : String(s.project_id);
    const cur =
      map.get(key) ??
      ({ key, name: nameOf(s), color: colorOf(s.project_id), ms: 0 } as Slice);
    cur.ms += s.active_ms ?? 0;
    map.set(key, cur);
  }
  return [...map.values()].filter((x) => x.ms > 0).sort((a, b) => b.ms - a.ms);
}

function totalOf(segs: Segment[]): number {
  return segs.reduce((s, r) => s + (r.active_ms ?? 0), 0);
}

/* ---------- 图例 ---------- */

const legend = computed(() => {
  const map = new Map<string, Slice>();
  for (const s of segments.value) {
    const key = s.project_id == null ? "temp" : String(s.project_id);
    const cur =
      map.get(key) ??
      ({ key, name: nameOf(s), color: colorOf(s.project_id), ms: 0 } as Slice);
    cur.ms += s.active_ms ?? 0;
    map.set(key, cur);
  }
  return [...map.values()].filter((x) => x.ms > 0).sort((a, b) => b.ms - a.ms);
});

/* ---------- 标题 ---------- */

const title = computed(() => {
  const d = new Date(`${cursor.value}T12:00:00`);
  if (mode.value === "day") {
    return `${d.getFullYear()} 年 ${d.getMonth() + 1} 月 ${d.getDate()} 日 · 周${DOW[(d.getDay() + 6) % 7]}`;
  }
  if (mode.value === "week") {
    const mon = mondayOf(cursor.value);
    const sun = addDays(mon, 6);
    return `${mon.slice(5).replace("-", "/")} – ${sun.slice(5).replace("-", "/")}`;
  }
  return `${d.getFullYear()} 年 ${d.getMonth() + 1} 月`;
});

/* ---------- 日视图 ---------- */

function hhmm(iso: string): string {
  const d = new Date(iso);
  return `${String(d.getHours()).padStart(2, "0")}:${String(d.getMinutes()).padStart(2, "0")}`;
}

const dayRows = computed(() =>
  segments.value.map((s) => ({
    id: s.id,
    time: hhmm(s.started_at),
    name: nameOf(s),
    dur: fmtDur(s.active_ms ?? 0),
    note: s.note ?? "",
    color: colorOf(s.project_id),
  }))
);

const dayTotal = computed(() => totalOf(segments.value));

/* ---------- 周视图 ---------- */

const WEEK_H = 672; // 24h × 28px

const weekCols = computed(() =>
  Array.from({ length: 7 }, (_, i) => {
    const key = addDays(mondayOf(cursor.value), i);
    const daySegs = segments.value.filter((s) => s.day_key === key);
    return {
      key,
      label: `周${DOW[i]}`,
      date: Number(key.slice(8)),
      isToday: key === dayKey(new Date()),
      total: totalOf(daySegs),
      stack: slicesOf(daySegs),
      blocks: daySegs.map((s) => {
        const d = new Date(s.started_at);
        const startMin = d.getHours() * 60 + d.getMinutes();
        const durMin = Math.max(4, Math.round((s.active_ms ?? 0) / 60000));
        const height = Math.max(6, (durMin / 1440) * WEEK_H);
        return {
          id: s.id,
          top: (startMin / 1440) * WEEK_H,
          height,
          color: colorOf(s.project_id),
          label: nameOf(s),
          time: hhmm(s.started_at),
          dur: shortDur(s.active_ms ?? 0),
          showLabel: height >= 15,
        };
      }),
    };
  })
);

/* ---------- 月视图 ---------- */

const monthCells = computed(() => {
  const first = `${cursor.value.slice(0, 7)}-01`;
  const start = mondayOf(first);
  const monthPrefix = cursor.value.slice(0, 7);
  return Array.from({ length: 42 }, (_, i) => {
    const key = addDays(start, i);
    const daySegs = segments.value.filter((s) => s.day_key === key);
    const stack = slicesOf(daySegs);
    const total = totalOf(daySegs);
    return {
      key,
      date: Number(key.slice(8)),
      inMonth: key.startsWith(monthPrefix),
      isToday: key === dayKey(new Date()),
      total,
      stack,
      title: stack.length
        ? stack.map((s) => `${s.name} ${fmtDur(s.ms)}`).join(" · ")
        : "空着",
    };
  });
});

function gotoDay(key: string) {
  cursor.value = key;
  mode.value = "day";
  void reload();
}
</script>

<template>
  <div class="wrap">
    <header class="head">
      <div class="modes">
        <button :class="{ on: mode === 'day' }" @click="setMode('day')">日</button>
        <button :class="{ on: mode === 'week' }" @click="setMode('week')">周</button>
        <button :class="{ on: mode === 'month' }" @click="setMode('month')">月</button>
      </div>
      <div class="nav">
        <button class="arrow" @click="shift(-1)">‹</button>
        <span class="title">{{ title }}</span>
        <button class="arrow" @click="shift(1)">›</button>
      </div>
      <button class="today" @click="toToday">今天</button>
    </header>

    <div class="legend" v-if="legend.length">
      <span v-for="p in legend" :key="p.key" class="lg">
        <i :style="{ background: p.color }" />{{ p.name }}
      </span>
    </div>

    <div v-if="loading" class="empty">读取中…</div>
    <div v-else-if="error" class="empty error">{{ error }}</div>

    <!-- 日 -->
    <template v-else-if="mode === 'day'">
      <div v-if="dayRows.length === 0" class="empty">这一天什么都没有。空白也是合法的。</div>
      <div v-else class="day-list">
        <div v-for="r in dayRows" :key="r.id" class="day-row">
          <span class="time">{{ r.time }}</span>
          <span class="bar" :style="{ background: r.color }" />
          <span class="pname">{{ r.name }}</span>
          <span class="dur">{{ r.dur }}</span>
          <div v-if="r.note" class="note">「{{ r.note }}」</div>
        </div>
        <div class="total">累计 {{ fmtDur(dayTotal) }}</div>
      </div>
    </template>

    <!-- 周 -->
    <template v-else-if="mode === 'week'">
      <div class="week">
        <div class="week-head">
          <div class="gutter" />
          <div v-for="c in weekCols" :key="c.key" class="col-head" :class="{ today: c.isToday }">
            <div class="ch-top">周{{ DOW[weekCols.indexOf(c)] }} <b>{{ c.date }}</b></div>
            <div class="ch-meta">
              <template v-if="c.total">{{ shortDur(c.total) }}</template>
              <template v-else>—</template>
            </div>
            <div class="stack thin" v-if="c.total">
              <span
                v-for="s in c.stack"
                :key="s.key"
                :style="{ background: s.color, flexGrow: s.ms }"
                :title="`${s.name} ${fmtDur(s.ms)}`"
              />
            </div>
          </div>
        </div>
        <div class="week-body">
          <div class="gutter">
            <div v-for="h in 24" :key="h" class="hour">{{ h - 1 }}</div>
          </div>
          <div v-for="c in weekCols" :key="c.key" class="col" :class="{ today: c.isToday }">
            <div v-for="h in 24" :key="h" class="cell" />
            <div
              v-for="b in c.blocks"
              :key="b.id"
              class="block"
              :style="{
                top: b.top + 'px',
                height: b.height + 'px',
                background: b.color + '2E',
                borderLeftColor: b.color,
              }"
              :title="`${b.label} · ${b.time} · ${b.dur}`"
            >
              <span v-if="b.showLabel">{{ b.label }}</span>
            </div>
          </div>
        </div>
        <div class="week-foot">
          <span class="foot-label">本周</span>
          <span>{{ shortDur(totalOf(segments)) }}</span>
          <div class="stack foot-stack" v-if="totalOf(segments) > 0">
            <span
              v-for="s in slicesOf(segments)"
              :key="s.key"
              :style="{ background: s.color, flexGrow: s.ms }"
              :title="`${s.name} ${fmtDur(s.ms)}`"
            />
          </div>
        </div>
      </div>
    </template>

    <!-- 月 -->
    <template v-else>
      <div class="month-head">
        <div v-for="d in DOW" :key="d" class="mh">周{{ d }}</div>
      </div>
      <div class="month">
        <button
          v-for="c in monthCells"
          :key="c.key"
          class="mcell"
          :class="{ out: !c.inMonth, today: c.isToday }"
          :title="c.title"
          @click="gotoDay(c.key)"
        >
          <span class="mdate">{{ c.date }}</span>
          <span v-if="c.total" class="mtotal">{{ shortDur(c.total) }}</span>
          <span v-if="c.total" class="stack mstack">
            <span
              v-for="s in c.stack"
              :key="s.key"
              :style="{ background: s.color, flexGrow: s.ms }"
            />
          </span>
        </button>
      </div>
    </template>
  </div>
</template>

<style scoped>
.wrap {
  max-width: 900px;
  margin: 0 auto;
}

.head {
  display: flex;
  align-items: center;
  gap: 14px;
  margin-bottom: 12px;
}

.modes {
  display: flex;
  border: 1px solid #e3dac7;
  border-radius: 8px;
  overflow: hidden;
}

.modes button {
  font-family: inherit;
  font-size: 12px;
  padding: 6px 14px;
  border: none;
  border-right: 1px solid #e3dac7;
  background: #fff;
  color: #78746b;
  cursor: pointer;
}

.modes button:last-child {
  border-right: none;
}

.modes button.on {
  background: #202a35;
  color: #fbf7ef;
}

.nav {
  display: flex;
  align-items: center;
  gap: 8px;
  margin-left: auto;
}

.arrow {
  width: 24px;
  height: 24px;
  border-radius: 6px;
  border: 1px solid #e3dac7;
  background: #fff;
  color: #202a35;
  cursor: pointer;
  line-height: 1;
}

.title {
  font-size: 13px;
  font-weight: 600;
  min-width: 180px;
  text-align: center;
}

.today {
  font-family: inherit;
  font-size: 11.5px;
  padding: 5px 12px;
  border-radius: 7px;
  border: 1px solid rgba(32, 42, 53, 0.25);
  background: transparent;
  color: #202a35;
  cursor: pointer;
}

/* 图例 */
.legend {
  display: flex;
  flex-wrap: wrap;
  gap: 6px 14px;
  margin-bottom: 12px;
}

.lg {
  display: inline-flex;
  align-items: center;
  gap: 6px;
  font-size: 11.5px;
  color: #78746b;
}

.lg i {
  width: 9px;
  height: 9px;
  border-radius: 3px;
}

/* 堆叠条 */
.stack {
  display: flex;
  gap: 1px;
  height: 6px;
  border-radius: 3px;
  overflow: hidden;
  background: rgba(32, 42, 53, 0.06);
}

.stack > span {
  display: block;
  height: 100%;
  min-width: 2px;
}

.stack.thin {
  height: 3px;
  border-radius: 2px;
}

.empty {
  font-size: 12.5px;
  color: #8a867c;
  padding: 8px 0;
}

.empty.error {
  color: #ff6b6b;
}

/* 日 */
.day-list {
  border: 1px solid #e3dac7;
  border-radius: 12px;
  background: #fff;
  padding: 14px 18px;
}

.day-row {
  display: grid;
  grid-template-columns: 52px 4px 1fr auto;
  gap: 10px;
  align-items: center;
  padding: 8px 0;
  border-bottom: 1px dashed #f0e9dc;
}

.day-row:last-of-type {
  border-bottom: none;
}

.time {
  font-size: 11.5px;
  color: #8a867c;
}

.bar {
  width: 4px;
  height: 18px;
  border-radius: 2px;
}

.pname {
  font-size: 13px;
}

.dur {
  font-size: 11.5px;
  color: #78746b;
}

.note {
  grid-column: 3 / span 2;
  font-size: 11.5px;
  color: #8a867c;
  margin-top: 2px;
}

.total {
  text-align: right;
  font-size: 11.5px;
  color: #78746b;
  margin-top: 10px;
}

/* 周 */
.week {
  border: 1px solid #e3dac7;
  border-radius: 12px;
  background: #fff;
  padding: 10px 12px 8px;
}

.week-head {
  display: grid;
  grid-template-columns: 32px repeat(7, 1fr);
  gap: 4px;
  margin-bottom: 6px;
}

.col-head {
  padding: 4px 6px 6px;
  border-radius: 7px;
}

.col-head.today {
  background: rgba(255, 107, 107, 0.09);
}

.ch-top {
  font-size: 11px;
  color: #8a867c;
  white-space: nowrap;
}

.ch-top b {
  font-size: 12.5px;
  color: #202a35;
  margin-left: 2px;
}

.col-head.today .ch-top,
.col-head.today .ch-top b {
  color: #ff6b6b;
}

.ch-meta {
  font-size: 10.5px;
  color: #a09a8e;
  margin: 1px 0 4px;
}

.week-body {
  display: grid;
  grid-template-columns: 32px repeat(7, 1fr);
  gap: 4px;
  height: 672px;
}

.gutter {
  display: flex;
  flex-direction: column;
}

.hour {
  height: 28px;
  font-size: 9.5px;
  color: #b3ada1;
  text-align: right;
  padding-right: 4px;
  transform: translateY(-6px);
}

.col {
  position: relative;
  border-left: 1px solid #f0e9dc;
}

.col.today {
  background: rgba(255, 107, 107, 0.035);
}

.cell {
  height: 28px;
  border-bottom: 1px solid #f6f1e6;
}

.block {
  position: absolute;
  left: 2px;
  right: 2px;
  border-left: 3px solid;
  border-radius: 3px;
  padding: 1px 4px;
  overflow: hidden;
  white-space: nowrap;
  text-overflow: ellipsis;
  font-size: 9px;
  line-height: 1.35;
  color: #202a35;
}

.week-foot {
  display: flex;
  align-items: center;
  gap: 8px;
  padding: 8px 4px 2px;
  border-top: 1px solid #f0e9dc;
  margin-top: 6px;
  font-size: 11px;
  color: #78746b;
}

.foot-label {
  color: #a09a8e;
}

.foot-stack {
  flex: 1 1 auto;
  max-width: 260px;
}

/* 月 */
.month-head {
  display: grid;
  grid-template-columns: repeat(7, 1fr);
  gap: 6px;
  margin-bottom: 6px;
}

.mh {
  font-size: 11px;
  color: #8a867c;
  text-align: center;
}

.month {
  display: grid;
  grid-template-columns: repeat(7, 1fr);
  gap: 6px;
}

.mcell {
  position: relative;
  height: 82px;
  border: 1px solid #eee6d8;
  border-radius: 9px;
  background: #fff;
  cursor: pointer;
  font-family: inherit;
  padding: 0;
  overflow: hidden;
  text-align: left;
}

.mcell:hover {
  border-color: #d8cdb8;
}

.mcell.out {
  opacity: 0.4;
}

.mcell.today {
  border-color: #ff6b6b;
  box-shadow: inset 0 0 0 1px rgba(255, 107, 107, 0.2);
}

.mdate {
  position: absolute;
  left: 7px;
  top: 5px;
  font-size: 11px;
  color: #202a35;
}

.mtotal {
  position: absolute;
  right: 7px;
  top: 5px;
  font-size: 10px;
  color: #a09a8e;
}

.mstack {
  position: absolute;
  left: 6px;
  right: 6px;
  bottom: 6px;
}
</style>
