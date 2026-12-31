-- -- 从库
SHOW recovery_min_apply_delay;
ALTER SYSTEM RESET recovery_min_apply_delay;
SELECT pg_reload_conf();
-- 主库观察
SELECT application_name, state, replay_lag FROM pg_stat_replication;
-- 主从分别执行
SELECT COUNT(*), SUM(amount) FROM orders;
