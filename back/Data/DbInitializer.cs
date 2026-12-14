using System.Data;
using System.Globalization;
using System.Text.Json;
using ERental.Models;
using ERental.Services;
using Microsoft.EntityFrameworkCore;

// 建库与版本化升级：按 SchemaVersion 逐级执行 DDL，并补建索引、清理冗余索引。
// 每一步都要幂等——重复启动不能报错，也不能改坏已有数据。
namespace ERental.Data;

public static class DbInitializer
{
    private const string TableCustomer = "customer";
    private const string TableVehicle = "vehicle";
    private const string TableRentalOrder = "rental_order";
    private const string TablePaymentRecord = "payment_record";
    private const string TableMaintenanceOrder = "maintenance_order";
    private const string TableCarCheckList = "car_check_list";
    private const string TableMessage = "message";
    private const string TableSystemLog = "system_log";
    private const string TableSessionState = "session_state";

    private const string ModuleRentalOrder = "租赁订单管理";
    private const string ModuleVehicle = "车辆信息管理";

    private const string LegacyCustomerPassword = "123456";

    public static void EnsureDatabase(AppDbContext db) => db.Database.EnsureCreated();

    public const int SchemaVersion = 15;

    public static void EnsureSchemaUpgrades(AppDbContext db)
    {
        EnsureMigrationTable(db);
        var current = ReadSchemaVersion(db);
        var upgraded = current < SchemaVersion;

        if (upgraded)
        {
            RunStructuralUpgrades(db);
            WriteSchemaVersion(db, SchemaVersion);
            Console.WriteLine($"[schema] 数据库结构已升级：版本 {current} → {SchemaVersion}（版本未变化时启动将跳过这批 DDL）");
        }
        else
        {
            SchemaDrift.Reconcile(db);
        }

        SchemaObjects.EnsureInstalled(db);

        BackfillOrderPricingSnapshot(db);
    }

    private static void BackfillOrderPricingSnapshot(AppDbContext db)
    {
        if (!ColumnExists(db, TableRentalOrder, "daily_rent")
            || !ColumnExists(db, TableRentalOrder, "price_factor")) return;

        var orders = db.RentalOrders
            .Where(o => o.DailyRent == null
                && (o.OrderStatus == "待支付" || o.OrderStatus == "已支付" || o.OrderStatus == "租赁中"))
            .Select(o => new { o.OrderId, o.VehicleId })
            .ToList();
        if (orders.Count == 0) return;

        var vehicleRents = db.Vehicles.AsNoTracking()
            .Select(v => new { v.VehicleId, v.DailyRent })
            .ToDictionary(v => v.VehicleId, v => v.DailyRent);
        var configs = db.SystemConfigs.AsNoTracking().Where(c => c.ConfigKey == "daily_rent").ToList();
        var globalRent = decimal.TryParse(configs.FirstOrDefault()?.ConfigValue,
            NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 30m;

        var entities = db.RentalOrders.Where(o => orders.Select(x => x.OrderId).Contains(o.OrderId)).ToList();
        foreach (var order in entities)
        {
            var daily = vehicleRents.GetValueOrDefault(order.VehicleId) ?? globalRent;
            order.SetPricingSnapshot(daily, 1m);
        }
        db.SaveChanges();
        Console.WriteLine($"[schema] 已为 {entities.Count} 笔在途订单回填价格快照（历史系数不可还原，按 1.00 处理）");
    }

    private static void RunStructuralUpgrades(AppDbContext db)
    {
        UpgradeAccountColumns(db);
        UpgradeStaffPasswordColumns(db);
        NormalizeMemberRightsDescriptions(db);
        UpgradeConfigColumns(db);
        UpgradeAccountStateColumns(db);
        CreateMissingTables(db);
        MigrateLegacySessions(db);
        NormalizeRenewalDays(db);
        UpgradeVehicleColumns(db);
        UpgradeRentalColumns(db);
        UpgradeVehicleImageColumns(db);
        UpgradePaymentColumns(db);
        UpgradeMessageTable(db);
        DropLegacyRolePermission(db);
        UpgradeCheckReportColumns(db);
        UpgradeCustomerRightsColumns(db);
        UpgradeLogColumns(db);
        UpgradeCouponCodeColumns(db);
        UpgradeImageColumns(db);
        UpgradeOpsCenterColumns(db);
        CreateOpsExtTables(db);
        NormalizeToBcnf(db);

        SchemaDrift.Reconcile(db);

        BackfillLegacyAccounts(db);

        EnsureHotPathIndexes(db);

        EnsureConcurrencyConstraints(db);

        EnsureSchemaIndexes(db);
    }

    private static void EnsureMigrationTable(AppDbContext db) =>
        db.Database.ExecuteSqlRaw("""
            CREATE TABLE IF NOT EXISTS `schema_migration` (
            `id` TINYINT NOT NULL COMMENT '固定为 1',
            `schema_version` INT NOT NULL COMMENT '已应用的数据库结构版本',
            `applied_at` DATETIME NOT NULL COMMENT '最近一次升级时间',
            PRIMARY KEY (`id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='数据库结构版本（内部使用，请勿手工修改）';
            """);

    private static int ReadSchemaVersion(AppDbContext db) =>
        db.Database.SqlQueryRaw<int>(
            "SELECT `schema_version` AS `Value` FROM `schema_migration` WHERE `id` = 1").FirstOrDefault();

    private static void WriteSchemaVersion(AppDbContext db, int version) =>
        db.Database.ExecuteSqlRaw("""
            INSERT INTO `schema_migration` (`id`, `schema_version`, `applied_at`) VALUES (1, {0}, NOW())
            ON DUPLICATE KEY UPDATE `schema_version` = VALUES(`schema_version`), `applied_at` = VALUES(`applied_at`)
            """, version);

    private static void UpgradeAccountColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableCustomer, "login_account"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `login_account` VARCHAR(20) NULL COMMENT '注册用户名' AFTER `customer_id`;");
        }
        if (!IndexExists(db, TableCustomer, "uk_login_account"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD UNIQUE KEY `uk_login_account` (`login_account`);");
        }

        if (!ColumnExists(db, TableCustomer, "login_password"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `login_password` VARCHAR(100) NULL COMMENT '登录密码（BCrypt）';");
        }

        db.Database.ExecuteSqlRaw("ALTER TABLE `customer` MODIFY COLUMN `id_card` VARCHAR(18) NULL COMMENT '身份证号（租车环节采集）';");
    }

    private static void NormalizeMemberRightsDescriptions(AppDbContext db)
    {
        if (!TableExists(db, "member_rights")) return;
        var replacements = new (string Level, string[] Old, string New)[]
        {
            ("银卡会员", ["95折", "9.5折", "95 折"], "会员专享活动、生日礼遇"),
            ("金卡会员", ["85折", "8.5折", "85 折"], "会员专享活动、优先取车"),
            ("钻石会员", ["75折", "7.5折", "75 折"], "会员专享活动、优先取车、专属客服"),
            ("普通会员", ["无折扣"], "会员专享活动"),
        };
        foreach (var item in replacements)
        {
            var current = db.MemberRights.FirstOrDefault(r => r.MemberLevel == item.Level);
            if (current == null || !item.Old.Contains((current.RightsDesc ?? string.Empty).Trim())) continue;
            current.UpdateRights(current.Discount, current.MinRentCount, current.PurchasePrice, item.New);
        }
        db.SaveChanges();
    }

    private static void UpgradeStaffPasswordColumns(AppDbContext db)
    {
        if (!ColumnExists(db, "system_user", "must_change_password"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `system_user` ADD COLUMN `must_change_password` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否必须先修改临时密码' AFTER `lock_until`;");
        }
        if (!ColumnExists(db, "system_user", "pwd_reset_expire"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `system_user` ADD COLUMN `pwd_reset_expire` DATETIME NULL COMMENT '临时密码失效时间' AFTER `must_change_password`;");
        }
    }

    private static void UpgradeConfigColumns(AppDbContext db)
    {
        db.Database.ExecuteSqlRaw("ALTER TABLE `system_config` MODIFY COLUMN `config_value` TEXT NULL COMMENT '配置值（TEXT：容纳支付密钥等长文本）';");

        EnsureMessageContentWidth(db);
    }

    private static void UpgradeAccountStateColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableCustomer, "account_status"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `account_status` VARCHAR(10) NOT NULL DEFAULT '正常' COMMENT '账号状态（正常/已注销）';");
        }

        if (!ColumnExists(db, TableCustomer, "version"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `version` INT NOT NULL DEFAULT 1 COMMENT '乐观并发版本号';");
        }

        db.Database.ExecuteSqlRaw("""
            UPDATE `customer`
                SET `id_card` = NULL, `contact_phone` = NULL, `login_account` = NULL,`full_name` = CONCAT('已注销用户#', `customer_id`)
                WHERE `account_status` = '已注销'AND (`id_card` IS NOT NULL OR `contact_phone` IS NOT NULL OR `login_account` IS NOT NULL OR `full_name` NOT LIKE '已注销用户#%');
        """);
    }

    private static void CreateMissingTables(AppDbContext db)
    {
        EnsureTable(db, "renewal_record", """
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
        """);

        EnsureTable(db, TableCarCheckList, """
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
        PRIMARY KEY (`check_id`),
        UNIQUE KEY `uk_check_no` (`check_no`),
        KEY `idx_vehicle_id` (`vehicle_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆盘点单表';
        """);

        EnsureTable(db, "check_report", """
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
        """);

        EnsureTable(db, "order_handover", """
        CREATE TABLE IF NOT EXISTS `order_handover` (
        `handover_id` INT NOT NULL AUTO_INCREMENT,
        `order_id` INT NOT NULL COMMENT '订单ID',
        `phase` VARCHAR(6) NOT NULL COMMENT '阶段：取车 / 还车',
        `battery_level` INT DEFAULT NULL COMMENT '电量（0-100）',
        `photo_paths` VARCHAR(500) DEFAULT NULL COMMENT '现场照片路径（多张逗号分隔，最多3张）',
        `condition_note` VARCHAR(200) DEFAULT NULL COMMENT '车况备注',
        `operator_id` INT DEFAULT NULL COMMENT '经办人ID',
        `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '登记时间',
        PRIMARY KEY (`handover_id`),
        UNIQUE KEY `uk_order_phase` (`order_id`, `phase`),
        KEY `idx_handover_order` (`order_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='订单交接验车快照表';
        """);

        EnsureTable(db, "pay_notify_log", """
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
        """);

        EnsureTable(db, "pay_reconcile_log", """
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
        """);

        EnsureTable(db, TableSessionState, """
        CREATE TABLE IF NOT EXISTS `session_state` (
        `session_id` INT NOT NULL AUTO_INCREMENT,
        `session_key` VARCHAR(64) NOT NULL COMMENT '账号键：staff.<id> / customer.<id>',
        `session_token` VARCHAR(64) DEFAULT NULL COMMENT '当前会话 sid（空串=强制下线墓碑）',
        `refresh_jti` VARCHAR(64) DEFAULT NULL COMMENT '当前续期令牌 jti',
        `revoked_reason` VARCHAR(100) DEFAULT NULL COMMENT '强制下线原因',
        `update_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '最后更新时间',
        PRIMARY KEY (`session_id`),
        UNIQUE KEY `uk_session_key` (`session_key`),
        KEY `idx_session_update` (`update_time`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='登录会话状态表';
        """);

        CreateOperationsTables(db);
    }

    private static void MigrateLegacySessions(AppDbContext db)
    {
        var legacy = db.SystemConfigs.AsNoTracking()
            .Where(c => c.ConfigKey.StartsWith("sess."))
            .ToList();
        if (legacy.Count == 0) return;

        var existingKeys = db.Sessions.AsNoTracking()
            .Select(s => s.SessionKey)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var row in legacy)
        {
            if (existingKeys.Contains(row.ConfigKey) || string.IsNullOrWhiteSpace(row.ConfigValue)) continue;

            string? token = null;
            string? revoked = null;
            string? refreshJti = null;
            try
            {
                using var doc = JsonDocument.Parse(row.ConfigValue);
                var root = doc.RootElement;
                if (root.TryGetProperty("Token", out var tokenEl)) token = tokenEl.GetString();
                if (root.TryGetProperty("Revoked", out var revokedEl)) revoked = revokedEl.GetString();
                if (root.TryGetProperty("RefreshJti", out var jtiEl)) refreshJti = jtiEl.GetString();
            }
            catch (JsonException)
            {
                continue;
            }

            db.Sessions.Add(SessionState.Create(row.ConfigKey, token, refreshJti, revoked));
            existingKeys.Add(row.ConfigKey);
        }

        db.SaveChanges();
        db.SystemConfigs.Where(c => c.ConfigKey.StartsWith("sess.")).ExecuteDelete();
    }

    private static void CreateOperationsTables(AppDbContext db)
    {
        EnsureTable(db, "coupon", """
        CREATE TABLE IF NOT EXISTS `coupon` (
        `coupon_id` INT NOT NULL AUTO_INCREMENT,
        `name` VARCHAR(40) NOT NULL COMMENT '券名称',
        `amount` DECIMAL(10,2) NOT NULL COMMENT '抵扣金额（元）',
        `min_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '使用门槛（0 表示无门槛）',
        `valid_from` DATETIME NOT NULL COMMENT '生效时间',
        `valid_to` DATETIME NOT NULL COMMENT '失效时间',
        `total_qty` INT NOT NULL DEFAULT 0 COMMENT '发放总量，0 表示不限量',
        `issued_qty` INT NOT NULL DEFAULT 0 COMMENT '已发放数量',
        `per_limit` INT NOT NULL DEFAULT 1 COMMENT '同一顾客最多可领张数',
        `status` VARCHAR(10) NOT NULL DEFAULT '启用' COMMENT '状态（启用/停用）',
        `image_url` VARCHAR(255) DEFAULT NULL COMMENT '券图片（/uploads/coupon/…）',
        `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
        PRIMARY KEY (`coupon_id`),
        KEY `idx_coupon_status` (`status`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='优惠券模板表';
        """);

        EnsureTable(db, "customer_coupon", """
        CREATE TABLE IF NOT EXISTS `customer_coupon` (
        `id` INT NOT NULL AUTO_INCREMENT,
        `coupon_id` INT NOT NULL COMMENT '券模板ID',
        `customer_id` INT NOT NULL COMMENT '持有人',
        `status` VARCHAR(10) NOT NULL DEFAULT '未使用' COMMENT '状态（未使用/已使用/已过期）',
        `receive_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '领取时间',
        `expire_time` DATETIME NOT NULL COMMENT '过期时间',
        `use_time` DATETIME DEFAULT NULL COMMENT '使用时间',
        `order_id` INT DEFAULT NULL COMMENT '核销订单',
        PRIMARY KEY (`id`),
        KEY `idx_coupon_customer_status` (`customer_id`, `status`),
        KEY `idx_coupon_order` (`order_id`),
        KEY `idx_coupon_template` (`coupon_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='顾客优惠券表';
        """);

        EnsureTable(db, "addon_item", """
        CREATE TABLE IF NOT EXISTS `addon_item` (
        `addon_id` INT NOT NULL AUTO_INCREMENT,
        `name` VARCHAR(30) NOT NULL COMMENT '服务名称',
        `price` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '价格（元）',
        `unit` VARCHAR(10) NOT NULL DEFAULT '一次性' COMMENT '计价方式（一次性/按天）',
        `description` VARCHAR(200) DEFAULT NULL COMMENT '说明',
        `image_url` VARCHAR(255) DEFAULT NULL COMMENT '服务图片（/uploads/addon/…）',
        `stock_qty` INT NOT NULL DEFAULT -1 COMMENT '库存，-1 表示不限',
        `low_stock_threshold` INT NOT NULL DEFAULT 0 COMMENT '低库存提醒阈值',
        `status` VARCHAR(10) NOT NULL DEFAULT '启用' COMMENT '状态（启用/停用）',
        `sort_no` INT NOT NULL DEFAULT 0 COMMENT '排序号',
        `create_time` DATETIME DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
        PRIMARY KEY (`addon_id`),
        KEY `idx_addon_status_sort` (`status`, `sort_no`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='增值服务项表';
        """);

        EnsureTable(db, "order_addon", """
        CREATE TABLE IF NOT EXISTS `order_addon` (
        `id` INT NOT NULL AUTO_INCREMENT,
        `order_id` INT NOT NULL,
        `addon_id` INT NOT NULL COMMENT '服务项ID',
        `name` VARCHAR(30) NOT NULL COMMENT '下单时的名称快照',
        `unit` VARCHAR(10) NOT NULL COMMENT '下单时的计价方式',
        `price` DECIMAL(10,2) NOT NULL COMMENT '下单时的单价快照',
        `qty` INT NOT NULL DEFAULT 1 COMMENT '计费数量',
        `amount` DECIMAL(10,2) NOT NULL COMMENT '金额',
        `stock_restored` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '取消订单是否已回补库存',
        PRIMARY KEY (`id`),
        KEY `idx_addon_order` (`order_id`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='订单增值服务明细表';
        """);

        EnsureTable(db, "point_log", """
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
        """);

        EnsureTable(db, "shift", """
        CREATE TABLE IF NOT EXISTS `shift` (
        `shift_id` INT NOT NULL AUTO_INCREMENT,
        `shift_no` VARCHAR(30) NOT NULL COMMENT '班次号',
        `operator_id` INT DEFAULT NULL COMMENT '操作人',
        `operator_name` VARCHAR(20) NOT NULL COMMENT '操作人姓名快照',
        `open_time` DATETIME NOT NULL COMMENT '开班时间',
        `close_time` DATETIME DEFAULT NULL COMMENT '交班时间',
        `opening_cash` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '开班备用金',
        `cash_collected` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '本班现金净收入',
        `cash_actual` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '交班时实点现金',
        `difference` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '长款/短款差额',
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
        """);

        EnsureTable(db, "order_change", """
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
        """);

        EnsureTable(db, "contract", """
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
        """);
    }

    private static void NormalizeRenewalDays(AppDbContext db)
    {
        if (!TableExists(db, "renewal_record")) return;
        db.Database.ExecuteSqlRaw("""
            UPDATE `renewal_record`
               SET `renewal_days` = `renewal_days` DIV 24
             WHERE `renewal_days` >= 24
               AND `renewal_days` % 24 = 0
               AND `renewal_days` = TIMESTAMPDIFF(HOUR, `old_end_time`, `new_end_time`)
               AND `renewal_days` <> TIMESTAMPDIFF(DAY, `old_end_time`, `new_end_time`);
        """);
    }

    private static void UpgradeVehicleColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableMaintenanceOrder, "fault_image"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `maintenance_order` ADD COLUMN `fault_image` VARCHAR(500) NULL COMMENT '故障现场照片路径（多张逗号分隔）' AFTER `fault_description`;");
        }

        if (!ColumnExists(db, TableVehicle, "daily_rent"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `vehicle` ADD COLUMN `daily_rent` DECIMAL(10,2) NULL COMMENT '该车日租金（元/天），NULL 表示回退系统配置';");
        }
        if (!ColumnExists(db, TableVehicle, "deposit"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `vehicle` ADD COLUMN `deposit` DECIMAL(10,2) NULL COMMENT '该车押金（元），NULL 表示回退系统配置';");
        }
    }

    private static void UpgradeRentalColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableRentalOrder, "early_return_status"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `early_return_status` VARCHAR(20) NULL COMMENT '提前还车申请状态（NULL=未申请，待审核=顾客已申请等前台处理）' AFTER `cancel_reason`;");
        }

        db.Database.ExecuteSqlRaw("""
            UPDATE `rental_order` SET `early_return_status` = ''
            WHERE `order_status` IN ('已完结', '已取消') AND `early_return_status` = '待审核';
            """);

        if (!ColumnExists(db, TableRentalOrder, "discount_amount"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `discount_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '优惠抵扣合计（券 + 积分）' AFTER `total_rent`;");
        }
        if (!ColumnExists(db, TableRentalOrder, "rent_discount"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `rent_discount` DECIMAL(3,2) NOT NULL DEFAULT 1.00 COMMENT '下单时固化的会员折扣率' AFTER `discount_amount`;");
        }
        if (!ColumnExists(db, TableRentalOrder, "addon_fee"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `addon_fee` DECIMAL(10,2) NOT NULL DEFAULT 0.00 COMMENT '增值服务费（已并入 total_rent）' AFTER `rent_discount`;");
        }
        if (!ColumnExists(db, TableRentalOrder, "customer_coupon_id"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `customer_coupon_id` INT NULL COMMENT '本单使用的顾客券（customer_coupon.id）' AFTER `addon_fee`;");
        }
        if (!ColumnExists(db, TableRentalOrder, "points_used"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `points_used` INT NOT NULL DEFAULT 0 COMMENT '本单抵扣的积分数' AFTER `customer_coupon_id`;");
        }

        if (!ColumnExists(db, TableRentalOrder, "daily_rent"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `daily_rent` DECIMAL(10,2) NULL COMMENT '下单时日租金快照（NULL=历史订单）' AFTER `addon_fee`;");
        }
        if (!ColumnExists(db, TableRentalOrder, "price_factor"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `rental_order` ADD COLUMN `price_factor` DECIMAL(5,2) NULL COMMENT '下单时动态定价系数快照（1.00=无规则）' AFTER `daily_rent`;");
        }
    }

    private static void UpgradeVehicleImageColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableVehicle, "image_url"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `vehicle` ADD COLUMN `image_url` VARCHAR(255) NULL COMMENT '车辆图片相对路径，如 /uploads/vehicle/xxx.jpg' AFTER `deposit`;");
        }

        db.Database.ExecuteSqlRaw("""
            UPDATE `vehicle` SET `qr_code` = CONCAT('ERENTAL:VEHICLE:', `vehicle_id`)
            WHERE `qr_code` IS NULL OR `qr_code` = '';
            """);
    }

    private static void UpgradePaymentColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TablePaymentRecord, "biz_type"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `payment_record` ADD COLUMN `biz_type` VARCHAR(10) NOT NULL DEFAULT 'order' COMMENT '业务类型（order=首付款，supplement=线上补缴）' AFTER `transaction_no`;");
        }
        if (!ColumnExists(db, TablePaymentRecord, "out_trade_no"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `payment_record` ADD COLUMN `out_trade_no` VARCHAR(64) NULL COMMENT '通道侧商户订单号（补缴单独有，全局唯一）' AFTER `biz_type`;");
        }
    }

    private static void UpgradeMessageTable(AppDbContext db)
    {
        EnsureTable(db, TableMessage, """
        CREATE TABLE IF NOT EXISTS `message` (
          `message_id` INT NOT NULL AUTO_INCREMENT,
          `receiver_type` VARCHAR(10) NOT NULL COMMENT '接收人类型（customer=顾客 / staff=工作人员）',
          `receiver_id` INT NOT NULL COMMENT '接收人ID（customer 时为 customer_id；staff 时为 system_user.user_id）',
          `ref_type` VARCHAR(20) NOT NULL COMMENT '业务类型（refund/supplement/supplement_paid/overdue/expiring/pending/maintenance/profile_incomplete/maintain_due）',
          `ref_id` VARCHAR(60) DEFAULT NULL COMMENT '业务实体ID（订单号/车辆ID等），用于幂等去重与跳转定位',
          `title` VARCHAR(120) NOT NULL COMMENT '消息标题',
          `content` TEXT NOT NULL COMMENT '消息正文',
          `level` VARCHAR(10) DEFAULT NULL COMMENT '预警级别（danger/warning/info/success），顾客事件消息可为空',
          `link` VARCHAR(120) DEFAULT NULL COMMENT '点击跳转的前端路由',
          `is_read` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否已读（0未读 1已读）',
          `created_at` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP COMMENT '创建时间',
          `read_at` DATETIME DEFAULT NULL COMMENT '已读时间',
          `dismissed_at` DATETIME DEFAULT NULL COMMENT '忽略时间（员工侧删除通知=软删；预警失效随行硬删后标记清除）',
          PRIMARY KEY (`message_id`),
          UNIQUE KEY `uk_msg_biz` (`receiver_type`, `receiver_id`, `ref_type`, `ref_id`),
          KEY `idx_msg_receiver` (`receiver_type`, `receiver_id`, `is_read`)
        ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='通用消息表（统一通知中心）';
        """);

        if (!ColumnExists(db, TableMessage, "dismissed_at"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `message` ADD COLUMN `dismissed_at` DATETIME NULL COMMENT '忽略时间（员工侧删除通知=软删；预警失效随行硬删后标记清除）' AFTER `read_at`;");
        }
    }

    private static void DropLegacyRolePermission(AppDbContext db)
    {
        if (TableExists(db, "role_permission"))
        {
            db.Database.ExecuteSqlRaw("DROP TABLE `role_permission`;");
        }
    }

    private static void UpgradeCheckReportColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableCarCheckList, "report_id"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `car_check_list` ADD COLUMN `report_id` INT NULL COMMENT '所属盘点报表ID' AFTER `operator_id`;");
        }
        if (TableExists(db, TableCarCheckList) && !IndexExists(db, TableCarCheckList, "idx_report_id"))
        {
            db.Database.ExecuteSqlRaw("CREATE INDEX `idx_report_id` ON `car_check_list` (`report_id`);");
        }
    }

    private static void UpgradeCustomerRightsColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableCustomer, "points"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `points` INT NOT NULL DEFAULT 0 COMMENT '积分余额（结算 1 元得 1 分）' AFTER `member_level`;");
        }
    }

    private static void UpgradeLogColumns(AppDbContext db)
    {
        if (!ColumnExists(db, TableSystemLog, "customer_id"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `system_log` ADD COLUMN `customer_id` INT NULL COMMENT '归属顾客（顾客自助操作的会员流水）' AFTER `user_id`;");
        }
        if (TableExists(db, TableSystemLog) && !IndexExists(db, TableSystemLog, "idx_log_customer"))
        {
            db.Database.ExecuteSqlRaw("CREATE INDEX `idx_log_customer` ON `system_log` (`customer_id`, `operate_time`);");
        }
        db.Database.ExecuteSqlRaw("""
            UPDATE `system_log` l LEFT JOIN `system_user` u ON u.`user_id` = l.`user_id`
            SET l.`customer_id` = l.`user_id`, l.`user_id` = NULL
            WHERE l.`user_id` IS NOT NULL AND u.`user_id` IS NULL
            AND EXISTS (SELECT 1 FROM `customer` c WHERE c.`customer_id` = l.`user_id`);
            """);
    }

    private static void UpgradeImageColumns(AppDbContext db)
    {
        if (!ColumnExists(db, "customer", "avatar_url"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer` ADD COLUMN `avatar_url` VARCHAR(255) NULL COMMENT '头像地址（/uploads/avatars/…）' AFTER `contact_phone`;");
        }
        if (!ColumnExists(db, "system_user", "avatar_url"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `system_user` ADD COLUMN `avatar_url` VARCHAR(255) NULL COMMENT '头像地址（/uploads/avatars/…）' AFTER `user_name`;");
        }

        if (!ColumnExists(db, "coupon", "image_url"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `coupon` ADD COLUMN `image_url` VARCHAR(255) NULL COMMENT '券图片（/uploads/coupon/…）' AFTER `status`;");
        }
        if (!ColumnExists(db, "addon_item", "image_url"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `addon_item` ADD COLUMN `image_url` VARCHAR(255) NULL COMMENT '服务图片（/uploads/addon/…）' AFTER `description`;");
        }
    }

    private static void UpgradeOpsCenterColumns(AppDbContext db)
    {
        if (!ColumnExists(db, "addon_item", "stock_qty"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `addon_item` ADD COLUMN `stock_qty` INT NOT NULL DEFAULT -1 COMMENT '库存，-1 表示不限' AFTER `image_url`;");
        }
        if (!ColumnExists(db, "addon_item", "low_stock_threshold"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `addon_item` ADD COLUMN `low_stock_threshold` INT NOT NULL DEFAULT 0 COMMENT '低库存提醒阈值' AFTER `stock_qty`;");
        }
        if (!ColumnExists(db, "order_addon", "stock_restored"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `order_addon` ADD COLUMN `stock_restored` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '取消订单是否已回补库存' AFTER `amount`;");
        }

        EnsureTable(db, "ops_approval", """
            CREATE TABLE IF NOT EXISTS `ops_approval` (
              `approval_id` INT NOT NULL AUTO_INCREMENT,
              `request_no` VARCHAR(32) NOT NULL COMMENT '审批单号',
              `biz_type` VARCHAR(20) NOT NULL COMMENT '业务类型：退款/免押/改价/减免',
              `ref_type` VARCHAR(20) DEFAULT NULL COMMENT '关联单据类型',
              `ref_id` VARCHAR(60) DEFAULT NULL COMMENT '关联单据号',
              `order_id` INT DEFAULT NULL,
              `amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `reason` VARCHAR(500) NOT NULL COMMENT '申请原因',
              `status` VARCHAR(20) NOT NULL DEFAULT '待审批',
              `applicant_id` INT NOT NULL,
              `approver_id` INT DEFAULT NULL,
              `approve_time` DATETIME DEFAULT NULL,
              `approve_note` VARCHAR(500) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`approval_id`),
              UNIQUE KEY `uk_ops_approval_no` (`request_no`),
              KEY `idx_ops_approval_status` (`status`, `create_time`),
              KEY `idx_ops_approval_biz` (`biz_type`, `ref_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='运营金额审批单';
            """);

        EnsureTable(db, "ops_invoice", """
            CREATE TABLE IF NOT EXISTS `ops_invoice` (
              `invoice_id` INT NOT NULL AUTO_INCREMENT,
              `invoice_no` VARCHAR(40) NOT NULL COMMENT '发票申请单号',
              `order_id` INT NOT NULL,
              `customer_id` INT NOT NULL,
              `title` VARCHAR(100) NOT NULL COMMENT '发票抬头',
              `tax_no` VARCHAR(50) NOT NULL COMMENT '纳税人识别号',
              `invoice_type` VARCHAR(20) NOT NULL DEFAULT '电子普通发票',
              `amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `email` VARCHAR(120) NOT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '待开票',
              `remark` VARCHAR(300) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              `issue_time` DATETIME DEFAULT NULL,
              PRIMARY KEY (`invoice_id`),
              UNIQUE KEY `uk_ops_invoice_no` (`invoice_no`),
              KEY `idx_ops_invoice_status` (`status`, `create_time`),
              KEY `idx_ops_invoice_order` (`order_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='电子发票申请';
            """);

        EnsureTable(db, "maintenance_plan", """
            CREATE TABLE IF NOT EXISTS `maintenance_plan` (
              `plan_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `plan_name` VARCHAR(60) NOT NULL,
              `trigger_type` VARCHAR(10) NOT NULL DEFAULT '按天数',
              `trigger_value` INT NOT NULL DEFAULT 1,
              `last_service_time` DATETIME DEFAULT NULL,
              `last_mileage` INT NOT NULL DEFAULT 0,
              `current_mileage` INT NOT NULL DEFAULT 0,
              `next_due_time` DATETIME DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '启用',
              `remark` VARCHAR(200) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`plan_id`),
              KEY `idx_plan_vehicle_status` (`vehicle_id`, `status`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='预防性保养计划';
            """);
    }

    private static void CreateOpsExtTables(AppDbContext db)
    {
        EnsureTable(db, "store", """
            CREATE TABLE IF NOT EXISTS `store` (
              `store_id` INT NOT NULL AUTO_INCREMENT,
              `store_name` VARCHAR(60) NOT NULL,
              `address` VARCHAR(200) DEFAULT NULL,
              `phone` VARCHAR(30) DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '启用',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`store_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='门店';
            """);

        EnsureTable(db, "vehicle_store", """
            CREATE TABLE IF NOT EXISTS `vehicle_store` (
              `id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `store_id` INT NOT NULL,
              `bind_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`id`),
              UNIQUE KEY `uk_vehicle_store_vehicle` (`vehicle_id`),
              KEY `idx_vehicle_store_store` (`store_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆归属门店';
            """);

        EnsureTable(db, "appointment", """
            CREATE TABLE IF NOT EXISTS `appointment` (
              `appointment_id` INT NOT NULL AUTO_INCREMENT,
              `customer_id` INT NOT NULL,
              `vehicle_id` INT NOT NULL,
              `store_id` INT DEFAULT NULL,
              `appoint_time` DATETIME NOT NULL,
              `contact_phone` VARCHAR(30) DEFAULT NULL,
              `note` VARCHAR(300) DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '待确认',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`appointment_id`),
              KEY `idx_appointment_status_time` (`status`, `appoint_time`),
              KEY `idx_appointment_customer` (`customer_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='到店预约';
            """);

        EnsureTable(db, "return_request", """
            CREATE TABLE IF NOT EXISTS `return_request` (
              `request_id` INT NOT NULL AUTO_INCREMENT,
              `order_id` INT NOT NULL,
              `customer_id` INT NOT NULL,
              `expect_time` DATETIME NOT NULL,
              `mileage` INT NOT NULL DEFAULT 0,
              `battery_percent` INT NOT NULL DEFAULT 0,
              `note` VARCHAR(300) DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '待处理',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              `handle_time` DATETIME DEFAULT NULL,
              PRIMARY KEY (`request_id`),
              KEY `idx_return_order_status` (`order_id`, `status`),
              KEY `idx_return_status_time` (`status`, `expect_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='还车预登记';
            """);

        EnsureTable(db, "review", """
            CREATE TABLE IF NOT EXISTS `review` (
              `review_id` INT NOT NULL AUTO_INCREMENT,
              `order_id` INT NOT NULL,
              `customer_id` INT NOT NULL,
              `vehicle_id` INT NOT NULL,
              `rating` INT NOT NULL DEFAULT 5,
              `content` VARCHAR(500) DEFAULT NULL,
              `reply` VARCHAR(500) DEFAULT NULL,
              `reply_time` DATETIME DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`review_id`),
              UNIQUE KEY `uk_review_order` (`order_id`),
              KEY `idx_review_vehicle_time` (`vehicle_id`, `create_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='订单评价';
            """);

        EnsureTable(db, "support_ticket", """
            CREATE TABLE IF NOT EXISTS `support_ticket` (
              `ticket_id` INT NOT NULL AUTO_INCREMENT,
              `customer_id` INT NOT NULL,
              `order_id` INT DEFAULT NULL,
              `category` VARCHAR(30) NOT NULL DEFAULT '其他',
              `content` VARCHAR(500) NOT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '待处理',
              `handler_id` INT DEFAULT NULL,
              `reply` VARCHAR(500) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              `close_time` DATETIME DEFAULT NULL,
              PRIMARY KEY (`ticket_id`),
              KEY `idx_ticket_status_time` (`status`, `create_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='客服工单';
            """);

        EnsureTable(db, "referral", """
            CREATE TABLE IF NOT EXISTS `referral` (
              `referral_id` INT NOT NULL AUTO_INCREMENT,
              `referrer_id` INT NOT NULL,
              `invitee_id` INT NOT NULL,
              `reward_coupon_id` INT DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '已注册',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`referral_id`),
              UNIQUE KEY `uk_referral_invitee` (`invitee_id`),
              KEY `idx_referral_referrer` (`referrer_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='老带新推荐';
            """);

        EnsureTable(db, "customer_credit_profile", """
            CREATE TABLE IF NOT EXISTS `customer_credit_profile` (
              `profile_id` INT NOT NULL AUTO_INCREMENT,
              `customer_id` INT NOT NULL,
              `company_name` VARCHAR(80) DEFAULT NULL,
              `tax_no` VARCHAR(50) DEFAULT NULL,
              `credit_limit` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `real_name_status` VARCHAR(20) NOT NULL DEFAULT '未认证',
              `id_card_no` VARCHAR(30) DEFAULT NULL,
              `deposit_waiver_limit` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `referral_code` VARCHAR(12) DEFAULT NULL,
              `referrer_id` INT DEFAULT NULL,
              `update_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`profile_id`),
              UNIQUE KEY `uk_credit_customer` (`customer_id`),
              KEY `idx_credit_referral_code` (`referral_code`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='客户信用/企业/实名扩展';
            """);

        EnsureTable(db, "battery", """
            CREATE TABLE IF NOT EXISTS `battery` (
              `battery_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `serial_no` VARCHAR(40) NOT NULL,
              `health_percent` INT NOT NULL DEFAULT 100,
              `cycle_count` INT NOT NULL DEFAULT 0,
              `status` VARCHAR(20) NOT NULL DEFAULT '在用',
              `last_check_time` DATETIME DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`battery_id`),
              UNIQUE KEY `uk_battery_serial` (`serial_no`),
              KEY `idx_battery_vehicle` (`vehicle_id`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='电池资产';
            """);

        EnsureTable(db, "insurance_policy", """
            CREATE TABLE IF NOT EXISTS `insurance_policy` (
              `policy_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `insurer` VARCHAR(60) NOT NULL DEFAULT '',
              `policy_no` VARCHAR(50) NOT NULL DEFAULT '',
              `start_date` DATETIME NOT NULL,
              `end_date` DATETIME NOT NULL,
              `premium` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `status` VARCHAR(20) NOT NULL DEFAULT '有效',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`policy_id`),
              KEY `idx_insurance_vehicle_end` (`vehicle_id`, `end_date`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆保险';
            """);

        EnsureTable(db, "accident_record", """
            CREATE TABLE IF NOT EXISTS `accident_record` (
              `accident_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `order_id` INT DEFAULT NULL,
              `customer_id` INT DEFAULT NULL,
              `accident_time` DATETIME NOT NULL,
              `description` VARCHAR(500) NOT NULL,
              `loss_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `claim_amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `status` VARCHAR(20) NOT NULL DEFAULT '待处理',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`accident_id`),
              KEY `idx_accident_vehicle_time` (`vehicle_id`, `accident_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='事故记录';
            """);

        EnsureTable(db, "vehicle_cost", """
            CREATE TABLE IF NOT EXISTS `vehicle_cost` (
              `cost_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `cost_type` VARCHAR(30) NOT NULL DEFAULT '其他',
              `amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `occur_date` DATETIME NOT NULL,
              `note` VARCHAR(300) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`cost_id`),
              KEY `idx_cost_vehicle_date` (`vehicle_id`, `occur_date`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='车辆成本台账';
            """);

        EnsureTable(db, "spare_part", """
            CREATE TABLE IF NOT EXISTS `spare_part` (
              `part_id` INT NOT NULL AUTO_INCREMENT,
              `part_name` VARCHAR(60) NOT NULL,
              `sku` VARCHAR(40) DEFAULT NULL,
              `stock_qty` INT NOT NULL DEFAULT 0,
              `low_threshold` INT NOT NULL DEFAULT 0,
              `unit` VARCHAR(10) NOT NULL DEFAULT '个',
              `price` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`part_id`),
              KEY `idx_part_name` (`part_name`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='备件库存';
            """);

        EnsureTable(db, "pricing_rule", """
            CREATE TABLE IF NOT EXISTS `pricing_rule` (
              `rule_id` INT NOT NULL AUTO_INCREMENT,
              `rule_name` VARCHAR(80) NOT NULL,
              `rule_type` VARCHAR(20) NOT NULL DEFAULT '时段溢价',
              `start_time` DATETIME DEFAULT NULL,
              `end_time` DATETIME DEFAULT NULL,
              `factor` DECIMAL(5,2) NOT NULL DEFAULT 1.00,
              `status` VARCHAR(20) NOT NULL DEFAULT '启用',
              `remark` VARCHAR(200) DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`rule_id`),
              KEY `idx_pricing_status_time` (`status`, `start_time`, `end_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='动态定价规则';
            """);

        EnsureTable(db, "group_voucher", """
            CREATE TABLE IF NOT EXISTS `group_voucher` (
              `voucher_id` INT NOT NULL AUTO_INCREMENT,
              `code` VARCHAR(30) NOT NULL,
              `title` VARCHAR(80) NOT NULL DEFAULT '',
              `amount` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `valid_from` DATETIME NOT NULL,
              `valid_to` DATETIME NOT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '未使用',
              `used_order_id` INT DEFAULT NULL,
              `used_time` DATETIME DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`voucher_id`),
              UNIQUE KEY `uk_group_voucher_code` (`code`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='团购券/联合券';
            """);

        EnsureTable(db, "api_key", """
            CREATE TABLE IF NOT EXISTS `api_key` (
              `key_id` INT NOT NULL AUTO_INCREMENT,
              `name` VARCHAR(60) NOT NULL DEFAULT '',
              `key_hash` VARCHAR(64) NOT NULL,
              `prefix` VARCHAR(12) NOT NULL DEFAULT '',
              `status` VARCHAR(20) NOT NULL DEFAULT '启用',
              `last_used` DATETIME DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`key_id`),
              UNIQUE KEY `uk_api_key_hash` (`key_hash`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='开放 API Key';
            """);

        EnsureTable(db, "gps_device", """
            CREATE TABLE IF NOT EXISTS `gps_device` (
              `device_id` INT NOT NULL AUTO_INCREMENT,
              `vehicle_id` INT NOT NULL,
              `imei` VARCHAR(30) NOT NULL,
              `sim_no` VARCHAR(30) DEFAULT NULL,
              `status` VARCHAR(20) NOT NULL DEFAULT '离线',
              `last_lat` DECIMAL(10,6) DEFAULT NULL,
              `last_lng` DECIMAL(10,6) DEFAULT NULL,
              `last_report` DATETIME DEFAULT NULL,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`device_id`),
              UNIQUE KEY `uk_gps_vehicle` (`vehicle_id`),
              UNIQUE KEY `uk_gps_imei` (`imei`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='GPS/智能锁设备';
            """);

        EnsureTable(db, "coupon_campaign", """
            CREATE TABLE IF NOT EXISTS `coupon_campaign` (
              `campaign_id` INT NOT NULL AUTO_INCREMENT,
              `coupon_id` INT NOT NULL,
              `campaign_name` VARCHAR(80) NOT NULL DEFAULT '',
              `start_time` DATETIME NOT NULL,
              `end_time` DATETIME NOT NULL,
              `total_quota` INT NOT NULL DEFAULT 0,
              `issued_qty` INT NOT NULL DEFAULT 0,
              `status` VARCHAR(20) NOT NULL DEFAULT '启用',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`campaign_id`),
              KEY `idx_campaign_status_time` (`status`, `start_time`, `end_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='券活动';
            """);

        EnsureTable(db, "notification_outbox", """
            CREATE TABLE IF NOT EXISTS `notification_outbox` (
              `notify_id` INT NOT NULL AUTO_INCREMENT,
              `channel` VARCHAR(20) NOT NULL DEFAULT '站内',
              `receiver_type` VARCHAR(30) NOT NULL DEFAULT 'customer',
              `receiver_id` INT NOT NULL,
              `template` VARCHAR(30) NOT NULL DEFAULT '',
              `content` VARCHAR(500) NOT NULL DEFAULT '',
              `status` VARCHAR(20) NOT NULL DEFAULT '待发送',
              `retry_count` INT NOT NULL DEFAULT 0,
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              `send_time` DATETIME DEFAULT NULL,
              PRIMARY KEY (`notify_id`),
              KEY `idx_notify_status_time` (`status`, `create_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='短信/微信通知出站队列';
            """);

        EnsureTable(db, "damage_assessment", """
            CREATE TABLE IF NOT EXISTS `damage_assessment` (
              `assessment_id` INT NOT NULL AUTO_INCREMENT,
              `order_id` INT NOT NULL,
              `vehicle_id` INT NOT NULL,
              `source` VARCHAR(20) NOT NULL DEFAULT '图片',
              `severity` INT NOT NULL DEFAULT 1,
              `estimated_cost` DECIMAL(10,2) NOT NULL DEFAULT 0.00,
              `findings` VARCHAR(500) NOT NULL DEFAULT '',
              `status` VARCHAR(20) NOT NULL DEFAULT '待复核',
              `create_time` DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
              PRIMARY KEY (`assessment_id`),
              KEY `idx_damage_order_time` (`order_id`, `create_time`)
            ) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COMMENT='AI 车损评估';
            """);
    }

    private static void UpgradeCouponCodeColumns(AppDbContext db)
    {
        if (!ColumnExists(db, "coupon", "redeem_code"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `coupon` ADD COLUMN `redeem_code` VARCHAR(20) NULL COMMENT '兑换码（口令领券，留空表示不开放）' AFTER `status`;");
        }
        if (!ColumnExists(db, "coupon", "redeem_open"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `coupon` ADD COLUMN `redeem_open` TINYINT(1) NOT NULL DEFAULT 0 COMMENT '是否开放兑换（0否 1是）' AFTER `redeem_code`;");
        }

        if (!ColumnExists(db, "customer_coupon", "code"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer_coupon` ADD COLUMN `code` VARCHAR(24) NULL COMMENT '券码（顾客端二维码 / 前台扫码核销）' AFTER `order_id`;");
        }

        db.Database.ExecuteSqlRaw("""
            UPDATE `customer_coupon`
               SET `code` = CONCAT('CP', UPPER(HEX(RANDOM_BYTES(8))))
             WHERE `code` IS NULL OR `code` = '';
            """);
        if (TableExists(db, "customer_coupon") && !IndexExists(db, "customer_coupon", "uk_customer_coupon_code"))
        {
            db.Database.ExecuteSqlRaw("ALTER TABLE `customer_coupon` ADD UNIQUE KEY `uk_customer_coupon_code` (`code`);");
        }
    }

    private static void BackfillLegacyAccounts(AppDbContext db)
    {
        var legacy = db.Customers
            .Where(c => c.AccountStatus != "已注销" && (c.LoginAccount == null || c.LoginAccount == ""))
            .ToList();
        var needPwd = db.Customers
            .Where(c => c.AccountStatus != "已注销" && (c.LoginPassword == null || c.LoginPassword == ""))
            .ToList();
        if (legacy.Count > 0 || needPwd.Count > 0)
        {
            var hash = BCrypt.Net.BCrypt.HashPassword(LegacyCustomerPassword);
            foreach (var c in legacy.Where(c => string.IsNullOrWhiteSpace(c.LoginAccount)))
                c.AssignLoginAccount(!string.IsNullOrWhiteSpace(c.IdCard) ? c.IdCard : $"user{c.CustomerId}");
            foreach (var c in needPwd.Where(c => string.IsNullOrWhiteSpace(c.LoginPassword)))
                c.SetPasswordHash(hash);
            db.SaveChanges();
            Console.WriteLine($"[安全] 已为 {legacy.Count + needPwd.Count} 个老客户档案回填登录账号/口令（初始口令为 {LegacyCustomerPassword}），请通知顾客首次登录后修改。");
        }
        db.SaveChanges();
    }

    private static void EnsureHotPathIndexes(AppDbContext db)
    {
        EnsureIndex(db, TableRentalOrder, "idx_create_time", "`create_time`");
        EnsureIndex(db, TableRentalOrder, "idx_lease_end", "`lease_end`");
        EnsureIndex(db, TableRentalOrder, "idx_order_status", "`order_status`");
        EnsureCompositeIndex(db, TableRentalOrder, "idx_status_lease_end", "`order_status`, `lease_end`", "租期提醒：按状态过滤后按到期时间排序");
        EnsureIndex(db, TablePaymentRecord, "idx_pay_time", "`pay_time`");
        EnsureIndex(db, TablePaymentRecord, "idx_pay_status", "`pay_status`");
        EnsureIndex(db, TableSystemLog, "idx_operate_time", "`operate_time`");
        EnsureIndex(db, TableMaintenanceOrder, "idx_status", "`status`");
        EnsureIndex(db, TableMaintenanceOrder, "idx_create_time", "`create_time`");
        EnsureIndex(db, TableCarCheckList, "idx_check_date", "`check_date`");
    }


    private static void EnsureSchemaIndexes(AppDbContext db)
    {
        EnsureUniqueIndex(db, "system_user", "uk_login_account", "`login_account`", "同一登录账号只能存在一个用户");
        EnsureUniqueIndex(db, TableCustomer, "uk_id_card", "`id_card`", "同一身份证只能绑定一个客户档案");
        EnsureUniqueIndex(db, TableVehicle, "uk_vehicle_no", "`vehicle_no`", "同一车牌号只能有一辆车");
        EnsureUniqueIndex(db, TableRentalOrder, "uk_order_no", "`order_no`", "订单号唯一（支付回调按 order_no 反查，重复会串单）");
        EnsureUniqueIndex(db, TableMaintenanceOrder, "uk_work_order_no", "`work_order_no`", "工单号唯一");
        EnsureUniqueIndex(db, "system_config", "uk_config_key", "`config_key`", "配置键唯一（并发锁依赖它锁到确定的行）");
        EnsureUniqueIndex(db, TableCarCheckList, "uk_check_no", "`check_no`", "盘点单号唯一");
        EnsureUniqueIndex(db, "check_report", "uk_report_no", "`report_no`", "盘点报表号唯一");
        EnsureUniqueIndex(db, "member_rights", "uk_member_level", "`member_level`", "会员等级名唯一（客户表自然外键）");
        EnsureNullableUniqueIndex(db, "coupon", "uk_coupon_redeem_code", "`redeem_code`", "券兑换码唯一");
        EnsureNullableUniqueIndex(db, TablePaymentRecord, "uk_pay_out_trade_no", "`out_trade_no`", "支付商户单号唯一");
        EnsureNullableUniqueIndex(db, TableRentalOrder, "uk_rental_request_key", "`request_key`", "订单幂等键唯一（重复提交只保留一单）");
        EnsureUniqueIndex(db, "order_addon", "uk_order_addon", "`order_id`, `addon_id`", "同一订单同一增值服务唯一");
        EnsureUniqueIndex(db, "point_log", "uk_point_order_source", "`order_id`, `source`", "同一订单同一积分动作唯一（防止重复退分）", duplicateFilter: "`order_id` IS NOT NULL");

        EnsureCompositeIndex(db, TableRentalOrder, "idx_vehicle_status", "`vehicle_id`, `order_status`", "车辆占用/归还判定：按车 + 按状态");
        EnsureCompositeIndex(db, TableMaintenanceOrder, "idx_vehicle_status", "`vehicle_id`, `status`", "维保放行判定：按车 + 按工单状态");

        EnsureCompositeIndex(db, TableMessage, "idx_msg_inbox", "`receiver_type`, `receiver_id`, `dismissed_at`, `created_at`", "通知中心：按接收人过滤已忽略 + 按时间倒序");

        EnsureCompositeIndex(db, TableSystemLog, "idx_log_module_time", "`operate_module`, `operate_time`", "操作日志：按模块 + 时间倒序");

        EnsureIndex(db, "settle_record", "idx_settle_time", "`settle_time`");
        EnsureIndex(db, TableRentalOrder, "idx_lease_start", "`lease_start`");
        EnsureCompositeIndex(db, TableRentalOrder, "idx_customer_lease", "`customer_id`, `lease_start`", "顾客订单：按客户 + 起租时间");

        EnsureCompositeIndex(db, TableMaintenanceOrder, "idx_maint_vehicle_finish", "`vehicle_id`, `finish_time`", "保养到期：按车取最近完工时间");

        EnsureCompositeIndex(db, TableVehicle, "idx_vehicle_status_no", "`vehicle_status`, `vehicle_no`", "可租车辆：状态 + 车牌排序");
        EnsureIndex(db, TableCustomer, "idx_customer_create_time", "`create_time`");
        EnsureCompositeIndex(db, TableRentalOrder, "idx_customer_create", "`customer_id`, `create_time`", "顾客订单：按客户 + 创建时间倒序");
        EnsureCompositeIndex(db, TablePaymentRecord, "idx_pay_biz_order", "`biz_type`, `order_id`, `pay_id`", "订单/补缴流水：按业务类型取最新一笔");
        EnsureCompositeIndex(db, TablePaymentRecord, "idx_pay_status_time", "`pay_status`, `pay_time`", "营收报表：支付状态 + 时间区间");
        EnsureCompositeIndex(db, TableMaintenanceOrder, "idx_maint_status_create", "`status`, `create_time`", "维保工单：状态 + 创建时间");
        EnsureIndex(db, TableMaintenanceOrder, "idx_maint_finish_time", "`finish_time`");
        EnsureCompositeIndex(db, "appointment", "idx_appointment_vehicle_time", "`vehicle_id`, `appoint_time`", "预约冲突：按车 + 时间区间");
        EnsureCompositeIndex(db, "appointment", "idx_appointment_customer_time", "`customer_id`, `appoint_time`", "顾客预约：按客户 + 时间");
        EnsureCompositeIndex(db, "return_request", "idx_return_status_create", "`status`, `create_time`", "还车申请：状态 + 创建时间");
        EnsureCompositeIndex(db, "return_request", "idx_return_customer_create", "`customer_id`, `create_time`", "顾客还车申请：按客户 + 时间");
        EnsureCompositeIndex(db, "support_ticket", "idx_ticket_customer_time", "`customer_id`, `create_time`", "顾客工单：按客户 + 时间");
        EnsureCompositeIndex(db, "customer_coupon", "idx_coupon_status_expire", "`status`, `expire_time`", "券过期事件：状态 + 到期时间");
        EnsureCompositeIndex(db, "shift", "idx_shift_operator_status", "`operator_id`, `status`, `shift_id`", "进行中班次：按操作员 + 状态");
        EnsureCompositeIndex(db, "group_voucher", "idx_voucher_status_valid", "`status`, `valid_to`", "团购券过期：状态 + 有效期");
        EnsureCompositeIndex(db, "coupon_campaign", "idx_campaign_status_end", "`status`, `end_time`", "券活动结束：状态 + 结束时间");
        EnsureCompositeIndex(db, "insurance_policy", "idx_insurance_status_end", "`status`, `end_date`", "保险到期：状态 + 到期日");
        EnsureCompositeIndex(db, "maintenance_plan", "idx_plan_status_due", "`status`, `next_due_time`", "保养计划：状态 + 下次到期");
        EnsureIndex(db, "pay_reconcile_log", "idx_reconcile_created", "`created_at`");
        EnsureIndex(db, TableRentalOrder, "idx_total_rent", "`total_rent`");
        EnsureIndex(db, TableRentalOrder, "idx_deposit", "`deposit`");

        DropRedundantIndexes(db);
    }

    private static void DropRedundantIndexes(AppDbContext db)
    {
        (string Table, string Index, string ReplacedBy)[] redundant =
        [
            (TableRentalOrder, "IX_rental_order_customer_id", "idx_customer_lease"),
            (TableRentalOrder, "IX_rental_order_vehicle_id", "idx_vehicle_status"),
            (TableRentalOrder, "idx_order_status", "idx_status_create"),
            (TablePaymentRecord, "IX_payment_record_order_id", "idx_order_status"),
            (TablePaymentRecord, "idx_pay_status", "idx_pay_status_time"),
            (TableMaintenanceOrder, "IX_maintenance_order_vehicle_id", "idx_vehicle_status"),
            (TableMaintenanceOrder, "idx_status", "idx_maint_status_create"),
            ("settle_record", "IX_settle_record_order_id", "uk_settle_order"),
            ("order_handover", "idx_handover_order", "uk_order_phase"),
            ("shift", "idx_shift_operator", "idx_shift_operator_status"),
            ("appointment", "idx_appointment_customer", "idx_appointment_customer_time"),
            ("return_request", "idx_return_status_time", "idx_return_status_create")
        ];

        foreach (var (table, index, replacedBy) in redundant)
        {
            if (!TableExists(db, table) || !IndexExists(db, table, index)) continue;
            if (!IndexExists(db, table, replacedBy)) continue;

            try
            {
                db.Database.ExecuteSqlRaw(string.Concat("ALTER TABLE ", Q(table), " DROP INDEX ", Q(index), ";"));
                Console.WriteLine($"[索引] 已删除冗余索引 {table}.{index}（由 {replacedBy} 覆盖）");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[索引] 保留 {table}.{index}：{ex.Message}");
            }
        }
    }

    private static void NormalizeToBcnf(AppDbContext db)
    {
        if (TableExists(db, "member_rights"))
        {
            if (TableExists(db, TableCustomer))
            {
                db.Database.ExecuteSqlRaw("""
                    INSERT INTO `member_rights` (`member_level`, `discount`)
                    SELECT DISTINCT c.`member_level`, 1.00
                    FROM `customer` c
                    LEFT JOIN `member_rights` r ON r.`member_level` = c.`member_level`
                    WHERE r.`rights_id` IS NULL;
                    """);
            }
            EnsureUniqueIndex(db, "member_rights", "uk_member_level", "`member_level`", "会员等级名唯一（客户表以此为外键）");
        }

        if (TableExists(db, TableCustomer))
        {
            DropForeignKeysOnColumn(db, TableCustomer, "member_rights_id");
            if (IndexExists(db, TableCustomer, "idx_customer_rights"))
            {
                db.Database.ExecuteSqlRaw("ALTER TABLE `customer` DROP INDEX `idx_customer_rights`;");
            }
            if (ColumnExists(db, TableCustomer, "member_rights_id"))
            {
                db.Database.ExecuteSqlRaw("ALTER TABLE `customer` DROP COLUMN `member_rights_id`;");
            }

            EnsureIndex(db, TableCustomer, "idx_customer_level", "`member_level`");
            if (!ConstraintExists(db, TableCustomer, "fk_customer_member_level"))
            {
                try
                {
                    db.Database.ExecuteSqlRaw("""
                        ALTER TABLE `customer`
                        ADD CONSTRAINT `fk_customer_member_level`
                        FOREIGN KEY (`member_level`) REFERENCES `member_rights` (`member_level`)
                        ON UPDATE CASCADE ON DELETE RESTRICT;
                        """);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[BCNF] 客户等级外键建立失败，已跳过：{ex.Message}");
                }
            }
        }

        if (TableExists(db, TableMessage))
        {
            db.Database.ExecuteSqlRaw("DROP TRIGGER IF EXISTS `trg_message_receiver_insert`;");
            db.Database.ExecuteSqlRaw("DROP TRIGGER IF EXISTS `trg_message_receiver_update`;");
            DropForeignKeysOnColumn(db, TableMessage, "receiver_customer_id");
            DropForeignKeysOnColumn(db, TableMessage, "receiver_staff_id");
            string[] messageReceiverIndexes = ["idx_msg_customer", "idx_msg_staff"];
            foreach (var index in messageReceiverIndexes)
            {
                if (IndexExists(db, TableMessage, index))
                    db.Database.ExecuteSqlRaw(string.Concat("ALTER TABLE `message` DROP INDEX `", index, "`;"));
            }
            string[] messageReceiverColumns = ["receiver_customer_id", "receiver_staff_id"];
            foreach (var column in messageReceiverColumns)
            {
                if (ColumnExists(db, TableMessage, column))
                    db.Database.ExecuteSqlRaw(string.Concat("ALTER TABLE `message` DROP COLUMN `", column, "`;"));
            }
        }

        EnsureNullableUniqueIndex(db, "coupon", "uk_coupon_redeem_code", "`redeem_code`", "券兑换码唯一（顾客按码领券必须命中唯一模板）");
        EnsureNullableUniqueIndex(db, TablePaymentRecord, "uk_pay_out_trade_no", "`out_trade_no`", "支付商户单号唯一（回调与对账按单号反查）");
        EnsureUniqueIndex(db, "order_addon", "uk_order_addon", "`order_id`, `addon_id`", "同一订单的同一增值服务只能出现一次");
    }

    private static void DropForeignKeysOnColumn(AppDbContext db, string table, string column)
    {
        if (!TableExists(db, table) || !ColumnExists(db, table, column)) return;

        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = """
            SELECT CONSTRAINT_NAME FROM information_schema.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t AND COLUMN_NAME = @c
              AND REFERENCED_TABLE_NAME IS NOT NULL
            """;
        var p1 = cmd.CreateParameter(); p1.ParameterName = "@t"; p1.Value = table; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "@c"; p2.Value = column; cmd.Parameters.Add(p2);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();

        var names = new List<string>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read()) names.Add(reader.GetString(0));
        }
        foreach (var name in names)
            db.Database.ExecuteSqlRaw(string.Concat("ALTER TABLE `", table, "` DROP FOREIGN KEY `", name, "`;"));
    }

    private static void EnsureNullableUniqueIndex(AppDbContext db, string table, string index, string column, string purpose)
    {
        if (!TableExists(db, table) || IndexExists(db, table, index)) return;

        db.Database.ExecuteSqlRaw(string.Concat("UPDATE `", table, "` SET ", column, " = NULL WHERE ", column, " = '';"));
        var dups = ScalarLong(db,
            $"SELECT COUNT(*) FROM (SELECT {column} FROM `{table}` WHERE {column} IS NOT NULL GROUP BY {column} HAVING COUNT(*) > 1) AS d");
        if (dups > 0)
        {
            Console.WriteLine($"[BCNF] 跳过 {table}.{index}（{purpose}）：存量数据有 {dups} 组重复值，请先清理。");
            return;
        }
        try
        {
            var sql = string.Concat("ALTER TABLE ", Q(table), " ADD UNIQUE KEY ", Q(index), " (", column, ");");
            db.Database.ExecuteSqlRaw(sql);
            Console.WriteLine($"[BCNF] 已建立唯一索引 {table}.{index}（{purpose}）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[BCNF] 建立 {table}.{index} 失败，已跳过：{ex.Message}");
        }
    }

    private static void EnsureMessageContentWidth(AppDbContext db)
    {
        if (!TableExists(db, TableMessage)) return;
        var current = ColumnType(db, TableMessage, "content");
        if (current.StartsWith("varchar(500)", StringComparison.OrdinalIgnoreCase)) return;

        var longest = ScalarLong(db, "SELECT IFNULL(MAX(CHAR_LENGTH(`content`)), 0) FROM `message`");
        if (longest > 500)
        {
            Console.WriteLine($"[schema] message.content 现有最长 {longest} 字，超过 VARCHAR(500)，本次跳过收窄（当前类型 {current}）");
            return;
        }

        db.Database.ExecuteSqlRaw("ALTER TABLE `message` MODIFY COLUMN `content` VARCHAR(500) NOT NULL COMMENT '消息正文';");
        Console.WriteLine($"[schema] message.content 已由 {current} 收窄为 varchar(500)（现有最长 {longest} 字）");
    }

    private static void EnsureConcurrencyConstraints(AppDbContext db)
    {
        EnsureUniqueIndex(db, "settle_record", "uk_settle_order", "`order_id`", purpose: "同一订单只能结算一次（并发双重退款的最后防线）");

        EnsureCheckConstraint(db, TablePaymentRecord, "ck_pay_amount", "`pay_amount` >= 0");
        EnsureCheckConstraint(db, TablePaymentRecord, "ck_pay_refund", "`refund_amount` >= 0 AND `refund_amount` <= `pay_amount`");
        EnsureCheckConstraint(db, "settle_record", "ck_settle_amount", "`actual_rent` >= 0 AND `overdue_fee` >= 0 AND `damage_fee` >= 0 AND `refund_amount` >= 0 AND `supplement_amount` >= 0");
        EnsureCheckConstraint(db, TableRentalOrder, "ck_order_amount", "`total_rent` >= 0 AND `deposit` >= 0");
        EnsureCheckConstraint(db, TableRentalOrder, "ck_order_period", "`lease_end` > `lease_start`");

        EnsureCheckConstraint(db, TableVehicle, "ck_vehicle_status", "`vehicle_status` IN ('空闲','在租','维保','报废')");
        EnsureCheckConstraint(db, TableRentalOrder, "ck_order_status", "`order_status` IN ('待支付','已支付','租赁中','已完结','已取消','已完成')");
        EnsureCheckConstraint(db, TablePaymentRecord, "ck_pay_status", "`pay_status` IN ('待支付','已支付','部分退款','已退款','已取消')");
        EnsureCheckConstraint(db, TableMaintenanceOrder, "ck_maint_status", "`status` IN ('待处理','处理中','已完成','已撤回')");

        EnsureCompositeIndex(db, TableRentalOrder, "idx_status_create", "`order_status`, `create_time`", purpose: "超时待支付订单回收");
        EnsureCompositeIndex(db, TablePaymentRecord, "idx_order_status", "`order_id`, `pay_status`", purpose: "支付回调定位本次支付记录");
    }

    private const string Tick = "\u0060";

    private static string Q(string identifier) => string.Concat(Tick, identifier, Tick);

    private static void EnsureUniqueIndex(AppDbContext db, string table, string index, string columns, string purpose, string? duplicateFilter = null)
    {
        if (!TableExists(db, table) || IndexExists(db, table, index)) return;

        var filter = string.IsNullOrWhiteSpace(duplicateFilter) ? string.Empty : $" WHERE {duplicateFilter}";
        var dups = ScalarLong(db,
            $"SELECT COUNT(*) FROM (SELECT {columns} FROM `{table}`{filter} GROUP BY {columns} HAVING COUNT(*) > 1) AS d");
        if (dups > 0)
        {
            Console.WriteLine($"[并发约束] 跳过 {table}.{index}（{purpose}）：存量数据中有 {dups} 组重复值，请先人工核对并清理后再建唯一索引。");
            return;
        }

        try
        {
            var sql = string.Concat(
                "ALTER TABLE ", Q(table), " ADD UNIQUE KEY ", Q(index), " (", columns, ");");
            db.Database.ExecuteSqlRaw(sql);
            Console.WriteLine($"[并发约束] 已建立唯一索引 {table}.{index}（{purpose}）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[并发约束] 建立 {table}.{index} 失败，已跳过：{ex.Message}");
        }
    }

    private static void EnsureCompositeIndex(AppDbContext db, string table, string index, string columns, string purpose)
    {
        if (!TableExists(db, table) || IndexExists(db, table, index)) return;
        try
        {
            var sql = string.Concat(
                "CREATE INDEX ", Q(index), " ON ", Q(table), " (", columns, ");");
            db.Database.ExecuteSqlRaw(sql);
            Console.WriteLine($"[并发约束] 已建立复合索引 {table}.{index}（{purpose}）");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[并发约束] 建立 {table}.{index} 失败，已跳过：{ex.Message}");
        }
    }

    private static void EnsureCheckConstraint(AppDbContext db, string table, string name, string expression)
    {
        if (!TableExists(db, table)) return;
        if (!SupportsCheckConstraint(db)) return;
        if (ConstraintExists(db, table, name)) return;

        try
        {
            var sql = string.Concat("ALTER TABLE ", Q(table), " ADD CONSTRAINT ", Q(name), " CHECK (", expression, ") ENFORCED;");
            db.Database.ExecuteSqlRaw(sql);
            Console.WriteLine($"[并发约束] 已建立 CHECK 约束 {table}.{name}：{expression}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[并发约束] 建立 CHECK {table}.{name} 失败（可能存在违反约束的历史数据），已跳过：{ex.Message}");
        }
    }

    private static bool SupportsCheckConstraint(AppDbContext db)
    {
        try
        {
            var raw = Convert.ToString(Scalar(db, "SELECT VERSION()")) ?? "";
            if (!Version.TryParse(CleanVersion(raw), out var v)) return false;
            if (v.Major != 8) return v.Major > 8;
            return v.Minor > 0 || v.Build >= 16;
        }
        catch
        {
            return false;
        }
    }

    private static string CleanVersion(string raw)
    {
        var cut = raw.IndexOfAny(['-', '+', ' ']);
        return cut > 0 ? raw[..cut] : raw;
    }

    private static object? Scalar(AppDbContext db, string sql)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = sql;
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    private static long ScalarLong(AppDbContext db, string sql) => Convert.ToInt64(Scalar(db, sql) ?? 0L);

    private static bool ConstraintExists(AppDbContext db, string table, string name)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM information_schema.TABLE_CONSTRAINTS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t AND CONSTRAINT_NAME = @c";
        var p1 = cmd.CreateParameter(); p1.ParameterName = "@t"; p1.Value = table; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "@c"; p2.Value = name; cmd.Parameters.Add(p2);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static void EnsureIndex(AppDbContext db, string table, string index, string columns)
    {
        if (!TableExists(db, table) || IndexExists(db, table, index)) return;
        var sql = string.Concat("CREATE INDEX ", Q(index), " ON ", Q(table), " (", columns, ");");
        db.Database.ExecuteSqlRaw(sql);
    }

    private static void EnsureTable(AppDbContext db, string table, string createSql)
    {
        if (TableExists(db, table)) return;
        db.Database.ExecuteSqlRaw(createSql);
    }

    private static bool TableExists(AppDbContext db, string table)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t";
        var p = cmd.CreateParameter(); p.ParameterName = "@t"; p.Value = table; cmd.Parameters.Add(p);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static bool ColumnExists(AppDbContext db, string table, string column)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t AND COLUMN_NAME = @c";
        var p1 = cmd.CreateParameter(); p1.ParameterName = "@t"; p1.Value = table; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "@c"; p2.Value = column; cmd.Parameters.Add(p2);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static bool IndexExists(AppDbContext db, string table, string index)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t AND INDEX_NAME = @i";
        var p1 = cmd.CreateParameter(); p1.ParameterName = "@t"; p1.Value = table; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "@i"; p2.Value = index; cmd.Parameters.Add(p2);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    private static string ColumnType(AppDbContext db, string table, string column)
    {
        using var cmd = db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText = "SELECT COLUMN_TYPE FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = @t AND COLUMN_NAME = @c";
        var p1 = cmd.CreateParameter(); p1.ParameterName = "@t"; p1.Value = table; cmd.Parameters.Add(p1);
        var p2 = cmd.CreateParameter(); p2.ParameterName = "@c"; p2.Value = column; cmd.Parameters.Add(p2);
        if (cmd.Connection!.State != ConnectionState.Open) cmd.Connection.Open();
        return cmd.ExecuteScalar()?.ToString() ?? string.Empty;
    }

    public static void Seed(AppDbContext db, IConfiguration? config = null, IHostEnvironment? env = null, ILogger? logger = null)
    {
        if (!db.MemberRights.Any(r => r.MemberLevel == "普通会员"))
        {
            db.MemberRights.Add(MemberRights.Create("普通会员", 1.00m, null, null, "会员专享活动"));
            db.SaveChanges();
        }

        if (!db.Roles.Any())
        {
            db.Roles.AddRange(
                Role.Create("管理员", "系统管理员，拥有全部权限"),
                Role.Create("前台", "前台工作人员，负责租赁业务"),
                Role.Create("财务", "财务人员，负责结算和报表")
            );
            db.SaveChanges();
        }

        if (!db.Permissions.Any())
        {
            db.Permissions.AddRange(
                Permission.Create("数据看板查看", "dashboard:view", "工作台", "查看首页核心数据看板与预警提醒"),
                Permission.Create("订单查询", "order:view", ModuleRentalOrder, "按多维度筛选查询订单与订单明细"),
                Permission.Create("订单创建", "order:create", ModuleRentalOrder, "创建租赁订单并完成开单"),
                Permission.Create("订单取消", "order:cancel", ModuleRentalOrder, "取消订单并记录取消原因"),
                Permission.Create("订单续租", "order:renew", ModuleRentalOrder, "对在租订单发起续租并核算续租费用"),
                Permission.Create("归还结算", "settle:create", "费用结算管理", "还车验收、费用结算与押金退还抵扣"),
                Permission.Create("退款管理", "payment:refund", "费用结算管理", "处理订单退款并记录退款明细"),
                Permission.Create("客户档案管理", "customer:manage", "客户管理", "客户档案的新增、编辑、删除与查询"),
                Permission.Create("车辆档案管理", "vehicle:manage", ModuleVehicle, "车辆档案的新增、编辑、删除"),
                Permission.Create("车辆状态管理", "vehicle:status", ModuleVehicle, "调整车辆状态并全程留痕"),
                Permission.Create("车辆盘点", "check:manage", ModuleVehicle, "生成盘点单并输出盘点报表"),
                Permission.Create("车辆报废", "vehicle:scrap", ModuleVehicle, "车辆报废处理并留存报废记录"),
                Permission.Create("故障上报", "maintenance:report", "车辆维保管理", "上报车辆故障并生成维保工单"),
                Permission.Create("维保工单处理", "maintenance:handle", "车辆维保管理", "处理并完结维保工单"),
                Permission.Create("经营数据统计", "report:view", "统计报表管理", "查看营收、订单、车辆、客户、维保报表"),
                Permission.Create("报表导出", "report:export", "统计报表管理", "导出统计报表"),
                Permission.Create("用户管理", "user:manage", "系统管理", "系统用户的新增、编辑、删除与角色设置"),
                Permission.Create("系统配置", "config:manage", "系统管理", "租金规则、押金、超时倍数等参数配置"),
                Permission.Create("日志查看", "log:view", "系统管理", "查询系统操作日志"),
                Permission.Create("账号注销", "account:deactivate", "系统管理", "用户自主注销本人账号"),
                Permission.Create("优惠券管理", "coupon:manage", "运营管理", "配置优惠券模板、发放与停用"),
                Permission.Create("增值服务管理", "addon:manage", "运营管理", "配置保险、头盔等增值服务项"),
                Permission.Create("交接班管理", "shift:manage", "运营管理", "开班登记备用金、交班汇总与现金对账"),
                Permission.Create("订单变更", "order:change", "租赁订单管理", "办理换车、改期并处理差价"),
                Permission.Create("合同签署", "contract:sign", "租赁订单管理", "顾客手写签署电子租车合同"),
                Permission.Create("积分查看", "point:view", "客户管理", "查看顾客积分余额与流水")
            );
            db.SaveChanges();
        }

        if (!db.SystemUsers.Any(u => u.LoginAccount == AdminCredentialProvider.Account))
        {
            var adminRole = db.Roles.First(r => r.RoleName == "管理员");

            var configuredAdminPwd = (config?["Admin:InitialPassword"] ?? "").Trim();
            if (configuredAdminPwd.Length > 0 && !AdminCredentialProvider.IsStrong(configuredAdminPwd))
            {
                logger?.LogWarning("Admin:InitialPassword 长度不足 8 位或属于弱口令，已忽略并改用随机口令");
            }

            var credential = AdminCredentialProvider.Resolve(config, env);
            db.SystemUsers.Add(SystemUser.CreateStaff<AdminUser>(
                AdminCredentialProvider.Account, BCrypt.Net.BCrypt.HashPassword(credential.Password), adminRole.RoleId, "唐荣强"));
            db.SaveChanges();

            logger?.LogWarning("已创建管理员账号 {Account}，初始口令来源：{Source}。请首次登录后立即修改密码", AdminCredentialProvider.Account, credential.Source);
            Console.WriteLine($"[安全] 已创建管理员账号 {AdminCredentialProvider.Account}，初始口令来源：{credential.Source}");
            if (credential.GeneratedFilePath is not null)
                Console.WriteLine($"[安全] 随机初始口令已写入 {credential.GeneratedFilePath}；登录后请立即改密并删除该文件");
            else
                Console.WriteLine("[安全] 请用配置的初始口令登录，随后立即改密并从部署配置中移除 Admin:InitialPassword");
        }
        else
        {
            var admin = db.SystemUsers.First(u => u.LoginAccount == AdminCredentialProvider.Account);
            if (AdminCredentialProvider.IsLegacyDefaultHash(admin.LoginPwd))
            {
                logger?.LogWarning("管理员账号 {Account} 仍在使用公开的出厂口令 123456，请立即修改", AdminCredentialProvider.Account);
                Console.WriteLine($"[安全] ⚠ 管理员账号 {AdminCredentialProvider.Account} 仍在使用出厂口令 123456，请立即在「个人设置」修改。");
            }
        }

        var defaultConfigs = new (string Key, string Value, string Desc)[]
        {
            ("daily_rent", "30", "日租金（元/天）"),
            ("deposit", "500", "押金（元）"),
            ("overdue_multiplier", "1.5", "超时租金倍数（超出约定还车时间后，超出部分按小时租金的倍数计费）"),
            ("max_login_fail", "5", "单IP（顾客按账号+IP）最大登录失败次数，达标后封锁该网络来源"),
            ("lock_minutes", "10", "IP锁定时长（分钟，登录失败达标后封锁来源网络）"),
            ("maintain_cycle_days", "90", "保养周期（天，0 表示关闭保养提醒）"),
    ("damage_maintenance_threshold", "100", "归还损坏费达到该金额时自动把车辆转入维保（元，0 表示一律不转）"),
            ("pending_pay_timeout_minutes", "15", "待支付订单有效期（分钟，超时自动取消并释放车辆；前台倒计时与超时回收共用该值）"),
            ("credit_deposit_multiplier", "2", "信用受限客户押金倍数（历史逾期次数达阈值或累计损坏赔付较高的客户）"),
            ("credit_overdue_threshold", "3", "逾期次数阈值（历史逾期达该次数即视为高风险客户，0 表示关闭）"),
            ("credit_max_lease_days", "7", "信用受限客户单次租期上限（天，0 表示不限）"),
            ("upload_archive_days", "180", "验车/维保照片归档天数（超过该天数的证据图移入 uploads/_archive，仍可按原路径访问；0 表示不归档）"),
            ("member_default_price", "99", "会员默认价格（元，新增会员类型时表单预填）"),
            ("ai.comfyui_base_url", "http://127.0.0.1:8188", "AI 生图-ComfyUI 服务地址（桌面版默认 127.0.0.1:8188）"),
            ("site.name", "途电驿站", "站点名称（登录页与侧边栏标题；留空则用系统默认）"),
            ("login.modes", "staff,customer", "登录方式（逗号分隔：staff=员工入口，customer=顾客入口）"),
            ("theme.options", "light,dark,pink", "可用主题（逗号分隔，登录页主题切换在这些值之间轮换）")
        };
        var existKeys = db.SystemConfigs.Select(c => c.ConfigKey).ToList();
        var missing = defaultConfigs.Where(c => !existKeys.Contains(c.Key)).ToList();
        if (missing.Count > 0)
        {
            db.SystemConfigs.AddRange(missing.Select(c => SystemConfig.Create(c.Key, c.Value, c.Desc)));
            db.SaveChanges();
        }

        var themeRow = db.SystemConfigs.FirstOrDefault(c => c.ConfigKey == "theme.options");
        if (themeRow != null && themeRow.ConfigValue == "light,dark")
        {
            themeRow.SetValue("light,dark,pink");
            db.SaveChanges();
        }

        var staleDesc = db.SystemConfigs
            .Where(c => defaultConfigs.Select(d => d.Key).Contains(c.ConfigKey))
            .ToList()
            .Where(c => defaultConfigs.First(d => d.Key == c.ConfigKey).Desc != c.ConfigDesc)
            .ToList();
        if (staleDesc.Count > 0)
        {
            foreach (var row in staleDesc)
                row.SetDescription(defaultConfigs.First(d => d.Key == row.ConfigKey).Desc);
            db.SaveChanges();
        }

        MigrateAlipayConfigToDb(db, config);
    }

    private static void MigrateAlipayConfigToDb(AppDbContext db, IConfiguration? config)
    {
        if (config == null) return;
        var section = config.GetSection("Alipay");
        if (!section.Exists()) return;

        string Val(string key) => (section[key] ?? "").Trim();
        var appId = Val("AppId");
        var priv = Val("PrivateKey");
        var pub = Val("AlipayPublicKey");
        if (appId.Length == 0 && priv.Length == 0 && pub.Length == 0) return;

        var existing = db.SystemConfigs
            .Where(c => c.ConfigKey.StartsWith(PayConfigService.Prefix))
            .Select(c => c.ConfigKey)
            .ToList();

        var toAdd = new List<SystemConfig>();
        void AddIfAbsent(string key, string value, string desc)
        {
            if (value.Length == 0) return;
            if (existing.Contains(key)) return;
            toAdd.Add(SystemConfig.Create(key, value, desc));
        }

        var isSandbox = !string.Equals(Val("Sandbox"), "false", StringComparison.OrdinalIgnoreCase);
        if (isSandbox)
        {
            AddIfAbsent(PayConfigService.KeySandboxAppId, appId, "支付-沙箱 AppId");
            AddIfAbsent(PayConfigService.KeySandboxPrivateKey, priv, "支付-沙箱应用私钥");
            AddIfAbsent(PayConfigService.KeySandboxAlipayPublicKey, pub, "支付-沙箱支付宝公钥");
            AddIfAbsent(PayConfigService.KeySandboxGateway, Val("Gateway"), "支付-沙箱网关");
        }
        else
        {
            AddIfAbsent(PayConfigService.KeyProdEnabled, Val("Enabled") is "true" or "True" or "1" ? "1" : "0", "支付-启用生产环境（1开0关）");
            AddIfAbsent(PayConfigService.KeyProdAppId, appId, "支付-生产 AppId");
            AddIfAbsent(PayConfigService.KeyProdPrivateKey, priv, "支付-生产应用私钥");
            AddIfAbsent(PayConfigService.KeyProdAlipayPublicKey, pub, "支付-生产支付宝公钥");
            AddIfAbsent(PayConfigService.KeyProdGateway, Val("Gateway"), "支付-生产网关");
        }
        AddIfAbsent(PayConfigService.KeyNotifyUrl, Val("NotifyUrl"), "支付-异步回调地址（须公网可达）");
        AddIfAbsent(PayConfigService.KeyReturnUrl, Val("ReturnUrl"), "支付-同步跳转地址");

        if (toAdd.Count > 0)
        {
            db.SystemConfigs.AddRange(toAdd);
            db.SaveChanges();
            Console.WriteLine($"[支付配置迁移] 已从 appsettings 迁入 {toAdd.Count} 项支付宝配置到 system_config（后续请在管理员端维护）。");
        }
    }
}
