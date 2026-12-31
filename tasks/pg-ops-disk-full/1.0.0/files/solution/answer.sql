-- du -sh /var/lib/postgresql/data-layer/*
rm -f /var/lib/postgresql/data-layer/.dtp-diskfill.bin
df -h /var/lib/postgresql/data-layer
INSERT INTO orders (id, customer_name, status, amount, created_at) VALUES (9999,'test','paid',1,'2026-01-01 00:00:00');
