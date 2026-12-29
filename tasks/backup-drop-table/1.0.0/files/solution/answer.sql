-- 恢复表结构（可从 binlog 中的 CREATE TABLE 或备份脚本获得）后，从备份/INSERT 语句恢复数据
CREATE TABLE orders (
  id INT PRIMARY KEY,
  customer_name VARCHAR(50) NOT NULL,
  status VARCHAR(20) NOT NULL,
  amount DECIMAL(10,2) NOT NULL,
  created_at DATETIME NOT NULL
);
-- 将 /workspace/backup/binlog.sql 中故障前的 INSERT 语句导入本表
