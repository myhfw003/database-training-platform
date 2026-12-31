-- INSERT INTO orders (id, customer_name, status, amount, created_at)
WITH RECURSIVE seq(n) AS (SELECT 1 UNION ALL SELECT n + 1 FROM seq WHERE n < 1000)
SELECT n, 'CUST-' || LPAD(n::text, 5, '0'), (ARRAY['pending','paid','cancelled'])[1 + (n % 3)], ROUND((10 + (n % 490))::numeric, 2), TIMESTAMP '2026-01-01 00:00:00' + (n || ' minutes')::interval
FROM seq;
