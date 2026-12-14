import { useSyncExternalStore } from 'react'
import type { UserInfo } from '../types'
import { clearAccessToken, setAccessToken } from './authToken'

const STORAGE_KEY = 'user'

export const ROLE = {
  ADMIN: '管理员',
  RECEPTION: '前台',
  FINANCE: '财务',
  CUSTOMER: '顾客',
} as const

export const HOME_BY_ROLE: Record<string, string> = {
  [ROLE.ADMIN]: '/dashboard',
  [ROLE.RECEPTION]: '/dashboard',
  [ROLE.FINANCE]: '/dashboard',
  [ROLE.CUSTOMER]: '/my-orders',
}

function readStorage(): UserInfo | null {
  try {
    const raw = localStorage.getItem(STORAGE_KEY)
    if (!raw) return null
    const parsed = JSON.parse(raw) as UserInfo & { token?: string; refreshToken?: string }
    if (!parsed?.userId || !parsed?.roleName) return null
    const { token: _legacyToken, refreshToken: _legacyRefresh, ...profile } = parsed
    if (_legacyToken || _legacyRefresh) localStorage.setItem(STORAGE_KEY, JSON.stringify(profile))
    return profile as UserInfo
  } catch {
    return null
  }
}

let cache: UserInfo | null = readStorage()
const listeners = new Set<() => void>()

function emit() {
  listeners.forEach(l => l())
}

function subscribe(listener: () => void) {
  listeners.add(listener)
  return () => {
    listeners.delete(listener)
  }
}

function getSnapshot() {
  return cache
}

export function setAuth(info: UserInfo & { token?: string }) {
  const { token, ...profile } = info
  if (token) setAccessToken(token)
  localStorage.setItem(STORAGE_KEY, JSON.stringify(profile))
  cache = profile
  emit()
}

export function clearAuth() {
  clearAccessToken()
  localStorage.removeItem(STORAGE_KEY)
  cache = null
  emit()
}

export function homePathOf(user: UserInfo | null | undefined): string {
  if (!user) return '/login'
  if (user.userType === 'customer') return HOME_BY_ROLE[ROLE.CUSTOMER]
  return HOME_BY_ROLE[user.roleName] || '/dashboard'
}

export function isCustomerRole(user: UserInfo | null | undefined) {
  return !!user && (user.userType === 'customer' || user.roleName === ROLE.CUSTOMER)
}

export function useAuth() {
  const user = useSyncExternalStore(subscribe, getSnapshot)

  return {
    user,
    login: setAuth,
    logout: clearAuth,
    isLoggedIn: !!user,
    isCustomer: isCustomerRole(user),
    isStaff: !!user && !isCustomerRole(user),
    homePath: homePathOf(user),
    hasRole: (roles: string[]) => !!user && roles.includes(user.roleName),
  }
}
