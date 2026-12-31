-- CREATE ROLE app_ro LOGIN PASSWORD 'Readonly#2026';
GRANT SELECT ON orders TO app_ro;
SELECT grantee, table_name, privilege_type FROM information_schema.role_table_grants WHERE grantee = 'app_ro';
