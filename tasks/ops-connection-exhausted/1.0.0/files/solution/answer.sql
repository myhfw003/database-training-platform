SELECT id, user, command, time FROM information_schema.processlist WHERE command = 'Query' AND info LIKE 'SELECT SLEEP%';
-- KILL <id>;
