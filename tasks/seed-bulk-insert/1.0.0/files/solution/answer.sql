DELIMITER //
CREATE PROCEDURE fill_orders(IN n INT)
BEGIN
  DECLARE i INT DEFAULT 1;
  DECLARE s VARCHAR(20);
  WHILE i <= n DO
    SET s = ELT(1 + (i MOD 3), 'pending', 'paid', 'cancelled');
    INSERT INTO orders VALUES (i, CONCAT('CUST-', LPAD(i, 5, '0')), s, ROUND(10 + RAND() * 490, 2), NOW());
    SET i = i + 1;
  END WHILE;
END//
DELIMITER ;
CALL fill_orders(1000);
