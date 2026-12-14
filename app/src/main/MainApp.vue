<script setup lang="ts">
import { ref } from "vue";
import LibraryView from "./LibraryView.vue";
import CalendarView from "./CalendarView.vue";
import SettingsView from "./SettingsView.vue";

type Tab = "library" | "calendar" | "settings";
const tab = ref<Tab>("library");
</script>

<template>
  <div class="app">
    <header class="bar">
      <div class="brand">鲸账 · IrohaLog</div>
      <nav class="tabs">
        <button :class="{ on: tab === 'library' }" @click="tab = 'library'">库</button>
        <button :class="{ on: tab === 'calendar' }" @click="tab = 'calendar'">日历</button>
        <button :class="{ on: tab === 'settings' }" @click="tab = 'settings'">设置</button>
      </nav>
    </header>
    <main class="body">
      <LibraryView v-if="tab === 'library'" />
      <CalendarView v-else-if="tab === 'calendar'" />
      <SettingsView v-else />
    </main>
  </div>
</template>

<style scoped>
.app {
  display: flex;
  flex-direction: column;
  height: 100vh;
  background: #fbf7ef;
  color: #202a35;
}

.bar {
  display: flex;
  align-items: center;
  gap: 24px;
  padding: 14px 22px;
  border-bottom: 1px solid #e3dac7;
  flex: 0 0 auto;
}

.brand {
  font-size: 14px;
  font-weight: 600;
  letter-spacing: 0.02em;
}

.tabs {
  display: flex;
  gap: 6px;
}

.tabs button {
  font-family: inherit;
  font-size: 12.5px;
  padding: 5px 14px;
  border-radius: 7px;
  border: 1px solid transparent;
  background: transparent;
  color: #78746b;
  cursor: pointer;
}

.tabs button:hover {
  background: rgba(32, 42, 53, 0.05);
}

.tabs button.on {
  background: #202a35;
  color: #fbf7ef;
  border-color: #202a35;
}

.body {
  flex: 1 1 auto;
  overflow: auto;
  padding: 20px 22px 28px;
  /* Keep the content scrollable without the heavy native rail in the ledger. */
  scrollbar-width: none;
  -ms-overflow-style: none;
}

.body::-webkit-scrollbar {
  width: 0;
  height: 0;
}
</style>
