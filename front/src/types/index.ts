export type RoleName = '管理员' | '前台' | '财务' | '顾客'
export type UserType = 'customer' | 'staff' | 'admin' | 'reception' | 'finance'

export interface UserInfo {
  userType: UserType
  roleName: RoleName | string
  memberLevel?: string
  userName: string
  userId: number
  loginAccount?: string
  avatarUrl?: string | null
  profileCompleted?: boolean
  mustChangePassword?: boolean
  passwordResetExpire?: string
}

export interface Vehicle {
  vehicleId: number
  vehicleNo: string
  frameNumber?: string
  brand?: string
  buyTime?: string
  buyPrice?: number
  vehicleStatus: string
  dailyRent?: number | null
  deposit?: number | null
  qrCode?: string
  imageUrl?: string | null
}

export interface VehicleOrderBrief {
  orderId: number
  orderNo: string
  customerName?: string
  contactPhone?: string
  leaseStart: string
  leaseEnd: string
  actualReturn?: string
  orderStatus: string
  totalRent: number
  deposit: number
}

export interface VehicleQrDetail extends Vehicle {
  rented: boolean
  currentOrder?: VehicleOrderBrief | null
  orders: VehicleOrderBrief[]
}

export interface Customer {
  customerId: number
  loginAccount?: string
  idCard?: string
  fullName: string
  contactPhone?: string
  avatarUrl?: string | null
  memberLevel: string
  memberDiscount: number
  createTime: string
  profileCompleted?: boolean
  accountStatus?: string
  version?: number
  overdueCount?: number
  damageTotal?: number
  unpaidSupplementCount?: number
}

export interface MemberRights {
  rightsId: number
  memberLevel: string
  discount: number
  minRentCount?: number | null
  purchasePrice?: number | null
  rightsDesc?: string | null
  memberCount: number
}

export interface Order {
  orderId: number
  orderNo: string
  customerName: string
  vehicleNo: string
  vehicleBrand?: string | null
  vehicleImageUrl?: string | null
  leaseStart: string
  leaseEnd: string
  totalRent: number
  discountAmount?: number
  addonFee?: number
  pointsUsed?: number
  customerCouponId?: number | null
  rentDiscount?: number
  dailyRent?: number | null
  priceFactor?: number | null
  actualRent?: number | null
  deposit: number
  orderStatus: string
  createTime: string
  payType?: string | null
  earlyReturnStatus?: string | null
  isOverdue?: boolean
}

export interface StaffUser {
  userId: number
  loginAccount: string
  userName: string
  roleName: string
  userStatus: number
  loginFailCount: number
  mustChangePassword?: boolean
  avatarUrl?: string
}


export interface RenewalRecord {
  renewalId: number
  orderId: number
  renewalDays: number
  renewalFee: number
  oldEndTime: string
  newEndTime: string
  renewalTime: string
}

export interface CarCheckList {
  checkId: number
  checkNo: string
  checkDate: string
  vehicleId: number
  vehicleNo?: string
  vehicle?: Vehicle
  systemStatus: string
  actualStatus: string
  isMatch: boolean
  differenceDesc?: string
}

export interface CheckReport {
  reportId: number
  reportNo: string
  checkDate: string
  totalCount: number
  matchCount: number
  diffCount: number
  reportContent?: string
  generateTime: string
}

export interface NotificationItem {
  messageId?: number
  id: string
  level: 'danger' | 'warning' | 'info' | 'success'
  category: string
  title: string
  description: string
  time: string
  link?: string
  isRead?: boolean
  readTime?: string
}

export interface CustomerMessage {
  messageId: number
  refType?: string | null
  refId?: string | null
  title: string
  content: string
  level?: string | null
  link?: string | null
  isRead: boolean
  createdAt: string
  readAt?: string | null
}

export interface SupplementPayItem {
  payId: number
  orderId: number
  orderNo: string
  payAmount: number
  payType?: string | null
  payStatus: string
  payTime?: string | null
  transactionNo?: string | null
}

export interface RentableVehicle {
  vehicleId: number
  vehicleNo: string
  brand?: string
  vehicleStatus: string
  dailyRent: number
  hourlyRent: number
  deposit: number
  customPriced: boolean
  imageUrl?: string | null
  buyTime?: string | null
  orderCount?: number
}

export interface RentEstimate {
  hours: number
  days: number
  dailyRent: number
  hourlyRent: number
  deposit: number
  depositBase?: number
  creditNote?: string | null
  maxLeaseDays?: number | null
  discount: number
  priceFactor?: number
  totalRent: number
  payable: number
}

export interface DashboardStats {
  totalRevenue: number
  totalOrders: number
  totalCustomers: number
  totalMaintenanceFee: number
  monthlyRevenue: Record<string, number>
  orderTrend: Record<string, number>
  vehicleStatusStats: Record<string, number>
  orderStatusStats: Record<string, number>
  todayRevenue: number
  todayOrders: number
  rentedCount: number
  freeCount: number
  activeOrderCount: number
  overdueCount: number
  expiringCount: number
  pendingPayCount: number
  maintenanceCount: number
  incompleteProfileCount: number
  maintenanceDueCount: number
}

export interface ApiResponse<T> {
  code: number
  message: string
  success: boolean
  data: T
}

export interface PopularVehicle {
  vehicleId: number
  vehicleNo: string
  brand?: string
  imageUrl?: string | null
  vehicleStatus: string
  dailyRent: number
  hourlyRent: number
  deposit: number
  orderCount: number
}

export interface CreateUserPayload {
  loginAccount: string
  password: string
  userName: string
  roleType: string
}

export interface UpdateUserPayload {
  userName?: string
  password?: string
  userStatus?: number
}

export interface CreateCustomerPayload {
  loginAccount?: string
  idCard?: string
  fullName?: string
  contactPhone?: string
  memberLevel?: string
}

export interface UpdateCustomerPayload {
  fullName?: string
  idCard?: string
  contactPhone?: string
  memberLevel?: string
  version: number
}

export interface SaveVehiclePayload {
  vehicleNo: string
  frameNumber?: string | null
  brand?: string | null
  buyTime?: string | null
  buyPrice?: number | null
  vehicleStatus: string
  dailyRent?: number | null
  deposit?: number | null
  imageUrl?: string | null
}

export interface BatchVehicleUpdatePayload {
  ids: number[]
  applyStatus: boolean
  vehicleStatus?: string | null
  applyDailyRent: boolean
  dailyRent?: number | null
  applyDeposit: boolean
  deposit?: number | null
  applyBrand: boolean
  brand?: string | null
}

export interface CreateOrderPayload {
  customerId: number
  vehicleId: number
  leaseStart: string
  leaseEnd: string
  payType?: string
  idCard?: string
  contactPhone?: string
  fullName?: string
  newCustomerName?: string
  newCustomerIdCard?: string
  newCustomerPhone?: string
  customerCouponId?: number | null
  pointsUsed?: number
  addonIds?: number[]
  requestId?: string
}

export interface SettleOrderPayload {
  orderId: number
  damageFee: number
  remark?: string | null
  supplementPayMethod?: string
}

export interface Coupon {
  couponId: number
  name: string
  amount: number
  minAmount: number
  validFrom: string
  validTo: string
  totalQty: number
  issuedQty: number
  perLimit: number
  status: string
  createTime: string
  redeemCode?: string | null
  redeemOpen: boolean
  imageUrl?: string | null
}

export interface CouponInput {
  name: string
  amount: number
  minAmount?: number
  validFrom: string
  validTo: string
  totalQty?: number
  perLimit?: number
  redeemCode?: string | null
  redeemOpen?: boolean
  imageUrl?: string | null
}

export interface GrantCouponPayload {
  couponId: number
  customerIds?: number[]
}

export interface MyCoupon {
  id: number
  couponId: number
  name: string
  amount: number
  minAmount: number
  expireTime: string
  status: string
  imageUrl?: string | null
  receiveTime: string
  orderId?: number | null
  code?: string | null
}

export interface CouponVerifyInfo {
  customerCouponId: number
  couponId: number
  code: string
  name: string
  amount: number
  minAmount: number
  status: string
  expireTime: string
  useTime?: string | null
  orderId?: number | null
  customerId: number
  customerName: string
  contactPhone?: string | null
  idCardMasked?: string | null
  memberLevel: string
  usable: boolean
  imageUrl?: string | null
}

export interface AddonItem {
  addonId: number
  name: string
  price: number
  unit: string
  description?: string | null
  status: string
  sortNo: number
  imageUrl?: string | null
  stockQty?: number
  lowStockThreshold?: number
  lowStock?: boolean
}

export interface AddonInput {
  name: string
  price: number
  unit: string
  description?: string | null
  sortNo?: number
  imageUrl?: string | null
  stockQty?: number
  lowStockThreshold?: number
}

export interface OrderAddon {
  name: string
  unit: string
  price: number
  qty: number
  amount: number
}

export interface PointSummary {
  balance: number
  maxRedeem: number
  maxRedeemAmount: number
  rule: string
  logs: PointLog[]
}

export interface PointLog {
  changeAmount: number
  balance: number
  source: string
  remark?: string | null
  orderId?: number | null
  createTime: string
}

export interface PointRedeemPreview {
  points: number
  amount: number
  maxPoints: number
  maxAmount: number
}

export interface Shift {
  shiftId: number
  shiftNo: string
  operatorName: string
  openTime: string
  closeTime?: string | null
  openingCash: number
  cashCollected: number
  cashActual: number
  difference: number
  alipayAmount: number
  wechatAmount: number
  bankAmount: number
  orderCount: number
  settleCount: number
  status: string
  note?: string | null
  isCurrent: boolean
}

export interface OpenShiftPayload {
  openingCash: number
}

export interface CloseShiftPayload {
  shiftId: number
  cashActual: number
  note?: string | null
}

export interface OrderChangePreview {
  orderId: number
  changeType: string
  oldRent: number
  newRent: number
  diffAmount: number
  newDailyRent: number
  newPriceFactor: number
  newHourlyRent: number
  billableHours: number
  settleMode: string
}

export interface OrderChange {
  changeId: number
  orderId: number
  changeType: string
  oldVehicleId?: number | null
  newVehicleId?: number | null
  oldStart?: string | null
  oldEnd?: string | null
  newStart?: string | null
  newEnd?: string | null
  oldRent: number
  newRent: number
  diffAmount: number
  reason?: string | null
  createTime: string
}

export interface ChangeVehiclePayload {
  orderId: number
  newVehicleId: number
  reason?: string | null
}

export interface ReschedulePayload {
  orderId: number
  leaseStart: string
  leaseEnd: string
  reason?: string | null
}

export interface VehicleArchive {
  vehicleId: number
  vehicleNo: string
  brand?: string | null
  vehicleStatus: string
  imageUrl?: string | null
  frameNumber?: string | null
  buyTime?: string | null
  buyPrice?: number | null
  dailyRent?: number | null
  deposit?: number | null
  totalRevenue: number
  maintenanceCost: number
  orderCount: number
  events: VehicleArchiveEvent[]
}

export interface VehicleArchiveEvent {
  time: string
  type: string
  title: string
  detail?: string | null
  amount?: number | null
  status?: string | null
}

export interface Contract {
  contractId: number
  contractNo: string
  orderId: number
  version: string
  contentHash: string
  signatureUrl?: string | null
  signTime: string
  status: string
  content: string
}

export interface SignContractPayload {
  orderId: number
  signatureData: string
}

export interface Store { storeId: number; storeName: string; address?: string | null; phone?: string | null; status: string; vehicleCount: number; createTime: string }

export interface Appointment {
  appointmentId: number; customerId: number; customerName?: string | null; contactPhone?: string | null
  vehicleId: number; vehicleNo?: string | null; brand?: string | null
  storeId?: number | null; storeName?: string | null
  appointTime: string; note?: string | null; status: string; createTime: string
}

export interface ReturnRequest {
  requestId: number; orderId: number; orderNo?: string | null; customerId: number; customerName?: string | null
  vehicleNo?: string | null; expectTime: string; mileage: number; batteryPercent: number
  note?: string | null; status: string; createTime: string; handleTime?: string | null
}

export interface Review {
  reviewId: number; orderId: number; orderNo?: string | null; customerId: number; customerName?: string | null
  vehicleId: number; vehicleNo?: string | null; rating: number; content?: string | null
  reply?: string | null; replyTime?: string | null; createTime: string
}

export interface SupportTicket {
  ticketId: number; customerId: number; customerName?: string | null; orderId?: number | null; orderNo?: string | null
  category: string; content: string; status: string; handlerId?: number | null; handlerName?: string | null
  reply?: string | null; createTime: string; closeTime?: string | null
}

export interface CustomerCredit {
  customerId: number; companyName?: string | null; taxNo?: string | null; creditLimit: number
  realNameStatus: string; idCardNo?: string | null; depositWaiverLimit: number
  referralCode?: string | null; updateTime?: string | null; isCorporate: boolean
}

export interface ReferralStats {
  referralCode: string; invitedCount: number; rewardTotal: number
  items: { referralId: number; referrerId: number; inviteeId: number; inviteeName?: string | null; rewardCouponId?: number | null; status: string; createTime: string }[]
}

export interface Battery { batteryId: number; vehicleId: number; vehicleNo?: string | null; serialNo: string; healthPercent: number; cycleCount: number; status: string; lastCheckTime?: string | null; lowHealth: boolean }
export interface Insurance { policyId: number; vehicleId: number; vehicleNo?: string | null; insurer: string; policyNo: string; startDate: string; endDate: string; premium: number; status: string; daysLeft: number; expiring: boolean }
export interface Accident { accidentId: number; vehicleId: number; vehicleNo?: string | null; orderId?: number | null; orderNo?: string | null; customerId?: number | null; customerName?: string | null; accidentTime: string; description: string; lossAmount: number; claimAmount: number; status: string; createTime: string }
export interface VehicleCost { costId: number; vehicleId: number; vehicleNo?: string | null; costType: string; amount: number; occurDate: string; note?: string | null }
export interface SparePart { partId: number; partName: string; sku?: string | null; stockQty: number; lowThreshold: number; unit: string; price: number; lowStock: boolean }
export interface PricingRule { ruleId: number; ruleName: string; ruleType: string; startTime?: string | null; endTime?: string | null; factor: number; status: string; remark?: string | null; activeNow: boolean }
export interface CouponCampaign { campaignId: number; couponId: number; couponName?: string | null; campaignName: string; startTime: string; endTime: string; totalQuota: number; issuedQty: number; status: string }
export interface GroupVoucher { voucherId: number; code: string; title: string; amount: number; validFrom: string; validTo: string; status: string; usedOrderId?: number | null; usedTime?: string | null; expired: boolean }
export interface ApiKey { keyId: number; name: string; prefix: string; status: string; lastUsed?: string | null; createTime: string }
export interface ApiKeyCreated { keyId: number; name: string; key: string }
export interface GpsDevice { deviceId: number; vehicleId: number; vehicleNo?: string | null; imei: string; simNo?: string | null; status: string; lastLat?: number | null; lastLng?: number | null; lastReport?: string | null }
export interface NotificationOutbox { notifyId: number; channel: string; receiverType: string; receiverId: number; receiverName?: string | null; template: string; content: string; status: string; retryCount: number; createTime: string; sendTime?: string | null }
export interface DamageAssessment { assessmentId: number; orderId: number; orderNo?: string | null; vehicleId: number; vehicleNo?: string | null; severity: number; estimatedCost: number; findings: string; status: string; createTime: string }
export interface ForecastPoint { date: string; orders: number; revenue: number }
export interface Forecast { days: number; avgOrders: number; trend: string; history: ForecastPoint[]; forecast: ForecastPoint[] }
export interface StaffPerformance { userId: number; userName: string; roleName: string; orderCount: number; settleCount: number; revenue: number; refundAmount: number }
