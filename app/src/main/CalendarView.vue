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

const mode = ref<Mode>("day");
const cursor = ref(dayKey(new Date()));
const segments = ref<Segment[]>([]);
const colorOf = ref<Record<number, string>>({});
const loading = ref(true);

const DOW = ["一", "二", "三", "四", "五", "六", "日"];

async function reload() {
  loading.value = true;
  const projects: Project[] = await listAllProjects();
  const map: Record<number, string> = {};
  for (const p of projects) map[p.id] = p.color;
  colorOf.value = map;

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
  loading.value = false;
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

function fmtDur(ms: number): string {
  const min = Math.round(ms / 60000);
  if (min < 1) return "不到 1 分钟";
  if (min < 60) return `${min} 分钟`;
  const h = Math.floor(min / 60);
  const m = min % 60;
  return m ? `${h} 小时 ${m} 分` : `${h} 小时`;
}

const dayTotal = computed(() => segments.value.reduce((s, r) => s + (r.active_ms ?? 0), 0));

const dayRows = computed(() =>
  segments.value.map((s) => ({
    id: s.id,
    time: hhmm(s.started_at),
    name: s.project,
    dur: fmtDur(s.active_ms ?? 0),
    note: s.note ?? "",
    color: s.project_id != null ? colorOf.value[s.project_id] ?? "#8a867c" : "#8a867c",
  }))
);

/* ---------- 周视图 ---------- */

const WEEK_H = 672; // 24h * 28px
const weekStart = computed(() => mondayOf(cursor.value));

const weekCols = computed(() =>
  Array.from({ length: 7 }, (_, i) => {
    const key = addDays(weekStart.value, i);
    return {
      key,
      label: `周${DOW[i]}`,
      date: Number(key.slice(8)),
      isToday: key === dayKey(new Date()),
      blocks: segments.value
        .filter((s) => s.day_key === key)
        .map((s) => {
          const d = new Date(s.started_at);
          const startMin = d.getHours() * 60 + d.getMinutes();
          const durMin = Math.max(4, Math.round((s.active_ms ?? 0) / 60000));
          return {
            id: s.id,
            top: (startMin / 1440) * WEEK_H,
            height: Math.max(5, (durMin / 1440) * WEEK_H),
            color: s.project_id != null ? colorOf.value[s.project_id] ?? "#8a867c" : "#8a867c",
            label: s.project,
          };
        }),
    };
  })
);

/* ---------- 月视图 ---------- */

const monthCells = computed(() => {
  const first = `${cursor.value.slice(0, 7)}-01`;
  const start = mondayOf(first);
  const byDay: Record<string, { ms: number; color: string }> = {};
  for (const s of segments.value) {
    const rec = byDay[s.day_key] ?? { ms: 0, color: "#8a867c" };
    rec.ms += s.active_ms ?? 0;
    if ((s.active_ms ?? 0) > 0 && (rec.ms === 0 || true)) {
      rec.color = s.project_id != null ? colorOf.value[s.project_id] ?? "#8a867c" : "#8a867c";
    }
    byDay[s.day_key] = rec;
  }
  const monthPrefix = cursor.value.slice(0, 7);
  return Array.from({ length: 42 }, (_, i) => {
    const key = addDays(start, i);
    const rec = byDay[key];
    const minutes = rec ? rec.ms / 60000 : 0;
    return {
      key,
      date: Number(key.slice(8)),
      inMonth: key.startsWith(monthPrefix),
      isToday: key === dayKey(new Date()),
      minutes,
      color: rec ? rec.color : "#8a867c",
      alpha: Math.min(0.82, minutes / 180),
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

    <div v-if="loading" class="empty">读取中…</div>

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
          <div
            v-for="c in weekCols"
            :key="c.key"
            class="col-head"
            :class="{ today: c.isToday }"
          >
            周{{ DOW[weekCols.indexOf(c)] }} <span class="num">{{ c.date }}</span>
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
              :style="{ top: b.top + 'px', height: b.height + 'px', background: b.color }"
              :title="b.label"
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
          @click="gotoDay(c.key)"
        >
          <span class="mdate">{{ c.date }}</span>
          <span
            v-if="c.minutes > 0"
            class="heat"
            :style="{ background: c.color, opacity: 0.18 + c.alpha * 0.82 }"
          />
          <span v-if="c.minutes >= 1" class="mmins">{{ Math.round(c.minutes) }}′</span>
        </button>
      </div>
    </template>
  </div>
</template>

<style scoped>
.wrap {
  max-width: 900px;
}

.head {
  display: flex;
  align-items: center;
  gap: 14px;
  margin-bottom: 16px;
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

.empty {
  font-size: 12.5px;
  color: #8a867c;
  padding: 8px 0;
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
  padding: 10px 12px 12px;
}

.week-head {
  display: grid;
  grid-template-columns: 32px repeat(7, 1fr);
  gap: 4px;
  margin-bottom: 6px;
}

.col-head {
  font-size: 11px;
  color: #8a867c;
  text-align: center;
  padding: 4px 0;
  border-radius: 6px;
}

.col-head.today {
  background: rgba(200, 95, 85, 0.1);
  color: #c85f55;
  font-weight: 600;
}

.num {
  font-size: 12px;
  color: #202a35;
  margin-left: 2px;
}

.col-head.today .num {
  color: #c85f55;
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
  background: rgba(200, 95, 85, 0.035);
}

.cell {
  height: 28px;
  border-bottom: 1px solid #f6f1e6;
}

.block {
  position: absolute;
  left: 2px;
  right: 2px;
  border-radius: 3px;
  opacity: 0.85;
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
  height: 78px;
  border: 1px solid #eee6d8;
  border-radius: 9px;
  background: #fff;
  cursor: pointer;
  font-family: inherit;
  padding: 0;
  overflow: hidden;
}

.mcell.out {
  opacity: 0.38;
}

.mcell.today {
  border-color: #c85f55;
}

.mdate {
  position: absolute;
  left: 7px;
  top: 5px;
  font-size: 11px;
  color: #202a35;
}

.heat {
  position: absolute;
  inset: 0;
}

.mmins {
  position: absolute;
  right: 7px;
  bottom: 5px;
  font-size: 10px;
  color: #fff;
  mix-blend-mode: normal;
  text-shadow: 0 1px 2px rgba(0, 0, 0, 0.35);
}
</style>
