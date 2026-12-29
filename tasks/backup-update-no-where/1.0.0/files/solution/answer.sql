-- 从 binlog 的 UPDATE_BEFORE 镜像恢复每行原来的 status
-- UPDATE orders SET status = '<原值>' WHERE id = <id>;
SELECT COUNT(DISTINCT status) FROM orders;
