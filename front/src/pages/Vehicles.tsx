import { useCallback, useEffect, useMemo, useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { vehicleApi } from '@/api'
import { useUI } from '@/components/UIProvider'
import { useAsyncAction, errMessage } from '@/hooks/useAsyncAction'
import Icon from '@/components/Icon'
import VehicleCard from '@/components/VehicleCard'
import Pagination from '@/components/Pagination'
import type { PopularVehicle } from '@/types'

const STATUS_FILTERS = ['全部', '空闲', '在租', '维保', '报废']

const PAGE_SIZE = 12

export default function Vehicles() {
  const navigate = useNavigate()
  const { toast } = useUI()

  const [list, setList] = useState<PopularVehicle[]>([])
  const [loading, setLoading] = useState(true)
  const [keyword, setKeyword] = useState('')
  const [status, setStatus] = useState('全部')
  const [page, setPage] = useState(1)

  const [loadError, setLoadError] = useState<string | null>(null)

  const load = useCallback(() => {
    setLoading(true)
    setLoadError(null)
    return vehicleApi.catalog()
      .then((res: any) => setList(res.data || []))
      .catch((e: any) => {
        const msg = errMessage(e, '车辆列表加载失败')
        setLoadError(msg)
        toast(msg, 'error')
      })
      .finally(() => setLoading(false))
  }, [toast])

  useEffect(() => { load() }, [load])

  const refreshAct = useAsyncAction()
  const handleRefresh = () => refreshAct.run(async () => {
    await load()
    toast(`车辆列表已刷新，共 ${list.length} 台`, 'success')
  })

  const shown = useMemo(() => {
    const k = keyword.trim().toLowerCase()
    return list.filter(v => {
      const matchStatus = status === '全部' || v.vehicleStatus === status
      const matchKeyword = !k
        || v.vehicleNo.toLowerCase().includes(k)
        || (v.brand || '').toLowerCase().includes(k)
      return matchStatus && matchKeyword
    })
  }, [list, keyword, status])

  useEffect(() => { setPage(1) }, [keyword, status])

  const paged = useMemo(
    () => shown.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE),
    [shown, page]
  )

  const idleCount = list.filter(v => v.vehicleStatus === '空闲').length

  return (
    <div>
      <div className="card">
        <div className="card-title">
          <Icon name="vehicles" size={18} chip />全部车辆
          <span className="card-title-count">共 {list.length} 台 · 可租 {idleCount} 台</span>
          <div className="card-title-actions">
            <button className="card-title-action" onClick={() => navigate('/rent')}>
              <Icon name="chevron-left" size={12} />返回租车
            </button>
            <button className="card-title-action" onClick={handleRefresh} disabled={refreshAct.pending}>
              <Icon name="refresh" size={12} />{refreshAct.pending ? '刷新中…' : '刷新'}
            </button>
          </div>
        </div>

        {}
        <div className="toolbar">
          <div className="search-box">
            <input
              placeholder="搜索车牌号 / 品牌"
              value={keyword}
              onChange={e => setKeyword(e.target.value)}
            />
            <select value={status} onChange={e => setStatus(e.target.value)}>
              {STATUS_FILTERS.map(s => (
                <option key={s} value={s}>{s === '全部' ? '全部状态' : s}</option>
              ))}
            </select>
            {(keyword || status !== '全部') && (
              <button className="btn-sm btn-sm-default" onClick={() => { setKeyword(''); setStatus('全部') }}>
                <Icon name="refresh" size={14} />重置
              </button>
            )}
          </div>
          <span className="toolbar-note"><Icon name="info" size={15} />「在租」「维保」车辆暂不可下单</span>
        </div>

        {loading ? (
          <div className="loading-line"><Icon name="refresh" size={18} />正在加载车辆…</div>
        ) : loadError ? (
          <div className="empty">
            <Icon name="error" size={38} chip />
            <span style={{ color: 'var(--danger-text)', fontWeight: 600 }}>{loadError}</span>
            <button className="btn-sm btn-sm-default" style={{ marginTop: 10 }}
              onClick={handleRefresh} disabled={refreshAct.pending}>
              <Icon name="refresh" size={14} />{refreshAct.pending ? '重试中…' : '重新加载'}
            </button>
          </div>
        ) : shown.length === 0 ? (
          <div className="empty">
            <Icon name="empty" size={40} chip />
            <span>{list.length === 0 ? '暂无车辆' : '没有符合条件的车辆，换个条件试试'}</span>
          </div>
        ) : (
          <div className="popular-grid">
            {paged.map(v => (
              <VehicleCard
                key={v.vehicleId}
                vehicle={v}
                onClick={() => navigate('/rent', { state: { vehicleId: v.vehicleId, vehicleStatus: v.vehicleStatus, vehicleNo: v.vehicleNo } })}
              />
            ))}
          </div>
        )}

        {}
        {!loading && !loadError && shown.length > 0 && (
          <Pagination total={shown.length} page={page} pageSize={PAGE_SIZE} onChange={setPage} />
        )}

        <p className="field-hint">
          租车按小时计费（小时价 = 日租金 ÷ 24），不足 1 小时按 1 小时计。
          点击卡片返回租车页并选中该车；「在租」「维保」车辆暂不可租。
        </p>
      </div>
    </div>
  )
}
