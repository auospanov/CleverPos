-- Minimal demo rows AFTER databaseschema.sql was applied to marketpos_demo.
-- Safe to re-run (INSERT IGNORE / fixed Oids).

INSERT IGNORE INTO fin_warehouse
  (Oid, Disabled, Code, Designation, IsDefault)
VALUES
  ('aaaaaaaa-0001-0001-0001-000000000001', 0, 'DEMO1', 'Демо магазин', 1);

INSERT IGNORE INTO fin_configurationpaymentmethod
  (Oid, Disabled, Token, Designation)
VALUES
  ('aaaaaaaa-0002-0001-0001-000000000001', 0, 'MONEY', 'Наличные'),
  ('aaaaaaaa-0002-0001-0001-000000000002', 0, 'CARD', 'Карта');

INSERT IGNORE INTO fin_documentfinancetype
  (Oid, Acronym, Designation)
VALUES
  ('aaaaaaaa-0003-0001-0001-000000000001', 'FS', 'Simplified Invoice');

INSERT IGNORE INTO cfg_configurationcurrency
  (Oid, Disabled, Acronym)
VALUES
  ('aaaaaaaa-0004-0001-0001-000000000001', 0, 'KZT');

INSERT IGNORE INTO fin_article
  (Oid, Disabled, Code, Designation, BarCode, Price1, Accounting)
VALUES
  ('aaaaaaaa-0005-0001-0001-000000000001', 0, '1001', 'Кофе американо', '4600001001', 700, 100),
  ('aaaaaaaa-0005-0001-0001-000000000002', 0, '1002', 'Чай чёрный', '4600001002', 450, 100),
  ('aaaaaaaa-0005-0001-0001-000000000003', 0, '1003', 'Вода 0.5л', '4600001003', 250, 100);

INSERT IGNORE INTO fin_articlewarehouse
  (Oid, Disabled, Article, Warehouse, Quantity)
VALUES
  ('aaaaaaaa-0006-0001-0001-000000000001', 0, 'aaaaaaaa-0005-0001-0001-000000000001', 'aaaaaaaa-0001-0001-0001-000000000001', 100),
  ('aaaaaaaa-0006-0001-0001-000000000002', 0, 'aaaaaaaa-0005-0001-0001-000000000002', 'aaaaaaaa-0001-0001-0001-000000000001', 100),
  ('aaaaaaaa-0006-0001-0001-000000000003', 0, 'aaaaaaaa-0005-0001-0001-000000000003', 'aaaaaaaa-0001-0001-0001-000000000001', 100);
