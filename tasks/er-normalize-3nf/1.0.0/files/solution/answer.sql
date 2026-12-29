CREATE TABLE customers (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(50) NOT NULL, phone VARCHAR(20));
CREATE TABLE products (id INT PRIMARY KEY AUTO_INCREMENT, name VARCHAR(80) NOT NULL, price DECIMAL(10,2) NOT NULL);
CREATE TABLE order_items (id INT PRIMARY KEY AUTO_INCREMENT, order_id INT, product_id INT, quantity INT);
CREATE TABLE orders (id INT PRIMARY KEY AUTO_INCREMENT, customer_id INT, status VARCHAR(20));
INSERT INTO customers(name, phone) VALUES ('张三','13800000001'), ('李四','13800000002');
INSERT INTO products(name, price) VALUES ('键盘',199.00), ('鼠标',89.00), ('显示器',1299.00);
INSERT INTO orders VALUES (1,1,'paid'), (2,1,'paid'), (3,2,'pending');
INSERT INTO order_items(order_id, product_id, quantity) VALUES (1,1,2), (2,2,3), (3,3,1);
ALTER TABLE orders_wide DROP COLUMN customer_name, DROP COLUMN customer_phone, DROP COLUMN product_name, DROP COLUMN product_price;
