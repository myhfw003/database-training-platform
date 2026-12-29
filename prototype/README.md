# 数据库训练平台 · 可运行原型

独立于正式 `frontend/` 的界面原型，**深色科技风**、**按典型场景组织**、**完成度随操作实时更新**。全部数据为 `src/mocks/data.ts` 中的 mock，不连接后端。

## 启动

```bash
cd prototype
npm install
npm run dev        # http://localhost:5173
```

登录 / 注册：任意用户名，密码 `123456`（登录）或直接切到「注册」页签注册。

## 演示路径（实时完成度）

1. 登录 → 场景广场：七个典型场景卡片、故障案例入口、全部实验列表（点场景卡片可筛选）
2. 点故障案例「整表被清空了」→ 实验详情「误删订单后的恢复」（场景流程 + 检查点权重 + 环境拓扑）→ 开始实验（排队 → 准备 → 就绪）
3. 工作区顶部：完成度环 0%、倒计时、立即检查、结束尝试；「任务说明」显示检查点实时状态
4. 切到「终端」依次执行：
   - `mysqldump -u root -p app invoices > /workspace/backup/invoices.sql` → 备份过程图出现，约 0.8 秒后完成度 25%，第 1 个检查点「已达成 +25%」
   - `mysql -u root -p app < /workspace/backup/invoices.sql` → 完成度 75%（第 2 项 +50%）
5. 切到「SQL 工作台」执行 `SHOW INDEX FROM invoices` → 完成度 100%，顶部出现「实验完成」横幅（自动完成）
6. 点「查看完成记录」→ 完成记录页；左侧「我的记录」查看历史 + 本会话记录
7. 再开始一次：点某个检查点的「查看提示」并确认 → 该项标记「提示 -50%」，执行对应操作后只按 50% 权重计入（如 25% 变 12.5%）
8. 左侧「发布实验」：上传 → 校验 → 试运行（100%）→ 发布（演示）；「管理」：用户管理、平台配置（演示）

其它标签页：SQL 工作台（操作反馈 + EXPLAIN 路径图）、ER 建模（拖动节点、连线、生成 DDL 预览、从数据库导入）、工作区文件、拓扑视图（单节点拓扑 + 指标卡）。

## 图示组件（`src/components/diagrams/`）

| 文件 | 作用 |
|---|---|
| `HeroDiagram.tsx` | 登录页沙箱与校验流程 SVG 插图 |
| `ModuleGlyph.tsx` | 七类场景线性图标 |
| `ScenarioFlow.tsx` | 四步场景流程（准备环境 → 注入故障 → 你来操作 → 实时校验） |
| `TopologyDiagram.tsx` | `single` / `replication` / `migration` 三种拓扑 SVG 图（故障点脉冲高亮） |
| `SqlFeedback.tsx` | 「这条语句发生了什么」解析卡 + EXPLAIN 访问路径图 |
| `BackupFlow.tsx` | 终端识别 mysqldump 后的备份过程卡 |
| `ScoreRing.tsx` | 完成度环 / 得分环 |

## 截图

`docs/screenshots/` 下 16 张（1440 宽），由 Playwright 对构建产物自动截取：登录、场景广场、实验详情、工作区 0%/25%/75%/100%、终端备份、SQL 工作台、拓扑视图、完成记录、我的记录、发布实验、管理后台、提示确认、提示折减。

## 构建

```bash
npm run build      # tsc --noEmit + vite build
```
