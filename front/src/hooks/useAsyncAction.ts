import { useCallback, useRef, useState } from 'react'

export function errMessage(e: any, fallback = '操作失败，请重试'): string {
  if (!e) return fallback
  if (e.code === 'ECONNABORTED' || /timeout/i.test(String(e.message || ''))) return '请求超时，请检查网络后重试'
  if (e.response?.data?.message) return String(e.response.data.message)
  if (e.response?.data?.Message) return String(e.response.data.Message)
  if (!e.response && e.request) return '无法连接服务器，请检查网络或服务是否已启动'
  if (e.name === 'AbortError') return '请求超时，请稍后重试'
  return String(e.message || fallback)
}

export function useAsyncAction() {
  const [pending, setPending] = useState(false)
  const locked = useRef(false)

  const run = useCallback(async <T,>(fn: () => Promise<T>): Promise<T | undefined> => {
    if (locked.current) return undefined
    locked.current = true
    setPending(true)
    try {
      return await fn()
    } finally {
      setPending(false)
      locked.current = false
    }
  }, [])

  return { pending, run, locked }
}
