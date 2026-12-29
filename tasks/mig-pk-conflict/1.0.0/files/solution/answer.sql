-- 目标端为 PostgreSQL
DELETE FROM orders WHERE id NOT IN (1,2,3,4,5,6,7,8,9,10);
INSERT INTO orders (id, amount) VALUES (1,10),(2,20),(3,30),(4,40)
  ON CONFLICT (id) DO UPDATE SET amount = EXCLUDED.amount;
ALTER TABLE orders ADD PRIMARY KEY (id);
