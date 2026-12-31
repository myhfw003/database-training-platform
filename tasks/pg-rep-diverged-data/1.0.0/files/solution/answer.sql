-- -- 主库
SELECT application_name, state, replay_lag FROM pg_stat_replication;
-- 拓扑视图 → standby → 重建从库
SELECT COUNT(*), SUM(amount) FROM orders;  -- 主从对比
