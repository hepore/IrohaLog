<script setup lang="ts">
import { onMounted, ref } from "vue";
import { getState, setState } from "../shared/db";

const rhythm = ref(40);
const clinginess = ref("normal");
const dayEnd = ref("23:30");
const postureOn = ref(true);
const waterOn = ref(true);
const waterMin = ref(90);
const saved = ref(false);
const dbPath = "%APPDATA%\\com.irohalog.app\\irohalog.db";

onMounted(async () => {
  rhythm.value = Number((await getState("rhythm_seconds")) ?? "2400") / 60;
  clinginess.value = (await getState("clinginess")) ?? "normal";
  dayEnd.value = (await getState("day_end_time")) ?? "23:30";
  postureOn.value = ((await getState("posture_enabled")) ?? "1") === "1";
  waterOn.value = ((await getState("water_enabled")) ?? "1") === "1";
  waterMin.value = Number((await getState("water_seconds")) ?? "5400") / 60;
});

async function save() {
  await setState("rhythm_seconds", String(Math.round(rhythm.value * 60)));
  await setState("clinginess", clinginess.value);
  await setState("day_end_time", dayEnd.value);
  await setState("posture_enabled", postureOn.value ? "1" : "0");
  await setState("water_enabled", waterOn.value ? "1" : "0");
  await setState("water_seconds", String(Math.round(waterMin.value * 60)));
  saved.value = true;
  setTimeout(() => (saved.value = false), 1600);
}
</script>

<template>
  <div class="wrap">
    <section class="card">
      <h3>节奏间隔</h3>
      <p class="hint">
        久坐提醒与主线停表共用的节拍。它服务于身体，不是工作冲刺——所以到点说的是"起来走两步"，不是"休息五分钟"。
      </p>
      <div class="seg">
        <button v-for="v in [30, 40, 50, 60]" :key="v" :class="{ on: rhythm === v }" @click="rhythm = v">
          {{ v }} 分钟
        </button>
      </div>
    </section>

    <section class="card">
      <h3>提醒</h3>
      <p class="hint">
        这两条是她"在场"的最低承诺：不管你多久没理她，这两个都会继续。全屏或游戏时暂未做成系统通知。
      </p>

      <div class="line">
        <span class="label">久坐提醒</span>
        <div class="seg small">
          <button :class="{ on: postureOn }" @click="postureOn = true">开</button>
          <button :class="{ on: !postureOn }" @click="postureOn = false">关</button>
        </div>
        <span class="note">每 {{ rhythm }} 分钟，按住姿势直到你点她</span>
      </div>

      <div class="line">
        <span class="label">喝水提醒</span>
        <div class="seg small">
          <button :class="{ on: waterOn }" @click="waterOn = true">开</button>
          <button :class="{ on: !waterOn }" @click="waterOn = false">关</button>
        </div>
        <div class="seg small">
          <button v-for="v in [60, 90, 120]" :key="v" :class="{ on: waterMin === v }" @click="waterMin = v">
            {{ v }} 分钟
          </button>
        </div>
      </div>
    </section>

    <section class="card">
      <h3>粘人度</h3>
      <p class="hint">她有多想跟你说话，以及多久不理她就会睡过去。久坐和喝水不受影响。</p>
      <div class="seg">
        <button :class="{ on: clinginess === 'cold' }" @click="clinginess = 'cold'">冷淡 · 4 天</button>
        <button :class="{ on: clinginess === 'normal' }" @click="clinginess = 'normal'">正常 · 10 天</button>
        <button :class="{ on: clinginess === 'clingy' }" @click="clinginess = 'clingy'">粘人 · 21 天</button>
      </div>
    </section>

    <section class="card">
      <h3>一天结束时间</h3>
      <p class="hint">到这个点她会请你翻一眼今天。日界是凌晨 4 点——凌晨 1 点做的事算前一天。</p>
      <input v-model="dayEnd" type="time" class="time" />
    </section>

    <section class="card">
      <h3>数据</h3>
      <p class="hint">本地 SQLite 单文件，不联网、不注册账号。</p>
      <code class="path">{{ dbPath }}</code>
    </section>

    <div class="footer">
      <button class="primary" @click="save">保存设置</button>
      <span v-if="saved" class="ok">已保存 · 点她一下即生效</span>
    </div>
  </div>
</template>

<style scoped>
.wrap {
  max-width: 640px;
}

.card {
  border: 1px solid #e3dac7;
  background: #fff;
  border-radius: 12px;
  padding: 16px 18px;
  margin-bottom: 14px;
}

h3 {
  margin: 0 0 6px;
  font-size: 13.5px;
  font-weight: 600;
}

.hint {
  margin: 0 0 12px;
  font-size: 12px;
  line-height: 1.6;
  color: #78746b;
}

.seg {
  display: inline-flex;
  border: 1px solid #e3dac7;
  border-radius: 8px;
  overflow: hidden;
}

.seg.small button {
  padding: 5px 11px;
  font-size: 11.5px;
}

.seg button {
  font-family: inherit;
  font-size: 12px;
  padding: 7px 14px;
  border: none;
  border-right: 1px solid #e3dac7;
  background: #fff;
  color: #78746b;
  cursor: pointer;
}

.seg button:last-child {
  border-right: none;
}

.seg button.on {
  background: #202a35;
  color: #fbf7ef;
}

.line {
  display: flex;
  align-items: center;
  gap: 12px;
  padding: 8px 0;
  border-top: 1px dashed #f0e9dc;
}

.line:first-of-type {
  border-top: none;
}

.label {
  font-size: 12.5px;
  min-width: 72px;
}

.note {
  font-size: 11.5px;
  color: #a09a8e;
}

.time {
  font-family: inherit;
  font-size: 13px;
  padding: 6px 10px;
  border: 1px solid #e3dac7;
  border-radius: 8px;
  outline: none;
}

.path {
  display: block;
  font-size: 12px;
  color: #202a35;
  background: #fbf7ef;
  border: 1px solid #eee6d8;
  border-radius: 8px;
  padding: 8px 10px;
}

.footer {
  display: flex;
  align-items: center;
  gap: 12px;
}

.primary {
  font-family: inherit;
  font-size: 12.5px;
  padding: 8px 18px;
  border-radius: 8px;
  border: 1px solid #202a35;
  background: #202a35;
  color: #fbf7ef;
  font-weight: 600;
  cursor: pointer;
}

.ok {
  font-size: 12px;
  color: #6e8b6a;
}
</style>
