# 数据模型：以"段"为原子，按天索引

> 你的直觉是对的：一天可能做几个项目，所以"天"是用来**查**的，不是用来**装**的。
> 结论：原子存"一段时光（segment）"，额外存一列 `day_key` 做索引；"一天"是查询结果，不是存储容器。

## 1. 为什么不"一天存一条大记录"

| 方案 | 好处 | 致命处 |
|---|---|---|
| 一天一个 JSON blob | 写入简单 | 改一段要重写整天；增删中途一段很难；崩溃时整天可能丢 |
| **一段一行（归一化）** | 任意增删改；聚合交给 SQL | 查一天多一个 WHERE |

选后者。SQLite 本来就是干这个的，而且天然支持"一天 N 段、N 个项目"。

## 2. 表

### project

| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | INTEGER PK | |
| `category` | TEXT | `mainline` / `free` / `maybe` |
| `name` | TEXT | |
| `color` | TEXT | 日历块颜色 |
| `priority` | INTEGER | 自由库派工权重 |
| `total_hours` | REAL NULL | 主线：总目标小时 |
| `weekly_floor` | REAL NULL | 主线：周底线 |
| `default_min` | INTEGER NULL | 派工里的"预计时长"默认值 |
| `status` | TEXT | `active` / `archived` / `done` |
| `created_at` | TEXT | ISO8601 |

### segment（核心表）

| 字段 | 类型 | 说明 |
|---|---|---|
| `id` | INTEGER PK | |
| `day_key` | TEXT NOT NULL | `YYYY-MM-DD`，由 `started_at` 按 04:00 日界派生 |
| `project_id` | INTEGER NULL | NULL = 临时任务（不挂项目） |
| `kind` | TEXT NOT NULL | `mainline` / `free` / `maybe` / `temp` |
| `started_at` | TEXT NOT NULL | 本地 ISO8601 |
| `ended_at` | TEXT NULL | NULL = 未正常结束（崩溃 / 关机） |
| `active_ms` | INTEGER | 净时长（已扣除停表停顿） |
| `paused_ms` | INTEGER | 累计停顿 |
| `budget_ms` | INTEGER NULL | 仅临时任务：用户给的额度 |
| `note` | TEXT NULL | **那"一句话"** |
| `source` | TEXT | `timer` / `manual` |
| `confirmed` | INTEGER | 0/1，是否被用户确认 |

### day_note

| 字段 | 类型 | 说明 |
|---|---|---|
| `day_key` | TEXT PK | |
| `one_line` | TEXT NULL | 复盘里的"今日一句" |
| `mood` | TEXT NULL | 预留 |

### setting / category / schema_migrations

- `setting(key PK, value)` —— 所有可配项，包含节奏间隔、粘人度、日界、超时等。
- `app_state(key PK, value)` —— 运行时状态（亲近度、上次复位时刻、休眠标记），与用户设置分开存。
- `category(id, name, kind, builtin, color, sort)` —— 三个内置分类。
- `schema_migrations(version, applied_at)` —— 迁移用，从第一天就带，省得以后补。

## 3. `day_key` 怎么算

```
day_key(t) = (t - 4h).date()
```

- 是**派生列**，冗余存一份：查询快，且日界规则只写在一个函数里（改时区/改日界只改一处）。
- 一段跨日界的时光**整段归开始那天**，不切分。理由：切开会变成两条残段，日历上出现两个奇怪的半块，用户会以为记错了。

## 4. "一句话"到底存在哪

两个层次，不冲突、都是可选：

| 存在哪 | 什么时候写 | 显示在哪 |
|---|---|---|
| `segment.note` | 每段结束（可空） | 白天：点日历块 → 「上次停在这」；晚上：复盘 → 「今天做到的」 |
| `day_note.one_line` | 复盘时（可空） | 只出现在当天复盘顶部 |

同一句话两种读法，**不要求用户写两遍**。空着也能入账——低摩擦优先。

## 5. 常用查询

| 用途 | 查询 |
|---|---|
| 某天时间线 | `WHERE day_key = ? ORDER BY started_at` |
| 周 / 月 | `WHERE day_key BETWEEN ? AND ?` |
| 项目累计 | `SUM(active_ms) WHERE project_id = ?` |
| 主线本周进度 | 同上 + `day_key >= 本周一` |
| 月热力图 | `GROUP BY day_key, kind` |

v1 数据量小（一天几条），**不做物化视图、不做缓存表**。

## 6. 崩溃恢复

启动时检查 `ended_at IS NULL` 的段：

- `started_at` 在 24 小时内 → 弹一句「上次那段到 21:40，还记吗？」（记下 / 丢掉）
- 超过 24 小时 → 直接丢弃并写日志

不做"静默补记"，因为宁可不记也不能记错。

## 7. 备份与导出

- 备份：每天复制 `.db` 文件到 `backups/YYYY-MM-DD.db`，保留 30 份。
- 导出：整库 JSON + `segment JOIN project` 的 CSV（UTF-8 BOM，Excel 直接开）。
