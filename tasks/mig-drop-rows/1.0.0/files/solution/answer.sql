-- 目标端为 MySQL：用递归 CTE 补齐 1..20，已存在的行保持不变
INSERT INTO orders (id, amount)
WITH RECURSIVE seq(n) AS (
  SELECT 1
  UNION ALL
  SELECT n + 1 FROM seq WHERE n < 20
)
SELECT n, n FROM seq
ON DUPLICATE KEY UPDATE amount = VALUES(amount);
