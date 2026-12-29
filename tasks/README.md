# 内置任务包

本目录存放平台内置实验包，目录结构 `tasks/{taskId}/{semver}/`，格式见 `docs/04-任务包规范.md`。
已按 `docs/08-实施计划.md` §4 补齐 22 个内置任务包（各 1.0.0）；静态校验见 `backend/tests/Dtp.Tests/BuiltinPackagesTests.cs`，部署时由 `deploy/scripts/import-builtin-tasks.sh` 导入。
