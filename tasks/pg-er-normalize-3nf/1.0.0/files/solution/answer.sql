-- CREATE TABLE products (id SERIAL PRIMARY KEY, name VARCHAR(100) NOT NULL, price NUMERIC(10,2) NOT NULL);
CREATE TABLE order_items (id SERIAL PRIMARY KEY, order_id INT NOT NULL, product_id INT NOT NULL, quantity INT NOT NULL);
INSERT INTO order_items (order_id, product_id, quantity) SELECT id, 1, quantity FROM orders_wide;
ALTER TABLE orders_wide DROP COLUMN customer_name;
