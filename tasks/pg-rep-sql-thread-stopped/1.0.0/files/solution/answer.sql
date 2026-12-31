-- -- 从库
SELECT pg_is_in_recovery(), pg_last_wal_replay_lsn();
SELECT pg_wal_replay_resume();
-- 主库
SELECT application_name, state, replay_lag FROM pg_stat_replication;
-- 主从对比
SELECT COUNT(*), SUM(amount) FROM orders;
