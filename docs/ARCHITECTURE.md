# 项目结构

> 给第一次要动这个代码的人（包括未来的我）。读完能回答三个问题：东西都在哪、数据怎么流、改一处会影响什么。

---

## 一、一句话概括

**一个 Rust 进程，两个窗口，一份 SQLite。**

```
┌─────────────────────────────────────────────────────────────┐
│  IrohaLog.exe（Rust / Tauri）                                │
│                                                             │
│  ┌──────────────────┐        ┌──────────────────────────┐   │
│  │ pet 窗口          │        │ main 窗口                 │   │
│  │ 128×156 透明置顶  │ 托盘 →  │ 960×660 普通窗口          │   │
│  │ 她在桌角          │        │ 库 / 日历 / 设置           │   │
│  └────────┬─────────┘        └────────────┬─────────────┘   │
│           │        WebView2（同一个前端 bundle）             │
│           └──────────────┬─────────────────┘                │
│                          │ sql 插件                          │
│                   ┌──────▼──────┐                           │
│                   │ irohalog.db │  SQLite 单文件             │
│                   └─────────────┘                           │
└─────────────────────────────────────────────────────────────┘
```

- 两个窗口共用同一套前端代码，靠 URL 的 `#/main` 区分渲染哪个根组件。
- 两边都直接连同一个 SQLite 文件，没有单独的后端服务。
- 托盘和"打开账本"由 **Rust** 负责（不依赖前端是否还活着）。

---

## 二、目录

```
app/
├── src/                        前端（Vue 3 + TS）
│   ├── main.ts                 入口：按 location.hash 选 PetApp 还是 MainApp
│   ├── style.css               全局基础样式（透明背景等）
│   │
│   ├── pet/PetApp.vue          桌宠窗全部逻辑（≈900 行，单文件）
│   │   ├── 点击语义 / 拖拽 / 窗口伸缩
│   │   ├── 派工便笺 → 记账 → 结束 → 一句话
│   │   ├── 环境播报、久坐提醒 + 脚下进度条
│   │   └── 亲近度、休眠、托盘事件监听
│   │
│   ├── main/                   主窗口
│   │   ├── MainApp.vue         三个页签的壳
│   │   ├── LibraryView.vue     项目增删改、完成/放回、首启引导
│   │   ├── CalendarView.vue    日 / 周 / 月
│   │   └── SettingsView.vue    节奏间隔、久坐开关、粘人度、日界
│   │
│   └── shared/                 两个窗口共用
│       ├── db.ts               SQLite 建表/迁移、项目 CRUD、时段读写、日期工具
│       └── offer.ts            派工顺序：主线未达周底线 → 自由 → 没事干
│
├── src-tauri/                  Rust 外壳
│   ├── src/lib.rs              托盘菜单、打开账本、单实例、插件注册
│   ├── tauri.conf.json         窗口参数（pet 是这里定义的；main 由代码创建）
│   ├── capabilities/default.json  两个窗口的权限清单
│   └── Cargo.toml              依赖
│
├── scripts/copy-asset.mjs      构建前把立绘拷进 public/
└── package.json                dev / build / tauri 脚本
```

---

## 三、数据

四张表（`src/shared/db.ts` 里建表和迁移）：

| 表 | 装什么 | 关键字段 |
|---|---|---|
| `project` | 想做的事 | `category`(mainline/free/maybe)、`color`、`weekly_floor`、`status`(active/done/archived)、`completed_at` |
| `segment` | 一段时光 | `day_key`、`project_id`、`started_at`、`active_ms`、`note` |
| `app_state` | 运行时状态 | `warmth`、`last_day`、`rhythm_seconds`、`posture_enabled` … |
| `day_note` | 今日一句 | `day_key`、`one_line`（目前未接界面） |

两条硬规则：

1. **`day_key` 是派生的**（`started_at - 4h` 的日期），凌晨 4 点换日。跨日界的一段整段归开始那天。
2. **一段时光以 `segment` 为原子**，不是"一天一条记录"。一天多段、多项目都靠这个。

数据库位置：`%APPDATA%\com.irohalog.app\irohalog.db`。

---

## 四、数据的流动

**记账一条链路：**

```
点她（pet 窗口）
  → listProjects()          读 project 表
  → pickOffer()             挑一个（主线优先）
  → 便笺显示
  → 点「就这么办」
  → startSegment()          INSERT segment（started_at=now, active_ms=0）
  → 计时中（1 秒一次更新 elapsed）
  → 点「结束」→ 便笺输入
  → finishSegment()         UPDATE segment（ended_at, active_ms, note）
```

**账本/日历是纯读：** `segmentsBetween(from, to)` 拿到时段数组，前端在内存里分组、求和、排版。不做物化视图、不做缓存表。

**两个窗口之间没有实时同步。** 改完项目后切到日历会重新读库；pet 窗口每次点击都会 `getAllState()` 刷新一次设置。数据量小，这样最省事。

---

## 五、两个窗口的分工

| | pet | main |
|---|---|---|
| 谁创建 | `tauri.conf.json` 里的 `windows[]` | `src-tauri/src/lib.rs` 的 `open_dashboard()` |
| 属性 | 128×156、透明、无边框、置顶、不进任务栏 | 960×660、普通窗口、居中 |
| 职责 | 陪伴、提醒、派工、短时面板 | 库 / 日历 / 设置 |
| 打开方式 | 开机自启 / 桌面 / 开始菜单 | **只能从托盘「打开账本」**（D59） |

为什么拆两个：pet 窗口必须**小且置顶**，而库和日历需要**大且可交互**。早期把账本塞进 pet 窗口展开，窗口会突然变成 470×560 盖住桌面，体验很差。

---

## 六、Rust 那一层到底做了什么

代码只有 100 行左右（`src-tauri/src/lib.rs`），四件事：

1. **托盘菜单**：打开账本 / 演示速度 / 显示隐藏她 / 退出
2. **打开账本**：`open_dashboard()`——已有就聚焦，没有就用 `WebviewWindowBuilder` 新建
3. **单实例**：`tauri-plugin-single-instance`，第二次启动只唤起已有的她
4. **插件注册**：`tauri-plugin-sql`（数据库）、`opener`（打开链接）

前端要调这些能力，必须在 `capabilities/default.json` 里列出权限（窗口操作、事件、sql 的读写）。**权限漏一项，前端调用就会静默失败**——`sql:default` 不含 `execute` 这个坑就是这么踩的。

开发小工具：设环境变量 `IROHALOG_OPEN_DASHBOARD=1` 启动，会直接打开账本，省得点托盘。

---

## 七、构建与部署

```
npm run build          vue-tsc 类型检查 + vite 打前端到 app/dist
npm run tauri build    cargo 编译 Rust，把 dist 嵌进 exe
```

产物：`app/src-tauri/target/release/app.exe`（约 9 MB，含立绘）。

**改了代码要部署两份：**

```powershell
Copy-Item app\src-tauri\target\release\app.exe "$env:LOCALAPPDATA\IrohaLog\IrohaLog.exe" -Force
```

`%LOCALAPPDATA%\IrohaLog\IrohaLog.exe` 才是桌面/开始菜单/开机自启指向的那个。

两个构建坑：

- 必须用 `npm run tauri build`，直接 `cargo build --release` 会打出连 `devUrl` 的版本（白屏）。
- 改了 `dist` 不一定触发重编，必要时 touch `build.rs`。

---

## 八、改哪里做什么

| 想改 | 去哪 |
|---|---|
| 她的台词 | `pet/PetApp.vue` 顶部常量（`ambientLines` / `postureLine`） |
| 派工规则 | `shared/offer.ts` |
| 提醒节奏、亲和度参数 | `pet/PetApp.vue` 的 `postureDelayMs` / `ambientDelayMs`，默认值在 `SettingsView.vue` |
| 项目字段、迁移 | `shared/db.ts` 的建表 + `PRAGMA table_info` 升级段 |
| 日历样式 | `main/CalendarView.vue` 的 `<style scoped>` |
| 窗口尺寸/透明 | `tauri.conf.json`（pet）或 `lib.rs` 的 `inner_size`（main） |
| 托盘菜单项 | `lib.rs` 的 `MenuItem::with_id` + `on_menu_event` |

---

## 九、还没接上的部分

- **主线停表（T3）**：记账中的主线到点不停表
- **复盘**：一天结束时间那张卡
- **临时预算**：自定时长、到点询问
- **导出 / 备份**
- **全屏检测**：全屏时应收起托盘
- **今日一句**：`day_note` 表建了但没界面
