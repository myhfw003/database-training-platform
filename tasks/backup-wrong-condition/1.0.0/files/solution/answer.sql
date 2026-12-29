-- 用 mysqlbinlog 定位 DELETE 事件，提取 status='paid' 的原始行并 INSERT 回去
-- INSERT INTO orders (id, customer_name, status, amount, created_at) VALUES (...);
SELECT COUNT(*), SUM(amount) FROM orders;
