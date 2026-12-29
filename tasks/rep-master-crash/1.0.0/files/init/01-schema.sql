CREATE TABLE orders (
  id INT PRIMARY KEY,
  customer_name VARCHAR(50) NOT NULL,
  status VARCHAR(20) NOT NULL,
  amount DECIMAL(10,2) NOT NULL,
  created_at DATETIME NOT NULL
);
