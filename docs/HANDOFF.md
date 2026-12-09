# 交接与导航

> 目标是：读完这一篇，知道该读哪几篇，以及现在停在哪一步。

---

## 1. 一句话

鲸伊吕波住在 Windows 桌角。你空下来点她，她翻出一件你说过想做的事；你愿意开始，她就陪着；结束时替你记下这段时间。

---

## 2. 文档地图

| 你想知道 | 读哪篇 |
|---|---|
| 这个软件是什么、规则怎么定 | [DESIGN.md](DESIGN.md) |
| 怎么实现（窗口 / 点击 / 提醒 / 数据库） | [SPEC.md](SPEC.md) |
| 该画成什么样、交什么素材 | [ART_DIRECTION.md](ART_DIRECTION.md) |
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
- ⬜ Tauri 脚手架还没建（原型是为了先验证手感，不是最终代码）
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
