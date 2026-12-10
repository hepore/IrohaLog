<script setup lang="ts">
import { computed, onBeforeUnmount, onMounted, ref } from "vue";
import { getCurrentWindow } from "@tauri-apps/api/window";
import { LogicalPosition, LogicalSize } from "@tauri-apps/api/dpi";

const PET_W = 128;
const PET_H = 156;
const CARD_W = 300;
const CARD_H = 340;
const KEY = "irohalog.records.v1";

type Phase = "idle" | "running" | "paused";
type CardKind = "offer" | "picker" | "control" | "note" | "bubble";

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

const phase = ref<Phase>("idle");
const card = ref<CardKind | null>(null);
const cardText = ref("");
const projectIndex = ref(0);
const swapUsed = ref(false);
const elapsedSec = ref(0);
const noteText = ref("");
const bouncing = ref(false);

const win = getCurrentWindow();

let sessionStart = 0;
let pausedAt = 0;
let pausedTotal = 0;
let tickHandle: number | undefined;
let bubbleHandle: number | undefined;
let ambientHandle: number | undefined;
let pendingRecord: SessionRec | null = null;
let expanded = false;

interface SessionRec {
  day: string;
  start: string;
  project: string;
  seconds: number;
  note: string;
}

const project = computed(() => projects[projectIndex.value]);

const clock = computed(() => {
  const m = Math.floor(elapsedSec.value / 60).toString().padStart(2, "0");
  const s = (elapsedSec.value % 60).toString().padStart(2, "0");
  return `${m}:${s}`;
});

const durationText = computed(() => {
  if (elapsedSec.value < 60) return `${elapsedSec.value} 秒`;
  const m = Math.floor(elapsedSec.value / 60);
  return `${m} 分钟`;
});

function dayKey(d: Date): string {
  const t = new Date(d);
  if (t.getHours() < 4) t.setDate(t.getDate() - 1);
  return `${t.getFullYear()}-${String(t.getMonth() + 1).padStart(2, "0")}-${String(t.getDate()).padStart(2, "0")}`;
}

let savedPos = { x: 0, y: 0 };
let scale = 1;
let winQueue: Promise<void> = Promise.resolve();

async function logicalPos() {
  const p = await win.outerPosition();
  return { x: p.x / scale, y: p.y / scale };
}

// 窗口的尺寸/位置操作必须串行：收起和展开若并发，会读到中间态坐标，窗口就会跑偏
function enqueue(fn: () => Promise<void>) {
  winQueue = winQueue.then(fn).catch(() => {});
}

function expand() {
  if (expanded) return;
  expanded = true;
  enqueue(async () => {
    savedPos = await logicalPos();
    await win.setSize(new LogicalSize(PET_W + CARD_W, CARD_H));
    await win.setPosition(
      new LogicalPosition(
        Math.max(0, savedPos.x - CARD_W),
        Math.max(0, savedPos.y - (CARD_H - PET_H))
      )
    );
  });
}

function collapse() {
  if (!expanded) return;
  expanded = false;
  enqueue(async () => {
    await win.setSize(new LogicalSize(PET_W, PET_H));
    await win.setPosition(new LogicalPosition(savedPos.x, savedPos.y));
  });
}

function openCard(kind: CardKind) {
  card.value = kind;
  void expand();
}

function closeCard() {
  if (!card.value) return;
  card.value = null;
  if (bubbleHandle !== undefined) {
    clearTimeout(bubbleHandle);
    bubbleHandle = undefined;
  }
  void collapse();
}

function say(text: string, secs = 6) {
  cardText.value = text;
  card.value = "bubble";
  void expand();
  if (bubbleHandle !== undefined) clearTimeout(bubbleHandle);
  bubbleHandle = window.setTimeout(() => {
    if (card.value === "bubble") closeCard();
  }, secs * 1000);
}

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

function handleClick() {
  bounce();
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

function acceptOffer() {
  phase.value = "running";
  sessionStart = Date.now();
  pausedTotal = 0;
  elapsedSec.value = 0;
  closeCard();
  say("行，那你去吧。我在这儿。", 5);
  if (tickHandle !== undefined) clearInterval(tickHandle);
  tickHandle = window.setInterval(() => {
    if (phase.value === "running") {
      elapsedSec.value = Math.floor((Date.now() - sessionStart - pausedTotal) / 1000);
    }
  }, 1000);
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
  };
  phase.value = "idle";
  if (tickHandle !== undefined) {
    clearInterval(tickHandle);
    tickHandle = undefined;
  }
  noteText.value = "";
  openCard("note");
}

function saveNote(withNote: boolean) {
  if (pendingRecord) {
    if (withNote) pendingRecord.note = noteText.value.trim();
    try {
      const all = JSON.parse(localStorage.getItem(KEY) || "[]");
      all.push(pendingRecord);
      localStorage.setItem(KEY, JSON.stringify(all));
    } catch {
      /* 原型阶段忽略写盘失败 */
    }
    pendingRecord = null;
  }
  closeCard();
  say("嗯，不错。记下了。", 5);
}

function scheduleAmbient() {
  const delay = 28000 + Math.random() * 32000;
  ambientHandle = window.setTimeout(() => {
    if (!card.value && phase.value === "idle") {
      say(ambientLines[Math.floor(Math.random() * ambientLines.length)], 8);
    }
    scheduleAmbient();
  }, delay);
}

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
  document.addEventListener("mousemove", onMove);
  document.addEventListener("mouseup", onUp);
  scheduleAmbient();
});

onBeforeUnmount(() => {
  document.removeEventListener("mousemove", onMove);
  document.removeEventListener("mouseup", onUp);
  if (tickHandle !== undefined) clearInterval(tickHandle);
  if (ambientHandle !== undefined) clearTimeout(ambientHandle);
  if (bubbleHandle !== undefined) clearTimeout(bubbleHandle);
});
</script>

<template>
  <div class="root">
    <div v-if="card" class="card-slot">
      <div class="card">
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
            <button
              v-for="(p, i) in projects"
              :key="p.name"
              class="btn wide"
              @click="pick(i)"
            >
              {{ p.name }}
            </button>
          </div>
        </template>

        <template v-else-if="card === 'control'">
          <div class="title">{{ project.name }}</div>
          <div class="meta">已记 {{ clock }}</div>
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

        <template v-else>
          <div class="bubble-text">{{ cardText }}</div>
        </template>
      </div>
    </div>

    <div class="pet-slot" @mousedown="onDown">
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
}

.card {
  width: 272px;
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
