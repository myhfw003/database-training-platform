-- CREATE INDEX idx_orders_status ON orders(status);
EXPLAIN SELECT id, amount FROM orders WHERE status = 'paid';
