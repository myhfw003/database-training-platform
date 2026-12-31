-- CREATE INDEX idx_orders_status_created ON orders(status, created_at);
EXPLAIN SELECT id, amount FROM orders WHERE status = 'paid' ORDER BY created_at DESC LIMIT 20;
