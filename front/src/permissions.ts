import { ROLE } from './hooks/useAuth'

export const ROUTE_ROLES: Record<string, string[]> = {
  '/dashboard': [ROLE.ADMIN, ROLE.RECEPTION, ROLE.FINANCE],
  '/orders': [ROLE.ADMIN, ROLE.RECEPTION, ROLE.FINANCE],
  '/orders/create': [ROLE.RECEPTION],
  '/settlements': [ROLE.ADMIN, ROLE.RECEPTION, ROLE.FINANCE],
  '/customers': [ROLE.ADMIN, ROLE.RECEPTION],
  '/members': [ROLE.ADMIN],
  '/operations': [ROLE.ADMIN],
  '/coupon-verify': [ROLE.RECEPTION],
  '/shifts': [ROLE.ADMIN, ROLE.RECEPTION],
  '/vehicles': [ROLE.ADMIN, ROLE.RECEPTION],
  '/maintenance': [ROLE.ADMIN, ROLE.RECEPTION],
  '/reports': [ROLE.ADMIN, ROLE.FINANCE],
  '/users': [ROLE.ADMIN],
  '/config': [ROLE.ADMIN],
  '/dict': [ROLE.ADMIN],
  '/pay-config': [ROLE.ADMIN],
  '/my-orders': [ROLE.CUSTOMER],
  '/my-settlements': [ROLE.CUSTOMER],
  '/notifications': [ROLE.ADMIN, ROLE.RECEPTION, ROLE.FINANCE, ROLE.CUSTOMER],
  '/supplement-pay': [ROLE.CUSTOMER],
  '/rent': [ROLE.CUSTOMER],
  '/coupons': [ROLE.CUSTOMER],
  '/vehicle-catalog': [ROLE.CUSTOMER],
  '/profile': [ROLE.CUSTOMER],
  '/membership': [ROLE.CUSTOMER],
}

export function canAccess(path: string, roleName: string): boolean {
  const clean = path.split(/[?#]/)[0]
  const base = Object.keys(ROUTE_ROLES)
    .filter(p => clean === p || clean.startsWith(p + '/'))
    .sort((a, b) => b.length - a.length)[0]
  if (!base) return false
  return ROUTE_ROLES[base].includes(roleName)
}

export function isRegisteredPath(path: string): boolean {
  const clean = path.split(/[?#]/)[0]
  return Object.keys(ROUTE_ROLES).some(p => clean === p || clean.startsWith(p + '/'))
}
