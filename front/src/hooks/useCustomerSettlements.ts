import { useCallback, useEffect, useMemo, useState } from 'react'
import { settleApi, supplementApi } from '@/api'
import { useUI } from '@/components/UIProvider'

export function useCustomerSettlements() {
  const { toast } = useUI()
  const [settles, setSettles] = useState<any[]>([])
  const [supplements, setSupplements] = useState<any[]>([])
  const [loading, setLoading] = useState(true)

  const reload = useCallback(() => {
    setLoading(true)
    settleApi.mine()
      .then((res: any) => setSettles(res.data || []))
      .catch((e: any) => toast(e?.message || '结算单加载失败', 'error'))
      .finally(() => setLoading(false))
    supplementApi.mine()
      .then((res: any) => setSupplements(res.data || []))
      .catch(() => {  })
  }, [toast])

  useEffect(() => { reload() }, [reload])

  const orphanSupplements = useMemo(() => supplements
    .filter((s: any) => s.payStatus === '待支付')
    .filter((s: any) => !settles.some((x: any) => x.orderId === s.orderId)),
  [supplements, settles])

  return { settles, supplements, orphanSupplements, loading, reload }
}
