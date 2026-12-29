CREATE TABLE orders_wide (
  id INT PRIMARY KEY,
  customer_name VARCHAR(50) NOT NULL,
  customer_phone VARCHAR(20) NOT NULL,
  product_name VARCHAR(80) NOT NULL,
  product_price DECIMAL(10,2) NOT NULL,
  quantity INT NOT NULL,
  status VARCHAR(20) NOT NULL
);
INSERT INTO orders_wide VALUES
  (1, '张三', '13800000001', '键盘', 199.00, 2, 'paid'),
  (2, '张三', '13800000001', '鼠标', 89.00, 3, 'paid'),
  (3, '李四', '13800000002', '显示器', 1299.00, 1, 'pending');
