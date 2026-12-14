import { authApi } from '@/api'
import { clearAuth } from '@/hooks/useAuth'

export function logoutEverywhere() {
  authApi.logout().catch(() => {  })
  clearAuth()
}
