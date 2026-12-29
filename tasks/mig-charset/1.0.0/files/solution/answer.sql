ALTER DATABASE training CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci;
ALTER TABLE customers CONVERT TO CHARACTER SET utf8mb4;
-- 被 latin1 破坏的数据需从源端重新导入
DELETE FROM customers;
INSERT INTO customers VALUES (1, '张三'), (2, '李四');
