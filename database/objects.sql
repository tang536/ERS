-- 数据库对象定义：视图 / 函数 / 触发器 / 存储过程 / 事件。
-- 本文件是这些对象的唯一定义处，后端启动时由 back/Data/SchemaObjects.cs 按内容哈希幂等安装。
-- 手工执行：USE erental; 再 source 本文件。

DROP FUNCTION IF EXISTS `fn_effective_daily_rent`;
DELIMITER $$
CREATE FUNCTION `fn_effective_daily_rent`(
  p_vehicle_id INT
)
RETURNS DECIMAL(10, 2)
READS SQL DATA
BEGIN
  DECLARE v_rent   DECIMAL(10, 2);
  DECLARE v_global DECIMAL(10, 2);

  SELECT `daily_rent`
    INTO v_rent
    FROM `vehicle`
   WHERE `vehicle_id` = p_vehicle_id;

  IF v_rent IS NULL THEN
    SELECT CAST(NULLIF(`config_value`, '') AS DECIMAL(10, 2))
      INTO v_global
      FROM `system_config`
     WHERE `config_key` = 'daily_rent';
    SET v_rent = v_global;
  END IF;

  RETURN COALESCE(v_rent, 30.00);
END$$
DELIMITER ;

DROP FUNCTION IF EXISTS `fn_member_discount`;
DELIMITER $$
CREATE FUNCTION `fn_member_discount`(
  p_member_level VARCHAR(20)
)
RETURNS DECIMAL(3, 2)
READS SQL DATA
BEGIN
  DECLARE v_discount DECIMAL(3, 2);

  SELECT `discount`
    INTO v_discount
    FROM `member_rights`
   WHERE `member_level` = p_member_level COLLATE utf8mb4_unicode_ci
   LIMIT 1;

  RETURN COALESCE(v_discount, 1.00);
END$$
DELIMITER ;

DROP FUNCTION IF EXISTS `fn_billable_hours`;
DELIMITER $$
CREATE FUNCTION `fn_billable_hours`(
  p_start DATETIME,
  p_end   DATETIME
)
RETURNS INT
DETERMINISTIC
BEGIN
  RETURN GREATEST(1, CEIL(TIMESTAMPDIFF(SECOND, p_start, COALESCE(p_end, p_start)) / 3600));
END$$
DELIMITER ;

DROP FUNCTION IF EXISTS `fn_vehicle_has_active_order`;
DELIMITER $$
CREATE FUNCTION `fn_vehicle_has_active_order`(
  p_vehicle_id       INT,
  p_exclude_order_id INT
)
RETURNS INT
READS SQL DATA
BEGIN
  DECLARE v_count INT DEFAULT 0;

  SELECT COUNT(*)
    INTO v_count
    FROM `rental_order` o
   WHERE o.`vehicle_id` = p_vehicle_id
     AND (p_exclude_order_id IS NULL OR o.`order_id` <> p_exclude_order_id)
     AND o.`order_status` IN ('待支付', '已支付', '租赁中')
   LIMIT 1;

  RETURN v_count;
END$$
DELIMITER ;

-- 视图：把列表/详情需要的联表与派生字段收口到数据库；
-- LATERAL 子查询只取每单最新的一条支付/补缴聚合，避免整表分组后物化。
CREATE OR REPLACE SQL SECURITY INVOKER VIEW `v_order_overview` AS
SELECT
  o.`order_id`,
  o.`order_no`,
  o.`customer_id`,
  c.`full_name`       AS `customer_name`,
  c.`contact_phone`   AS `customer_phone`,
  c.`id_card`         AS `customer_id_card`,
  o.`vehicle_id`,
  v.`vehicle_no`,
  v.`brand`           AS `vehicle_brand`,
  v.`image_url`       AS `vehicle_image_url`,
  o.`lease_start`,
  o.`lease_end`,
  o.`actual_return`,
  o.`total_rent`,
  o.`discount_amount`,
  o.`addon_fee`,
  o.`customer_coupon_id`,
  o.`points_used`,
  o.`rent_discount`,
  o.`daily_rent`,
  o.`price_factor`,
  o.`deposit`,
  o.`order_status`,
  o.`create_time`,
  o.`cancel_reason`,
  o.`early_return_status`,
  o.`operator_id`,
  s.`actual_rent`,
  op.`pay_type`,
  CASE
    WHEN o.`lease_end` < NOW()
     AND o.`order_status` NOT IN ('已完结', '已取消', '已完成')
    THEN 1 ELSE 0
  END                 AS `is_overdue`,
  fn_member_discount(c.`member_level`) AS `member_discount`,
  fn_billable_hours(o.`lease_start`, COALESCE(o.`actual_return`, NOW())) AS `billable_hours`
FROM `rental_order` o
LEFT JOIN `customer` c ON c.`customer_id` = o.`customer_id`
LEFT JOIN `vehicle`  v ON v.`vehicle_id`  = o.`vehicle_id`
LEFT JOIN `settle_record` s ON s.`order_id` = o.`order_id`
LEFT JOIN LATERAL (
  SELECT p.`pay_type`
    FROM `payment_record` p
   WHERE p.`order_id` = o.`order_id`
     AND p.`biz_type` = 'order'
   ORDER BY p.`pay_id` DESC
   LIMIT 1
) op ON TRUE;

CREATE OR REPLACE SQL SECURITY INVOKER VIEW `v_settlement_bill` AS
SELECT
  s.`settle_id`,
  s.`order_id`,
  s.`actual_rent`,
  s.`overdue_fee`,
  s.`damage_fee`,
  s.`refund_amount`,
  s.`supplement_amount`,
  s.`settle_time`,
  s.`operator_id`,
  s.`remark`,
  o.`order_no`,
  o.`customer_id`,
  c.`full_name`   AS `customer_name`,
  v.`vehicle_no`,
  COALESCE(pm.`paid_amount`, 0) AS `supplement_paid`,
  CASE
    WHEN s.`supplement_amount` <= 0
      OR COALESCE(pm.`paid_amount`, 0) >= s.`supplement_amount` - 0.01
    THEN 1 ELSE 0
  END             AS `supplement_collected`,
  paid.`pay_type` AS `supplement_channel`,
  pm.`pending_pay_id` AS `supplement_pending_pay_id`
FROM `settle_record` s
LEFT JOIN `rental_order` o ON o.`order_id`  = s.`order_id`
LEFT JOIN `customer`     c ON c.`customer_id` = o.`customer_id`
LEFT JOIN `vehicle`      v ON v.`vehicle_id`  = o.`vehicle_id`
LEFT JOIN LATERAL (
  SELECT
    SUM(CASE WHEN p.`pay_status` = '已支付' THEN p.`pay_amount` ELSE 0 END) AS `paid_amount`,
    MAX(CASE WHEN p.`pay_status` = '已支付' THEN p.`pay_id` END) AS `paid_pay_id`,
    MAX(CASE WHEN p.`pay_status` = '待支付' THEN p.`pay_id` END) AS `pending_pay_id`
  FROM `payment_record` p
  WHERE p.`order_id` = s.`order_id`
    AND p.`biz_type` = 'supplement'
) pm ON TRUE
LEFT JOIN `payment_record` paid ON paid.`pay_id` = pm.`paid_pay_id`;

CREATE OR REPLACE SQL SECURITY INVOKER VIEW `v_vehicle_maintenance_due` AS
SELECT
  d.`vehicle_id`,
  d.`vehicle_no`,
  d.`brand`,
  d.`vehicle_status`,
  d.`buy_time`,
  d.`last_finish_time`,
  d.`basis_time`,
  d.`days_since`,
  d.`cycle_days`,
  CASE
    WHEN d.`cycle_days` <= 0 THEN 0
    WHEN d.`basis_time` IS NULL THEN 0
    WHEN d.`days_since` >= d.`cycle_days` THEN 1
    ELSE 0
  END AS `is_due`
FROM (
  SELECT
    v.`vehicle_id`,
    v.`vehicle_no`,
    v.`brand`,
    v.`vehicle_status`,
    v.`buy_time`,
    m.`last_finish_time`,
    COALESCE(m.`last_finish_time`, v.`buy_time`) AS `basis_time`,
    CASE
      WHEN COALESCE(m.`last_finish_time`, v.`buy_time`) IS NULL THEN NULL
      ELSE TIMESTAMPDIFF(DAY, COALESCE(m.`last_finish_time`, v.`buy_time`), NOW())
    END AS `days_since`,
    COALESCE(CAST(NULLIF(cfg.`config_value`, '') AS DECIMAL(10, 0)), 90) AS `cycle_days`
  FROM `vehicle` v
  LEFT JOIN (
    SELECT `vehicle_id`, MAX(`finish_time`) AS `last_finish_time`
      FROM `maintenance_order`
     WHERE `finish_time` IS NOT NULL
     GROUP BY `vehicle_id`
  ) m ON m.`vehicle_id` = v.`vehicle_id`
  LEFT JOIN `system_config` cfg ON cfg.`config_key` = 'maintain_cycle_days'
  WHERE v.`vehicle_status` <> '报废'
) d;

DROP TRIGGER IF EXISTS `trg_order_status_transition`;
DELIMITER $$
-- 触发器：状态机合法性、续租时间、消息接收人类型、金额非负、优惠券状态、
-- 同一操作员单开班次等一致性约束，都在库侧兜底。
CREATE TRIGGER `trg_order_status_transition`
BEFORE UPDATE ON `rental_order`
FOR EACH ROW
BEGIN
  DECLARE v_msg VARCHAR(200);

  IF NEW.`order_status` NOT IN ('待支付', '已支付', '租赁中', '已完结', '已取消', '已完成') THEN
    SET v_msg = CONCAT('ERENTAL:订单状态值非法：', NEW.`order_status`);
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = v_msg;
  END IF;

  IF NEW.`order_status` <> OLD.`order_status` THEN
    IF NOT (
      (OLD.`order_status` = '待支付' AND NEW.`order_status` IN ('已支付', '已取消'))
      OR (OLD.`order_status` = '已支付' AND NEW.`order_status` IN ('租赁中', '已完结', '已取消'))
      OR (OLD.`order_status` = '租赁中' AND NEW.`order_status` = '已完结')
      OR (OLD.`order_status` = '已完成' AND NEW.`order_status` = '已完结')
    ) THEN
      SET v_msg = CONCAT('ERENTAL:订单状态不允许从「', OLD.`order_status`, '」变更为「', NEW.`order_status`, '」');
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = v_msg;
    END IF;
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_order_terminal_release`;
DELIMITER $$
CREATE TRIGGER `trg_order_terminal_release`
AFTER UPDATE ON `rental_order`
FOR EACH ROW
BEGIN
  IF NEW.`order_status` IN ('已完结', '已取消', '已完成')
     AND NEW.`order_status` <> OLD.`order_status` THEN
    UPDATE `vehicle` v
       SET v.`vehicle_status` = '空闲'
     WHERE v.`vehicle_id` = NEW.`vehicle_id`
       AND v.`vehicle_status` = '在租'
       AND fn_vehicle_has_active_order(NEW.`vehicle_id`, NEW.`order_id`) = 0;
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_renewal_sync_lease`;
DELIMITER $$
CREATE TRIGGER `trg_renewal_sync_lease`
AFTER INSERT ON `renewal_record`
FOR EACH ROW
BEGIN
  DECLARE v_status VARCHAR(10);

  IF NEW.`new_end_time` <= NEW.`old_end_time` THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:续租后的到期时间必须晚于原到期时间';
  END IF;

  SELECT `order_status` INTO v_status
    FROM `rental_order`
   WHERE `order_id` = NEW.`order_id`;

  IF v_status IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:续租记录必须关联有效订单';
  END IF;
  IF v_status NOT IN ('已支付', '租赁中') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单状态不允许续租';
  END IF;

  UPDATE `rental_order`
     SET `lease_end` = NEW.`new_end_time`
   WHERE `order_id` = NEW.`order_id`;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_payment_paid_insert`;
DELIMITER $$
CREATE TRIGGER `trg_payment_paid_insert`
AFTER INSERT ON `payment_record`
FOR EACH ROW
BEGIN
  IF NEW.`pay_status` = '已支付' THEN
    UPDATE `rental_order`
       SET `order_status` = '已支付'
     WHERE `order_id` = NEW.`order_id`
       AND `order_status` = '待支付';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_payment_paid_update`;
DELIMITER $$
CREATE TRIGGER `trg_payment_paid_update`
AFTER UPDATE ON `payment_record`
FOR EACH ROW
BEGIN
  IF NEW.`pay_status` = '已支付'
     AND OLD.`pay_status` <> '已支付' THEN
    UPDATE `rental_order`
       SET `order_status` = '已支付'
     WHERE `order_id` = NEW.`order_id`
       AND `order_status` = '待支付';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_message_receiver_insert`;
DELIMITER $$
CREATE TRIGGER `trg_message_receiver_insert`
BEFORE INSERT ON `message`
FOR EACH ROW
BEGIN
  IF NEW.`receiver_type` NOT IN ('customer', 'staff') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:消息接收人类型只能是 customer 或 staff';
  END IF;
  IF NEW.`receiver_id` IS NULL OR NEW.`receiver_id` <= 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:消息接收人 ID 无效';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_message_receiver_update`;
DELIMITER $$
CREATE TRIGGER `trg_message_receiver_update`
BEFORE UPDATE ON `message`
FOR EACH ROW
BEGIN
  IF NEW.`receiver_type` NOT IN ('customer', 'staff') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:消息接收人类型只能是 customer 或 staff';
  END IF;
  IF NEW.`receiver_id` IS NULL OR NEW.`receiver_id` <= 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:消息接收人 ID 无效';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_order_values_insert`;
DELIMITER $$
CREATE TRIGGER `trg_order_values_insert`
BEFORE INSERT ON `rental_order`
FOR EACH ROW
BEGIN
  IF NEW.`lease_end` <= NEW.`lease_start` THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:租期结束时间必须晚于开始时间';
  END IF;
  IF NEW.`order_status` NOT IN ('待支付', '已支付', '租赁中', '已完结', '已取消', '已完成') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单状态值非法';
  END IF;
  IF NEW.`total_rent` < 0 OR NEW.`deposit` < 0 OR NEW.`discount_amount` < 0
     OR NEW.`addon_fee` < 0 OR NEW.`points_used` < 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单金额或抵扣积分不能为负数';
  END IF;
  IF NEW.`rent_discount` < 0 OR NEW.`rent_discount` > 1 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:会员折扣率必须在 0 到 1 之间';
  END IF;
  IF NEW.`daily_rent` IS NOT NULL AND NEW.`daily_rent` <= 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单日租金快照必须大于 0';
  END IF;
  IF NEW.`price_factor` IS NOT NULL AND NEW.`price_factor` <= 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:动态定价系数必须大于 0';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_payment_values_insert`;
DELIMITER $$
CREATE TRIGGER `trg_payment_values_insert`
BEFORE INSERT ON `payment_record`
FOR EACH ROW
BEGIN
  IF NEW.`pay_amount` < 0 OR NEW.`refund_amount` < 0
     OR NEW.`refund_amount` > NEW.`pay_amount` THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付金额不能为负，退款金额不能超过支付金额';
  END IF;
  IF NEW.`pay_status` NOT IN ('待支付', '已支付', '已退款', '部分退款', '已取消') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付状态值非法';
  END IF;
  IF NEW.`biz_type` NOT IN ('order', 'supplement') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付业务类型只能是 order 或 supplement';
  END IF;
  IF NEW.`pay_status` IN ('已支付', '已退款', '部分退款') AND NEW.`pay_time` IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:已支付/退款流水必须有支付时间';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_payment_values_update`;
DELIMITER $$
CREATE TRIGGER `trg_payment_values_update`
BEFORE UPDATE ON `payment_record`
FOR EACH ROW
BEGIN
  IF NEW.`pay_amount` < 0 OR NEW.`refund_amount` < 0
     OR NEW.`refund_amount` > NEW.`pay_amount` THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付金额不能为负，退款金额不能超过支付金额';
  END IF;
  IF NEW.`pay_status` NOT IN ('待支付', '已支付', '已退款', '部分退款', '已取消') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付状态值非法';
  END IF;
  IF NEW.`biz_type` NOT IN ('order', 'supplement') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:支付业务类型只能是 order 或 supplement';
  END IF;
  IF NEW.`pay_status` IN ('已支付', '已退款', '部分退款') AND NEW.`pay_time` IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:已支付/退款流水必须有支付时间';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_customer_coupon_insert`;
DELIMITER $$
CREATE TRIGGER `trg_customer_coupon_insert`
BEFORE INSERT ON `customer_coupon`
FOR EACH ROW
BEGIN
  IF NEW.`status` NOT IN ('未使用', '已使用', '已过期') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:顾客券状态值非法';
  END IF;
  IF NEW.`status` = '已使用' AND (NEW.`order_id` IS NULL OR NEW.`use_time` IS NULL) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:已使用的顾客券必须关联订单和核销时间';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_customer_coupon_update`;
DELIMITER $$
CREATE TRIGGER `trg_customer_coupon_update`
BEFORE UPDATE ON `customer_coupon`
FOR EACH ROW
BEGIN
  IF NEW.`status` NOT IN ('未使用', '已使用', '已过期') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:顾客券状态值非法';
  END IF;
  IF NEW.`status` <> OLD.`status` AND NOT (
       (OLD.`status` = '未使用' AND NEW.`status` IN ('已使用', '已过期'))
    OR (OLD.`status` = '已使用' AND NEW.`status` = '未使用')
  ) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:顾客券状态迁移非法';
  END IF;
  IF NEW.`status` = '已使用' AND (NEW.`order_id` IS NULL OR NEW.`use_time` IS NULL) THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:已使用的顾客券必须关联订单和核销时间';
  END IF;
END$$
DELIMITER ;

DROP TRIGGER IF EXISTS `trg_shift_single_open`;
DELIMITER $$
CREATE TRIGGER `trg_shift_single_open`
BEFORE INSERT ON `shift`
FOR EACH ROW
BEGIN
  DECLARE v_open INT DEFAULT 0;

  IF NEW.`operator_id` IS NOT NULL AND NEW.`status` = '进行中' THEN
    SELECT COUNT(*)
      INTO v_open
      FROM `shift` s
     WHERE s.`operator_id` = NEW.`operator_id`
       AND s.`status` = '进行中'
     LIMIT 1;
    IF v_open > 0 THEN
      SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:该操作员已有进行中的班次';
    END IF;
  END IF;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_claim_vehicle`;
DELIMITER $$
-- 存储过程：占车/释放、取消、续租、超时回收；事务边界写在过程内部，应用层不再拼事务。
CREATE PROCEDURE `sp_claim_vehicle`(
  IN p_vehicle_id INT
)
SQL SECURITY INVOKER
BEGIN
  UPDATE `vehicle`
     SET `vehicle_status` = '在租'
   WHERE `vehicle_id` = p_vehicle_id
     AND `vehicle_status` = '空闲';

  SELECT ROW_COUNT() AS `claimed`;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_release_vehicle`;
DELIMITER $$
CREATE PROCEDURE `sp_release_vehicle`(
  IN p_vehicle_id       INT,
  IN p_exclude_order_id INT
)
SQL SECURITY INVOKER
BEGIN
  UPDATE `vehicle` v
     SET v.`vehicle_status` = '空闲'
   WHERE v.`vehicle_id` = p_vehicle_id
     AND v.`vehicle_status` = '在租'
     AND fn_vehicle_has_active_order(p_vehicle_id, p_exclude_order_id) = 0;

  SELECT ROW_COUNT() AS `released`;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_cancel_order`;
DELIMITER $$
CREATE PROCEDURE `sp_cancel_order`(
  IN p_order_id INT,
  IN p_reason   VARCHAR(200)
)
SQL SECURITY INVOKER
BEGIN
  DECLARE v_status     VARCHAR(10);
  DECLARE v_vehicle_id INT;
  DECLARE v_reason     VARCHAR(200);
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  SET SESSION innodb_lock_wait_timeout = 5;
  START TRANSACTION;

  SELECT `order_status`, `vehicle_id`
    INTO v_status, v_vehicle_id
    FROM `rental_order`
   WHERE `order_id` = p_order_id
   FOR UPDATE;

  IF v_status IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单不存在';
  END IF;
  IF v_status NOT IN ('待支付', '已支付') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:当前状态不可取消';
  END IF;

  SET v_reason = COALESCE(NULLIF(TRIM(p_reason), ''), '订单已取消');

  UPDATE `rental_order`
     SET `order_status` = '已取消',
         `cancel_reason` = v_reason
   WHERE `order_id` = p_order_id;

  UPDATE `payment_record`
     SET `pay_status` = '已取消'
   WHERE `order_id` = p_order_id
     AND `pay_status` = '待支付';

  UPDATE `vehicle` v
     SET v.`vehicle_status` = '空闲'
   WHERE v.`vehicle_id` = v_vehicle_id
     AND v.`vehicle_status` = '在租'
     AND fn_vehicle_has_active_order(v_vehicle_id, p_order_id) = 0;

  COMMIT;

  SELECT 1 AS `cancelled`;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_cancel_pending_order`;
DELIMITER $$
CREATE PROCEDURE `sp_cancel_pending_order`(
  IN p_order_id    INT,
  IN p_customer_id INT
)
SQL SECURITY INVOKER
BEGIN
  DECLARE v_status      VARCHAR(10);
  DECLARE v_customer_id INT;
  DECLARE v_vehicle_id  INT;
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  SET SESSION innodb_lock_wait_timeout = 5;
  START TRANSACTION;

  SELECT `order_status`, `customer_id`, `vehicle_id`
    INTO v_status, v_customer_id, v_vehicle_id
    FROM `rental_order`
   WHERE `order_id` = p_order_id
   FOR UPDATE;

  IF v_status IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单不存在';
  END IF;
  IF v_customer_id <> p_customer_id THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:无权操作该订单';
  END IF;
  IF v_status <> '待支付' THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:仅「待支付」的订单可以自助取消；已支付订单请联系门店处理';
  END IF;

  UPDATE `rental_order`
     SET `order_status` = '已取消',
         `cancel_reason` = '顾客主动取消（未支付）'
   WHERE `order_id` = p_order_id;

  UPDATE `payment_record`
     SET `pay_status` = '已取消'
   WHERE `order_id` = p_order_id
     AND `pay_status` = '待支付';

  UPDATE `vehicle` v
     SET v.`vehicle_status` = '空闲'
   WHERE v.`vehicle_id` = v_vehicle_id
     AND v.`vehicle_status` = '在租'
     AND fn_vehicle_has_active_order(v_vehicle_id, p_order_id) = 0;

  COMMIT;

  SELECT 1 AS `cancelled`;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_apply_renewal`;
DELIMITER $$
CREATE PROCEDURE `sp_apply_renewal`(
  IN p_order_id    INT,
  IN p_days        INT,
  IN p_operator_id INT
)
SQL SECURITY INVOKER
BEGIN
  DECLARE v_status       VARCHAR(10);
  DECLARE v_vehicle_id   INT;
  DECLARE v_daily_rent   DECIMAL(10, 2);
  DECLARE v_order_daily  DECIMAL(10, 2);
  DECLARE v_order_factor DECIMAL(5, 2);
  DECLARE v_renewal_id   INT;
  DECLARE v_fee          DECIMAL(10, 2);
  DECLARE v_old_end      DATETIME;
  DECLARE v_new_end      DATETIME;
  DECLARE v_renewal_time DATETIME;
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  IF p_days IS NULL OR p_days <= 0 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:续租天数必须大于 0 天';
  END IF;
  IF p_days > 365 THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:单次续租不能超过 365 天';
  END IF;

  SET SESSION innodb_lock_wait_timeout = 5;
  START TRANSACTION;

  SELECT o.`order_status`, o.`vehicle_id`, o.`lease_end`, o.`daily_rent`, o.`price_factor`
    INTO v_status, v_vehicle_id, v_old_end, v_order_daily, v_order_factor
    FROM `rental_order` o
   WHERE o.`order_id` = p_order_id
   FOR UPDATE;

  IF v_status IS NULL THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单不存在';
  END IF;
  IF v_status NOT IN ('已支付', '租赁中') THEN
    SIGNAL SQLSTATE '45000' SET MESSAGE_TEXT = 'ERENTAL:订单状态不允许续租';
  END IF;

  SET v_daily_rent = COALESCE(v_order_daily, fn_effective_daily_rent(v_vehicle_id));
  SET v_fee = ROUND(v_daily_rent * COALESCE(v_order_factor, 1.00) * p_days, 2);
  SET v_new_end = DATE_ADD(v_old_end, INTERVAL p_days DAY);
  SET v_renewal_time = NOW();

  INSERT INTO `renewal_record`
    (`order_id`, `renewal_days`, `renewal_fee`, `old_end_time`, `new_end_time`, `renewal_time`, `operator_id`)
  VALUES
    (p_order_id, p_days, v_fee, v_old_end, v_new_end, v_renewal_time, p_operator_id);

  SET v_renewal_id = LAST_INSERT_ID();
  COMMIT;

  SELECT
    v_renewal_id   AS `renewal_id`,
    p_order_id     AS `order_id`,
    p_days         AS `renewal_days`,
    v_fee          AS `renewal_fee`,
    v_old_end      AS `old_end_time`,
    v_new_end      AS `new_end_time`,
    v_renewal_time AS `renewal_time`,
    p_operator_id  AS `operator_id`;
END$$
DELIMITER ;

DROP PROCEDURE IF EXISTS `sp_cancel_expired_pending_orders`;
DELIMITER $$
CREATE PROCEDURE `sp_cancel_expired_pending_orders`(
  IN p_timeout_minutes INT,
  IN p_grace_minutes   INT,
  IN p_batch           INT
)
SQL SECURITY INVOKER
BEGIN
  DECLARE v_deadline       DATETIME;
  DECLARE v_grace_deadline DATETIME;
  DECLARE v_cancelled      INT;
  DECLARE EXIT HANDLER FOR SQLEXCEPTION
  BEGIN
    ROLLBACK;
    RESIGNAL;
  END;

  IF p_timeout_minutes IS NULL OR p_timeout_minutes <= 0 THEN
    SET p_timeout_minutes = 15;
  END IF;
  IF p_grace_minutes IS NULL OR p_grace_minutes < 0 THEN
    SET p_grace_minutes = 0;
  END IF;
  IF p_batch IS NULL OR p_batch <= 0 THEN
    SET p_batch = 200;
  END IF;

  SET v_deadline = DATE_SUB(NOW(), INTERVAL p_timeout_minutes MINUTE);
  SET v_grace_deadline = DATE_SUB(v_deadline, INTERVAL p_grace_minutes MINUTE);
  SET SESSION innodb_lock_wait_timeout = 5;
  START TRANSACTION;

  UPDATE `rental_order` AS o
     SET o.`order_status` = '已取消',
         o.`cancel_reason` = CASE
           WHEN EXISTS (
             SELECT 1
               FROM `payment_record` p
              WHERE p.`order_id` = o.`order_id`
                AND p.`pay_status` = '待支付'
                AND p.`pay_type` <> '待定'
           )
           THEN CONCAT('已发起支付但超过 ', p_timeout_minutes + p_grace_minutes, ' 分钟仍未完成，系统自动取消并释放车辆')
           ELSE CONCAT('超过 ', p_timeout_minutes, ' 分钟未支付，系统自动取消并释放车辆')
         END
   WHERE o.`order_status` = '待支付'
     AND o.`create_time` < v_deadline
     AND (
       o.`create_time` < v_grace_deadline
       OR NOT EXISTS (
         SELECT 1
           FROM `payment_record` p2
          WHERE p2.`order_id` = o.`order_id`
            AND p2.`pay_status` = '待支付'
            AND p2.`pay_type` <> '待定'
       )
     )
   ORDER BY o.`order_id`
   LIMIT p_batch;

  SET v_cancelled = ROW_COUNT();

  UPDATE `payment_record` p
    JOIN `rental_order` o ON o.`order_id` = p.`order_id`
     SET p.`pay_status` = '已取消'
   WHERE p.`pay_status` = '待支付'
     AND o.`order_status` = '已取消'
     AND o.`cancel_reason` LIKE '%系统自动取消并释放车辆';

  COMMIT;

  SELECT v_cancelled AS `cancelled`;
END$$
DELIMITER ;

DROP EVENT IF EXISTS `ev_expire_benefits`;
DELIMITER $$
-- 事件：定时清理过期权益、僵死会话、对账日志与通知外发记录。
CREATE EVENT `ev_expire_benefits`
ON SCHEDULE EVERY 1 DAY STARTS (CURRENT_TIMESTAMP + INTERVAL 1 DAY)
ON COMPLETION PRESERVE
ENABLE
COMMENT '优惠券/团购券/券活动/保险到期状态收口'
DO
BEGIN
  UPDATE `customer_coupon`
     SET `status` = '已过期'
   WHERE `status` = '未使用'
     AND `expire_time` < NOW()
   LIMIT 5000;

  UPDATE `group_voucher`
     SET `status` = '已过期'
   WHERE `status` = '未使用'
     AND `valid_to` < NOW()
   LIMIT 5000;

  UPDATE `coupon_campaign`
     SET `status` = '已结束'
   WHERE `status` = '启用'
     AND `end_time` < NOW()
   LIMIT 5000;

  UPDATE `insurance_policy`
     SET `status` = '已过期'
   WHERE `status` = '有效'
     AND `end_date` < NOW()
   LIMIT 5000;
END$$
DELIMITER ;

DROP EVENT IF EXISTS `ev_purge_stale_sessions`;
DELIMITER $$
CREATE EVENT `ev_purge_stale_sessions`
ON SCHEDULE EVERY 1 DAY STARTS (CURRENT_TIMESTAMP + INTERVAL 1 DAY)
ON COMPLETION PRESERVE
ENABLE
COMMENT '清理 90 天未更新的会话状态'
DO
BEGIN
  DELETE FROM `session_state`
   WHERE `update_time` < NOW() - INTERVAL 90 DAY
   LIMIT 5000;
END$$
DELIMITER ;

DROP EVENT IF EXISTS `ev_purge_reconcile_logs`;
DELIMITER $$
CREATE EVENT `ev_purge_reconcile_logs`
ON SCHEDULE EVERY 1 MONTH STARTS (CURRENT_TIMESTAMP + INTERVAL 1 MONTH)
ON COMPLETION PRESERVE
ENABLE
COMMENT '清理超过 365 天的支付对账流水'
DO
BEGIN
  DELETE FROM `pay_reconcile_log`
   WHERE `created_at` < NOW() - INTERVAL 365 DAY
   LIMIT 5000;
END$$
DELIMITER ;

DROP EVENT IF EXISTS `ev_purge_notification_outbox`;
DELIMITER $$
CREATE EVENT `ev_purge_notification_outbox`
ON SCHEDULE EVERY 1 MONTH STARTS (CURRENT_TIMESTAMP + INTERVAL 1 MONTH)
ON COMPLETION PRESERVE
ENABLE
COMMENT '清理 180 天前已完成的通知出站记录'
DO
BEGIN
  DELETE FROM `notification_outbox`
   WHERE `status` IN ('已发送', '失败')
     AND `create_time` < NOW() - INTERVAL 180 DAY
   LIMIT 5000;
END$$
DELIMITER ;
