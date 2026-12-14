import axios from 'axios'
import type { InternalAxiosRequestConfig } from 'axios'
import type {
  CreateUserPayload, UpdateUserPayload,
  CreateCustomerPayload, UpdateCustomerPayload,
  SaveVehiclePayload, BatchVehicleUpdatePayload,
  CreateOrderPayload, SettleOrderPayload,
  CouponInput, GrantCouponPayload, AddonInput,
  OpenShiftPayload, CloseShiftPayload,
  ChangeVehiclePayload, ReschedulePayload, SignContractPayload,
} from '../types'
import { clearAuth, setAuth } from '../hooks/useAuth'
import { getAccessToken, setAccessToken } from '../hooks/authToken'

// 统一请求层：baseURL 为 /api 并携带 Cookie；token 将过期时提前刷新，401 时刷新后重放一次。
const api = axios.create({ baseURL: '/api', timeout: 15000, withCredentials: true })

async function uploadImage(url: string, file: File) {
  const token = getAccessToken()
  if (!token || secondsLeft(token) < 60) await refreshAccessToken()
  const fd = new FormData()
  fd.append('file', file)
  return api.post(url, fd, { headers: { 'Content-Type': 'multipart/form-data' } })
}

function secondsLeft(token: string): number {
  try {
    const part = token.split('.')[1]
    if (!part) return 0
    const json = atob(part.replace(/-/g, '+').replace(/_/g, '/'))
    const exp = JSON.parse(json)?.exp
    return typeof exp === 'number' ? exp - Date.now() / 1000 : 0
  } catch {
    return 0
  }
}

const REFRESH_AHEAD_SECONDS = 10 * 60

let refreshing: Promise<string | null> | null = null

function refreshAccessToken(): Promise<string | null> {
  if (refreshing) return refreshing
  refreshing = (async () => {
    try {
      const res = await axios.post('/api/auth/refresh', {}, { withCredentials: true })
      const data = res.data?.data
      const token = data?.token
      if (!token) return null
      setAccessToken(token)
      if (data?.userId && data?.roleName) setAuth(data)
      return token as string
    } catch {
      return null
    } finally {
      refreshing = null
    }
  })()
  return refreshing
}

api.interceptors.request.use(async config => {
  if (typeof window !== 'undefined' && window.location?.origin) {
    config.headers['X-Client-Origin'] = window.location.origin
  }

  let token = getAccessToken()
  if (token && secondsLeft(token) < REFRESH_AHEAD_SECONDS) {
    token = (await refreshAccessToken()) || token
  }
  if (token) config.headers.Authorization = `Bearer ${token}`
  return config
})

api.interceptors.response.use(
  res => res.data,
  async err => {
    const status = err.response?.status
    if (status === 401) {
      const cfg = err.config as (InternalAxiosRequestConfig & { __authRetried?: boolean }) | undefined
      if (cfg && !cfg.__authRetried && !String(cfg.url || '').includes('/auth/refresh')) {
        cfg.__authRetried = true
        const fresh = await refreshAccessToken()
        if (fresh) {
          cfg.headers = cfg.headers || {}
          cfg.headers.Authorization = `Bearer ${fresh}`
          return api(cfg)
        }
      }

      const onAnonymousPayPage =
        window.location.pathname.startsWith('/pay-result') ||
        window.location.pathname.startsWith('/mock-pay')
      if (!onAnonymousPayPage) {
        const message: string = err.response?.data?.message || '登录已过期，请重新登录'
        clearAuth()
        if (!window.location.pathname.startsWith('/login')) {
          sessionStorage.setItem('authNotice', message)
          window.location.href = '/login'
        }
        return Promise.reject({ message })
      }
      return Promise.reject({ message: '登录已过期，请重新登录' })
    }
    if (status === 403) {
      return Promise.reject({ message: err.response?.data?.message || '当前角色无权执行该操作' })
    }

    if (!err.response || status === 502 || status === 503 || status === 504) {
      return Promise.reject({ message: '网络异常，请稍后再试' })
    }

    const data: unknown = err.response.data
    const serverMsg = typeof data === 'string' ? '' : (data as { message?: string } | null)?.message
    if (status >= 500) {
      return Promise.reject({
        message: serverMsg || '服务器内部错误，请稍后重试'
      })
    }
    return Promise.reject(data || err)
  }
)

export const authApi = {
  options: () => api.get('/auth/options'),
  sliderCaptcha: () => api.get('/auth/slider-captcha'),
  verifySlider: (data: { id: string; offset: number }) =>
    api.post('/auth/slider-captcha/verify', data),
  staffLogin: (data: { loginAccount: string; password: string; roleType: string; sliderTicket: string }) =>
    api.post('/auth/staff-login', data),
  customerLogin: (data: { account: string; password: string; sliderTicket: string }) =>
    api.post('/auth/customer-login', data),
  customerRegister: (data: { loginAccount: string; password: string; referralCode?: string }) =>
    api.post('/auth/customer-register', data),
  updateCustomerProfile: (data: { fullName?: string; idCard?: string; contactPhone?: string }) =>
    api.post('/auth/customer-profile', data),
  deactivate: (password: string) =>
    api.post('/auth/deactivate', { password }),
  changePassword: (oldPassword: string, newPassword: string) =>
    api.post('/auth/customer-change-password', { oldPassword, newPassword }),
  staffChangePassword: (oldPassword: string, newPassword: string) =>
    api.post('/auth/staff-change-password', { oldPassword, newPassword }),
  logout: () => api.post('/auth/logout'),
  uploadAvatar: (file: File) => uploadImage('/auth/avatar', file)
}

export const userApi = {
  list: () => api.get('/user'),
  create: (data: CreateUserPayload, adminPassword: string) =>
    api.post('/user', data, { headers: { 'X-Admin-Password': adminPassword } }),
  update: (id: number, data: UpdateUserPayload, adminPassword: string) =>
    api.put(`/user/${id}`, data, { headers: { 'X-Admin-Password': adminPassword } }),
  resetPassword: (id: number, adminPassword: string) =>
    api.post(`/user/${id}/reset-password`, null, { headers: { 'X-Admin-Password': adminPassword } }),
  disable: (id: number, adminPassword: string) =>
    api.put(`/user/${id}/disable`, null, { headers: { 'X-Admin-Password': adminPassword } }),
  remove: (id: number, adminPassword: string) =>
    api.delete(`/user/${id}`, { headers: { 'X-Admin-Password': adminPassword } })
}

export const customerApi = {
  list: (keyword?: string) => api.get('/customer', { params: { keyword } }),
  page: (params: {
    keyword?: string; level?: string; accountStatus?: string
    profile?: 'completed' | 'incomplete'
    page: number; pageSize: number
  }) => api.get('/customer', { params }),
  get: (id: number) => api.get(`/customer/${id}`),
  create: (data: CreateCustomerPayload) => api.post('/customer', data),
  update: (id: number, data: UpdateCustomerPayload) => api.put(`/customer/${id}`, data),
  remove: (id: number) => api.delete(`/customer/${id}`),
  records: (id: number, params?: { from?: string; to?: string; status?: string }) =>
    api.get(`/customer/${id}/records`, { params })
}

export const vehicleApi = {
  list: (status?: string, keyword?: string) => api.get('/vehicle', { params: { status, keyword } }),
  page: (params: {
    status?: string; keyword?: string; brand?: string
    sortBy?: string; sortDesc?: boolean
    page: number; pageSize: number
  }) => api.get('/vehicle', { params }),
  stats: (params?: { keyword?: string; brand?: string }) => api.get('/vehicle/stats', { params }),
  create: (data: SaveVehiclePayload) => api.post('/vehicle', data),
  update: (id: number, data: SaveVehiclePayload, opPassword?: string) =>
    api.put(`/vehicle/${id}`, data, opPassword
      ? { headers: { 'X-Op-Password': opPassword } }
      : undefined),
  remove: (id: number) => api.delete(`/vehicle/${id}`),
  updateStatus: (id: number, status: string, password: string) =>
    api.put(`/vehicle/${id}/status`, { status, password }, { headers: { 'Content-Type': 'application/json' } }),
  byQrCode: (code: string) => api.get('/vehicle/qr', { params: { code } }),
  archive: (id: number) => api.get(`/vehicle/${id}/archive`),
  catalog: (keyword?: string) => api.get('/vehicle/catalog', { params: { keyword } }),
  uploadImage: (id: number, file: File) => {
    const fd = new FormData()
    fd.append('file', file)
    return api.post(`/vehicle/${id}/image`, fd, { headers: { 'Content-Type': 'multipart/form-data' } })
  },
  removeImage: (id: number) => api.delete(`/vehicle/${id}/image`),
  setImageUrl: (id: number, url: string) =>
    api.put(`/vehicle/${id}/image-url`, { url }, { headers: { 'Content-Type': 'application/json' } }),
  batchCreate: (list: SaveVehiclePayload[]) => api.post('/vehicle/batch', list),
  batchUpdate: (dto: BatchVehicleUpdatePayload, opPassword?: string) =>
    api.put('/vehicle/batch', dto, opPassword
      ? { headers: { 'X-Op-Password': opPassword } }
      : undefined)
}

const AI_GENERATE_TIMEOUT_MS = 630_000
const AI_SCHEMA_TIMEOUT_MS = 60_000

export const aiApi = {
  status: () => api.get('/ai-image/status'),
  schema: (template: string) => api.get('/ai-image/schema', { params: { template }, timeout: AI_SCHEMA_TIMEOUT_MS }),
  progress: (jobId: string) => api.get(`/ai-image/progress/${encodeURIComponent(jobId)}`, { timeout: 10_000 }),
  text2img: (data: {
    template: string; prompt: string; negativePrompt?: string
    width?: number; height?: number; steps?: number; cfg?: number
    seed?: number; model?: string
    inputs?: Record<string, string>
    jobId?: string
  }) => api.post('/ai-image/text2img', data, { timeout: AI_GENERATE_TIMEOUT_MS }),
  img2img: (data: {
    template: string; prompt: string; negativePrompt?: string
    width?: number; height?: number; steps?: number; cfg?: number
    seed?: number; model?: string; denoise?: number
    inputs?: Record<string, string>
    jobId?: string
  }, refFile: File) => {
    const fd = new FormData()
    fd.append('file', refFile)
    Object.entries(data).forEach(([k, v]) => {
      if (v !== undefined && v !== null && v !== '') fd.append(k, String(v))
    })
    if (data.inputs && Object.keys(data.inputs).length) {
      fd.append('inputsJson', JSON.stringify(data.inputs))
    }
    return api.post('/ai-image/img2img', fd, {
      headers: { 'Content-Type': 'multipart/form-data' },
      timeout: AI_GENERATE_TIMEOUT_MS
    })
  }
}

export const orderApi = {
  list: (status?: string, keyword?: string) => api.get('/order', { params: { status, keyword } }),
  page: (params: {
    status?: string; keyword?: string
    dateFrom?: string; dateTo?: string
    sortBy?: string; sortDesc?: boolean
    page: number; pageSize: number
  }) => api.get('/order', { params }),
  timeline: (id: number) => api.get(`/order/${id}/timeline`),
  createStaff: (data: CreateOrderPayload) => api.post('/order/staff', data),
  waitReturn: (params?: {
    keyword?: string; dateFrom?: string; dateTo?: string
    sortBy?: string; sortDesc?: boolean; page?: number; pageSize?: number
  }) => api.get('/order/wait-return', { params }),
  createOnline: (data: {
    vehicleId: number; leaseStart: string; leaseEnd: string; payType?: string
    customerCouponId?: number | null; pointsUsed?: number; addonIds?: number[]
    requestId?: string
  }) => api.post('/order/online', data),
  availableVehicles: () => api.get('/order/available-vehicles'),
  calendar: (params?: { from?: string; to?: string; vehicleId?: number }) => api.get('/order/calendar', { params }),
  estimate: (leaseStart: string, leaseEnd: string, vehicleId?: number) =>
    api.get('/order/estimate', { params: { leaseStart, leaseEnd, vehicleId } }),

  staffEstimate: (customerId: number, leaseStart: string, leaseEnd: string, vehicleId?: number) =>
    api.get('/order/staff-estimate', { params: { customerId, leaseStart, leaseEnd, vehicleId } }),
  cancel: (id: number, reason: string) => api.put(`/order/${id}/cancel`, reason, { headers: { 'Content-Type': 'application/json' } }),
  pickup: (id: number) => api.post(`/order/${id}/pickup`),
  cancelPending: (id: number) => api.post(`/order/${id}/cancel-pending`),
  requestEarlyReturn: (id: number) => api.post(`/order/${id}/early-return`),
  reviewEarlyReturn: (id: number, approve: boolean, rejectReason?: string, damageFee = 0, remark?: string) =>
    api.post(`/order/${id}/early-return/review`, { approve, rejectReason, damageFee, remark }),
  warnings: (warnDays = 3) => api.get('/order/warnings', { params: { warnDays } })
}

export const memberApi = {
  center: () => api.get('/member/center'),
  createPay: (data: { memberLevel: string; payType?: string }) => api.post('/member/pay/create', data),
  rights: () => api.get('/member/rights'),
  createRight: (data: { memberLevel: string; discount: number; minRentCount?: number | null; rightsDesc?: string }) =>
    api.post('/member/rights', data),
  updateRight: (id: number, data: { discount: number; minRentCount?: number | null; rightsDesc?: string }) =>
    api.put(`/member/rights/${id}`, data),
  history: (customerId: number) => api.get(`/member/history/${customerId}`),
}

export const settleApi = {
  list: (params?: { from?: string; to?: string; keyword?: string; page?: number; pageSize?: number }) =>
    api.get('/settlement', { params }),
  preview: (orderId: number) => api.get(`/settlement/preview/${orderId}`),
  settle: (data: SettleOrderPayload) => api.post('/settlement/settle', data),
  mine: () => api.get('/settlement/mine'),
  payOnline: (settleId: number, channel: string) =>
    api.post(`/settlement/${settleId}/pay-online`, JSON.stringify(channel), {
      headers: { 'Content-Type': 'application/json' },
    }),
  handovers: (orderId: number) => api.get(`/settlement/handover/${orderId}`),
  saveHandover: (data: { orderId: number; phase: string; batteryLevel?: number | null; photoPaths?: string | null; conditionNote?: string | null }) =>
    api.post('/settlement/handover', data),
  uploadHandoverPhoto: (file: File, orderId?: number, phase?: string) => {
    const fd = new FormData()
    fd.append('file', file)
    return api.post('/settlement/handover/upload', fd, {
      headers: { 'Content-Type': 'multipart/form-data' },
      params: { orderId, phase },
    })
  },
}

export const maintenanceApi = {
  list: (status?: string) => api.get('/maintenance', { params: { status } }),
  create: (data: { vehicleId: number; faultType?: string; faultDescription: string; faultImage?: string }) =>
    api.post('/maintenance', data),
  upload: (file: File) => {
    const fd = new FormData()
    fd.append('file', file)
    return api.post('/maintenance/upload', fd, { headers: { 'Content-Type': 'multipart/form-data' } })
  },
  complete: (id: number, fee: number) =>
    api.put(`/maintenance/${id}/complete`, { fee }, { headers: { 'Content-Type': 'application/json' } }),
  update: (id: number, data: { faultType?: string; faultDescription: string; faultImage?: string }) =>
    api.put(`/maintenance/${id}`, data, { headers: { 'Content-Type': 'application/json' } }),
  withdraw: (id: number) => api.post(`/maintenance/${id}/withdraw`),
  scraps: () => api.get('/maintenance/scraps'),
  scrap: (data: { vehicleId: number; reason: string }) => api.post('/maintenance/scrap', data)
}

export const reportApi = {
  dashboard: () => api.get('/report/dashboard'),
  summary: (from?: string, to?: string) => api.get('/report/summary', { params: { from, to } }),
  reconcile: (from: string, to: string) => api.get('/report/reconcile', { params: { from, to } }),
  drill: (dim: 'time' | 'order' | 'merchant', from?: string, to?: string) =>
    api.get('/report/finance/drill', { params: { dim, from, to } }),

  vehicleStats: (params?: { keyword?: string; status?: string; from?: string; to?: string }) =>
    api.get('/report/vehicles', { params }),

  maintenanceStats: (params?: { from?: string; to?: string }) =>
    api.get('/report/maintenance', { params }),

  damageCost: (params?: { from?: string; to?: string }) =>
    api.get('/report/damage-cost', { params })
}

export const configApi = {
  list: () => api.get('/config'),
  update: (key: string, value: string) =>
    api.put(`/config/${key}`, JSON.stringify(value), { headers: { 'Content-Type': 'application/json' } }),
  remove: (key: string) => api.delete(`/config/${encodeURIComponent(key)}`),
  dictList: () => api.get('/config/dict'),
  dictAdd: (data: { group: string; value: string; desc?: string }) => api.post('/config/dict', data),
  dictUpdate: (id: number, data: { value: string; desc?: string }) => api.put(`/config/dict/${id}`, data),
  dictRemove: (id: number) => api.delete(`/config/dict/${id}`),
  dictSync: () => api.post('/config/dict/sync'),
  resetDb: () => api.post('/config/reset-db'),
  comfyuiGet: () => api.get('/config/comfyui'),
  comfyuiSet: (url: string) => api.put('/config/comfyui', { url }),
  comfyuiTest: (url: string) => api.post('/config/comfyui/test', { url }),
}

export const opsApi = {
  tasks: () => api.get('/ops/tasks'),
  approvals: (status?: string) => api.get('/ops/approvals', { params: { status } }),
  createApproval: (data: { bizType: string; amount: number; reason: string; orderId?: number | null; refType?: string; refId?: string }) =>
    api.post('/ops/approvals', data),
  decideApproval: (id: number, approve: boolean, note?: string) =>
    api.post(`/ops/approvals/${id}/decide`, { approve, note }),
  invoices: (status?: string) => api.get('/ops/invoices', { params: { status } }),
  createInvoice: (data: { orderId: number; title: string; taxNo: string; invoiceType: string; amount: number; email: string; remark?: string }) =>
    api.post('/ops/invoices', data),
  issueInvoice: (id: number) => api.post(`/ops/invoices/${id}/issue`),
  rejectInvoice: (id: number, note?: string) => api.post(`/ops/invoices/${id}/reject`, { note }),
  plans: () => api.get('/ops/plans'),
  createPlan: (data: { vehicleId: number; planName: string; triggerType: string; triggerValue: number; lastServiceTime?: string | null; lastMileage: number; currentMileage: number; remark?: string }) =>
    api.post('/ops/plans', data),
  updatePlan: (id: number, data: { vehicleId?: number; planName: string; triggerType: string; triggerValue: number; lastServiceTime?: string | null; lastMileage: number; currentMileage: number; remark?: string }) =>
    api.put(`/ops/plans/${id}`, data),
  setPlanStatus: (id: number, status: string) => api.post(`/ops/plans/${id}/status`, { note: status }),
  generatePlan: (id: number) => api.post(`/ops/plans/${id}/generate`),
  contracts: (q?: string) => api.get('/ops/contracts', { params: { q } }),
  verifyContract: (id: number) => api.get(`/ops/contracts/${id}/verify`),
}

export const extApi = {
  stores: () => api.get('/ext/stores'),
  createStore: (data: Record<string, unknown>) => api.post('/ext/stores', data),
  bindVehicleStore: (storeId: number, vehicleId: number) => api.post(`/ext/stores/${storeId}/bind-vehicle/${vehicleId}`),

  appointments: (status?: string) => api.get('/ext/appointments', { params: { status } }),
  setAppointmentStatus: (id: number, status: string) => api.post(`/ext/appointments/${id}/status`, { status }),

  returns: (status?: string) => api.get('/ext/returns', { params: { status } }),
  setReturnStatus: (id: number, status: string) => api.post(`/ext/returns/${id}/status`, { status }),


  tickets: (status?: string) => api.get('/ext/tickets', { params: { status } }),
  replyTicket: (id: number, reply: string, close = false) => api.post(`/ext/tickets/${id}/reply`, { reply, close }),

  credit: (customerId: number) => api.get(`/ext/customers/${customerId}/credit`),
  saveCredit: (customerId: number, data: Record<string, unknown>) => api.put(`/ext/customers/${customerId}/credit`, data),

  batteries: () => api.get('/ext/batteries'),
  createBattery: (data: Record<string, unknown>) => api.post('/ext/batteries', data),

  insurance: () => api.get('/ext/insurance'),
  createInsurance: (data: Record<string, unknown>) => api.post('/ext/insurance', data),

  accidents: () => api.get('/ext/accidents'),
  createAccident: (data: Record<string, unknown>) => api.post('/ext/accidents', data),

  vehicleCosts: (vehicleId?: number) => api.get('/ext/vehicle-costs', { params: { vehicleId } }),
  createVehicleCost: (data: Record<string, unknown>) => api.post('/ext/vehicle-costs', data),

  parts: () => api.get('/ext/parts'),
  createPart: (data: Record<string, unknown>) => api.post('/ext/parts', data),
  updatePart: (id: number, data: Record<string, unknown>) => api.put(`/ext/parts/${id}`, data),

  gps: () => api.get('/ext/gps'),
  createGps: (data: Record<string, unknown>) => api.post('/ext/gps', data),

  pricing: () => api.get('/ext/pricing'),
  createPricing: (data: Record<string, unknown>) => api.post('/ext/pricing', data),
  setPricingStatus: (id: number, status: string) => api.post(`/ext/pricing/${id}/status`, { status }),

  campaigns: () => api.get('/ext/campaigns'),
  createCampaign: (data: Record<string, unknown>) => api.post('/ext/campaigns', data),

  vouchers: () => api.get('/ext/vouchers'),
  createVoucher: (data: Record<string, unknown>) => api.post('/ext/vouchers', data),
  redeemVoucher: (code: string, orderId?: number | null) => api.post(`/ext/vouchers/${encodeURIComponent(code)}/redeem`, { orderId }),

  apiKeys: () => api.get('/ext/api-keys'),
  createApiKey: (name: string) => api.post('/ext/api-keys', { name }),
  revokeApiKey: (id: number) => api.post(`/ext/api-keys/${id}/revoke`),

  notifications: (status?: string) => api.get('/ext/notifications', { params: { status } }),
  markNotificationSent: (id: number) => api.post(`/ext/notifications/${id}/sent`),

  damage: (orderId?: number) => api.get('/ext/damage', { params: { orderId } }),
  createDamage: (data: Record<string, unknown>) => api.post('/ext/damage', data),

  forecast: (days = 7) => api.get('/ext/forecast', { params: { days } }),
  performance: (from?: string, to?: string) => api.get('/ext/performance', { params: { from, to } }),
}

export const myExtApi = {
  createAppointment: (data: Record<string, unknown>) => api.post('/my-ext/appointments', data),
  createReturn: (data: Record<string, unknown>) => api.post('/my-ext/returns', data),
  createReview: (data: Record<string, unknown>) => api.post('/my-ext/reviews', data),
  tickets: () => api.get('/my-ext/tickets'),
  createTicket: (data: Record<string, unknown>) => api.post('/my-ext/tickets', data),
  credit: () => api.get('/my-ext/credit'),
  referral: () => api.get('/my-ext/referral'),
}

export const paymentApi = {
  list: (params?: { status?: string; from?: string; to?: string; page?: number; size?: number }) => api.get('/payment', { params }),
  refund: (id: number, amount: number, reason?: string) =>
    api.put(`/payment/${id}/refund`, amount, {
      headers: { 'Content-Type': 'application/json' },
      params: reason ? { reason } : undefined,
    }),
  create: (data: { orderNo: string; payType: string }) => api.post('/payment/create', data),
  status: (orderNo: string) => api.get(`/payment/${encodeURIComponent(orderNo)}/status`),

  getConfig: () => api.get('/payment/config'),
  saveConfig: (data: Record<string, unknown>) => api.put('/payment/config', data),
  secret: (field: string) => api.get('/payment/config/secret', { params: { field } }),
  selfCheck: () => api.get('/payment/alipay/selfcheck'),
  selfCheckWechat: () => api.get('/payment/wechat/selfcheck'),
  selfCheckBank: () => api.get('/payment/bank/selfcheck'),
  channels: () => api.get('/payment/channels'),
  publicChannels: () => api.get('/payment/channels/public'),
  balances: (force = false) => api.get(`/payment/balances${force ? '?force=true' : ''}`)
}

export const logApi = {
  list: (params?: {
    page?: number; size?: number; userId?: number
    from?: string; to?: string; module?: string; result?: string; keyword?: string
  }) => api.get('/log', { params }),
  modules: () => api.get('/log/modules'),
  backup: () => api.post('/log/backup'),
  backups: () => api.get('/log/backups'),
  downloadBackup: (fileName: string) =>
    api.get(`/log/backups/${encodeURIComponent(fileName)}/download`, { responseType: 'blob' }),
  restore: (fileName: string) => api.post('/log/restore', { fileName, confirm: 'RESTORE' })
}

export const supplementApi = {
  mine: () => api.get('/supplement/mine'),
  pay: (payId: number, payType: string) =>
    api.post(`/supplement/${payId}/pay`, JSON.stringify(payType), {
      headers: { 'Content-Type': 'application/json' },
    }),
  status: (payId: number) => api.get(`/supplement/${payId}/status`),
  bills: (outstanding = true) => api.get('/supplement/bills', { params: { outstanding } }),
  collect: (settleId: number, channel: string) =>
    api.post(`/supplement/settle/${settleId}/collect`, { channel }),
  statusBySettle: (settleId: number) => api.get(`/supplement/settle/${settleId}/status`),
  remind: (settleId: number) => api.post(`/supplement/settle/${settleId}/remind`),
}

export const messageApi = {
  list: (page = 1, pageSize = 50) => api.get('/message/list', { params: { page, pageSize } }),
  markRead: (ids: number[] = []) => api.post('/message/read', { ids }),
  markAllRead: () => api.post('/message/read-all'),
  remove: (ids: number[] = []) => api.post('/message/delete', { ids }),
}

export const renewalApi = {
  list: (orderId?: number) => api.get('/renewal', { params: { orderId } }),
  create: (data: { orderId: number; days: number }) =>
    api.post('/renewal', { orderId: data.orderId, days: data.days })
}

export const checkApi = {
  list: (date?: string) => api.get('/check/list', { params: { date } }),
  add: (data: { vehicleId: number; actualStatus: string; diffDesc?: string }) => api.post('/check/add', data),
  reports: () => api.get('/check/reports'),
  generateReport: (date: string) => api.post('/check/generate-report', { date })
}

export const printApi = {
  orderReceipt: (orderId: number) => api.get(`/print/order/${orderId}`),
  settleReceipt: (settleId: number) => api.get(`/print/settle/${settleId}`),
  exportRevenue: (from?: string, to?: string) =>
    api.get('/print/export/revenue', { params: { from, to }, responseType: 'blob' }),
  exportOrders: (params?: { status?: string; keyword?: string; dateFrom?: string; dateTo?: string }) =>
    api.get('/print/export/orders', { params, responseType: 'blob' }),
  exportMaintenance: (params?: { status?: string }) =>
    api.get('/print/export/maintenance', { params, responseType: 'blob' }),
  reportView: (from?: string, to?: string) =>
    api.get('/print/report-view', { params: { from, to }, responseType: 'text', transformResponse: [(d: unknown) => d] })
}

export const couponApi = {
  list: () => api.get('/coupon'),
  create: (data: CouponInput) => api.post('/coupon', data),
  update: (id: number, data: CouponInput) => api.put(`/coupon/${id}`, data),
  setStatus: (id: number, status: string) => api.put(`/coupon/${id}/status`, { status }),
  grant: (data: GrantCouponPayload) => api.post('/coupon/grant', data),
  mine: () => api.get('/coupon/mine'),
  byCustomer: (customerId: number) => api.get(`/coupon/customer/${customerId}`),
  redeem: (code: string) => api.post('/coupon/redeem', { code }),
  verify: (code: string) => api.get('/coupon/verify', { params: { code } }),
  qr: (id: number) => api.post(`/coupon/${id}/qr`),
  uploadImage: (file: File) => uploadImage('/coupon/image', file),
  consume: (code: string) => api.post('/coupon/consume', { code })
}

export const addonApi = {
  list: (onlyEnabled = false) => api.get('/addon', { params: { onlyEnabled } }),
  create: (data: AddonInput) => api.post('/addon', data),
  update: (id: number, data: AddonInput) => api.put(`/addon/${id}`, data),
  setStatus: (id: number, status: string) => api.put(`/addon/${id}/status`, { status }),
  uploadImage: (file: File) => uploadImage('/addon/image', file)
}

export const pointApi = {
  summary: (customerId?: number, rent?: number) => api.get('/point', { params: { customerId, rent } }),
}

export const shiftApi = {
  current: () => api.get('/shift/current'),
  open: (data: OpenShiftPayload) => api.post('/shift/open', data),
  close: (data: CloseShiftPayload) => api.post('/shift/close', data),
  history: (page = 1, pageSize = 20) => api.get('/shift/history', { params: { page, pageSize } })
}

export const orderChangeApi = {
  changeVehicle: (data: ChangeVehiclePayload) => api.post('/orderchange/vehicle', data),
  reschedule: (data: ReschedulePayload) => api.post('/orderchange/reschedule', data),
  previewVehicle: (data: ChangeVehiclePayload) => api.post('/orderchange/preview/vehicle', data),
  previewReschedule: (data: ReschedulePayload) => api.post('/orderchange/preview/reschedule', data),
  byOrder: (orderId: number) => api.get(`/orderchange/order/${orderId}`)
}

export const contractApi = {
  get: (orderId: number) => api.get(`/contract/order/${orderId}`),
  sign: (data: SignContractPayload) => api.post('/contract/sign', data)
}

export default api
