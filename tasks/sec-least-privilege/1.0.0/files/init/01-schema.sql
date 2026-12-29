CREATE TABLE orders (id INT PRIMARY KEY, customer_name VARCHAR(50), amount DECIMAL(10,2));
CREATE TABLE secrets (id INT PRIMARY KEY, secret VARCHAR(100));
INSERT INTO orders VALUES (1, '张三', 100.00);
INSERT INTO secrets VALUES (1, 'top-secret');
