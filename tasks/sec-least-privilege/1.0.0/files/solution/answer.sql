CREATE USER 'app_ro'@'%' IDENTIFIED BY 'Readonly#2026';
GRANT SELECT ON training.orders TO 'app_ro'@'%';
FLUSH PRIVILEGES;
