-- 全量建库脚本：最终表结构以此为准，增量升级由 back/Data/DbInitializer.cs 负责。
CREATE DATABASE IF NOT EXISTS erental DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;
USE erental;

CREATE TABLE IF NOT EXISTS `role` (
  `role_id` INT NOT NULL AUTO_INCREMENT,
  `role_name` VARCHAR(20) NOT NULL COMMENT '角色名称',
  `role_desc` VARCHAR(100) DEFAULT NULL COMMENT '角色描述',
  PRIMARY KEY (`role_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='角色表';

CREATE TABLE IF NOT EXISTS `permission` (
  `permission_id` INT NOT NULL AUTO_INCREMENT,
  `permission_name` VARCHAR(50) NOT NULL,
  `permission_code` VARCHAR(100) DEFAULT NULL,
  `permission_desc` VARCHAR(200) DEFAULT NULL,
  `module_name` VARCHAR(50) DEFAULT NULL,
  PRIMARY KEY (`permission_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='权限表';

CREATE TABLE IF NOT EXISTS `system_user` (
  `user_id` INT NOT NULL AUTO_INCREMENT,
  `login_account` VARCHAR(20) NOT NULL COMMENT '登录账号',
  `login_pwd` VARCHAR(100) NOT NULL COMMENT '密码（BCrypt加密，登录校验唯一依据）',
  `role_id` INT NOT NULL COMMENT '角色ID',
  `user_name` VARCHAR(20) DEFAULT NULL COMMENT '姓名',
  `user_status` INT DEFAULT 1 COMMENT '状态：1启用 0禁用',
  `login_fail_count` INT DEFAULT 0 COMMENT '登录失败次数',
  `lock_until` DATETIME DEFAULT NULL COMMENT '锁定截止时间',
  `must_change_password` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否必须先修改临时密码',
  `pwd_reset_expire` DATETIME DEFAULT NULL COMMENT '临时密码失效时间',
  `user_type` VARCHAR(20) DEFAULT 'staff' COMMENT 'TPH鉴别器：admin/reception/finance/staff',
  PRIMARY KEY (`user_id`),
  UNIQUE KEY `uk_login_account` (`login_account`),
  KEY `idx_role_id` (`role_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='系统用户表';

CREATE TABLE IF NOT EXISTS `customer` (
  `customer_id` INT NOT NULL AUTO_INCREMENT,
  `login_account` VARCHAR(20) DEFAULT NULL COMMENT '注册用户名（顾客登录用）',
  `id_card` VARCHAR(18) DEFAULT NULL COMMENT '身份证号（租车环节采集）',
  `full_name` VARCHAR(20) NOT NULL COMMENT '姓名/昵称（注册时默认同用户名）',
  `contact_phone` VARCHAR(11) DEFAULT NULL COMMENT '手机号（租车环节采集）',
  `login_password` VARCHAR(100) DEFAULT NULL COMMENT '登录密码（BCrypt）',
  `member_level` VARCHAR(20) DEFAULT '普通会员' COMMENT '会员等级（引用 member_rights.member_level，折扣与门槛以权益表为准）',
  `points` INT NOT NULL DEFAULT 0 COMMENT '积分余额（结算 1 元得 1 分，100 分抵 1 元）',
  `account_status` VARCHAR(10) NOT NULL DEFAULT '正常' COMMENT '账号状态（正常/已注销）',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '注册时间',
  `version` INT NOT NULL DEFAULT 1 COMMENT '乐观并发版本号',
  PRIMARY KEY (`customer_id`),
  UNIQUE KEY `uk_login_account` (`login_account`),
  UNIQUE KEY `uk_id_card` (`id_card`),
  KEY `idx_customer_level` (`member_level`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='客户表';

CREATE TABLE IF NOT EXISTS `member_rights` (
  `rights_id` INT NOT NULL AUTO_INCREMENT,
  `member_level` VARCHAR(20) NOT NULL,
  `discount` DECIMAL(3,2) DEFAULT 1.00,
  `min_rent_count` INT DEFAULT NULL,
  `purchase_price` DECIMAL(10,2) DEFAULT NULL,
  `rights_desc` VARCHAR(200) DEFAULT NULL,
  PRIMARY KEY (`rights_id`),
  UNIQUE KEY `uk_member_level` (`member_level`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='会员权益表';

CREATE TABLE IF NOT EXISTS `vehicle` (
  `vehicle_id` INT NOT NULL AUTO_INCREMENT,
  `vehicle_no` VARCHAR(20) NOT NULL COMMENT '车牌号',
  `frame_number` VARCHAR(30) DEFAULT NULL COMMENT '车架号',
  `brand` VARCHAR(20) DEFAULT NULL COMMENT '品牌',
  `buy_time` DATE DEFAULT NULL COMMENT '购入时间',
  `buy_price` DECIMAL(10,2) DEFAULT NULL COMMENT '购入价',
  `vehicle_status` VARCHAR(10) DEFAULT '空闲' COMMENT '状态：空闲/在租/维保/报废',
  `qr_code` VARCHAR(100) DEFAULT NULL,
  `daily_rent` DECIMAL(10,2) DEFAULT NULL COMMENT '该车日租金（元/天），NULL 表示回退系统配置',
  `deposit` DECIMAL(10,2) DEFAULT NULL COMMENT '该车押金（元），NULL 表示回退系统配置',
  `image_url` VARCHAR(255) DEFAULT NULL COMMENT '车辆图片相对路径，如 /uploads/vehicle/xxx.jpg',
  PRIMARY KEY (`vehicle_id`),
  UNIQUE KEY `uk_vehicle_no` (`vehicle_no`),
  CONSTRAINT `ck_vehicle_status` CHECK (`vehicle_status` IN ('空闲','在租','维保','报废')) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆表';

CREATE TABLE IF NOT EXISTS `rental_order` (
  `order_id` INT NOT NULL AUTO_INCREMENT,
  `order_no` VARCHAR(30) NOT NULL COMMENT '订单号',
  `customer_id` INT NOT NULL,
  `vehicle_id` INT NOT NULL,
  `lease_start` DATETIME NOT NULL COMMENT '起租时间',
  `lease_end` DATETIME NOT NULL COMMENT '到期时间',
  `actual_return` DATETIME DEFAULT NULL COMMENT '实际归还时间',
  `total_rent` DECIMAL(10,2) NOT NULL COMMENT '总租金（会员折扣后租金 + 增值服务费）',
  `discount_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '优惠抵扣合计（券 + 积分，只抵租金）',
  `rent_discount` DECIMAL(3,2) NOT NULL DEFAULT 1.00 COMMENT '下单时固化的会员折扣率',
  `addon_fee` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '增值服务费（已并入 total_rent）',
  `customer_coupon_id` INT DEFAULT NULL COMMENT '本单使用的顾客券（customer_coupon.id）',
  `points_used` INT NOT NULL DEFAULT 0 COMMENT '本单抵扣的积分数',
  `deposit` DECIMAL(10,2) NOT NULL COMMENT '押金',
  `order_status` VARCHAR(10) DEFAULT '待支付' COMMENT '状态',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP,
  `cancel_reason` VARCHAR(200) DEFAULT NULL,
  `early_return_status` VARCHAR(20) DEFAULT NULL COMMENT '提前还车申请状态（NULL=未申请，待审核=顾客已申请等前台处理）',
  `operator_id` INT DEFAULT NULL COMMENT '操作人',
  PRIMARY KEY (`order_id`),
  UNIQUE KEY `uk_order_no` (`order_no`),
  KEY `idx_customer_id` (`customer_id`),
  KEY `idx_vehicle_id` (`vehicle_id`),
  KEY `idx_create_time` (`create_time`),
  KEY `idx_lease_end` (`lease_end`),
  KEY `idx_lease_start` (`lease_start`),
  KEY `idx_order_status` (`order_status`),
  KEY `idx_customer_lease` (`customer_id`, `lease_start`),
  KEY `idx_status_create` (`order_status`, `create_time`),
  KEY `idx_vehicle_status` (`vehicle_id`, `order_status`),
  CONSTRAINT `ck_order_amount` CHECK (`total_rent` >= 0 AND `deposit` >= 0) ENFORCED,
  CONSTRAINT `ck_order_period` CHECK (`lease_end` > `lease_start`) ENFORCED,
  CONSTRAINT `ck_order_status` CHECK (`order_status` IN ('待支付','已支付','租赁中','已完结','已取消','已完成')) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='租赁订单表';

CREATE TABLE IF NOT EXISTS `payment_record` (
  `pay_id` INT NOT NULL AUTO_INCREMENT,
  `order_id` INT NOT NULL,
  `pay_amount` DECIMAL(10,2) NOT NULL COMMENT '支付金额',
  `pay_type` VARCHAR(10) DEFAULT NULL COMMENT '支付方式',
  `pay_status` VARCHAR(10) DEFAULT '待支付' COMMENT '支付状态',
  `pay_time` DATETIME DEFAULT NULL COMMENT '支付时间',
  `refund_amount` DECIMAL(10,2) DEFAULT 0 COMMENT '退款金额',
  `transaction_no` VARCHAR(50) DEFAULT NULL COMMENT '交易流水号',
  `biz_type` VARCHAR(10) NOT NULL DEFAULT 'order' COMMENT '业务类型（order=首付款，supplement=线上补缴）',
  `out_trade_no` VARCHAR(64) DEFAULT NULL COMMENT '通道侧商户订单号（补缴单单独有，全局唯一）',
  PRIMARY KEY (`pay_id`),
  KEY `idx_order_id` (`order_id`),
  KEY `idx_pay_time` (`pay_time`),
  KEY `idx_pay_status` (`pay_status`),
  KEY `idx_order_status` (`order_id`, `pay_status`),
  KEY `idx_pay_order_biz_status` (`order_id`, `biz_type`, `pay_status`),
  UNIQUE KEY `uk_pay_out_trade_no` (`out_trade_no`),
  CONSTRAINT `ck_pay_amount` CHECK (`pay_amount` >= 0) ENFORCED,
  CONSTRAINT `ck_pay_refund` CHECK (`refund_amount` >= 0 AND `refund_amount` <= `pay_amount`) ENFORCED,
  CONSTRAINT `ck_pay_status` CHECK (`pay_status` IN ('待支付','已支付','部分退款','已退款','已取消')) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='支付记录表';

CREATE TABLE IF NOT EXISTS `settle_record` (
  `settle_id` INT NOT NULL AUTO_INCREMENT,
  `order_id` INT NOT NULL,
  `actual_rent` DECIMAL(10,2) NOT NULL COMMENT '实际租金',
  `overdue_fee` DECIMAL(10,2) DEFAULT 0 COMMENT '逾期费',
  `damage_fee` DECIMAL(10,2) DEFAULT 0 COMMENT '损坏费',
  `refund_amount` DECIMAL(10,2) NOT NULL COMMENT '退款金额',
  `settle_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '结算时间',
  `operator_id` INT DEFAULT NULL COMMENT '操作人',
  `supplement_amount` DECIMAL(10,2) DEFAULT 0 COMMENT '补缴金额',
  `remark` VARCHAR(200) DEFAULT NULL COMMENT '备注',
  PRIMARY KEY (`settle_id`),
  KEY `idx_order_id` (`order_id`),
  KEY `idx_settle_time` (`settle_time`),
  UNIQUE KEY `uk_settle_order` (`order_id`),
  CONSTRAINT `ck_settle_amount` CHECK (`actual_rent` >= 0 AND `overdue_fee` >= 0
    AND `damage_fee` >= 0 AND `refund_amount` >= 0 AND `supplement_amount` >= 0) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='结算记录表';

CREATE TABLE IF NOT EXISTS `maintenance_order` (
  `work_order_id` INT NOT NULL AUTO_INCREMENT,
  `work_order_no` VARCHAR(30) NOT NULL COMMENT '工单号',
  `vehicle_id` INT NOT NULL,
  `fault_type` VARCHAR(50) DEFAULT NULL COMMENT '故障类型',
  `maintain_fee` DECIMAL(10,2) DEFAULT 0 COMMENT '维修费用',
  `status` VARCHAR(10) DEFAULT '待处理' COMMENT '状态',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP,
  `finish_time` DATETIME DEFAULT NULL,
  `fault_description` VARCHAR(200) DEFAULT NULL COMMENT '故障描述',
  `fault_image` VARCHAR(500) DEFAULT NULL COMMENT '故障现场照片路径（多张逗号分隔，锁定维保位置）',
  `operator_id` INT DEFAULT NULL,
  PRIMARY KEY (`work_order_id`),
  UNIQUE KEY `uk_work_order_no` (`work_order_no`),
  KEY `idx_vehicle_id` (`vehicle_id`),
  KEY `idx_status` (`status`),
  KEY `idx_create_time` (`create_time`),
  KEY `idx_vehicle_status` (`vehicle_id`, `status`),
  KEY `idx_maint_vehicle_finish` (`vehicle_id`, `finish_time`),
  CONSTRAINT `ck_maint_status` CHECK (`status` IN ('待处理','处理中','已完成','已撤回')) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='维保工单表';

CREATE TABLE IF NOT EXISTS `scrap_record` (
  `scrap_id` INT NOT NULL AUTO_INCREMENT,
  `vehicle_id` INT NOT NULL,
  `scrap_reason` VARCHAR(200) DEFAULT NULL COMMENT '报废原因',
  `scrap_time` DATETIME DEFAULT CURRENT_TIMESTAMP,
  `operator_id` INT DEFAULT NULL,
  PRIMARY KEY (`scrap_id`),
  KEY `idx_vehicle_id` (`vehicle_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='报废记录表';

CREATE TABLE IF NOT EXISTS `system_config` (
  `config_id` INT NOT NULL AUTO_INCREMENT,
  `config_key` VARCHAR(50) NOT NULL,
  `config_value` VARCHAR(200) DEFAULT NULL,
  `config_desc` VARCHAR(100) DEFAULT NULL,
  `update_time` DATETIME DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
  PRIMARY KEY (`config_id`),
  UNIQUE KEY `uk_config_key` (`config_key`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='系统配置表';

CREATE TABLE IF NOT EXISTS `session_state` (
  `session_id` INT NOT NULL AUTO_INCREMENT,
  `session_key` VARCHAR(64) NOT NULL COMMENT '账号键：staff.{id} / customer.{id}',
  `session_token` VARCHAR(64) DEFAULT NULL COMMENT '当前会话 sid（空串=强制下线墓碑）',
  `refresh_jti` VARCHAR(64) DEFAULT NULL COMMENT '当前续期令牌 jti',
  `revoked_reason` VARCHAR(100) DEFAULT NULL COMMENT '强制下线原因',
  `update_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '最后更新时间',
  PRIMARY KEY (`session_id`),
  UNIQUE KEY `uk_session_key` (`session_key`),
  KEY `idx_session_update` (`update_time`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='登录会话状态表';

CREATE TABLE IF NOT EXISTS `system_log` (
  `log_id` INT NOT NULL AUTO_INCREMENT,
  `user_id` INT DEFAULT NULL,
  `customer_id` INT DEFAULT NULL COMMENT '归属顾客（顾客自助操作的会员流水，user_id 为空时用此列）',
  `operate_content` VARCHAR(200) DEFAULT NULL,
  `operate_time` DATETIME DEFAULT CURRENT_TIMESTAMP,
  `operate_result` VARCHAR(10) DEFAULT NULL,
  `operate_module` VARCHAR(30) DEFAULT NULL,
  `ip_address` VARCHAR(50) DEFAULT NULL,
  PRIMARY KEY (`log_id`),
  KEY `idx_operate_time` (`operate_time`),
  KEY `idx_log_module_time` (`operate_module`, `operate_time`),
  KEY `idx_log_customer` (`customer_id`, `operate_time`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='系统日志表';

CREATE TABLE IF NOT EXISTS `renewal_record` (
  `renewal_id` INT NOT NULL AUTO_INCREMENT,
  `order_id` INT NOT NULL COMMENT '原订单ID',
  `renewal_days` INT NOT NULL COMMENT '续租天数',
  `renewal_fee` DECIMAL(10,2) NOT NULL COMMENT '续租费用',
  `old_end_time` DATETIME NOT NULL COMMENT '原到期时间',
  `new_end_time` DATETIME NOT NULL COMMENT '新到期时间',
  `renewal_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '续租时间',
  `operator_id` INT DEFAULT NULL COMMENT '操作人ID',
  PRIMARY KEY (`renewal_id`),
  KEY `idx_order_id` (`order_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='续租记录表';

CREATE TABLE IF NOT EXISTS `car_check_list` (
  `check_id` INT NOT NULL AUTO_INCREMENT,
  `check_no` VARCHAR(30) NOT NULL COMMENT '盘点单号',
  `check_date` DATE NOT NULL COMMENT '盘点日期',
  `vehicle_id` INT NOT NULL COMMENT '车辆ID',
  `system_status` VARCHAR(10) NOT NULL COMMENT '系统状态',
  `actual_status` VARCHAR(10) NOT NULL COMMENT '实际状态',
  `is_match` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否一致：1一致 0差异',
  `difference_desc` VARCHAR(200) DEFAULT NULL COMMENT '差异说明',
  `operator_id` INT DEFAULT NULL COMMENT '盘点人ID',
  `report_id` INT DEFAULT NULL COMMENT '所属盘点报表ID（生成报表时回填）',
  PRIMARY KEY (`check_id`),
  UNIQUE KEY `uk_check_no` (`check_no`),
  KEY `idx_vehicle_id` (`vehicle_id`),
  KEY `idx_check_date` (`check_date`),
  KEY `idx_report_id` (`report_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆盘点单表';

CREATE TABLE IF NOT EXISTS `check_report` (
  `report_id` INT NOT NULL AUTO_INCREMENT,
  `report_no` VARCHAR(30) NOT NULL COMMENT '报表编号',
  `check_date` DATE NOT NULL COMMENT '盘点日期',
  `total_count` INT NOT NULL DEFAULT 0 COMMENT '盘点总数',
  `match_count` INT NOT NULL DEFAULT 0 COMMENT '一致数量',
  `diff_count` INT NOT NULL DEFAULT 0 COMMENT '差异数量',
  `report_content` TEXT COMMENT '报表内容',
  `generate_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '生成时间',
  `operator_id` INT DEFAULT NULL COMMENT '生成人ID',
  PRIMARY KEY (`report_id`),
  UNIQUE KEY `uk_report_no` (`report_no`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='盘点报表表';

CREATE TABLE IF NOT EXISTS `message` (
  `message_id` INT NOT NULL AUTO_INCREMENT,
  `receiver_type` VARCHAR(10) NOT NULL COMMENT '接收人类型（customer=顾客 / staff=工作人员）',
  `receiver_id` INT NOT NULL COMMENT '接收人ID（customer 时为 customer_id；staff 时为 system_user.user_id）',
  `ref_type` VARCHAR(20) NOT NULL COMMENT '业务类型（refund/supplement/supplement_paid/overdue/expiring/pending/maintenance/profile_incomplete/maintain_due）',
  `ref_id` VARCHAR(60) DEFAULT NULL COMMENT '业务实体ID（订单号/车辆ID等），用于幂等去重与跳转定位',
  `title` VARCHAR(120) NOT NULL COMMENT '消息标题',
  `content` VARCHAR(500) NOT NULL COMMENT '消息正文（VARCHAR 而非 TEXT：可建索引、无行外存储页跳）',
  `level` VARCHAR(10) DEFAULT NULL COMMENT '预警级别（danger/warning/info/success），顾客事件消息可为空',
  `link` VARCHAR(120) DEFAULT NULL COMMENT '点击跳转的前端路由',
  `is_read` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否已读（0未读 1已读）',
  `created_at` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
  `read_at` DATETIME DEFAULT NULL COMMENT '已读时间',
  `dismissed_at` DATETIME DEFAULT NULL COMMENT '软删时间（员工删除通知即置值，不为空即隐藏；预警解除后随行清理）',
  PRIMARY KEY (`message_id`),
  UNIQUE KEY `uk_msg_biz` (`receiver_type`, `receiver_id`, `ref_type`, `ref_id`),
  KEY `idx_msg_receiver` (`receiver_type`, `receiver_id`, `is_read`),
  KEY `idx_msg_inbox` (`receiver_type`, `receiver_id`, `dismissed_at`, `created_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='通用消息表（统一通知中心）';

CREATE TABLE IF NOT EXISTS `pay_notify_log` (
  `id` BIGINT NOT NULL AUTO_INCREMENT,
  `replay_key` CHAR(64) NOT NULL COMMENT '报文指纹（通道+关键字段的 SHA-256）',
  `channel` VARCHAR(20) NOT NULL COMMENT '支付通道（alipay/wechat/bank）',
  `order_no` VARCHAR(40) DEFAULT NULL COMMENT '业务单号（便于排障）',
  `created_at` DATETIME NOT NULL COMMENT '登记时间',
  `expires_at` DATETIME NOT NULL COMMENT '去重窗口截止时间',
  PRIMARY KEY (`id`),
  UNIQUE KEY `uk_pay_replay` (`replay_key`),
  KEY `idx_pay_expires` (`expires_at`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='支付回调去重登记表';
CREATE TABLE IF NOT EXISTS `pay_reconcile_log` (
  `id` BIGINT NOT NULL AUTO_INCREMENT,
  `channel` VARCHAR(10) NOT NULL COMMENT '渠道：支付宝/微信/银行卡/系统',
  `order_no` VARCHAR(64) DEFAULT NULL COMMENT '通道侧商户订单号（巡检行为空）',
  `pay_id` INT DEFAULT NULL COMMENT '本地支付流水ID（巡检行为空）',
  `local_status` VARCHAR(20) DEFAULT NULL COMMENT '处理前的本地状态',
  `channel_status` VARCHAR(20) DEFAULT NULL COMMENT '渠道返回状态',
  `local_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '本地金额',
  `channel_amount` DECIMAL(10,2) DEFAULT NULL COMMENT '渠道确认金额',
  `action` VARCHAR(20) NOT NULL COMMENT '动作：已补账/待人工核对/巡检',
  `detail` VARCHAR(200) DEFAULT NULL COMMENT '差异说明',
  `created_at` DATETIME NOT NULL COMMENT '记录时间',
  PRIMARY KEY (`id`),
  KEY `idx_reconcile_action_time` (`action`, `created_at`),
  KEY `idx_reconcile_order` (`order_no`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='支付渠道对账流水表';

CREATE TABLE IF NOT EXISTS `coupon` (
  `coupon_id` INT NOT NULL AUTO_INCREMENT,
  `name` VARCHAR(40) NOT NULL COMMENT '券名称',
  `amount` DECIMAL(10,2) NOT NULL COMMENT '抵扣金额（元）',
  `min_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '使用门槛：订单租金达到该金额才可用，0 表示无门槛',
  `valid_from` DATETIME NOT NULL COMMENT '生效时间',
  `valid_to` DATETIME NOT NULL COMMENT '失效时间',
  `total_qty` INT NOT NULL DEFAULT 0 COMMENT '发放总量，0 表示不限量',
  `issued_qty` INT NOT NULL DEFAULT 0 COMMENT '已发放数量',
  `per_limit` INT NOT NULL DEFAULT 1 COMMENT '同一顾客最多可领张数',
  `status` VARCHAR(10) NOT NULL DEFAULT '启用' COMMENT '状态（启用/停用）',
  `redeem_code` VARCHAR(20) NULL COMMENT '兑换码（口令领券，留空表示不开放）',
  `redeem_open` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否开放兑换（0否 1是）',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
  PRIMARY KEY (`coupon_id`),
  UNIQUE KEY `uk_coupon_redeem_code` (`redeem_code`),
  KEY `idx_coupon_status` (`status`),
  CONSTRAINT `ck_coupon_amount` CHECK (`amount` > 0 AND `min_amount` >= 0 AND `total_qty` >= 0 AND `per_limit` >= 1) ENFORCED
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='优惠券模板表';

CREATE TABLE IF NOT EXISTS `customer_coupon` (
  `id` INT NOT NULL AUTO_INCREMENT,
  `coupon_id` INT NOT NULL COMMENT '券模板ID',
  `customer_id` INT NOT NULL COMMENT '持有人',
  `status` VARCHAR(10) NOT NULL DEFAULT '未使用' COMMENT '状态（未使用/已使用/已过期）',
  `receive_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '领取时间',
  `expire_time` DATETIME NOT NULL COMMENT '过期时间',
  `use_time` DATETIME DEFAULT NULL COMMENT '使用时间',
  `order_id` INT DEFAULT NULL COMMENT '核销订单',
  `code` VARCHAR(24) NULL COMMENT '券码（顾客端二维码 / 前台扫码核销）',
  PRIMARY KEY (`id`),
  UNIQUE KEY `uk_customer_coupon_code` (`code`),
  KEY `idx_coupon_customer_status` (`customer_id`, `status`),
  KEY `idx_coupon_order` (`order_id`),
  KEY `idx_coupon_template` (`coupon_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='顾客优惠券表';

CREATE TABLE IF NOT EXISTS `addon_item` (
  `addon_id` INT NOT NULL AUTO_INCREMENT,
  `name` VARCHAR(30) NOT NULL COMMENT '服务名称',
  `price` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '价格（元）',
  `unit` VARCHAR(10) NOT NULL DEFAULT '一次性' COMMENT '计价方式（一次性/按天）',
  `description` VARCHAR(200) DEFAULT NULL COMMENT '说明',
  `status` VARCHAR(10) NOT NULL DEFAULT '启用' COMMENT '状态（启用/停用）',
  `sort_no` INT NOT NULL DEFAULT 0 COMMENT '排序号',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
  PRIMARY KEY (`addon_id`),
  KEY `idx_addon_status_sort` (`status`, `sort_no`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='增值服务项表';

CREATE TABLE IF NOT EXISTS `order_addon` (
  `id` INT NOT NULL AUTO_INCREMENT,
  `order_id` INT NOT NULL,
  `addon_id` INT NOT NULL COMMENT '服务项ID',
  `name` VARCHAR(30) NOT NULL COMMENT '下单时的名称快照',
  `unit` VARCHAR(10) NOT NULL COMMENT '下单时的计价方式',
  `price` DECIMAL(10,2) NOT NULL COMMENT '下单时的单价快照',
  `qty` INT NOT NULL DEFAULT 1 COMMENT '计费数量（按天项为天数，一次性项为 1）',
  `amount` DECIMAL(10,2) NOT NULL COMMENT '金额',
  PRIMARY KEY (`id`),
  UNIQUE KEY `uk_order_addon` (`order_id`, `addon_id`),
  KEY `idx_addon_order` (`order_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='订单增值服务明细表';

CREATE TABLE IF NOT EXISTS `point_log` (
  `id` INT NOT NULL AUTO_INCREMENT,
  `customer_id` INT NOT NULL,
  `change_amount` INT NOT NULL COMMENT '本次变动（正数获得、负数消耗）',
  `balance` INT NOT NULL COMMENT '变动后余额',
  `source` VARCHAR(20) NOT NULL COMMENT '来源（结算奖励/下单抵扣/取消退回/人工调整）',
  `order_id` INT DEFAULT NULL COMMENT '关联订单',
  `remark` VARCHAR(200) DEFAULT NULL COMMENT '说明',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '发生时间',
  PRIMARY KEY (`id`),
  KEY `idx_point_customer_time` (`customer_id`, `create_time`),
  KEY `idx_point_order` (`order_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='顾客积分流水表';

CREATE TABLE IF NOT EXISTS `shift` (
  `shift_id` INT NOT NULL AUTO_INCREMENT,
  `shift_no` VARCHAR(30) NOT NULL COMMENT '班次号',
  `operator_id` INT DEFAULT NULL COMMENT '操作人',
  `operator_name` VARCHAR(20) NOT NULL COMMENT '操作人姓名快照',
  `open_time` DATETIME NOT NULL COMMENT '开班时间',
  `close_time` DATETIME DEFAULT NULL COMMENT '交班时间',
  `opening_cash` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '开班备用金',
  `cash_collected` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '本班现金净收入（收款减退款）',
  `cash_actual` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '交班时实点现金',
  `difference` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '实收 - (备用金 + 现金净收入)，正数长款、负数短款',
  `alipay_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '支付宝净收款',
  `wechat_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '微信净收款',
  `bank_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '银行卡净收款',
  `order_count` INT NOT NULL DEFAULT 0 COMMENT '本班新单数',
  `settle_count` INT NOT NULL DEFAULT 0 COMMENT '本班结算单数',
  `status` VARCHAR(10) NOT NULL DEFAULT '进行中' COMMENT '状态（进行中/已交班）',
  `note` VARCHAR(200) DEFAULT NULL COMMENT '差额说明',
  PRIMARY KEY (`shift_id`),
  UNIQUE KEY `uk_shift_no` (`shift_no`),
  KEY `idx_shift_operator` (`operator_id`),
  KEY `idx_shift_open_time` (`open_time`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='交接班表';

CREATE TABLE IF NOT EXISTS `order_change` (
  `change_id` INT NOT NULL AUTO_INCREMENT,
  `order_id` INT NOT NULL,
  `change_type` VARCHAR(10) NOT NULL COMMENT '变更类型（换车/改期）',
  `old_vehicle_id` INT DEFAULT NULL,
  `new_vehicle_id` INT DEFAULT NULL,
  `old_start` DATETIME DEFAULT NULL,
  `old_end` DATETIME DEFAULT NULL,
  `new_start` DATETIME DEFAULT NULL,
  `new_end` DATETIME DEFAULT NULL,
  `old_rent` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '变更前租金',
  `new_rent` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '变更后租金',
  `diff_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '差价（正数补缴、负数退款）',
  `reason` VARCHAR(200) DEFAULT NULL COMMENT '变更原因',
  `operator_id` INT DEFAULT NULL COMMENT '经办人',
  `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '变更时间',
  PRIMARY KEY (`change_id`),
  KEY `idx_order_change_order` (`order_id`),
  KEY `idx_order_change_time` (`create_time`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='订单变更记录表';

CREATE TABLE IF NOT EXISTS `contract` (
  `contract_id` INT NOT NULL AUTO_INCREMENT,
  `contract_no` VARCHAR(40) NOT NULL COMMENT '合同编号',
  `order_id` INT NOT NULL COMMENT '关联订单',
  `customer_id` INT NOT NULL COMMENT '签署人',
  `version` VARCHAR(20) NOT NULL DEFAULT 'v1' COMMENT '合同版本',
  `content` TEXT NOT NULL COMMENT '签署时的合同正文快照',
  `content_hash` VARCHAR(64) NOT NULL COMMENT '正文 SHA-256（十六进制）',
  `signature_url` VARCHAR(255) DEFAULT NULL COMMENT '手写签名图相对路径',
  `sign_time` DATETIME NOT NULL COMMENT '签署时间',
  `sign_ip` VARCHAR(45) DEFAULT NULL COMMENT '签署 IP',
  `status` VARCHAR(10) NOT NULL DEFAULT '已签署' COMMENT '状态',
  PRIMARY KEY (`contract_id`),
  UNIQUE KEY `uk_contract_order` (`order_id`),
  UNIQUE KEY `uk_contract_no` (`contract_no`),
  KEY `idx_contract_customer` (`customer_id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='电子合同表';
