# 数据库训练平台 · 可运行原型

独立于正式 `frontend/` 的界面原型，全部数据为 `src/mocks/data.ts` 中的 mock，不连接后端。

## 启动

```bash
cd prototype
npm install
npm run dev        # http://localhost:5173
```

登录：任意学号，密码 `123456`。

## 演示路径

1. 登录 → 「我的课程」任务列表（第三章为锁定状态）
2. 点击「误删订单后的恢复」→ 开始任务（模拟排队 → 环境准备 → 进入工作区）
3. 工作区标签页：
   - 任务说明：查看提示会弹出扣分确认（该检查点最高得 50% 权重分）
   - SQL 工作台：Ctrl+Enter 执行，mock 返回结果；「解释执行计划」返回 EXPLAIN 表
   - 终端：输入 `help`；`mysqldump -u root -p app invoices > /workspace/backup/invoices2.sql` 会在「工作区文件」新增一条
   - ER 建模：拖动节点、连线、添加实体、改名、从数据库导入、生成 MySQL/PG DDL 预览
   - 工作区文件：列表与下载（下载为提示）
4. 提交评分（确认弹窗）→ 评分结果页（总分 75，检查点明细与提示）
5. 顶部「教师成绩表（演示）」：调分弹窗、导出 CSV（真实下载文件）、统计行

## 与正式前端的差异

见 `docs/09-前端与原型设计.md` 第 10 节：本原型不含 Monaco、xterm.js 与真实 WebSocket，终端为模拟输出。

## 构建

```bash
npm run build      # tsc --noEmit + vite build
```
