-- 拓扑视图 → primary → 启动
-- 主库
SELECT application_name, state, replay_lag FROM pg_stat_replication;
-- 主从分别执行
SELECT COUNT(*), SUM(amount) FROM orders;
