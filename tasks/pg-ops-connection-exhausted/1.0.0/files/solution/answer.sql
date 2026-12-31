-- SELECT pid, usename, state, query FROM pg_stat_activity WHERE query LIKE '%pg_sleep%';
SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE query LIKE '%pg_sleep%';
SELECT COUNT(*) FROM pg_stat_activity WHERE usename = 'postgres';
