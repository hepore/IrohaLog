<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { LogicalPosition, LogicalSize } from "@tauri-apps/api/dpi";
import { listen } from "@tauri-apps/api/event";
import Database from "@tauri-apps/plugin-sql";

/* ---------- 常量 ---------- */

const PET_W = 128;
const PET_H = 156;

type Phase = "idle" | "running" | "paused";
type CardKind = "offer" | "picker" | "control" | "note" | "bubble" | "ledger";

const GEOM: Record<CardKind, { w: number; h: number }> = {
  offer: { w: 300, h: 340 },
  picker: { w: 280, h: 300 },
  control: { w: 280, h: 240 },
  note: { w: 300, h: 300 },
  bubble: { w: 290, h: 220 },
  ledger: { w: 470, h: 560 },
};

const projects = [
  { name: "画台灯", step: "先翻到上次那一页", quote: "灯罩左边那道反光太直", est: 20 },
  { name: "那本小说", step: "打开文档，把上一版最后一句读一遍", quote: "这个月想把它压到八万字", est: 40 },
  { name: "练一首老歌", step: "把琴拿出来，调个音", quote: "这首歌副歌一直唱不上去", est: 30 },
];

const ambientLines = [
  "三点了。",
  "外面风挺大的。",
  "这杯茶，我已经续到认不出第一泡了。",
  "……你就这么看着我？",
  "也行吧。反正你开心就好。",
];

const postureLine = "47 分钟了。起来走两步吧，我懒得说你第二次。";

/* ---------- 状态 ---------- */

const phase = ref<Phase>("idle");
const card = ref<CardKind | null>(null);
const cardText = ref("");
const projectIndex = ref(0);
const swapUsed = ref(false);
const elapsedSec = ref(0);
const noteText = ref("");
const bouncing = ref(false);
const posture = ref(false);
const warmth = ref(100);
const fast = ref(false);
const dormant = ref(false);
const geom = ref({ w: GEOM.offer.w, h: GEOM.offer.h });
const ledgerDays = ref<
  { day: string; rows: { id: number; time: string; project: string; dur: string; note: string }[]; total: string }[]
>([]);

const win = getCurrentWindow();

let db: Database | null = null;
const stateCache = new Map<string, string>();

let sessionStart = 0;
let pausedAt = 0;
let pausedTotal = 0;
let heartbeat: number | undefined;
let bubbleTimer: number | undefined;

let nextAmbientAt = 0;
let nextPostureAt = 0;

let savedPos = { x: 0, y: 0 };
let scale = 1;
let expanded = false;
let winQueue: Promise<void> = Promise.resolve();

let pendingRecord:
  | { day: string; start: string; project: string; seconds: number; note: string; kind: string }
  | null = null;

/* ---------- 派生 ---------- */

const project = computed(() => projects[projectIndex.value]);

const clock = computed(() => {
  const m = Math.floor(elapsedSec.value / 60).toString().padStart(2, "0");
  const s = (elapsedSec.value % 60).toString().padStart(2, "0");
  return `${m}:${s}`;
});

function fmtDuration(sec: number): string {
  if (sec < 60) return `${sec} 秒`;
  const m = Math.floor(sec / 60);
  if (m < 60) return `${m} 分钟`;
  return `${Math.floor(m / 60)} 小时 ${m % 60} 分`;
}

const durationText = computed(() => fmtDuration(elapsedSec.value));

/* ---------- 日期（日界 04:00） ---------- */

function ymd(d: Date): string {
  return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
}

function dayKey(input: Date): string {
  const t = new Date(input);
  if (t.getHours() < 4) t.setDate(t.getDate() - 1);
  return ymd(t);
}

function diffDays(a: string, b: string): number {
  const da = new Date(`${a}T12:00:00`).getTime();
  const db2 = new Date(`${b}T12:00:00`).getTime();
  return Math.max(0, Math.round((db2 - da) / 86400000));
}

/* ---------- 数据层 ---------- */

async function openDb() {
  db = await Database.load("sqlite:irohalog.db");
  await db.execute(`CREATE TABLE IF NOT EXISTS segment (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    day_key TEXT NOT NULL,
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
}

async function loadState() {
  if (!db) return;
  const rows = await db.select<{ key: string; value: string }[]>("SELECT key, value FROM app_state");
  for (const r of rows) stateCache.set(r.key, r.value);
}

async function setState(key: string, value: string) {
  stateCache.set(key, value);
  if (!db) return;
  await db.execute(
    "INSERT INTO app_state(key, value) VALUES ($1, $2) ON CONFLICT(key) DO UPDATE SET value = $2",
    [key, value]
  );
}

/* ---------- 亲近度 / 粘人度 ---------- */

function decayDays(): number {
  const c = stateCache.get("clinginess") ?? "normal";
  if (c === "cold") return 4;
  if (c === "clingy") return 21;
  return 10;
}

async function applyDailyDecay() {
  const today = dayKey(new Date());
  const last = stateCache.get("last_day") ?? today;
  if (last === today) return;

  const rate = 100 / decayDays();
  let days = diffDays(last, today);
  let loss = 0;
  if (stateCache.get("last_day_active") === "1" && days >= 1) {
    loss += 2;
    days -= 1;
  }
  loss += days * rate;

  warmth.value = Math.max(0, Math.round(warmth.value - loss));
  dormant.value = warmth.value <= 0;
  await setState("warmth", String(warmth.value));
  await setState("last_day", today);
  await setState("last_day_active", "0");
}

async function touch(delta: number) {
  if (dormant.value && delta > 0) dormant.value = false;
  warmth.value = Math.max(0, Math.min(100, warmth.value + delta));
  await setState("warmth", String(warmth.value));
  await setState("last_day", dayKey(new Date()));
  await setState("last_day_active", "1");
}

/* ---------- 调度参数 ---------- */

function ambientDelayMs(): number {
  if (fast.value) return 15000 + Math.random() * 20000;
  const forced = Number(stateCache.get("ambient_seconds") ?? "0");
  if (forced > 0) return forced * 1000;
  const w = warmth.value;
  let lo = 12 * 60;
  let hi = 20 * 60;
  if (w < 20) {
    lo = 45 * 60;
    hi = 90 * 60;
  } else if (w < 50) {
    lo = 30 * 60;
    hi = 45 * 60;
  } else if (w < 80) {
    lo = 20 * 60;
    hi = 30 * 60;
  }
  return (lo + Math.random() * (hi - lo)) * 1000;
}

function postureDelayMs(): number {
  if (fast.value) return (60 + Math.random() * 30) * 1000;
  const forced = Number(stateCache.get("posture_seconds") ?? "2400");
  const sec = forced > 0 ? forced : 2400;
  return sec * 1000;
}

function scheduleAmbient() {
  nextAmbientAt = Date.now() + ambientDelayMs();
}

function schedulePosture() {
  nextPostureAt = Date.now() + postureDelayMs();
}

/* ---------- 窗口几何 ---------- */

async function logicalPos() {
  const p = await win.outerPosition();
  return { x: p.x / scale, y: p.y / scale };
}

function enqueue(fn: () => Promise<void>) {
  winQueue = winQueue.then(fn).catch(() => {});
}

function setGeoNow(): Promise<void> {
  return (async () => {
    await win.setSize(new LogicalSize(PET_W + geom.value.w, geom.value.h));
    await win.setPosition(
      new LogicalPosition(
        Math.max(0, savedPos.x - geom.value.w),
        Math.max(0, savedPos.y - (geom.value.h - PET_H))
      )
    );
  })();
}

function applyGeometry(kind: CardKind) {
  geom.value = GEOM[kind];
  if (!expanded) {
    expanded = true;
    enqueue(async () => {
      savedPos = await logicalPos();
      await setGeoNow();
    });
  } else {
    enqueue(() => setGeoNow());
  }
}

function collapse() {
  if (!expanded) return;
  expanded = false;
  enqueue(async () => {
    await win.setSize(new LogicalSize(PET_W, PET_H));
    await win.setPosition(new LogicalPosition(savedPos.x, savedPos.y));
  });
}

/* ---------- 卡片 ---------- */

function openCard(kind: CardKind) {
  card.value = kind;
  applyGeometry(kind);
}

function closeCard() {
  if (!card.value) return;
  card.value = null;
  if (bubbleTimer !== undefined) {
    clearTimeout(bubbleTimer);
    bubbleTimer = undefined;
  }
  collapse();
}

function say(text: string, secs = 8) {
  cardText.value = text;
  card.value = "bubble";
  applyGeometry("bubble");
  if (bubbleTimer !== undefined) clearTimeout(bubbleTimer);
  if (secs > 0) {
    bubbleTimer = window.setTimeout(() => {
      if (card.value === "bubble") closeCard();
    }, secs * 1000);
  }
}

/* ---------- 提醒 ---------- */

function canSpeak(): boolean {
  return phase.value === "idle" && card.value === null && !posture.value && !dormant.value;
}

function fireAmbient() {
  if (!canSpeak()) {
    scheduleAmbient();
    return;
  }
  const line = ambientLines[Math.floor(Math.random() * ambientLines.length)];
  say(line, 8);
  scheduleAmbient();
}

function firePosture() {
  posture.value = true;
  nextPostureAt = Number.MAX_SAFE_INTEGER;
  say(postureLine, 0);
}

/* ---------- 交互 ---------- */

let pressed = false;
let dragging = false;
let downX = 0;
let downY = 0;

function onDown(e: MouseEvent) {
  if (e.button !== 0) return;
  pressed = true;
  dragging = false;
  downX = e.clientX;
  downY = e.clientY;
}

function onMove(e: MouseEvent) {
  if (!pressed || dragging) return;
  if (Math.abs(e.clientX - downX) < 4 && Math.abs(e.clientY - downY) < 4) return;
  dragging = true;
  pressed = false;
  void win.startDragging();
}

function onUp() {
  if (!pressed) return;
  pressed = false;
  if (dragging) {
    dragging = false;
    return;
  }
  handleClick();
}

function bounce() {
  bouncing.value = true;
  window.setTimeout(() => (bouncing.value = false), 320);
}

function onRightClick() {
  if (card.value) {
    closeCard();
    return;
  }
  void openLedger();
}

function handleClick() {  void touch(2);
  bounce();

  if (posture.value) {
    posture.value = false;
    closeCard();
    schedulePosture();
    return;
  }
  if (card.value) {
    closeCard();
    return;
  }
  if (phase.value === "idle") {
    swapUsed.value = false;
    openCard("offer");
  } else {
    openCard("control");
  }
}

/* ---------- 派工与计时 ---------- */

function acceptOffer() {
  void touch(4);
  phase.value = "running";
  sessionStart = Date.now();
  pausedTotal = 0;
  elapsedSec.value = 0;
  closeCard();
  say("行，那你去吧。我在这儿。", 5);
  scheduleAmbient();
  schedulePosture();
}

function swapOffer() {
  if (swapUsed.value) return;
  swapUsed.value = true;
  projectIndex.value = (projectIndex.value + 1) % projects.length;
}

function showPicker() {
  openCard("picker");
}

function pick(i: number) {
  projectIndex.value = i;
  openCard("offer");
}

function togglePause() {
  if (phase.value === "running") {
    pausedAt = Date.now();
    phase.value = "paused";
  } else if (phase.value === "paused") {
    pausedTotal += Date.now() - pausedAt;
    phase.value = "running";
  }
}

function endSession() {
  const started = new Date(sessionStart);
  pendingRecord = {
    day: dayKey(started),
    start: started.toISOString(),
    project: project.value.name,
    seconds: elapsedSec.value,
    note: "",
    kind: "free",
  };
  phase.value = "idle";
  noteText.value = "";
  openCard("note");
  scheduleAmbient();
  schedulePosture();
}

async function saveNote(withNote: boolean) {
  void touch(5);
  if (pendingRecord) {
    const rec = pendingRecord;
    if (withNote) rec.note = noteText.value.trim();
    pendingRecord = null;
    if (db) {
      try {
        await db.execute(
          `INSERT INTO segment (day_key, project, started_at, ended_at, active_ms, note, source, kind)
           VALUES ($1, $2, $3, $4, $5, $6, $7, $8)`,
          [
            rec.day,
            rec.project,
            rec.start,
            new Date().toISOString(),
            rec.seconds * 1000,
            rec.note,
            "timer",
            rec.kind,
          ]
        );
      } catch (e) {
        console.error("写入失败", e);
      }
    }
  }
  closeCard();
  say("嗯，不错。记下了。", 5);
}

/* ---------- 账本 ---------- */

async function openLedger() {
  if (!db) return;
  const rows = await db.select<
    { id: number; day_key: string; project: string; started_at: string; active_ms: number; note: string }[]
  >("SELECT id, day_key, project, started_at, active_ms, note FROM segment ORDER BY started_at DESC LIMIT 300");

  const map = new Map<
    string,
    { day: string; rows: { id: number; time: string; project: string; dur: string; note: string }[]; total: string }
  >();
  for (const r of rows) {
    if (!map.has(r.day_key)) map.set(r.day_key, { day: r.day_key, rows: [], total: "" });
    const time = new Date(r.started_at);
    const hh = String(time.getHours()).padStart(2, "0");
    const mm = String(time.getMinutes()).padStart(2, "0");
    map.get(r.day_key)!.rows.push({
      id: r.id,
      time: `${hh}:${mm}`,
      project: r.project,
      dur: fmtDuration(Math.round((r.active_ms ?? 0) / 1000)),
      note: r.note ?? "",
    });
  }
  const days = [...map.values()].sort((a, b) => (a.day < b.day ? 1 : -1));
  for (const d of days) {
    const total = rows
      .filter((r) => r.day_key === d.day)
      .reduce((s, r) => s + Math.round((r.active_ms ?? 0) / 1000), 0);
    d.total = fmtDuration(total);
  }
  ledgerDays.value = days;
  openCard("ledger");
}

/* ---------- 心跳 ---------- */

function tick() {
  if (phase.value === "running") {
    elapsedSec.value = Math.floor((Date.now() - sessionStart - pausedTotal) / 1000);
  }
  const now = Date.now();
  if (!posture.value && now >= nextPostureAt) {
    // 有卡片开着时先不打断，15 秒后再看
    if (card.value === null && phase.value === "idle") {
      firePosture();
    } else {
      nextPostureAt = now + 15000;
    }
  } else if (now >= nextAmbientAt) {
    fireAmbient();
  }
}

/* ---------- 生命周期 ---------- */

let unlistenTray: (() => void) | undefined;

onMounted(async () => {
  try {
    scale = await win.scaleFactor();
    const x = Math.round(window.screen.availWidth - PET_W - 24);
    const y = Math.round(window.screen.availHeight - PET_H - 8);
    savedPos = { x, y };
    await win.setPosition(new LogicalPosition(x, y));
  } catch {
    /* 忽略 */
  }

  try {
    await openDb();
    await loadState();
    warmth.value = Number(stateCache.get("warmth") ?? "100");
    await applyDailyDecay();
    dormant.value = warmth.value <= 0;
  } catch (e) {
    console.error("数据库初始化失败", e);
    say("数据库没起来：" + String((e as Error)?.message ?? e), 20);
  }

  unlistenTray = await listen<string>("tray", (event) => {
    const id = event.payload;
    if (id === "ledger") void openLedger();
    if (id === "fast") {
      fast.value = !fast.value;
      scheduleAmbient();
      schedulePosture();
    }
  });

  document.addEventListener("mousemove", onMove);
  document.addEventListener("mouseup", onUp);

  scheduleAmbient();
  schedulePosture();
  heartbeat = window.setInterval(tick, 1000);
});

onBeforeUnmount(() => {
  document.removeEventListener("mousemove", onMove);
  document.removeEventListener("mouseup", onUp);
  if (heartbeat !== undefined) clearInterval(heartbeat);
  if (bubbleTimer !== undefined) clearTimeout(bubbleTimer);
  if (unlistenTray) unlistenTray();
});
</script>

<template>
  <div class="root">
    <div v-if="card" class="card-slot">
      <div class="card" :style="{ width: geom.w - 40 + 'px' }">
        <template v-if="card === 'offer'">
          <div class="title">{{ project.name }}</div>
          <div class="step">{{ project.step }}</div>
          <div class="quote">你上次写下「{{ project.quote }}」</div>
          <div class="chip">约 {{ project.est }} 分钟</div>
          <div class="row">
            <button class="btn primary" @click="acceptOffer">就这么办</button>
            <button class="btn" :disabled="swapUsed" @click="swapOffer">换一个</button>
            <button class="btn" @click="showPicker">我自己选</button>
          </div>
        </template>

        <template v-else-if="card === 'picker'">
          <div class="title">挑一件</div>
          <div class="col">
            <button v-for="(p, i) in projects" :key="p.name" class="btn wide" @click="pick(i)">
              {{ p.name }}
            </button>
          </div>
        </template>

        <template v-else-if="card === 'control'">
          <div class="title">{{ project.name }}</div>
          <div class="meta">{{ phase === "paused" ? "已暂停" : "已记" }} {{ clock }}</div>
          <div class="row">
            <button class="btn primary" @click="endSession">结 束</button>
            <button class="btn" @click="togglePause">
              {{ phase === "paused" ? "继 续" : "暂 停" }}
            </button>
          </div>
        </template>

        <template v-else-if="card === 'note'">
          <div class="title">已记 {{ durationText }}</div>
          <div class="meta">给下次的自己留句话（可空）</div>
          <textarea v-model="noteText" class="input" rows="2" spellcheck="false" />
          <div class="row">
            <button class="btn primary" @click="saveNote(true)">保存</button>
            <button class="btn" @click="saveNote(false)">直接关掉</button>
          </div>
        </template>

        <template v-else-if="card === 'ledger'">
          <div class="title">账本</div>
          <div v-if="ledgerDays.length === 0" class="meta">这页还空着。</div>
          <div v-for="d in ledgerDays" :key="d.day" class="day">
            <div class="day-head">{{ d.day }}</div>
            <div v-for="r in d.rows" :key="r.id" class="rec">
              <span class="rec-time">{{ r.time }}</span>
              <span class="rec-name">{{ r.project }}</span>
              <span class="rec-dur">{{ r.dur }}</span>
            </div>
            <div v-for="r in d.rows.filter((x) => x.note)" :key="'n' + r.id" class="rec-note">
              「{{ r.note }}」
            </div>
            <div class="day-sum">累计 {{ d.total }}</div>
          </div>
        </template>

        <template v-else>
          <div class="bubble-text">{{ cardText }}</div>
        </template>
      </div>
    </div>

    <div class="pet-slot" @mousedown="onDown" @contextmenu.prevent="onRightClick">
      <div class="breath" :class="{ active: phase !== 'idle' }">
        <div class="sway">
          <div class="bounce" :class="{ hit: bouncing }">
            <img class="pose base" src="/iroha-tea-v1.png" draggable="false" alt="" />
            <img
              class="pose fade"
              :class="{ on: phase !== 'idle' }"
              src="/iroha-tea-v1.png"
              draggable="false"
              alt=""
            />
          </div>
        </div>
      </div>
      <div v-if="phase !== 'idle'" class="pill">
        <span class="dot"></span>{{ project.name }} · {{ clock }}
      </div>
    </div>
  </div>
</template>

<style scoped>
.root {
  display: flex;
  height: 100%;
  align-items: flex-end;
  justify-content: flex-end;
}

.card-slot {
  flex: 1 1 auto;
  display: flex;
  align-items: flex-end;
  justify-content: flex-end;
  padding: 0 8px 32px 8px;
  min-width: 0;
  max-height: 100%;
}

.card {
  max-height: calc(100vh - 40px);
  overflow-y: auto;
  background: #fbf7ef;
  border: 1px solid #e3dac7;
  border-radius: 12px;
  box-shadow: 0 8px 24px rgba(51, 43, 34, 0.18);
  padding: 16px;
  color: #202a35;
  animation: cardIn 0.16s ease-out;
}

@keyframes cardIn {
  from {
    opacity: 0;
    transform: translateY(5px);
  }
  to {
    opacity: 1;
    transform: none;
  }
}

.title {
  font-size: 15px;
  font-weight: 600;
}

.step {
  margin-top: 6px;
  font-size: 12.5px;
  color: #78746b;
  line-height: 1.5;
}

.quote {
  margin-top: 8px;
  font-size: 12px;
  color: #8a867c;
  line-height: 1.5;
}

.meta {
  margin-top: 6px;
  font-size: 12px;
  color: #78746b;
}

.bubble-text {
  font-size: 12.5px;
  line-height: 1.5;
}

.chip {
  display: inline-block;
  margin-top: 10px;
  padding: 2px 8px;
  border-radius: 6px;
  background: rgba(179, 138, 88, 0.14);
  color: #8a673e;
  font-size: 11px;
}

.row {
  display: flex;
  gap: 8px;
  margin-top: 14px;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin-top: 10px;
}

.btn {
  font-family: inherit;
  font-size: 12.5px;
  padding: 6px 12px;
  border-radius: 8px;
  border: 1px solid rgba(32, 42, 53, 0.3);
  background: transparent;
  color: #202a35;
  cursor: pointer;
  transition: opacity 0.12s ease, background 0.12s ease;
}

.btn:hover {
  background: rgba(32, 42, 53, 0.06);
}

.btn:disabled {
  opacity: 0.35;
  cursor: default;
}

.btn.primary {
  background: #202a35;
  border-color: #202a35;
  color: #fbf7ef;
  font-weight: 600;
}

.btn.primary:hover {
  opacity: 0.88;
  background: #202a35;
}

.btn.wide {
  width: 100%;
  text-align: left;
}

.input {
  margin-top: 8px;
  width: 100%;
  font-family: inherit;
  font-size: 12.5px;
  padding: 6px;
  border: 1px solid #e3dac7;
  border-radius: 6px;
  background: #fff;
  color: #202a35;
  resize: none;
  outline: none;
}

.input:focus {
  border-color: #b38a58;
}

.day {
  margin-top: 16px;
}

.day-head {
  font-size: 11.5px;
  font-weight: 600;
  color: #78746b;
  margin-bottom: 6px;
}

.rec {
  display: flex;
  align-items: baseline;
  gap: 8px;
  font-size: 12.5px;
  padding: 2px 0;
}

.rec-time {
  color: #8a867c;
  font-size: 11.5px;
  min-width: 38px;
}

.rec-name {
  flex: 1 1 auto;
}

.rec-dur {
  color: #78746b;
  font-size: 11.5px;
}

.rec-note {
  margin-left: 46px;
  font-size: 11.5px;
  color: #8a867c;
  line-height: 1.5;
}

.day-sum {
  margin-top: 4px;
  text-align: right;
  font-size: 11px;
  color: #8a867c;
}

.pet-slot {
  position: relative;
  width: 128px;
  height: 156px;
  flex: 0 0 auto;
}

.breath {
  transform-origin: 50% 100%;
  animation: breathe 3.6s ease-in-out infinite;
}

.breath.active {
  animation: breatheFast 0.9s ease-in-out infinite;
}

@keyframes breathe {
  0%,
  100% {
    transform: scaleY(1);
  }
  50% {
    transform: scaleY(1.012);
  }
}

@keyframes breatheFast {
  0%,
  100% {
    transform: scaleY(1);
  }
  50% {
    transform: scaleY(1.02);
  }
}

.sway {
  transform-origin: 50% 100%;
  animation: sway 7.3s ease-in-out infinite;
}

@keyframes sway {
  0%,
  100% {
    transform: rotate(0deg);
  }
  30% {
    transform: rotate(0.5deg);
  }
  70% {
    transform: rotate(-0.5deg);
  }
}

.bounce {
  position: relative;
  transform-origin: 50% 100%;
}

.bounce.hit {
  animation: hit 0.32s cubic-bezier(0.34, 1.56, 0.64, 1);
}

@keyframes hit {
  0% {
    transform: scale(1);
  }
  40% {
    transform: scale(0.968);
  }
  100% {
    transform: scale(1);
  }
}

.pose {
  display: block;
  width: 128px;
  height: auto;
  pointer-events: none;
}

.pose.fade {
  position: absolute;
  left: 0;
  top: 0;
  opacity: 0;
  transition: opacity 0.18s ease;
  transform: scale(1.04);
  transform-origin: 50% 100%;
  filter: saturate(1.06) brightness(1.02) sepia(0.05);
}

.pose.fade.on {
  opacity: 1;
}

.pill {
  position: absolute;
  left: 50%;
  bottom: 0;
  transform: translateX(-50%);
  display: flex;
  align-items: center;
  gap: 5px;
  max-width: 128px;
  padding: 2px 9px;
  border-radius: 9px;
  background: rgba(32, 42, 53, 0.94);
  color: #fbf7ef;
  font-size: 10.5px;
  white-space: nowrap;
  overflow: hidden;
}

.dot {
  width: 5px;
  height: 5px;
  border-radius: 3px;
  background: #c85f55;
  flex: 0 0 auto;
  animation: blink 0.9s ease-in-out infinite;
}

@keyframes blink {
  0%,
  100% {
    opacity: 1;
  }
  50% {
    opacity: 0.25;
  }
}
</style>
