// 路由表：按角色做访问控制（ROUTE_ROLES），未登录跳登录页，页面统一懒加载分包。
import { useEffect, Suspense, lazy } from 'react'
import { Routes, Route, Navigate, useLocation } from 'react-router-dom'
import { useAuth, homePathOf, ROLE } from '@/hooks/useAuth'
import { ROUTE_ROLES, canAccess, isRegisteredPath } from '@/permissions'
import { useUI } from '@/components/UIProvider'
import Icon from '@/components/Icon'
import NotFound from '@/components/Forbidden'
import Layout from '@/components/Layout'

import Login from './components/Login'
import Landing from './pages/Landing'

const MyOrders = lazy(() => import('./pages/MyOrders'))
const MySettlements = lazy(() => import('./pages/MySettlements'))
const Notifications = lazy(() => import('./pages/Notifications'))
const RentBike = lazy(() => import('./pages/RentBike'))
const RentVehicle = lazy(() => import('./pages/RentVehicle'))
const MyCoupons = lazy(() => import('./pages/MyCoupons'))
const VehiclesCatalog = lazy(() => import('./pages/Vehicles'))
const Profile = lazy(() => import('./pages/Profile'))
const Membership = lazy(() => import('./pages/Membership'))
const PayPage = lazy(() => import('./pages/PayPage'))
const SupplementPayPage = lazy(() => import('./pages/SupplementPayPage'))
const MockPay = lazy(() => import('./pages/MockPay'))
const PayResult = lazy(() => import('./pages/PayResult'))
const ChangePassword = lazy(() => import('./pages/ChangePassword'))

const Dashboard = lazy(() => import('./pages/staff/Dashboard'))
const StaffVehicles = lazy(() => import('./pages/staff/Vehicles'))
const Customers = lazy(() => import('./pages/staff/Customers'))
const Members = lazy(() => import('./pages/staff/Members'))
const Orders = lazy(() => import('./pages/staff/Orders'))
const Settlements = lazy(() => import('./pages/staff/Settlements'))
const Reports = lazy(() => import('./pages/staff/Reports'))
const Users = lazy(() => import('./pages/staff/Users'))
const SystemConfig = lazy(() => import('./pages/staff/SystemConfig'))
const DataDict = lazy(() => import('./pages/staff/DataDict'))
const Operations = lazy(() => import('./pages/staff/Operations'))
const CouponVerify = lazy(() => import('./pages/staff/CouponVerify'))
const Shifts = lazy(() => import('./pages/staff/Shifts'))

function PageLoading() {
  return (
    <div
      role="status"
      aria-live="polite"
      style={{
        display: 'flex',
        alignItems: 'center',
        justifyContent: 'center',
        minHeight: '40vh',
        fontSize: 14,
        opacity: 0.7,
      }}
    >
      正在加载…
    </div>
  )
}

const L = (node: JSX.Element) => <Suspense fallback={<PageLoading />}>{node}</Suspense>

const R = (path: string) => ROUTE_ROLES[path]
const notified = new Set<string>()

function Guard({ roles, children }: { roles?: string[]; children: JSX.Element }) {
  const { user } = useAuth()
  const { toast } = useUI()
  const location = useLocation()

  const roleName = user?.roleName || ''
  const denied = !!user && !!roles && roles.length > 0 && !roles.includes(roleName)
  const home = homePathOf(user)

  useEffect(() => {
    if (!denied) return
    const key = `${roleName}@${location.pathname}`
    if (notified.has(key)) return
    notified.add(key)
    toast(`「${roleName}」角色没有该功能的访问权限，已返回工作台`, 'warning')
  }, [denied, roleName, location.pathname, toast])

  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  if (user.mustChangePassword && location.pathname !== '/change-password')
    return <Navigate to="/change-password" replace />
  if (denied) {
    if (home === location.pathname) return <NotFound />
    return <Navigate to={home} replace />
  }
  if (roles && roles.length > 0 && !isRegisteredPath(location.pathname)) return <NotFound />
  return children
}

function CustomerGuard({ pathKey, children }: { pathKey: string; children: JSX.Element }) {
  const { user } = useAuth()
  const { toast } = useUI()
  const location = useLocation()
  const home = homePathOf(user)

  const roleName = user?.roleName || ''
  const isCustomer = !!user && (user.userType === 'customer' || roleName === ROLE.CUSTOMER)
  const denied = !!user && !isCustomer

  useEffect(() => {
    if (!denied) return
    const key = `${roleName}@${location.pathname}`
    if (notified.has(key)) return
    notified.add(key)
    toast('该功能仅顾客账号可用，已返回工作台', 'warning')
  }, [denied, roleName, location.pathname, toast])

  if (!user) return <Navigate to="/login" replace state={{ from: location.pathname }} />
  if (denied) {
    if (home === location.pathname) return <NotFound />
    return <Navigate to={home} replace />
  }
  if (!canAccess(pathKey, ROLE.CUSTOMER)) return <NotFound />
  return children
}

function RootIndex() {
  const { user } = useAuth()
  if (!user) return <Landing />
  if (user.mustChangePassword) return <Navigate to="/change-password" replace />
  return <Navigate to={homePathOf(user)} replace />
}

export default function App() {
  return (
    <Routes>
      {}
      <Route path="/" element={<RootIndex />} />
      <Route path="/login" element={<Login />} />

      {}
      <Route path="/mock-pay" element={L(<MockPay />)} />
      <Route path="/pay-result" element={L(<PayResult />)} />

      <Route
        path="/"
        element={
          <Guard>
            <Layout />
          </Guard>
        }
      >
        {}
        <Route path="change-password" element={<Guard><ChangePassword /></Guard>} />

        {}
        <Route path="my-orders" element={<CustomerGuard pathKey="/my-orders"><MyOrders /></CustomerGuard>} />
        <Route path="my-settlements" element={<CustomerGuard pathKey="/my-settlements"><MySettlements /></CustomerGuard>} />
        <Route path="notifications" element={<Guard roles={R('/notifications')}><Notifications /></Guard>} />
        <Route path="rent" element={<CustomerGuard pathKey="/rent"><RentBike /></CustomerGuard>} />
        {}
        <Route path="rent/:vehicleId" element={<CustomerGuard pathKey="/rent"><RentVehicle /></CustomerGuard>} />
        <Route path="coupons" element={<CustomerGuard pathKey="/coupons"><MyCoupons /></CustomerGuard>} />
        <Route path="vehicle-catalog" element={<CustomerGuard pathKey="/vehicle-catalog"><VehiclesCatalog /></CustomerGuard>} />
        <Route path="profile" element={<CustomerGuard pathKey="/profile"><Profile /></CustomerGuard>} />
        <Route path="membership" element={<CustomerGuard pathKey="/membership"><Membership /></CustomerGuard>} />
        <Route path="pay/:orderNo" element={<CustomerGuard pathKey="/my-orders"><PayPage /></CustomerGuard>} />
        <Route path="supplement-pay/:payId" element={<CustomerGuard pathKey="/supplement-pay"><SupplementPayPage /></CustomerGuard>} />

        {}
        <Route path="dashboard" element={<Guard roles={R('/dashboard')}><Dashboard /></Guard>} />
        {}
        <Route path="orders" element={<Guard roles={R('/orders')}><Orders /></Guard>} />
        <Route path="orders/create" element={<Navigate to="/orders?view=create" replace />} />
        <Route path="settlements" element={<Guard roles={R('/settlements')}><Settlements /></Guard>} />
        <Route path="customers" element={<Guard roles={R('/customers')}><Customers /></Guard>} />
        <Route path="members" element={<Guard roles={R('/members')}><Members /></Guard>} />
        {}
        <Route path="vehicles" element={<Guard roles={R('/vehicles')}><StaffVehicles /></Guard>} />
        <Route path="maintenance" element={<Navigate to="/vehicles?view=maintenance" replace />} />
        <Route path="operations" element={<Guard roles={R('/operations')}><Operations /></Guard>} />
        <Route path="coupon-verify" element={<Guard roles={R('/coupon-verify')}><CouponVerify /></Guard>} />
        <Route path="shifts" element={<Guard roles={R('/shifts')}><Shifts /></Guard>} />
        <Route path="reports" element={<Guard roles={R('/reports')}><Reports /></Guard>} />
        <Route path="users" element={<Guard roles={R('/users')}><Users /></Guard>} />
        {}
        <Route path="config" element={<Guard roles={R('/config')}><SystemConfig /></Guard>} />
        <Route path="dict" element={<Guard roles={R('/dict')}><DataDict /></Guard>} />
        <Route path="pay-config" element={<Navigate to="/config?tab=pay" replace />} />

        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  )
}
