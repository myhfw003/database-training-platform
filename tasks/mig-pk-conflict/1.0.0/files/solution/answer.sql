-- 目标端为 MySQL：删除目标端多出的行，补齐源端 1..10，并恢复主键
DELETE FROM orders WHERE id NOT IN (1,2,3,4,5,6,7,8,9,10);
INSERT IGNORE INTO orders (id, amount) VALUES (1,10),(2,20),(3,30),(4,40);
ALTER TABLE orders ADD PRIMARY KEY (id);
