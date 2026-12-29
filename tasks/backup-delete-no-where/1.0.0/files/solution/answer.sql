-- 1) 用 mysqlbinlog 解析 binlog，找到故障前的完整数据
-- mysqlbinlog --base64-output=DECODE-ROWS -v /var/lib/mysql-data/binlog.000001 > /workspace/backup/binlog.sql
-- 2) 提取删除前的 INSERT 行恢复（或从逻辑备份 /workspace/backup/orders.sql 导入）
-- 示例：把解析出的 INSERT 语句重新执行
-- 3) 校验行数与金额合计
SELECT COUNT(*), SUM(amount) FROM orders;
