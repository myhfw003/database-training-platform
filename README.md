# 数据库训练平台（DatabaseTrainingPlatform）

面向所有有数据库实操需求的人（不限于学生）的在线训练平台：按典型场景（设计、生成模拟数据、备份、迁移、性能、安全、主从复制）提供可动手的沙箱实验，带故障注入，操作过程中以“完成度”实时反馈。任何人可开放注册，所有注册用户权限平等；管理员只负责平台配置与用户管理。

设计文档见 `docs/`，可交互的高保真原型见 `prototype/`（纯前端 mock，定稿样稿）。

## 当前进度

| 里程碑 | 内容 | 状态 |
|---|---|---|
| M0 | 仓库骨架与基础设施（后端解决方案、EF 迁移骨架、compose、部署脚本、前端骨架） | 已完成（代码级；本机无 Docker，`docker compose up` 未实测） |
| M1 | 开放注册、场景目录、故障案例入口（后端接口、种子数据、SignalR Hub 骨架） | 已完成（代码级；无数据库环境未做接口联调） |
| M2 | 单节点沙箱、队列、状态机、终端与 SQL 网关 | 已完成（代码级；本机无 Docker/PostgreSQL，未做容器与接口联调） |
| M3 | 实验包、参数化、校验器、实时完成度 | 完成（代码级）：参数派生/渲染、完成度与提示折减、实时判定与九种校验器、周期判定、进度推送；实验包上传+静态检查、试运行、发布；数据生成器与真值写入；沙箱 init/seed 初始化。对象存储已切换为 MinIO（S3 兼容，官方镜像下架，由 build-minio-image.sh 源码构建） |
| M6（后端+前端） | ER 模型版本持久化（乐观锁、20 版保留、终态冻结）、正向 DDL（MySQL/PG）、反向导入（information_schema）、erModelAssert 判定；**React Flow 画布**（表/列/主键/外键/索引编辑、拖拽布局、撤销重做 50 步、5 秒自动保存、模型校验提示、DDL 预览/复制/在沙箱执行、导出 SQL/PNG/SVG、反向导入替换/合并） | 完成，已在 Docker 部署环境用浏览器实测 |
| M7（用户端部分） | 正式前端：登录/注册、场景广场+故障案例、实验详情、工作区（完成度环+倒计时+下降提示、提示/立即检查、**Monaco SQL 工作台**（角色选择、Ctrl+Enter、CSV 导出、SQL 历史、语句反馈）、**xterm.js 终端**（按角色分标签、自适应、64KB 粘贴上限）、文件、ER 建模、拓扑）、我的记录；SignalR 订阅 + 轮询兜底 | 完成，已在 Docker 部署环境用浏览器实测（含迁移拓扑 target 角色终端/SQL） |
| M4（故障注入） | 故障注入执行器（BIZ sql、OPS container/control）、`files/injections` 解包与注入脚本、40 个故障目录类型种子、注入时机校验 | 完成（代码级，未在 Docker 环境实测）：BIZ 全部、OPS-DISK-FULL / SERVICE-STOPPED / BACKUP-FILE-TRUNCATED / LOCK-CONTENTION / DEADLOCK / CONNECTION-EXHAUSTED / SLOW-QUERY / CONFIG-OVERRIDE / BINLOG-DISABLED；OPS-DATA-DIR-CORRUPT 与 MIG/REP 执行器待 M5 |
| M5（主从与迁移拓扑） | 多节点编排（mysql-replication / pg-replication / migration）、内置拓扑脚本（mysql-setup-replication、mysql-rebuild-replica、pg-setup-replication、pg-reset-standby）、topologySetup 执行、rebuild_replica 作业与接口、MIG/REP 全部故障类型注入（含 OPS-DATA-DIR-CORRUPT）、工具箱镜像定义与白名单 | 完成（代码级，未在 Docker 环境实测）；REP-SERVER-ID-DUPLICATE 限定 MySQL 拓扑（PG 无 server_id 语义），REP-SKIPPED-TRANSACTION 在 PG 上按文档无等价操作，通过“重建从库”恢复 |
| M7（管理端与发布端） | 发布者页面（上传/校验/试运行/发布/我的实验包/统计）、`GET /api/v1/packages`、`GET /api/v1/me/stats`、`GET /api/v1/packages/{slug}/versions/{version}/trial`；管理员页面（用户管理、平台配置、系统状态、实验包下线与全平台统计）及对应接口 | 完成（前端构建通过，未与后端联调） |
| M8（内置任务包与导入） | 22 个 MySQL/迁移内置任务包（tasks/{id}/1.0.0，含 init/seed/injections/校验点/参考解答）、`import-builtin-tasks` CLI、`deploy/scripts/import-builtin-tasks.sh` 并接入 `init-platform.sh`、`BuiltinPackagesTests` 全量静态校验、容器 start/stop 控制（F-11-04）、试运行 100% 门禁脚本 `verify-builtin-tasks.sh` 与 50 并发压测脚本 `load-test.sh` | 完成；已在 Docker 29.10 + 用户态 PostgreSQL 17 真实联调通过：single（er-order-design、perf-index-choice、seed-bulk-insert 100%）、mysql-replication（rep-sql-thread-stopped）、pg-replication（试运行 100%→发布门禁）、migration（mig-charset）、OPS-SERVICE-STOPPED 容器启停→100%、内置包导入幂等、compose 整套部署（init-platform/healthcheck；对象存储切换为 MinIO 后本地以源码构建镜像联调）、backup-db + pg_restore 恢复演练、50 并发读接口压测（P95≈21ms）、pack-offline 生成 675MB 离线包并 load-offline 校验通过。MinIO 真实镜像联调见本轮记录 |
| 公测加固（P0/P1 与小项） | Worker 重启/整机重启后恢复实验会话（沙箱容器 `unless-stopped`、连接信息加密持久化、自动重连沙箱网络）；拓扑图组件（5 秒自动刷新，主从复制状态实时展示）；Monaco SQL 工作台与 xterm 终端增强；完成度环与倒计时；我的记录（时长、重看、重来）与实验完成记录页；登录页快捷账号直登（`QUICK_LOGIN_ENABLED` 开关，仅内网公测）；首页引擎/难度筛选与首次登录兴趣引导；备份类实验故障前自动逻辑备份（`preFaultBackup`）与终端恢复；rep-lag 故障注入改为持续写入的真实延迟并修正阈值；自动校准脚本支持终端恢复策略 | 已完成并在局域网 Docker 部署实测：`https://172.16.90.247`，22/22 内置实验自动校准达到 100%，内网 CA 证书、cron 定时任务、整机重启恢复演练（`systemctl restart docker`）均验证通过 |

## 目录结构

```text
.
├─ docs/          设计文档 00–09（需求、架构、数据模型、任务包、故障注入、评分、部署、实施计划、前端）
├─ prototype/     可运行前端原型（React + Vite + antd，全 mock）
├─ frontend/      正式前端（M0 为最小骨架，M1 起按 docs/09 实现）
├─ backend/       .NET 10 后端解决方案
│  ├─ src/Dtp.Api       API 宿主（含 EF Core 迁移）
│  ├─ src/Dtp.Worker    Worker 宿主（唯一挂载 Docker socket）
│  ├─ src/Dtp.Shared    共享契约与健康报告
│  └─ tests/Dtp.Tests   单元/集成测试
├─ tasks/         内置任务包（M3 起填充）
└─ deploy/        docker compose、Nginx 配置、Dockerfile、运维脚本
```

## 本地开发

后端（.NET SDK 10）：

```bash
cd backend
dotnet build DatabaseTrainingPlatform.slnx
dotnet test DatabaseTrainingPlatform.slnx
# 生成迁移（需要已安装本地工具 dotnet-ef，见 backend/dotnet-tools.json）
dotnet dotnet-ef migrations add <Name> --project src/Dtp.Api --startup-project src/Dtp.Api --output-dir Data/Migrations
```

前端（Node 24+）：

```bash
cd frontend
npm install
npm run build
npm run dev      # 代理 /api 到 http://localhost:8080
```

原型（独立，不参与上线）：

```bash
cd prototype
npm install
npm run dev
```

## 部署（单机 Docker Compose）

```bash
cd deploy
cp .env.example .env      # 填写 POSTGRES_PASSWORD、JWT_SIGNING_KEY、INTERNAL_HMAC_KEY、MINIO_ROOT_PASSWORD、BOOTSTRAP_ADMIN_* 等
docker compose up -d
./scripts/init-platform.sh
```

- 健康检查：`http://<宿主机>/healthz`（经 nginx 到 API），以及 `docker compose ps` 中 api / worker / nginx 的 healthy 状态。
- 离线包：在联网构建机执行 `deploy/scripts/pack-offline.sh`，产物拷到宿主机解压后执行 `load-offline.sh` → `docker compose up -d` → `init-platform.sh`。
- 元数据库每日备份：宿主机 cron 调用 `deploy/scripts/backup-db.sh`；健康巡检：`deploy/scripts/healthcheck.sh`。

详细见 `docs/07-部署与运维.md`。

## 文档索引

| 文档 | 内容 |
|---|---|
| `docs/00-总览.md` | 定位、硬性约束、术语、决策记录 |
| `docs/01-需求规格.md` | 角色、权限矩阵、功能与非功能需求 |
| `docs/02-系统架构.md` | 模块、状态机、网络与安全、实时判定 |
| `docs/03-数据模型.md` | 表结构、枚举、索引 |
| `docs/04-任务包规范.md` | 任务包 YAML、参数化、校验器、限制 |
| `docs/05-故障注入目录.md` | 故障编号、执行器、注入方式 |
| `docs/06-评分与校验.md` | 完成度公式、实时判定、校验器语义 |
| `docs/07-部署与运维.md` | 镜像、离线包、Nginx、备份、故障恢复 |
| `docs/08-实施计划.md` | 里程碑与验收标准 |
| `docs/09-前端与原型设计.md` | 路由、布局、组件、SignalR 事件、主题 |


## PostgreSQL 主推实验包

- 原 22 个内置实验保留不变（18 个 MySQL + 4 个 PG→MySQL 迁移）。
- 新增 17 个 PostgreSQL 版主推实验包（slug 以 `pg-` 开头）：设计 2、造数 1、备份 4、性能 3、安全 1、单库运维 3、主从复制 4（误跳事务在 PG 无等价故障，不提供 PG 版）。
- 首页按场景排序时 PostgreSQL 版优先展示并带「主推」标记；MySQL 版继续可用，便于差异对比与过渡教学。
- 运行：`deploy/scripts/import-builtin-tasks.sh` 导入；`BuiltinPackagesTests` 覆盖全部 39 个内置包静态校验。
