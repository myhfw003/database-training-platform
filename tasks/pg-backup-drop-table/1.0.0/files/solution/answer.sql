-- psql -h 127.0.0.1 -U postgres -d training -f /workspace/backup/database.sql
SELECT COUNT(*), SUM(amount) FROM orders;
