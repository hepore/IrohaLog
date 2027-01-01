<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { invoke } from "@tauri-apps/api/core";
import { availableMonitors, getCurrentWindow, primaryMonitor } from "@tauri-apps/api/window";
import { PhysicalPosition } from "@tauri-apps/api/dpi";
import { listen } from "@tauri-apps/api/event";
import {
  dayKey,
  finishSegment,
  getAllState,
  heartbeatSegment,
  lastDoneMap,
  lastNoteOf,
  listProjects,
  recoverDanglingSegments,
  setState,
  startSegment,
  type Project,
} from "../shared/db";
import { offerPool, pickOffer, reasonFor, type Offer } from "../shared/offer";

/* ---------- 常量 ---------- */

const PET_W = 128;
const PET_H = 176;

type Phase = "idle" | "running" | "paused";
type CardKind = "offer" | "picker" | "control" | "note" | "bubble" | "stop";

const GEOM: Record<CardKind, { w: number; h: number }> = {
  offer: { w: 300, h: 340 },
  picker: { w: 280, h: 300 },
  control: { w: 280, h: 240 },
  note: { w: 300, h: 300 },
  bubble: { w: 290, h: 220 },
  stop: { w: 300, h: 260 },
};

const ambientLines = [
  "三点了。",
  "外面风挺大的。",
  "这杯茶，我已经续到认不出第一泡了。",
  "……你就这么看着我？",
  "也行吧。反正你开心就好。",
];

function postureText(): string {
  const min = Math.max(1, Math.round(postureIntervalMs / 60000));
  return `${min} 分钟了。起来走两步吧，我懒得说你第二次。`;
}

function leftText(ms: number): string {
  const s = Math.max(0, Math.ceil(ms / 1000));
  if (s < 60) return `还有 ${s} 秒`;
  const m = Math.floor(s / 60);
  const r = s % 60;
  return r ? `还有 ${m} 分 ${r} 秒` : `还有 ${m} 分钟`;
}

/* ---------- 状态 ---------- */

const phase = ref<Phase>("idle");
const card = ref<CardKind | null>(null);
const cardText = ref("");
const offer = ref<Offer | null>(null);
const swapUsed = ref(false);
const elapsedSec = ref(0);
const noteText = ref("");
const bouncing = ref(false);
const alerting = ref(false);
const shaking = ref(false);
const progress = ref(0);
const stopped = ref(false);
const stopProgress = ref(0);
const idleLeft = ref("");
const stopLeft = ref("");
const stopMinutes = ref(0);
const warmth = ref(100);
const fast = ref(false);
const dormant = ref(false);
const geom = ref({ w: GEOM.offer.w, h: GEOM.offer.h });

const win = getCurrentWindow();

let state: Record<string, string> = {};
let segmentId: number | null = null;
let sessionStart = 0;
let pausedAt = 0;
let pausedTotal = 0;
let heartbeat: number | undefined;
let bubbleTimer: number | undefined;
let nextAmbientAt = 0;
let nextPostureAt = 0;
let postureIntervalMs = 0;
let postureRemainingMs = 0;
let stopAt = 0;
let stopIntervalMs = 0;

let savedPos = { x: 0, y: 0 };
let scale = 1;
let expanded = false;
let winQueue: Promise<void> = Promise.resolve();

const projectName = computed(() => offer.value?.project.name ?? "");
const clock = computed(() => {
  const m = Math.floor(elapsedSec.value / 60).toString().padStart(2, "0");
  const s = (elapsedSec.value % 60).toString().padStart(2, "0");
  return `${m}:${s}`;
});

function fmtDuration(sec: number): string {
  if (sec < 60) return `${sec} 秒`;
  const m = Math.floor(sec / 60);
  return `${m} 分钟`;
}
const durationText = computed(() => fmtDuration(elapsedSec.value));

/* ---------- 窗口几何 ---------- */

// savedPos 是「收起状态窗口左上角」的物理像素坐标，只有用户拖动才会改写
async function physicalPos() {
  const p = await win.outerPosition();
  return { x: p.x, y: p.y };
}

async function refreshScale() {
  try {
    scale = await win.scaleFactor();
  } catch {
    /* 忽略 */
  }
}

function enqueue(fn: () => Promise<void>) {
  winQueue = winQueue.then(fn).catch(() => {});
}

/** 窗口外框比内容多出的边（Windows 会给窗口加不可见边框），保持内容尺寸不变 */
async function chromeDelta() {
  try {
    const outer = await win.outerSize();
    const dpr = window.devicePixelRatio || scale || 1;
    return {
      w: Math.max(0, outer.width - Math.round(window.innerWidth * dpr)),
      h: Math.max(0, outer.height - Math.round(window.innerHeight * dpr)),
    };
  } catch {
    return { w: 0, h: 0 };
  }
}

function setGeoNow(): Promise<void> {
  return (async () => {
    await refreshScale();
    const d = await chromeDelta();
    // 原子调用 SetWindowPos：不会出现"先变大、还没挪位"的中间帧
    await invoke("set_pet_geometry", {
      x: Math.round(savedPos.x - geom.value.w * scale),
      y: Math.round(savedPos.y - (geom.value.h - PET_H) * scale),
      w: Math.round((PET_W + geom.value.w) * scale + d.w),
      h: Math.round(geom.value.h * scale + d.h),
    });
  })();
}

function applyGeometry(kind: CardKind) {
  geom.value = GEOM[kind];
  if (!expanded) {
    expanded = true;
    enqueue(async () => {
      await refreshScale();
      savedPos = await physicalPos();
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
    await refreshScale();
    const d = await chromeDelta();
    await invoke("set_pet_geometry", {
      x: Math.round(savedPos.x),
      y: Math.round(savedPos.y),
      w: Math.round(PET_W * scale + d.w),
      h: Math.round(PET_H * scale + d.h),
    });
  });
}

/** 记住位置：只在用户拖动结束后调用 */
async function persistPos() {
  await refreshScale();
  const p = await physicalPos();
  if (expanded) {
    savedPos = {
      x: Math.round(p.x + geom.value.w * scale),
      y: Math.round(p.y + (geom.value.h - PET_H) * scale),
    };
  } else {
    savedPos = { x: Math.round(p.x), y: Math.round(p.y) };
  }
  await setState("pet_pos_x", String(savedPos.x));
  await setState("pet_pos_y", String(savedPos.y));
}

function intersectsMonitor(
  mon: { position: { x: number; y: number }; size: { width: number; height: number } },
  pos: { x: number; y: number }
): boolean {
  const w = PET_W * scale;
  const h = PET_H * scale;
  return (
    pos.x < mon.position.x + mon.size.width &&
    pos.x + w > mon.position.x &&
    pos.y < mon.position.y + mon.size.height &&
    pos.y + h > mon.position.y
  );
}

/** 启动时回到上次的位置；没记录、或记录的位置已经不在任何显示器里，才兜底到右下角 */
async function placeInitial() {
  await refreshScale();

  let pos: { x: number; y: number } | null = null;
  const rx = state["pet_pos_x"];
  const ry = state["pet_pos_y"];
  if (rx !== undefined && ry !== undefined) {
    const nx = Number(rx);
    const ny = Number(ry);
    if (Number.isFinite(nx) && Number.isFinite(ny)) pos = { x: nx, y: ny };
  }

  let monitors: Awaited<ReturnType<typeof availableMonitors>> = [];
  try {
    monitors = await availableMonitors();
  } catch {
    monitors = [];
  }

  if (pos && monitors.length > 0 && !monitors.some((m) => intersectsMonitor(m, pos!))) {
    pos = null; // 显示器拔掉/分辨率变了，记录的位置已经看不见
  }

  if (!pos) {
    let mon = null;
    try {
      mon = await primaryMonitor();
    } catch {
      mon = null;
    }
    if (!mon) mon = monitors[0] ?? null;
    if (mon) {
      pos = {
        x: Math.round(mon.position.x + mon.size.width - (PET_W + 24) * scale),
        y: Math.round(mon.position.y + mon.size.height - (PET_H + 8) * scale),
      };
    } else {
      pos = {
        x: Math.round((window.screen.availWidth - PET_W - 24) * scale),
        y: Math.round((window.screen.availHeight - PET_H - 8) * scale),
      };
    }
  }

  savedPos = { x: Math.round(pos.x), y: Math.round(pos.y) };
  await win.setPosition(new PhysicalPosition(savedPos.x, savedPos.y));
  // 兜底到新位置时也存一下，避免一直反复兜底
  try {
    await setState("pet_pos_x", String(savedPos.x));
    await setState("pet_pos_y", String(savedPos.y));
  } catch {
    /* 忽略 */
  }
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

/* ---------- 派工 ---------- */

async function openOffer() {
  const projects: Project[] = await listProjects();
  if (projects.length === 0) {
    say("库里还空着。先去写一件想做的事吧。", 6);
    return;
  }
  const today = dayKey(new Date());
  const lastDone = await lastDoneMap();
  const next = await pickOffer(projects, today, lastNoteOf, lastDone);
  if (!next) {
    say("今天够了。去看那部电影吧。", 8);
    return;
  }
  offer.value = next;
  swapUsed.value = false;
  openCard("offer");
}

async function swapOffer() {
  if (swapUsed.value) return;
  swapUsed.value = true;
  const projects = await listProjects();
  if (!offer.value || projects.length < 2) return;

  const today = dayKey(new Date());
  const { pool, mainline, mainlineLeft } = await offerPool(projects, today);
  const lastDone = await lastDoneMap();
  const others = pool.filter((p) => p.id !== offer.value!.project.id);
  const candidates = others.length ? others : projects.filter((p) => p.id !== offer.value!.project.id);
  if (candidates.length === 0) return;
  const other = candidates[Math.floor(Math.random() * candidates.length)];

  offer.value = {
    project: other,
    step: (await lastNoteOf(other.id)) ?? "先挑一处今天愿意动手的地方",
    reason: reasonFor(other, lastDone, mainline, mainlineLeft),
    estimate: other.default_min ?? 20,
  };
}

async function showPicker() {
  projects.value = await listProjects();
  openCard("picker");
}

const projects = ref<Project[]>([]);

async function pick(p: Project) {
  const today = dayKey(new Date());
  const { mainline, mainlineLeft } = await offerPool(await listProjects(), today);
  const lastDone = await lastDoneMap();
  offer.value = {
    project: p,
    step: (await lastNoteOf(p.id)) ?? "先挑一处今天愿意动手的地方",
    reason: reasonFor(p, lastDone, mainline, mainlineLeft),
    estimate: p.default_min ?? 20,
  };
  openCard("offer");
}

/* ---------- 交互 ---------- */

let pressed = false;
let dragging = false;
let downX = 0;
let downY = 0;
let activePointer = -1;
let captureEl: HTMLElement | null = null;

function onDown(e: PointerEvent) {
  if (e.button !== 0) return;
  pressed = true;
  dragging = false;
  downX = e.clientX;
  downY = e.clientY;
  activePointer = e.pointerId;
  captureEl = e.currentTarget as HTMLElement;
  // 捕获指针：她只有 128px 宽，鼠标很快就会移出窗口，不捕获就收不到后续事件
  try {
    captureEl.setPointerCapture(e.pointerId);
  } catch {
    /* 忽略 */
  }
}

function onMove(e: PointerEvent) {
  if (!pressed || dragging) return;
  if (Math.abs(e.clientX - downX) < 4 && Math.abs(e.clientY - downY) < 4) return;
  dragging = true;
  pressed = false;
  if (captureEl && activePointer !== -1) {
    try {
      captureEl.releasePointerCapture(activePointer);
    } catch {
      /* 忽略 */
    }
  }
  captureEl = null;
  activePointer = -1;
  void beginDrag();
}

let dragPoll: number | undefined;

/**
 * startDragging 发出去就立刻返回，不等拖动结束。
 * 所以用轮询看窗口什么时候停下来，再存位置。
 */
async function beginDrag() {
  try {
    await win.startDragging();
  } catch {
    /* 忽略 */
  }
  if (dragPoll !== undefined) window.clearInterval(dragPoll);
  let first = true;
  let lastX = 0;
  let lastY = 0;
  let stable = 0;
  let sawMove = false;
  dragPoll = window.setInterval(async () => {
    try {
      const p = await win.outerPosition();
      if (first) {
        first = false;
        lastX = p.x;
        lastY = p.y;
        return;
      }
      if (p.x !== lastX || p.y !== lastY) {
        lastX = p.x;
        lastY = p.y;
        sawMove = true;
        stable = 0;
        return;
      }
      stable++;
      // 动过就一直等到它停稳；没动过最多等 2.5 秒就收工
      if ((sawMove && stable >= 2) || (!sawMove && stable >= 10)) {
        window.clearInterval(dragPoll);
        dragPoll = undefined;
        await persistPos();
      }
    } catch {
      /* 忽略 */
    }
  }, 250);
}

function onUp() {
  if (!pressed) return;
  pressed = false;
  if (captureEl && activePointer !== -1) {
    try {
      captureEl.releasePointerCapture(activePointer);
    } catch {
      /* 忽略 */
    }
  }
  captureEl = null;
  activePointer = -1;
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

async function touch(delta: number) {
  if (dormant.value && delta > 0) dormant.value = false;
  warmth.value = Math.max(0, Math.min(100, warmth.value + delta));
  await setState("warmth", String(warmth.value));
  await setState("last_day", dayKey(new Date()));
  await setState("last_day_active", "1");
}

async function refreshState() {
  try {
    state = await getAllState();
  } catch {
    /* 忽略 */
  }
}

function handleClick() {
  void touch(2);
  void refreshState();
  bounce();

  if (alerting.value) {
    alerting.value = false;
    closeCard();
    schedulePosture();
    return;
  }
  if (card.value) {
    closeCard();
    return;
  }
  if (phase.value === "idle") {
    void openOffer();
  } else if (stopped.value) {
    openCard("stop");
  } else {
    openCard("control");
  }
}

function onRightClick() {
  // 账本只能从托盘打开（D59），右键不做事
}

/* ---------- 计时 ---------- */

async function acceptOffer() {
  if (!offer.value) return;
  void touch(4);
  segmentId = await startSegment(offer.value.project);
  phase.value = "running";
  sessionStart = Date.now();
  pausedTotal = 0;
  elapsedSec.value = 0;
  stopped.value = false;
  stopProgress.value = 0;

  // 每种任务都有提醒：间隔取"这个任务设定的时长"（default_min），没设就退回节奏间隔
  const estMin =
    offer.value.project.default_min && offer.value.project.default_min > 0
      ? offer.value.project.default_min
      : Math.round(rhythmSeconds() / 60);
  stopIntervalMs = estMin * 60000;
  stopMinutes.value = estMin;
  stopAt = Date.now() + stopIntervalMs;
  pausePosture(); // 久坐时钟挂起，不归零
  closeCard();
  say("行，那你去吧。我在这儿。", 5);
  scheduleAmbient();
}

function togglePause() {
  if (stopped.value) return; // 停表状态由 stop 卡处理
  if (phase.value === "running") {
    pausedAt = Date.now();
    phase.value = "paused";
  } else if (phase.value === "paused") {
    const delta = Date.now() - pausedAt;
    pausedTotal += delta;
    phase.value = "running";
    if (stopIntervalMs > 0) stopAt += delta;
  }
}

function endSession() {
  phase.value = "idle";
  stopped.value = false;
  stopIntervalMs = 0;
  stopProgress.value = 0;
  noteText.value = "";
  openCard("note");
  scheduleAmbient();
  resumePosture();
}

/* ---------- 主线停表 ---------- */

function fireStop() {
  stopped.value = true;
  stopProgress.value = 1;
  pausedAt = Date.now();
  phase.value = "paused";
  ensureVisible();
  playChime();
  openCard("stop");
}

function resumeStop() {
  if (!stopped.value) return;
  stopped.value = false;
  pausedTotal += Date.now() - pausedAt;
  phase.value = "running";
  stopAt = Date.now() + stopIntervalMs;
  stopProgress.value = 0;
  closeCard();
  say("行，接着来。", 4);
}

function pausePosture() {
  if (nextPostureAt > 0 && nextPostureAt < Number.MAX_SAFE_INTEGER) {
    postureRemainingMs = Math.max(0, nextPostureAt - Date.now());
    nextPostureAt = Number.MAX_SAFE_INTEGER;
  }
}

function resumePosture() {
  if (postureRemainingMs > 0) {
    nextPostureAt = Date.now() + postureRemainingMs;
    postureRemainingMs = 0;
  }
}

async function saveNote(withNote: boolean) {
  void touch(5);
  if (segmentId != null) {
    await finishSegment(segmentId, elapsedSec.value * 1000, withNote ? noteText.value.trim() : "");
    segmentId = null;
  }
  closeCard();
  say("嗯，不错。记下了。", 5);
}

/* ---------- 提醒 ---------- */

function canSpeak(): boolean {
  return phase.value === "idle" && card.value === null && !alerting.value && !dormant.value;
}

function rhythmSeconds(): number {
  const v = Number(state["rhythm_seconds"] ?? "2400");
  return v > 0 ? v : 2400;
}

function ambientDelayMs(): number {
  if (fast.value) return 15000 + Math.random() * 20000;
  const forced = Number(state["ambient_seconds"] ?? "0");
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

function stateOn(key: string, dflt: boolean): boolean {
  const v = state[key];
  if (v === undefined) return dflt;
  return v === "1";
}

function postureDelayMs(): number {
  if (fast.value) return (60 + Math.random() * 30) * 1000;
  const forced = Number(state["posture_seconds"] ?? "0");
  return (forced > 0 ? forced : rhythmSeconds()) * 1000;
}

function scheduleAmbient() {
  nextAmbientAt = Date.now() + ambientDelayMs();
}

function schedulePosture() {
  postureIntervalMs = postureDelayMs();
  nextPostureAt = Date.now() + postureIntervalMs;
  progress.value = 0;
}

function fireAmbient() {
  if (!canSpeak()) {
    scheduleAmbient();
    return;
  }
  say(ambientLines[Math.floor(Math.random() * ambientLines.length)], 8);
  scheduleAmbient();
}

function firePosture() {
  alerting.value = true;
  nextPostureAt = Number.MAX_SAFE_INTEGER;
  progress.value = 1;
  ensureVisible();
  playChime();
  shaking.value = true;
  window.setTimeout(() => (shaking.value = false), 700);
  say(postureText(), 0);
}

/** 提醒时如果她躲在托盘里，把她叫出来（不抢焦点） */
function ensureVisible() {
  void win.show().catch(() => {});
}

/** 提示音（默认开；设置里可关） */
function playChime() {
  if (state["sound_enabled"] === "0") return;
  void invoke("play_chime").catch(() => {});
}

function tick() {
  const now = Date.now();

  if (phase.value === "running") {
    elapsedSec.value = Math.floor((now - sessionStart - pausedTotal) / 1000);
  }

  // 主线停表倒计时（只在 running 且未停表时推进）
  if (phase.value === "running" && !stopped.value && stopIntervalMs > 0) {
    const left = stopAt - now;
    stopProgress.value = Math.max(0, Math.min(1, 1 - left / stopIntervalMs));
    stopLeft.value = leftText(left);
    if (now >= stopAt) {
      fireStop();
      return;
    }
  }

  const busy = card.value !== null || phase.value !== "idle";

  if (!alerting.value) {
    if (stateOn("posture_enabled", true)) {
      if (now >= nextPostureAt) {
        if (!busy) {
          firePosture();
          return;
        }
        nextPostureAt = now + 15000;
      }
      // 会话期间久坐挂起，进度条冻结
      if (postureIntervalMs > 0 && postureRemainingMs === 0) {
        const left = nextPostureAt - now;
        progress.value = Math.max(0, Math.min(1, 1 - left / postureIntervalMs));
        idleLeft.value = leftText(left);
      }
    } else {
      progress.value = 0;
      idleLeft.value = "";
      if (now >= nextPostureAt) {
        nextPostureAt = now + postureDelayMs();
      }
    }
  }

  if (now >= nextAmbientAt) {
    fireAmbient();
  }
}

/* ---------- 生命周期 ---------- */

let unlistenTray: (() => void) | undefined;
let unlistenMove: (() => void) | undefined;
let unlistenScale: (() => void) | undefined;
let hbTimer: number | undefined;

function currentActiveMs(): number {
  if (phase.value === "idle") return elapsedSec.value * 1000;
  const end = phase.value === "running" ? Date.now() : pausedAt || Date.now();
  return Math.max(0, end - sessionStart - pausedTotal);
}

async function flushHeartbeat() {
  if (segmentId == null) return;
  try {
    await heartbeatSegment(segmentId, currentActiveMs());
  } catch {
    /* 忽略 */
  }
}

function onUnload() {
  void flushHeartbeat();
}

onMounted(async () => {
  await refreshScale();

  try {
    state = await getAllState();
    warmth.value = Number(state["warmth"] ?? "100");
    dormant.value = warmth.value <= 0;
  } catch (e) {
    console.error("读取状态失败", e);
    say("数据库没起来：" + String((e as Error)?.message ?? e), 20);
  }

  // 回到上次的位置（只有用户拖动过才会变）
  try {
    await placeInitial();
  } catch {
    /* 忽略 */
  }

  // 上次没正常结束的段（关机/断电/崩溃）在这里收尾，保留最后心跳记录的时间
  try {
    const recovered = await recoverDanglingSegments();
    if (recovered.length > 0) {
      const last = recovered[recovered.length - 1];
      const mins = Math.max(1, Math.round((last.active_ms ?? 0) / 60000));
      say(`上次那段记上了：${last.project} ${mins} 分钟`, 8);
    }
  } catch (e) {
    console.error("收尾失败", e);
  }

  unlistenTray = await listen<string>("tray", (event) => {
    if (event.payload === "fast") {
      fast.value = !fast.value;
      scheduleAmbient();
      schedulePosture();
    }
  });

  document.addEventListener("pointermove", onMove);
  document.addEventListener("pointerup", onUp);
  document.addEventListener("pointercancel", onUp);
  window.addEventListener("beforeunload", onUnload);

  // 拖拽后位置要更新 savedPos（物理像素），否则卡片关掉会弹回旧位置
  unlistenMove = await win.onMoved(({ payload }) => {
    if (!expanded) {
      savedPos = { x: Math.round(payload.x), y: Math.round(payload.y) };
    } else {
      savedPos = {
        x: Math.round(payload.x + geom.value.w * scale),
        y: Math.round(payload.y + (geom.value.h - PET_H) * scale),
      };
    }
  });

  // 跨显示器 DPI 变化时刷新缩放因子，不主动移动窗口
  unlistenScale = await win.onScaleChanged(({ payload }) => {
    scale = payload.scaleFactor;
  });

  scheduleAmbient();
  schedulePosture();
  heartbeat = window.setInterval(tick, 1000);
  hbTimer = window.setInterval(() => void flushHeartbeat(), 5000);
});

onBeforeUnmount(() => {
  document.removeEventListener("pointermove", onMove);
  document.removeEventListener("pointerup", onUp);
  document.removeEventListener("pointercancel", onUp);
  window.removeEventListener("beforeunload", onUnload);
  if (heartbeat !== undefined) clearInterval(heartbeat);
  if (hbTimer !== undefined) clearInterval(hbTimer);
  if (dragPoll !== undefined) clearInterval(dragPoll);
  if (bubbleTimer !== undefined) clearTimeout(bubbleTimer);
  if (unlistenTray) unlistenTray();
  if (unlistenMove) unlistenMove();
  if (unlistenScale) unlistenScale();
  void flushHeartbeat();
});
</script>

<template>
  <div class="root">
    <div v-if="card" class="card-slot">
      <div class="card" :style="{ width: geom.w - 40 + 'px' }">
        <template v-if="card === 'offer' && offer">
          <div class="title">{{ offer.project.name }}</div>
          <div class="step">{{ offer.step }}</div>
          <div class="quote">{{ offer.reason }}</div>
          <div class="chip">约 {{ offer.estimate }} 分钟</div>
          <div class="row">
            <button class="btn primary" @click="acceptOffer">就这么办</button>
            <button class="btn" :disabled="swapUsed" @click="swapOffer">换一个</button>
            <button class="btn" @click="showPicker">自己选</button>
          </div>
        </template>

        <template v-else-if="card === 'picker'">
          <div class="title">挑一件</div>
          <div class="col">
            <button v-for="p in projects" :key="p.id" class="btn wide" @click="pick(p)">
              <span class="pdot" :style="{ background: p.color }" />{{ p.name }}
            </button>
          </div>
        </template>

        <template v-else-if="card === 'control'">
          <div class="title">{{ projectName }}</div>
          <div class="meta">{{ phase === "paused" ? "已暂停" : "已记" }} {{ clock }}</div>
          <div class="row">
            <button class="btn primary" @click="endSession">结 束</button>
            <button class="btn" @click="togglePause">
              {{ phase === "paused" ? "继 续" : "暂 停" }}
            </button>
          </div>
        </template>

        <template v-else-if="card === 'stop'">
          <div class="title">{{ projectName }} · 停在这儿了</div>
          <div class="step">
            你给它的 {{ stopMinutes }} 分钟到了（已记 {{ clock }}）。起来走两步，回来说一声再继续。
          </div>
          <div class="row">
            <button class="btn primary" @click="resumeStop">继续</button>
            <button class="btn" @click="endSession">结束</button>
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

        <template v-else>
          <div class="bubble-text">{{ cardText }}</div>
        </template>
      </div>
    </div>

    <div class="pet-slot" @pointerdown="onDown" @contextmenu.prevent="onRightClick">
      <div class="breath" :class="{ active: phase !== 'idle' }">
        <div class="sway">
          <div class="bounce" :class="{ hit: bouncing, shake: shaking }">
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
      <div v-if="phase !== 'idle'" class="session">
        <div class="pill">
          <span class="dot" :class="{ hold: stopped }"></span>
          <span class="ptime">{{ clock }}</span>
          <span class="pname">{{ stopped ? "已暂停" : projectName }}</span>
        </div>
        <template v-if="stopIntervalMs > 0">
          <div class="sbar">
            <div
              class="sbar-fill"
              :class="{ near: stopProgress > 0.8, hold: stopped }"
              :style="{ width: Math.round(stopProgress * 100) + '%' }"
            />
          </div>
          <div class="left-text">{{ stopped ? "等你回来" : stopLeft }}</div>
        </template>
      </div>
      <div v-else-if="!alerting && !dormant" class="idle-meter">
        <div class="meter">
          <div
            class="meter-fill"
            :class="{ near: progress > 0.8 }"
            :style="{ width: Math.round(progress * 100) + '%' }"
          />
        </div>
        <div class="left-text">{{ idleLeft }}</div>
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
  flex-wrap: wrap;
  gap: 8px;
  margin-top: 14px;
}

.col {
  display: flex;
  flex-direction: column;
  gap: 6px;
  margin-top: 10px;
}

.pdot {
  display: inline-block;
  width: 7px;
  height: 7px;
  border-radius: 3px;
  margin-right: 7px;
}

.btn {
  font-family: inherit;
  font-size: 12.5px;
  padding: 6px 10px;
  border-radius: 8px;
  border: 1px solid rgba(32, 42, 53, 0.3);
  background: transparent;
  color: #202a35;
  cursor: pointer;
  white-space: nowrap;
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

.pet-slot {
  position: relative;
  width: 128px;
  height: 176px;
  flex: 0 0 auto;
}

.left-text {
  font-size: 9.5px;
  line-height: 1;
  color: #8a867c;
  white-space: nowrap;
}

.idle-meter {
  position: absolute;
  left: 50%;
  bottom: 3px;
  transform: translateX(-50%);
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 3px;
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

.bounce.shake {
  animation: shake 0.6s ease-in-out;
}

@keyframes shake {
  0%,
  100% {
    transform: translateX(0);
  }
  20% {
    transform: translateX(-2px);
  }
  45% {
    transform: translateX(2px);
  }
  70% {
    transform: translateX(-1px);
  }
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

.session {
  position: absolute;
  left: 50%;
  bottom: 3px;
  transform: translateX(-50%);
  display: flex;
  flex-direction: column;
  align-items: center;
  gap: 3px;
  width: 128px;
}

.pill {
  display: inline-flex;
  align-items: center;
  gap: 5px;
  max-width: 124px;
  padding: 2px 9px;
  border-radius: 9px;
  background: rgba(32, 42, 53, 0.94);
  color: #fbf7ef;
  font-size: 10.5px;
  white-space: nowrap;
  overflow: hidden;
}

.ptime {
  font-variant-numeric: tabular-nums;
  flex: 0 0 auto;
}

.pname {
  overflow: hidden;
  text-overflow: ellipsis;
  min-width: 0;
  color: rgba(251, 247, 239, 0.72);
}

.sbar {
  width: 100px;
  height: 3px;
  border-radius: 2px;
  background: rgba(32, 42, 53, 0.14);
  overflow: hidden;
}

.sbar-fill {
  height: 100%;
  border-radius: 2px;
  background: rgba(32, 42, 53, 0.55);
  transition: width 0.9s linear, background 0.6s ease;
}

.sbar-fill.near {
  background: #ff6b6b;
}

.sbar-fill.hold {
  background: #ff6b6b;
  opacity: 0.75;
}

.dot {
  width: 5px;
  height: 5px;
  border-radius: 3px;
  background: #ff6b6b;
  flex: 0 0 auto;
  animation: blink 0.9s ease-in-out infinite;
}

.dot.hold {
  background: #b3ada1;
  animation: none;
}

.meter {
  width: 100px;
  height: 3px;
  background: rgba(32, 42, 53, 0.14);
  border-radius: 2px;
  overflow: hidden;
}

.meter-fill {
  height: 100%;
  background: rgba(32, 42, 53, 0.55);
  border-radius: 2px;
  transition: width 0.9s linear, background 0.6s ease;
}

.meter-fill.near {
  background: #ff6b6b;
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
