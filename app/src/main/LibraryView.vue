<script setup lang="ts">
import { computed, onMounted, ref } from "vue";
import {
  archiveProject,
  completeProject,
  countActiveMainline,
  createProject,
  dayKey,
  getState,
  listDoneProjects,
  listProjects,
  PALETTE,
  reopenProject,
  segmentsBetween,
  updateProject,
  type Category,
  type Project,
} from "../shared/db";

const projects = ref<Project[]>([]);
const done = ref<Project[]>([]);
const toast = ref("");
let toastTimer: number | undefined;

const weekMinutes = ref<Record<number, number>>({});
const totalMinutes = ref<Record<number, number>>({});
const loading = ref(true);

const editingId = ref<number | null>(null);
const edit = ref({
  category: "free" as Category,
  name: "",
  color: PALETTE[0],
  weekly_floor: null as number | null,
  total_hours: null as number | null,
  default_min: 20 as number | null,
});
const form = ref({
  category: "free" as Category,
  name: "",
  color: PALETTE[0],
  weekly_floor: null as number | null,
  total_hours: null as number | null,
  default_min: 20 as number | null,
});

const groups = computed(() => [
  { key: "mainline" as Category, title: "主线", hint: "唯一会被催的，最多两件" },
  { key: "free" as Category, title: "自由", hint: "只累计时长，不评价" },
  { key: "maybe" as Category, title: "Maybe", hint: "冷藏库，前两类都没事可做时才翻出来" },
]);

function byCategory(c: Category): Project[] {
  return projects.value.filter((p) => p.category === c);
}

async function reload() {
  loading.value = true;
  projects.value = await listProjects();
  done.value = await listDoneProjects();
  const today = dayKey(new Date());
  const monday = (() => {
    const d = new Date(`${today}T12:00:00`);
    d.setDate(d.getDate() - ((d.getDay() + 6) % 7));
    return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
  })();

  const thisWeek = await segmentsBetween(monday, today);
  const all = await segmentsBetween("2000-01-01", "2999-12-31");
  const wm: Record<number, number> = {};
  const tm: Record<number, number> = {};
  for (const s of thisWeek) {
    if (s.project_id == null) continue;
    wm[s.project_id] = (wm[s.project_id] ?? 0) + (s.active_ms ?? 0) / 60000;
  }
  for (const s of all) {
    if (s.project_id == null) continue;
    tm[s.project_id] = (tm[s.project_id] ?? 0) + (s.active_ms ?? 0) / 60000;
  }
  weekMinutes.value = wm;
  totalMinutes.value = tm;
  loading.value = false;
}

function fmtMin(min: number): string {
  if (min < 1) return "0 分钟";
  if (min < 60) return `${Math.round(min)} 分钟`;
  const h = Math.floor(min / 60);
  const m = Math.round(min % 60);
  return m ? `${h} 小时 ${m} 分` : `${h} 小时`;
}

function completedOn(p: Project): string {
  if (!p.completed_at) return "";
  const d = new Date(p.completed_at);
  return `${d.getMonth() + 1} 月 ${d.getDate()} 日`;
}

function startEdit(p: Project) {
  editingId.value = p.id;
  edit.value = {
    category: p.category,
    name: p.name,
    color: p.color,
    weekly_floor: p.weekly_floor,
    total_hours: p.total_hours,
    default_min: p.default_min,
  };
}

function cancelEdit() {
  editingId.value = null;
}

async function saveEdit(p: Project) {
  const name = edit.value.name.trim();
  if (!name) return;

  if (edit.value.category === "mainline" && p.category !== "mainline") {
    if ((await countActiveMainline()) >= 2) {
      showToast("主线最多两件。先完结一件，或者把它放进自由。");
      return;
    }
  }

  try {
    await updateProject({
      ...p,
      category: edit.value.category,
      name,
      color: edit.value.color,
      weekly_floor: edit.value.category === "mainline" ? edit.value.weekly_floor : null,
      total_hours: edit.value.category === "mainline" ? edit.value.total_hours : null,
      default_min: edit.value.default_min,
    });
    editingId.value = null;
    await reload();
  } catch (e) {
    showToast("保存失败：" + String((e as Error)?.message ?? e));
  }
}

function nextColor(): string {
  const used = new Set(projects.value.map((p) => p.color));
  return PALETTE.find((c) => !used.has(c)) ?? PALETTE[projects.value.length % PALETTE.length];
}

function resetForm() {
  form.value = {
    category: "free",
    name: "",
    color: nextColor(),
    weekly_floor: null,
    total_hours: null,
    default_min: 20,
  };
}

async function submit() {
  const name = form.value.name.trim();
  if (!name) return;

  if (form.value.category === "mainline" && (await countActiveMainline()) >= 2) {
    showToast("主线最多两件。先完结一件，或者把它放进自由。");
    return;
  }

  await createProject({
    category: form.value.category,
    name,
    color: form.value.color,
    weekly_floor: form.value.category === "mainline" ? form.value.weekly_floor : null,
    total_hours: form.value.category === "mainline" ? form.value.total_hours : null,
    default_min: form.value.default_min,
  });
  resetForm();
  await reload();
}

async function remove(p: Project) {
  try {
    await archiveProject(p.id);
    await reload();
  } catch (e) {
    showToast("移出失败：" + String((e as Error)?.message ?? e));
  }
}

function showToast(msg: string) {
  toast.value = msg;
  if (toastTimer !== undefined) clearTimeout(toastTimer);
  toastTimer = window.setTimeout(() => (toast.value = ""), 3200);
}

async function finish(p: Project) {
  try {
    const total = fmtMin(totalMinutes.value[p.id] ?? 0);
    await completeProject(p.id);
    await reload();
    showToast(`完成了：${p.name} · 累计 ${total}`);
  } catch (e) {
    showToast("完结失败：" + String((e as Error)?.message ?? e));
    console.error(e);
  }
}

async function restore(p: Project) {
  try {
    await reopenProject(p.id);
    await reload();
    showToast(`又放回库里了：${p.name}`);
  } catch (e) {
    showToast("恢复失败：" + String((e as Error)?.message ?? e));
    console.error(e);
  }
}

onMounted(async () => {
  await reload();
  resetForm();
  const hint = await getState("onboarded");
  if (!hint && projects.value.length === 0) {
    form.value.category = "mainline";
    form.value.weekly_floor = 3;
  }
});
</script>

<template>
  <div class="wrap">
    <section class="editor">
      <div class="editor-title">写下一件想做的事</div>
      <div class="editor-row">
        <div class="seg">
          <button
            v-for="g in groups"
            :key="g.key"
            :class="{ on: form.category === g.key }"
            @click="form.category = g.key"
          >
            {{ g.title }}
          </button>
        </div>
        <input
          v-model="form.name"
          class="text"
          placeholder="比如：把台灯画完"
          @keyup.enter="submit"
        />
        <button class="primary" :disabled="!form.name.trim()" @click="submit">加进库里</button>
      </div>
      <div class="editor-row second">
        <label v-if="form.category === 'mainline'" class="field">
          每周底线
          <input v-model.number="form.weekly_floor" type="number" min="0" step="0.5" />
          小时
        </label>
        <label v-if="form.category === 'mainline'" class="field">
          总目标
          <input v-model.number="form.total_hours" type="number" min="0" step="1" />
          小时
        </label>
        <label class="field">
          预计一段
          <input v-model.number="form.default_min" type="number" min="5" step="5" />
          分钟
        </label>
        <div class="colors">
          <button
            v-for="c in PALETTE"
            :key="c"
            class="swatch"
            :class="{ on: form.color === c }"
            :style="{ background: c }"
            @click="form.color = c"
          />
        </div>
      </div>
    </section>

    <div v-if="loading" class="empty">读取中…</div>

    <template v-else>
      <div v-if="projects.length === 0" class="onboard">
        <div class="onboard-title">先别急着许愿，只挑一件事。</div>
        <div class="onboard-text">
          大多数人第一天就列十件，然后一件也不做。<br />
          建议先加<b>一件主线</b>（你愿意每周给它留时间的那件），再加两件自由项目。
        </div>
      </div>

      <section v-for="g in groups" :key="g.key" class="group">
        <header class="group-head">
          <span class="group-title">{{ g.title }}</span>
          <span class="group-hint">{{ g.hint }}</span>
        </header>

        <div v-if="byCategory(g.key).length === 0" class="group-empty">还没有</div>

        <div v-for="p in byCategory(g.key)" :key="p.id" class="row-wrap">
          <div v-if="editingId === p.id" class="row edit-row">
            <input v-model="edit.name" class="text" placeholder="名字" @keyup.enter="saveEdit(p)" />
            <div class="seg small">
              <button
                v-for="g2 in groups"
                :key="g2.key"
                :class="{ on: edit.category === g2.key }"
                @click="edit.category = g2.key"
              >
                {{ g2.title }}
              </button>
            </div>
            <label v-if="edit.category === 'mainline'" class="field">
              每周底线
              <input v-model.number="edit.weekly_floor" type="number" min="0" step="0.5" />
              小时
            </label>
            <label v-if="edit.category === 'mainline'" class="field">
              总目标
              <input v-model.number="edit.total_hours" type="number" min="0" step="1" />
              小时
            </label>
            <label class="field">
              预计一段
              <input v-model.number="edit.default_min" type="number" min="5" step="5" />
              分钟
            </label>
            <div class="colors">
              <button
                v-for="c in PALETTE"
                :key="c"
                class="swatch"
                :class="{ on: edit.color === c }"
                :style="{ background: c }"
                @click="edit.color = c"
              />
            </div>
            <button class="primary" @click="saveEdit(p)">保存</button>
            <button class="ghost" @click="cancelEdit">取消</button>
          </div>
          <div v-else class="row">
            <span class="dot" :style="{ background: p.color }" />
            <span class="name">{{ p.name }}</span>
            <span v-if="p.category === 'mainline' && p.weekly_floor" class="stat">
              本周 {{ fmtMin(weekMinutes[p.id] ?? 0) }} / {{ p.weekly_floor }} 小时
            </span>
            <span v-else class="stat">累计 {{ fmtMin(totalMinutes[p.id] ?? 0) }}</span>
            <button class="act" @click="startEdit(p)">编辑</button>
            <button class="act" @click="finish(p)">完成</button>
            <button class="act danger" @click="remove(p)">移出</button>
          </div>
        </div>
      </section>

      <section v-if="done.length" class="group done-group">
        <header class="group-head">
          <span class="group-title">已完成</span>
          <span class="group-hint">做完了就是做完了，不评等级</span>
        </header>
        <div v-for="p in done" :key="p.id" class="row done-row">
          <span class="dot" :style="{ background: p.color }" />
          <span class="name">{{ p.name }}</span>
          <span class="stat">
            {{ fmtMin(totalMinutes[p.id] ?? 0) }}<template v-if="p.completed_at">
              · {{ completedOn(p) }}完成</template>
          </span>
          <button class="act" @click="restore(p)">放回库里</button>
        </div>
      </section>
    </template>

    <transition name="toast">
      <div v-if="toast" class="toast">{{ toast }}</div>
    </transition>
  </div>
</template>

<style scoped>
.wrap {
  max-width: 760px;
  margin: 0 auto;
}

.editor {
  border: 1px solid #e3dac7;
  background: #fff;
  border-radius: 12px;
  padding: 16px 18px;
  margin-bottom: 24px;
}

.editor-title {
  font-size: 13.5px;
  font-weight: 600;
  margin-bottom: 12px;
}

.editor-row {
  display: flex;
  align-items: center;
  gap: 10px;
  flex-wrap: wrap;
}

.editor-row.second {
  margin-top: 10px;
}

.seg {
  display: flex;
  border: 1px solid #e3dac7;
  border-radius: 8px;
  overflow: hidden;
}

.seg button {
  font-family: inherit;
  font-size: 12px;
  padding: 6px 12px;
  border: none;
  background: #fff;
  color: #78746b;
  cursor: pointer;
  border-right: 1px solid #e3dac7;
}

.seg button:last-child {
  border-right: none;
}

.seg button.on {
  background: #202a35;
  color: #fbf7ef;
}

.text {
  flex: 1 1 200px;
  min-width: 160px;
  font-family: inherit;
  font-size: 13px;
  padding: 7px 10px;
  border: 1px solid #e3dac7;
  border-radius: 8px;
  outline: none;
}

.text:focus {
  border-color: #b38a58;
}

.primary {
  font-family: inherit;
  font-size: 12.5px;
  padding: 7px 16px;
  border-radius: 8px;
  border: 1px solid #202a35;
  background: #202a35;
  color: #fbf7ef;
  font-weight: 600;
  cursor: pointer;
}

.primary:disabled {
  opacity: 0.35;
  cursor: default;
}

.ghost {
  font-family: inherit;
  font-size: 12.5px;
  padding: 7px 12px;
  border-radius: 8px;
  border: 1px solid rgba(32, 42, 53, 0.25);
  background: transparent;
  color: #202a35;
  cursor: pointer;
}

.field {
  display: flex;
  align-items: center;
  gap: 6px;
  font-size: 12px;
  color: #78746b;
}

.field input {
  width: 64px;
  font-family: inherit;
  font-size: 12.5px;
  padding: 5px 7px;
  border: 1px solid #e3dac7;
  border-radius: 7px;
  outline: none;
}

.colors {
  display: flex;
  gap: 6px;
  margin-left: auto;
}

.swatch {
  width: 18px;
  height: 18px;
  border-radius: 5px;
  border: 2px solid transparent;
  cursor: pointer;
}

.swatch.on {
  border-color: #202a35;
}

.onboard {
  border: 1px dashed #d8cdb8;
  border-radius: 12px;
  padding: 18px;
  margin-bottom: 20px;
  background: rgba(179, 138, 88, 0.06);
}

.onboard-title {
  font-size: 14px;
  font-weight: 600;
  margin-bottom: 6px;
}

.onboard-text {
  font-size: 12.5px;
  line-height: 1.7;
  color: #78746b;
}

.group {
  margin-bottom: 22px;
}

.group-head {
  display: flex;
  align-items: baseline;
  gap: 10px;
  margin-bottom: 8px;
}

.group-title {
  font-size: 13px;
  font-weight: 600;
}

.group-hint {
  font-size: 11.5px;
  color: #a09a8e;
}

.group-empty {
  font-size: 12px;
  color: #b3ada1;
  padding: 4px 0 8px;
}

.row {
  display: flex;
  align-items: center;
  gap: 10px;
  padding: 9px 12px;
  background: #fff;
  border: 1px solid #eee6d8;
  border-radius: 9px;
  margin-bottom: 6px;
}

.row.edit-row {
  flex-wrap: wrap;
  gap: 8px;
  padding: 10px 12px;
  background: #fffdf8;
  border-color: rgba(255, 107, 107, 0.35);
  box-shadow: 0 3px 12px rgba(255, 107, 107, 0.1);
}

.edit-row .text {
  flex: 1 1 180px;
  min-width: 150px;
}

.edit-row .field input {
  width: 58px;
}

.edit-row .colors {
  margin-left: auto;
}

.seg.small button {
  padding: 4px 9px;
  font-size: 11.5px;
}

.dot {
  width: 8px;
  height: 8px;
  border-radius: 3px;
}

.name {
  font-size: 13px;
}

.stat {
  margin-left: auto;
  font-size: 11.5px;
  color: #8a867c;
}

.link {
  font-family: inherit;
  font-size: 11.5px;
  border: none;
  background: transparent;
  color: #8a867c;
  cursor: pointer;
  padding: 2px 4px;
}

.act {
  font-family: inherit;
  font-size: 11.5px;
  padding: 4px 10px;
  border-radius: 6px;
  border: 1px solid rgba(32, 42, 53, 0.18);
  background: #fff;
  color: #5f6a74;
  cursor: pointer;
  white-space: nowrap;
}

.act:hover {
  background: rgba(32, 42, 53, 0.05);
  color: #202a35;
}

.act.danger:hover {
  color: #ff6b6b;
  border-color: rgba(255, 107, 107, 0.45);
}

.link:hover {
  color: #202a35;
}

.link.danger:hover {
  color: #ff6b6b;
}

.empty {
  font-size: 12.5px;
  color: #8a867c;
}

.done-group {
  margin-top: 30px;
  padding-top: 6px;
  border-top: 1px solid #eee6d8;
}

.done-row {
  background: #faf7f1;
}

.done-row .name {
  color: #78746b;
}

.toast {
  position: fixed;
  right: 22px;
  bottom: 20px;
  z-index: 20;
  background: #202a35;
  color: #fbf7ef;
  font-size: 12.5px;
  padding: 9px 16px;
  border-radius: 9px;
  box-shadow: 0 10px 26px rgba(32, 42, 53, 0.22);
}

.toast-enter-active,
.toast-leave-active {
  transition: opacity 0.18s ease, transform 0.18s ease;
}

.toast-enter-from,
.toast-leave-to {
  opacity: 0;
  transform: translateY(6px);
}
</style>
