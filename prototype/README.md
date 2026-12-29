# 数据库训练平台 · 可运行原型

独立于正式 `frontend/` 的界面原型，**深色科技风**，全部数据为 `src/mocks/data.ts` 中的 mock，不连接后端。

## 启动

```bash
cd prototype
npm install
npm run dev        # http://localhost:5173
```

登录：任意学号，密码 `123456`。

## 演示路径

1. 登录页：左侧为沙箱与校验流程插图（`HeroDiagram`）
2. 「我的课程」：学习路径 + 模块图标任务卡 + 锁定章节
3. 点击「误删订单后的恢复」进入任务详情：场景流程图（准备环境 → 注入故障 → 你来操作 → 提交校验）、检查点权重、环境拓扑图、开始任务（排队 → 准备 → 就绪）
4. 沙箱工作区六个标签页：
   - 任务说明：场景进度、检查点卡片；查看提示弹扣分确认
   - SQL 工作台：Ctrl+Enter 执行；下方「这条语句发生了什么」解析类型、binlog、可回滚、锁范围；「解释执行计划」显示访问路径图
   - 终端：输入 `help`；执行 `mysqldump -u root -p app invoices > /workspace/backup/invoices2.sql` 会展示备份过程图并在「工作区文件」新增一条
   - ER 建模：拖动节点、连线、添加实体、改名、从数据库导入、生成 MySQL/PG DDL 预览
   - 工作区文件：列表与下载（下载为提示）
   - 拓扑视图：单节点沙箱拓扑（故障点高亮）+ 连接数 / 磁盘 / binlog / 行数指标卡
5. 提交评分：确认弹窗 → 逐步推进的“正在评分”弹层 → 评分结果页（得分环、评分过程时间线、得分构成、下一步建议）
6. 左侧「教师成绩表」：调分弹窗、导出 CSV 统计行

## 图示组件（`src/components/diagrams/`）

| 文件 | 作用 |
|---|---|
| `HeroDiagram.tsx` | 登录页沙箱与校验流程 SVG 插图 |
| `ModuleGlyph.tsx` | 七类业务模块线性图标 |
| `ScenarioFlow.tsx` | 四步场景流程图（预览态 / 工作区实时态） |
| `TopologyDiagram.tsx` | `single` / `replication` / `migration` 三种拓扑 SVG 图 |
| `SqlFeedback.tsx` | SQL 操作反馈解析卡 + EXPLAIN 访问路径图 |
| `BackupFlow.tsx` | 终端识别 mysqldump 后的备份过程卡 |
| `ScoreRing.tsx` | 得分环形图 |

## 截图

`docs/screenshots/` 下 16 张（1440×900），由 Playwright 对构建产物自动截取。

## 构建

```bash
npm run build      # tsc --noEmit + vite build
```
