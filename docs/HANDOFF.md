# 交接与导航

> 目标是：读完这一篇，知道该读哪几篇，以及现在停在哪一步。

---

## 1. 一句话

鲸伊吕波住在 Windows 桌角。你空下来点她，她翻出一件你说过想做的事；你愿意开始，她就陪着；结束时替你记下这段时间。

---

## 2. 文档地图

| 你想知道 | 读哪篇 |
|---|---|
| **代码怎么组织、改哪里做什么** | [ARCHITECTURE.md](ARCHITECTURE.md) |
| 这个软件是什么、规则怎么定 | [DESIGN.md](DESIGN.md) |
| 怎么实现（窗口 / 点击 / 提醒 / 数据库） | [SPEC.md](SPEC.md) |
| 该画成什么样、交什么素材 | [ART_DIRECTION.md](ART_DIRECTION.md) |
| 动画素材还缺哪些、按什么顺序画 | [ANIMATION_ASSETS.md](ANIMATION_ASSETS.md) |
| 一个晚上实际长什么样、台词怎么写 | [EXPERIENCE.md](EXPERIENCE.md) |
| 每个决定为什么这么定 | [DECISIONS.md](DECISIONS.md) |
| 概念图哪张是基准 | [../assets/concept/README.md](../assets/concept/README.md) |

历史文档（已合并，仅存档）：`docs/archive/` 里的 `OVERVIEW.md`、`PROTOTYPE-v1.1.md`、`tech/*.md`。

---

## 3. 现在到哪了

- ✅ 产品规则定稿（D1–D51）
- ✅ 文档整合完成：现行 5 篇 + 导航 1 篇
- ✅ 角色造型基准选定（`assets/concept/iroha-tea-v1.png`，透明底）
- ✅ 概念稿目录说明（哪张是基准、哪张淘汰）
- ✅ **最小可运行原型**（`prototype/` + `dist/IrohaLog.exe`）：WPF 单文件 exe，派工→计时→结束→笔记→账本闭环可点完
- ✅ **Tauri 版最小原型**（`app/`）：透明置顶窗、50% 缩放、程序化动效（呼吸/微摆/点击回弹）、状态交叉淡入、派工→计时→笔记闭环
- ⬜ Tauri 版还没接：久坐、环境播报、账本窗口、SQLite（目前 localStorage）、粘人度/亲近度
- ⬜ 还缺两张姿势：摊书（陪伴）、夹页（停表）
- ⬜ 4 项待确认见 [DECISIONS.md](DECISIONS.md) 第十节

---

## 4. 下一步

| 顺序 | 做什么 | 完成时能看到 |
|---|---|---|
| 1 · 桌面闭环 | 用现有 PNG 做透明可拖动的桌宠窗；接一段样例的派工、开始、结束和本地保存 | 点她看到建议，接受后计时，结束后重新打开还能查到 |
| 2 · 三个姿势 | 保留捧杯，新画摊书、夹页两张，同画布同锚点 | 切图时脸和鞋不跳 |
| 3 · 可日用首版 | 项目库、三类派工、计时分支、提醒、日周视图、复盘、导出 | 从建项目用到隔天接续 |
| 4 · 动画润色 | 眨眼、呼吸、翻书、合账、久坐、入睡 | 状态分得清，不抢注意力 |

**建议先交 1–3 步里"能亲手点完"的那一版**——角色好不好用，取决于放在常用应用旁是什么大小、便笺会不会遮住正文、能不能看懂她什么时候开始和停止记账。这三件事靠文档回答不了，只能靠点。

---

## 5. 待确认

见 [DECISIONS.md](DECISIONS.md) 第十节，4 项：

1. 临时任务是否在日历上显示
2. 界面上 project 用词（项目 / 想做的事 / 事件）
3. 亲近度的具体数值
4. 建项目的引导语

---

## 6. 给接手会话的提示

- 用户是计算机专业研究生，熟悉 Vue，做过横向项目；**桌面开发是第一次，需要讲解**，特别是 Rust 那一层。
- 用户喜欢先讨论清楚再动手，**先对齐，再动手**。
- 不要把"AI 秘书"做成话痨。她一天只说几次话，每次都要值。
- 任何"未完成 / 落后 / 浪费"的措辞都不要出现在 UI 和文案里。
- 北极星指标不是"记录了多少小时"，是"**每天成功开始了几次**"。
- 沙箱 shell 曾因 ACL 失败过；若 `pwsh` 报 `windows-acl workspace grant failed`，换 `danger-full-access` 重试。

---

## 7. 一句话记住这个产品

> 她不会催你，她只是记得你说过想做什么。

---

## 8. 开发环境（2026-12-09 配置完成）

| 组件 | 版本 | 说明 |
|---|---|---|
| Rust | 1.100.1 `stable-x86_64-pc-windows-msvc` | 装在 `%USERPROFILE%\.rustup`，`cargo` 在 `%USERPROFILE%\.cargo\bin` |
| MSVC | 14.52.37025（Visual Studio 18 Build Tools） | 只装了「使用 C++ 的桌面开发」 |
| Windows SDK | 10.0.26100 | winget 安装；**缺了它 `kernel32.lib` 找不到，链接必失败** |
| Node | 已装 | `npm` 可用；`pnpm` 未装 |
| WebView2 | 158.0.4370.61 | Tauri 运行时依赖，已就绪 |

两个国内网络相关的坑，已经处理：

1. **rustup 走官方源会卡死**（45 秒零增长）。用镜像装：
   ```powershell
   $env:RUSTUP_DIST_SERVER='https://rsproxy.cn'
   $env:RUSTUP_UPDATE_ROOT='https://rsproxy.cn/rustup'
   .\assets\rustup-init.exe -y --default-host x86_64-pc-windows-msvc --default-toolchain stable
   ```
2. **crates.io 直连慢**。`%USERPROFILE%\.cargo\config.toml` 已指向 rsproxy 的 sparse 索引，`git-fetch-with-cli = true`。

验证命令（应当无输出错误）：

```powershell
rustc -V; cargo -V
# 在任意空目录
cargo new t --bin; cd t; cargo build
```

注意：`rustup-init.exe` 留在 `assets/` 里，12 MB，可以删掉。

---

## 9. Tauri 版（`app/`）

```
app/
├── src/pet/PetApp.vue     桌宠窗：陪伴、点击语义、派工便笺、提醒
├── src/main/              主窗口：库 / 日历 / 设置
│   ├── MainApp.vue        三个页签
│   ├── LibraryView.vue    写入想做的事（主线/自由/Maybe）、编辑、移出
│   ├── CalendarView.vue   日 / 周 / 月
│   └── SettingsView.vue   节奏间隔、粘人度、一天结束时间
├── src/shared/            两个窗口共用的数据层与派工逻辑
│   ├── db.ts              SQLite、项目 CRUD、时段读写、日期工具
│   └── offer.ts           派工顺序：主线未达周底线 → 自由 → 无事可做
├── src-tauri/             窗口配置、托盘、权限
└── scripts/copy-asset.mjs prebuild 钩子
```

**两个窗口**：`pet`（透明、128×156、置顶）和 `main`（普通窗口，960×660，右键点她或托盘「打开账本」打开）。共用同一个 SQLite 文件。

### 启动方式（2026-12-13 起）

| 项 | 值 |
|---|---|
| 安装位置 | `%LOCALAPPDATA%\IrohaLog\IrohaLog.exe` |
| 开始菜单 | 搜 `IrohaLog` |
| 桌面 | `IrohaLog.lnk` |
| 开机自启 | 已开。快捷方式在 `%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\IrohaLog.lnk`，删掉即关闭 |
| 单实例 | 已接 `tauri-plugin-single-instance`：重复启动只会把已有窗口叫到前面，不会出现两只她 |

重新构建后要再拷一次：

```powershell
Copy-Item app\src-tauri\target\release\app.exe "$env:LOCALAPPDATA\IrohaLog\IrohaLog.exe" -Force
```

（以后做了安装包就不用手动拷。）

### 构建

```powershell
$env:PATH = "$env:USERPROFILE\.cargo\bin;$env:PATH"   # rustup 装的 PATH 新进程才生效
cd app
npm run tauri build -- --no-bundle                     # 产物 src-tauri/target/release/app.exe
```

### 三个坑（都踩过）

1. **必须用 `npm run tauri build`，不能直接 `cargo build --release`。**
   直接跑 cargo 不会设置 `TAURI_ENV_*`，打出来的二进制会去连 `devUrl`（localhost:1420），窗口里就是一张白底错误页。用 CLI 构建后 exe 从 4.5 MB 变成 6.7 MB，`frontendDist` 才真正嵌进去。
2. **改了前端不一定会触发重新编译。**
   `tauri-build` 不会因为 `dist/` 内容变化就重跑构建脚本。遇到"改了没生效"，把 `src-tauri/build.rs` 和 `src-tauri/src/lib.rs` 的修改时间刷一下再编。
3. **窗口尺寸/位置操作必须串行。**
   收起（setSize+setPosition）和展开若并发执行，会读到中间态坐标，窗口每次开合往右下漂移，几次就飘出屏幕。`App.vue` 里用 `winQueue` 串行化了。

### 现在的行为

点击她 → 便笺从左侧展开（窗口变宽变高，底边保持不动）→「就这么办」→ 她放大 4% 并交叉淡入到"记账中"，呼吸加快，脚下出现计时牌 → 再点她 → 结束 / 暂停 → 结束可留一句话，存 localStorage（`irohalog.records.v1`）。
拖拽在移动超过 4px 时调用系统级 `startDragging()`，小于 4px 视为点击。

### 补全后的功能（2026-12-10）

- **SQLite**：`%APPDATA%\com.irohalog.app\irohalog.db`，表 `segment` / `app_state`
- **派工 → 计时 → 结束 → 一句话 → 落库**：全链路打通
- **账本**：右键点她打开（`GEOM.ledger` 470×560），按天分组、显示累计
- **久坐提醒**：默认 40 分钟，点击确认后重新起算，提醒期间不自动消失
- **环境播报**：按亲近度分档随机（12–20 / 20–30 / 30–45 / 45–90 分钟），8 秒自动收起
- **亲近度**：0–100，交互 +2/+4/+5，跨天衰减（冷淡 4 / 正常 10 / 粘人 21 天归零），落 `app_state`
- **休眠**：亲近度归零后停播报，久坐继续
- **可调参数**：`app_state` 里写 `posture_seconds` / `ambient_seconds` 可直接覆盖默认间隔（调试用）

### 又踩了两个坑

4. **`sql:default` 不含 execute**。它只给 `allow-close / allow-load / allow-select`，建表和写库全部被拒——表现是数据库文件建出来了但一张表都没有。必须在 capabilities 里显式加 `"sql:allow-execute"`。
5. **代理关掉之后 cargo 会连不上**。系统代理（`127.0.0.1:7897`）在注册表里留着，Clash 一关，`cargo` 拉包就报 `over proxy 127.0.0.1`。临时解法是跑构建前设 `$env:NO_PROXY='*'`；长期要么开着代理，要么清掉 git/系统的代理配置。
