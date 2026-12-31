-- CREATE TABLE customers (id BIGSERIAL PRIMARY KEY, name VARCHAR(64) NOT NULL, phone VARCHAR(32), email VARCHAR(128));
CREATE TABLE orders (id BIGSERIAL PRIMARY KEY, customer_id BIGINT NOT NULL, order_no VARCHAR(32) NOT NULL UNIQUE, status VARCHAR(20) NOT NULL DEFAULT 'pending', total_amount NUMERIC(12,2) NOT NULL DEFAULT 0, created_at TIMESTAMP NOT NULL DEFAULT now());
CREATE TABLE order_items (id BIGSERIAL PRIMARY KEY, order_id BIGINT NOT NULL, product_name VARCHAR(128) NOT NULL, quantity INT NOT NULL, unit_price NUMERIC(10,2) NOT NULL);
ALTER TABLE orders ADD CONSTRAINT fk_orders_customers FOREIGN KEY (customer_id) REFERENCES customers(id);
ALTER TABLE order_items ADD CONSTRAINT fk_items_orders FOREIGN KEY (order_id) REFERENCES orders(id);
