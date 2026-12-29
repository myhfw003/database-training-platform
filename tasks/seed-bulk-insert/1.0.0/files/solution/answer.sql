-- MySQL 8 递归 CTE 一次性写入 1000 行（无需存储过程与 DELIMITER）
INSERT INTO orders (id, customer_name, status, amount, created_at)
WITH RECURSIVE seq(n) AS (
  SELECT 1
  UNION ALL
  SELECT n + 1 FROM seq WHERE n < 1000
)
SELECT n,
       CONCAT('CUST-', LPAD(n, 5, '0')),
       ELT(1 + (n % 3), 'pending', 'paid', 'cancelled'),
       ROUND(10 + (n % 490), 2),
       TIMESTAMPADD(MINUTE, n, '2026-01-01 00:00:00')
FROM seq;
