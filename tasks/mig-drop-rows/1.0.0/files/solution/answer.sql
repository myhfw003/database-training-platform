INSERT INTO orders (id, amount)
SELECT g, g FROM generate_series(1, 20) g
ON CONFLICT (id) DO NOTHING;
