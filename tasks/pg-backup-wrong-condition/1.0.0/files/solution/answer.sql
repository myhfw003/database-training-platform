-- psql -h 127.0.0.1 -U postgres -d training -c "DROP TABLE IF EXISTS orders;"
psql -h 127.0.0.1 -U postgres -d training -f /workspace/backup/database.sql
SELECT COUNT(*), SUM(amount) FROM orders WHERE status = 'paid';
