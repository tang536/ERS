import { useEffect, useMemo, useRef, useState } from 'react'
import { useUI } from '@/components/UIProvider'
import { settleApi, supplementApi, orderApi, printApi } from '@/api'
import Icon from '@/components/Icon'
import DateRangeCalendar from '@/components/DateRangeCalendar'
import PayBrandIcon from '@/components/PayBrandIcon'
import ReceiptModal from '@/components/ReceiptModal'
import CopyText from '@/components/CopyText'
import SkeletonRows from '@/components/SkeletonRows'
import Pagination from '@/components/Pagination'
import SortTh, { type SortDir } from '@/components/SortTh'
import { useAuth, ROLE } from '@/hooks/useAuth'
import { fmtDT, recentDateRange } from '@/utils/datetime'
import { compressImage } from '@/utils/image'
import VehicleQrLookup from '@/pages/staff/components/VehicleQrLookup'
import SupplementCollectModal, { SUPPLEMENT_CHANNELS, supplementMeta } from '@/pages/staff/components/SupplementCollectModal'
import InvoiceQueueModal from '@/pages/staff/components/InvoiceQueueModal'
import { ReturnRequestPanel } from '@/pages/staff/components/OpsExtPanels'

const emptyForm = () => ({
  orderId: 0, overdueFee: 0, damageFee: 0, remark: '', supplementPayMethod: '现金',
  batteryLevel: '' as string, conditionNote: '', hoPhotos: [] as string[],
  refundConfirmed: false,
})

export default function Settlements() {
  const { toast, confirm } = useUI()
  const { hasRole } = useAuth()
  const canOperate = hasRole([ROLE.ADMIN, ROLE.RECEPTION])
  const canFinance = hasRole([ROLE.ADMIN, ROLE.FINANCE])
  const [showInvoices, setShowInvoices] = useState(false)
  const [list, setList] = useState<any[]>([])
  const [total, setTotal] = useState(0)
  const [page, setPage] = useState(1)
  const [pageSize, setPageSize] = useState(20)
  const [orders, setOrders] = useState<any[]>([])
  const [loading, setLoading] = useState(true)
  const [showModal, setShowModal] = useState(false)
  const [form, setForm] = useState(emptyForm())
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [receipt, setReceipt] = useState<string | null>(null)
  const [preview, setPreview] = useState<any>(null)
  const [previewLoading, setPreviewLoading] = useState(false)
  const damageThreshold = Number(preview?.damageMaintenanceThreshold ?? 0)
  const damageThresholdHint = (fee: number) => {
    if (damageThreshold <= 0) return '未启用「损坏费自动转维保」（阈值为 0）：只计赔偿，车辆状态不变。'
    return fee >= damageThreshold
      ? `已达 ¥${damageThreshold.toFixed(2)} 阈值：结算后车辆自动转入「维保中」。`
      : `未达 ¥${damageThreshold.toFixed(2)} 阈值：只计赔偿，车辆状态不变。`
  }
  const [reminding, setReminding] = useState<number | null>(null)
  const [settling, setSettling] = useState(false)
  const [settleSec, setSettleSec] = useState(0)
  const [showScan, setShowScan] = useState(false)
  const [bills, setBills] = useState<any[]>([])
  const [showBills, setShowBills] = useState(false)
  const [billsLoading, setBillsLoading] = useState(false)
  const [collect, setCollect] = useState<{ settleId: number; amount: number } | null>(null)

  const [handover, setHandover] = useState<{ orderId: number; orderNo: string } | null>(null)
  const [handoverList, setHandoverList] = useState<any[]>([])
  const [handoverLoading, setHandoverLoading] = useState(false)
  const handoverModalRef = useRef<HTMLDivElement>(null)
  const [hoForm, setHoForm] = useState<{ phase: string; battery: string; note: string; photos: string[] }>(
    { phase: '还车', battery: '', note: '', photos: [] })
  const [hoSaving, setHoSaving] = useState(false)
  const [hoUploading, setHoUploading] = useState(false)

  const defaultRangeRef = useRef(recentDateRange(30))
  const DEF_FROM = defaultRangeRef.current.from
  const DEF_TO = defaultRangeRef.current.to
  const [filterKw, setFilterKw] = useState('')
  const [filterFrom, setFilterFrom] = useState(DEF_FROM)
  const [filterTo, setFilterTo] = useState(DEF_TO)
  const [sortBy, setSortBy] = useState('')
  const [sortDir, setSortDir] = useState<SortDir>('desc')

  const loadRecords = async () => {
    setLoading(true)
    try {
      const res: any = await settleApi.list({
        from: filterFrom || undefined,
        to: filterTo || undefined,
        keyword: filterKw.trim() || undefined,
        page,
        pageSize,
      })
      setList(res?.data?.items || [])
      setTotal(res?.data?.total || 0)
    } catch (e: any) {
      toast(e?.message || '结算数据加载失败', 'error')
    } finally {
      setLoading(false)
    }
  }

  const loadOrders = async () => {
    if (!canOperate) return
    try {
      const [o1, o2]: any[] = await Promise.all([orderApi.waitReturn(), orderApi.list('租赁中')])
      const merged: any[] = []
      const seen = new Set<number>()
      for (const o of [...(o1.data || []), ...(o2.data || [])]) {
        if (seen.has(o.orderId)) continue
        seen.add(o.orderId)
        merged.push(o)
      }
      const weight = (x: any) =>
        (x.isOverdue ? 2 : 0) + (x.earlyReturnStatus === '待审核' ? 1 : 0)
      setOrders([...merged].sort((a, b) => weight(b) - weight(a)))
    } catch (e: any) {
      toast(e?.message || '结算数据加载失败', 'error')
    }
  }

  const load = async () => {
    await Promise.all([loadRecords(), loadOrders()])
  }

  useEffect(() => { loadOrders() }, [])

  useEffect(() => {
    if (!handover) return
    const dialog = handoverModalRef.current
    const previous = document.activeElement as HTMLElement | null
    const focusables = () => Array.from(dialog?.querySelectorAll<HTMLElement>(
      'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])'
    ) || []).filter(el => el.offsetParent !== null)
    focusables()[0]?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') { e.preventDefault(); setHandover(null); return }
      if (e.key !== 'Tab') return
      const items = focusables()
      if (!items.length) return
      const first = items[0], last = items[items.length - 1]
      if (e.shiftKey && document.activeElement === first) { e.preventDefault(); last.focus() }
      else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus() }
    }
    document.addEventListener('keydown', onKey)
    return () => { document.removeEventListener('keydown', onKey); previous?.focus?.() }
  }, [handover])

  useEffect(() => {
    const t = window.setTimeout(() => { loadRecords() }, 300)
    return () => window.clearTimeout(t)
  }, [page, pageSize, filterFrom, filterTo, filterKw])

  const loadBills = async (silent = false) => {
    if (!canOperate) return
    if (!silent) setBillsLoading(true)
    try {
      const res: any = await supplementApi.bills()
      setBills(res.data || [])
    } catch (e: any) {
      if (!silent) toast(e?.message || '待收款账单加载失败', 'error')
    } finally {
      if (!silent) setBillsLoading(false)
    }
  }

  useEffect(() => {
    if (!canOperate) return
    loadBills()
    const t = window.setInterval(() => loadBills(true), 8000)
    return () => window.clearInterval(t)
  }, [canOperate])

  const hasFilter = !!(filterKw.trim() || filterFrom !== DEF_FROM || filterTo !== DEF_TO)

  const filteredList = useMemo(() => {
    const rows = list
    if (!sortBy) return rows
    const dir = sortDir === 'asc' ? 1 : -1
    const val = (r: any): number | string => {
      switch (sortBy) {
        case 'settleTime': return String(r.settleTime || '')
        case 'actualRent': return Number(r.actualRent) || 0
        case 'overdueFee': return Number(r.overdueFee) || 0
        case 'damageFee': return Number(r.damageFee) || 0
        case 'refundAmount': return Number(r.refundAmount) || 0
        case 'supplementAmount': return Number(r.supplementAmount) || 0
        default: return 0
      }
    }
    return [...rows].sort((a, b) => {
      const x = val(a), y = val(b)
      if (typeof x === 'string' || typeof y === 'string') return String(x).localeCompare(String(y)) * dir
      return (x - y) * dir
    })
  }, [list, sortBy, sortDir])

  const toggleSort = (key: string) => {
    if (key === sortBy) setSortDir(d => (d === 'asc' ? 'desc' : 'asc'))
    else { setSortBy(key); setSortDir('desc') }
  }

  const openSettle = (orderId = 0) => {
    setForm({ ...emptyForm(), orderId })
    setErrors({})
    setShowModal(true)
  }

  const settleTarget = orders.find(o => o.orderId === form.orderId)
  const plannedHours = settleTarget
    ? Math.max(1, Math.ceil(
        (new Date(settleTarget.leaseEnd).getTime() - new Date(settleTarget.leaseStart).getTime()) / 3_600_000))
    : 0

  const previewNet = preview
    ? preview.refundAmount - preview.supplementAmount - (form.damageFee || 0)
    : 0

  useEffect(() => {
    if (!showModal || !form.orderId) { setPreview(null); return }
    let alive = true
    setPreviewLoading(true)
    settleApi.preview(form.orderId)
      .then((res: any) => { if (alive) setPreview(res.data) })
      .catch(() => { if (alive) setPreview(null) })
      .finally(() => { if (alive) setPreviewLoading(false) })
    return () => { alive = false }
  }, [showModal, form.orderId])

  const dueOrders = orders.filter((o: any) => o.isOverdue)
  const isOpenOrder = (o: any) => o.orderStatus === '已支付' || o.orderStatus === '租赁中'
  const pendingReturns = orders.filter((o: any) => o.earlyReturnStatus === '待审核' && isOpenOrder(o))

  const [showRequests, setShowRequests] = useState(false)
  const [requests, setRequests] = useState<any[] | null>(null)
  const [requestsLoading, setRequestsLoading] = useState(false)
  const [reviewOrder, setReviewOrder] = useState<any>(null)
  const [rejectReason, setRejectReason] = useState('')
  const [reviewError, setReviewError] = useState('')
  const [reviewing, setReviewing] = useState(false)
  const [reviewDamageFee, setReviewDamageFee] = useState(0)
  const [reviewRemark, setReviewRemark] = useState('')

  const loadRequests = async () => {
    setRequestsLoading(true)
    try {
      const res: any = await orderApi.list()
      setRequests((res.data || []).filter((o: any) => o.earlyReturnStatus && isOpenOrder(o)))
    } catch (e: any) {
      toast(e?.message || '申请记录加载失败', 'error')
      setRequests([])
    } finally {
      setRequestsLoading(false)
    }
  }

  const openRequests = () => {
    setShowRequests(true)
    loadRequests()
  }

  const requestStatusTag = (s: string) =>
    s === '待审核' ? 'status-warning' : s === '已通过' ? 'status-success' : 'status-danger'

  const openReview = (o: any) => {
    setReviewOrder(o)
    setRejectReason('')
    setReviewError('')
    setReviewDamageFee(0)
    setReviewRemark('')
  }

  const rentedHours = (o: any) => {
    const ms = Date.now() - new Date(o.leaseStart).getTime()
    return Math.max(0, Math.round(ms / 36e5 * 10) / 10)
  }

  const handleReview = async (approve: boolean) => {
    const o = reviewOrder
    if (!o) return
    if (!approve && !rejectReason.trim()) {
      setReviewError('请填写驳回原因（顾客可见）')
      return
    }
    if (approve && reviewDamageFee < 0) {
      setReviewError('损坏费不能为负数')
      return
    }
    if (approve) {
      const ok = await confirm({
        title: '通过还车申请并结算',
        message: `将通过订单 ${o.orderNo} 的还车申请，按实际用车时长结算`
          + `${reviewDamageFee > 0 ? `，并计入验车损坏费 ¥${reviewDamageFee.toFixed(2)}` : ''}。`
          + '结算单生成后，顾客可自行选择在线支付或到店缴纳补缴款。是否继续？',
        type: 'question',
        confirmText: '通过并结算',
      })
      if (!ok) return
    }

    setReviewing(true)
    try {
      const res: any = await orderApi.reviewEarlyReturn(
        o.orderId, approve, approve ? undefined : rejectReason.trim(), reviewDamageFee, reviewRemark || undefined)
      if (!approve) {
        toast('已驳回该申请', 'success')
      } else {
        toast(res?.message || '已通过并完成结算', 'success')
        if (res?.data?.needCollect) {
          setCollect({ settleId: res.data.settleId, amount: Number(res.data.supplementAmount) || 0 })
        }
      }
      setReviewOrder(null)
      await load()
      await loadBills(true)
      if (showRequests) await loadRequests()
    } catch (e: any) { toast(e?.message || '审核失败', 'error') }
    finally { setReviewing(false) }
  }

  const handleScanPick = (detail: any) => {
    setShowScan(false)
    if (!detail?.currentOrder) {
      toast('订单不存在', 'warning')
      return
    }
    const target = orders.find((o: any) => o.orderNo === detail.currentOrder.orderNo)
    if (!target) {
      toast('该车辆当前订单不在待结算列表中', 'warning')
      return
    }
    setForm({ ...form, orderId: target.orderId })
    setErrors({ ...errors, orderId: '' })
  }

  const openHandover = async (s: any) => {
    setHandover({ orderId: s.orderId, orderNo: s.rentalOrder?.orderNo || `#${s.orderId}` })
    setHoForm({ phase: '还车', battery: '', note: '', photos: [] })
    await loadHandovers(s.orderId)
  }

  const loadHandovers = async (orderId: number) => {
    setHandoverLoading(true)
    try {
      const res: any = await settleApi.handovers(orderId)
      setHandoverList(res?.data || [])
    } catch (e: any) {
      toast(e?.message || '验车记录加载失败', 'error')
    } finally {
      setHandoverLoading(false)
    }
  }

  const uploadHoPhoto = async (file: File | undefined | null, target: 'settle' | 'modal') => {
    if (!file) return
    if ((target === 'settle' ? form.hoPhotos : hoForm.photos).length >= 3) {
      toast('每个阶段最多 3 张照片', 'warning')
      return
    }
    setHoUploading(true)
    try {
      const compressed = await compressImage(file)
      const res: any = await settleApi.uploadHandoverPhoto(
        compressed,
        target === 'settle' ? form.orderId : handover?.orderId,
        target === 'settle' ? '还车' : hoForm.phase,
      )
      const url = res?.data?.url
      if (!url) throw new Error('照片上传失败')
      if (target === 'settle') setForm(f => ({ ...f, hoPhotos: [...f.hoPhotos, url] }))
      else setHoForm(f => ({ ...f, photos: [...f.photos, url] }))
    } catch (e: any) {
      toast(e?.message || '照片上传失败', 'error')
    } finally {
      setHoUploading(false)
    }
  }

  const saveHandover = async () => {
    if (!handover) return
    setHoSaving(true)
    try {
      await settleApi.saveHandover({
        orderId: handover.orderId,
        phase: hoForm.phase,
        batteryLevel: hoForm.battery === '' ? null : Number(hoForm.battery),
        photoPaths: hoForm.photos.join(',') || null,
        conditionNote: hoForm.note || null,
      })
      toast(`${hoForm.phase}验车记录已保存`, 'success')
      setHoForm({ phase: hoForm.phase, battery: '', note: '', photos: [] })
      await loadHandovers(handover.orderId)
    } catch (e: any) {
      toast(e?.message || '验车记录保存失败', 'error')
    } finally {
      setHoSaving(false)
    }
  }

  const handleSettle = async () => {
    const e: Record<string, string> = {}
    if (!form.orderId) e.orderId = '请选择需要归还结算的订单'
    if (form.damageFee < 0) e.damageFee = '损坏费不能为负数'
    if (form.damageFee > 0 && !form.conditionNote.trim())
      e.conditionNote = '收损坏费需写明车况（划痕位置 / 损坏部位），顾客质疑时这是唯一依据'
    if (form.batteryLevel !== '' && (Number(form.batteryLevel) < 0 || Number(form.batteryLevel) > 100))
      e.batteryLevel = '归还电量只能是 0~100 之间的整数'
    if (previewNet > 0 && !form.refundConfirmed)
      e.refundConfirmed = '本单有应退金额，请先确认退款去向'
    setErrors(e)
    if (Object.keys(e).length) return

    const target = orders.find(o => o.orderId === form.orderId)
    const ok = await confirm({
      title: '归还结算',
      message: `确认对订单 ${target?.orderNo || ''} 完成结算吗？系统将自动核算实际租金、押金退还与补缴金额。`,
      type: 'question',
      confirmText: '确认结算',
    })
    if (!ok) return

    try {
      try {
        await settleApi.saveHandover({
          orderId: form.orderId,
          phase: '还车',
          batteryLevel: form.batteryLevel === '' ? null : Number(form.batteryLevel),
          photoPaths: form.hoPhotos.join(',') || null,
          conditionNote: form.conditionNote.trim() || null,
        })
      } catch (err: any) {
        toast('还车验车快照未保存：' + (err?.message || '未知错误'), 'warning')
      }

      setSettling(true)
      setSettleSec(0)
      const t0 = Date.now()
      const tick = window.setInterval(() => setSettleSec(Math.round((Date.now() - t0) / 1000)), 1000)
      try {
        const res: any = await settleApi.settle(form)
        toast(res?.message || '结算完成', 'success')
        setShowModal(false)
        await load()
        await loadBills(true)
        if (res?.data?.needCollect) {
          setCollect({ settleId: res.data.settleId, amount: Number(res.data.supplementAmount) || 0 })
        }
      } finally {
        window.clearInterval(tick)
        setSettling(false)
      }
    } catch (err: any) { toast(err?.message || '结算失败', 'error') }
  }

  const handlePrint = async (id: number) => {
    try {
      const res: any = await printApi.settleReceipt(id)
      setReceipt(res.content)
    } catch (e: any) { toast(e?.message || '获取小票失败', 'error') }
  }

  const handleRemind = async (s: any) => {
    setReminding(s.settleId)
    try {
      const res: any = await supplementApi.remind(s.settleId)
      toast(res?.message || '已提醒顾客补缴', 'success')
    } catch (e: any) {
      toast(e?.message || '催缴失败', 'error')
    } finally {
      setReminding(null)
    }
  }

  return (
    <div className="card">
      {
}
      <div className="card-title settle-card-title">
        <span className="settle-title-main">
          <Icon name="settlements" size={18} chip />归还结算
          <span className="card-title-count">共 {total} 条记录</span>
          {!canOperate && <span className="card-title-count">· 只读视图</span>}
        </span>
        {canOperate && (
          <div className="toolbar-actions settle-title-actions">
            <button className="btn-sm btn-sm-default btn-icon-sm" onClick={openRequests} title="查看申请单">
              <Icon name="orders" size={14} /><span className="btn-label">查看申请单{pendingReturns.length > 0 && `（${pendingReturns.length}）`}</span>
            </button>
            <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={() => openSettle()} title="归还结算">
              <Icon name="settlements" size={15} color="#fff" /><span className="btn-label">归还结算</span>
            </button>
          </div>
        )}
        {canFinance && (
          <div className="toolbar-actions settle-title-actions">
            <button className="btn-sm btn-sm-default btn-icon-sm" onClick={() => setShowInvoices(true)} title="待开票申请">
              <Icon name="print" size={14} /><span className="btn-label">待开票</span>
            </button>
          </div>
        )}
      </div>

      {
}
      {canOperate && bills.length > 0 && (
        <div className="collect-bar">
          <span className="collect-bar-icon"><Icon name="bell" size={15} color="#fff" /></span>
          <div className="collect-bar-text">
            <strong>
              待收款 {bills.length} 笔 · 合计 ¥{bills.reduce((n, b) => n + Math.max(0, Number(b.amount) - Number(b.paidAmount || 0)), 0).toFixed(2)}
            </strong>
            <span>逾期 / 损坏补缴尚未收清；顾客扫码付清后这里会自动消失（8 秒刷新）。</span>
          </div>
          <button className="btn-sm btn-sm-primary" onClick={() => setShowBills(true)}>
            <Icon name="settlements" size={13} color="#fff" /><span className="btn-label">去收款</span>
          </button>
        </div>
      )}

      {
}
      {canOperate && orders.length > 0 && (
        <div className="settle-pending-band">
          <div className="settle-pending-stat is-active">
            <span className="settle-pending-num">{orders.length}</span>
            <span className="settle-pending-label">待结算订单</span>
          </div>
          <div className={`settle-pending-stat ${dueOrders.length > 0 ? 'is-active' : ''}`}>
            <span className="settle-pending-num">{dueOrders.length}</span>
            <span className="settle-pending-label">到期未还</span>
          </div>
          <div className={`settle-pending-stat ${pendingReturns.length > 0 ? 'is-active' : ''}`}>
            <span className="settle-pending-num">{pendingReturns.length}</span>
            <span className="settle-pending-label">还车申请待审</span>
          </div>
        </div>
      )}

      {}
      {
}
      <div className="settle-filter-bar">
        <div className="settle-filter-inputs">
          <Icon name="search" size={15} className="settle-filter-icon" />
          <input
            className="settle-filter-kw"
            placeholder="结算单 / 订单 / 车牌"
            value={filterKw}
            onChange={e => { setFilterKw(e.target.value); setPage(1) }}
          />
          <DateRangeCalendar
            className="filter-date-range"
            start={filterFrom}
            end={filterTo}
            placeholder="结算日期"
            onChange={(s, e) => { setFilterFrom(s); setFilterTo(e); setPage(1) }}
          />
          {hasFilter && (
            <button className="btn-sm btn-sm-default" title="重置筛选条件"
              onClick={() => { setFilterKw(''); setFilterFrom(DEF_FROM); setFilterTo(DEF_TO); setPage(1) }}>
              <Icon name="refresh" size={13} /><span className="btn-label">重置</span>
            </button>
          )}
        </div>
        <span className="settle-filter-count">
          {hasFilter ? `筛选出 ${total} 条` : ''}
        </span>
      </div>

      <div className="table-wrap">
        <table className="data-table settlements-table">
          <thead>
            <tr>
              {
}
              <th className="col-hide-xl">结算单号</th><th>订单号</th>
              <SortTh label="实际租金" active={sortBy === 'actualRent'} dir={sortDir} onClick={() => toggleSort('actualRent')} className="num" />
              <SortTh label="逾期费" active={sortBy === 'overdueFee'} dir={sortDir} onClick={() => toggleSort('overdueFee')} className="num" />
              <SortTh label="损坏费" active={sortBy === 'damageFee'} dir={sortDir} onClick={() => toggleSort('damageFee')} className="num" />
              <SortTh label="退款" active={sortBy === 'refundAmount'} dir={sortDir} onClick={() => toggleSort('refundAmount')} className="num" />
              <SortTh label="补缴" active={sortBy === 'supplementAmount'} dir={sortDir} onClick={() => toggleSort('supplementAmount')} className="num" />
              <SortTh label="结算时间" active={sortBy === 'settleTime'} dir={sortDir} onClick={() => toggleSort('settleTime')} />
              <th className="col-hide-md">备注</th><th>操作</th>
            </tr>
          </thead>
          <tbody>
            {}
            {loading && list.length === 0 && <SkeletonRows cols={10} rows={6} />}
            {filteredList.map(s => (
              <tr key={s.settleId}>
                <td className="mono col-hide-xl"><CopyText text={`JS${String(s.settleId).padStart(6, '0')}`} label="复制结算单号" /></td>
                <td className="mono settle-order-no">
                  {s.rentalOrder?.orderNo
                    ? <CopyText text={s.rentalOrder.orderNo} label="复制订单号" />
                    : '—'}
                </td>
                <td className="num">¥{s.actualRent}</td>
                <td className="num">{s.overdueFee > 0 ? <span className="text-danger">¥{s.overdueFee}</span> : '¥0'}</td>
                <td className="num">{s.damageFee > 0 ? <span className="text-danger">¥{s.damageFee}</span> : '¥0'}</td>
                <td className="num"><span className="text-success">¥{s.refundAmount}</span></td>
                <td className="num">
                  {s.supplementAmount > 0 ? (
                    <span className="supplement-cell">
                      <span className="text-danger">¥{s.supplementAmount}</span>
                      {s.supplementCollected
                        ? <span className="status-tag status-success">已收清</span>
                        : <span className="status-tag status-warning">待收款</span>}
                    </span>
                  ) : '¥0'}
                </td>
                <td className="cell-time">{fmtDT(s.settleTime)}</td>
                <td className="col-hide-md settle-remark" title={s.remark || ''}>
                  <span className="settle-remark-text">{s.remark || '—'}</span>
                </td>
                <td>
                  {

}
                  <div className="row-actions">
                    <button className="btn-sm btn-sm-default" onClick={() => openHandover(s)}>验车</button>
                    {canOperate && (
                      <button className="btn-sm btn-sm-default" onClick={() => handlePrint(s.settleId)}>小票</button>
                    )}
                    {}
                    {canOperate && s.supplementAmount > 0 && !s.supplementCollected && (
                      <>
                        <button
                          className="btn-sm btn-sm-primary"
                          onClick={() => setCollect({ settleId: s.settleId, amount: Number(s.supplementAmount) || 0 })}
                        >
                          <Icon name="settlements" size={13} color="#fff" />收款
                        </button>
                        <button
                          className="btn-sm btn-sm-default"
                          disabled={reminding === s.settleId}
                          onClick={() => handleRemind(s)}
                        >
                          <Icon name={reminding === s.settleId ? 'refresh' : 'bell'} size={13} />
                          {reminding === s.settleId ? '催缴中…' : '催缴'}
                        </button>
                      </>
                    )}
                  </div>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {loading && list.length > 0 && <div className="loading-line"><Icon name="refresh" size={18} />正在刷新…</div>}
      {!loading && filteredList.length === 0 && (
        <div className="empty">
          <Icon name="empty" size={40} chip />
          <div>{hasFilter ? '没有符合条件的结算记录，试试换个关键词或放宽日期' : '暂无结算记录'}</div>
          {hasFilter && (
            <button
              className="btn-sm btn-sm-default" style={{ marginTop: 10 }}
              onClick={() => { setFilterKw(''); setFilterFrom(''); setFilterTo(''); setPage(1) }}
            >
              清除筛选条件
            </button>
          )}
        </div>
      )}

      {}
      {total > 0 && (
        <Pagination
          total={total}
          page={page}
          pageSize={pageSize}
          onChange={setPage}
          onPageSizeChange={n => { setPageSize(n); setPage(1) }}
        />
      )}

      {}
      {showRequests && (
        <div className="modal-overlay" onClick={() => setShowRequests(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>还车申请单{requests && `（${requests.length} 条）`}</span>
              <button className="close-btn" onClick={() => setShowRequests(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {requestsLoading ? (
                <div className="loading-line"><Icon name="refresh" size={16} />申请记录加载中…</div>
              ) : !requests || requests.length === 0 ? (
                <div className="empty">
                  <Icon name="empty" size={30} chip />
                  <div>暂无还车申请记录</div>
                </div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table nowrap-table">
                    <thead>
                      <tr>
                        <th>订单号</th><th>客户</th><th>车辆</th><th>起租时间</th>
                        <th className="col-hide-md">原定到期</th><th className="col-hide-md">已租时长</th><th>申请状态</th><th>操作</th>
                      </tr>
                    </thead>
                    <tbody>
                      {requests.map((o: any) => (
                        <tr key={o.orderId}>
                          <td className="mono">{o.orderNo}</td>
                          <td>{o.customerName}</td>
                          <td>{o.vehicleNo}</td>
                          <td className="cell-time">{fmtDT(o.leaseStart)}</td>
                          <td className="cell-time col-hide-md">{fmtDT(o.leaseEnd)}</td>
                          <td className="num col-hide-md">{rentedHours(o)} 小时</td>
                          <td><span className={`status-tag ${requestStatusTag(o.earlyReturnStatus)}`}>{o.earlyReturnStatus}</span></td>
                          <td>
                            {o.earlyReturnStatus === '待审核' ? (
                              <button className="btn-sm btn-sm-primary" onClick={() => openReview(o)}>
                                <Icon name="check" size={13} color="#fff" />审核
                              </button>
                            ) : (
                              <span className="text-muted">已处理</span>
                            )}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <div className="field-hint" style={{ marginTop: 12 }}>
                <Icon name="info" size={14} />只列仍在租订单的还车申请；订单结算后申请会一并关闭，不再留在这里等审核。
              </div>
              {}
              <div style={{ marginTop: 16 }}><ReturnRequestPanel /></div>
            </div>
          </div>
        </div>
      )}

      {}
      {reviewOrder && (
        <div className="modal-overlay" onClick={() => setReviewOrder(null)}>
          <div className="modal" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>还车申请单</span>
              <button className="close-btn" onClick={() => setReviewOrder(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="callout callout-warning">
                <Icon name="clock" size={18} chip />
                <span>顾客已对该订单提交还车申请，请核实车辆归还情况后进行审核。</span>
              </div>

              <div className="detail-grid detail-grid--2">
                <div className="detail-item">
                  <div className="detail-label">订单号</div>
                  <div className="detail-value mono">{reviewOrder.orderNo}</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">申请状态</div>
                  <div className="detail-value"><span className="status-tag status-warning">待审核</span></div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">客户</div>
                  <div className="detail-value">{reviewOrder.customerName || '—'}</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">车辆</div>
                  <div className="detail-value">{reviewOrder.vehicleNo || '—'}</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">起租时间</div>
                  <div className="detail-value mono">{fmtDT(reviewOrder.leaseStart)}</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">原定到期时间</div>
                  <div className="detail-value mono">{fmtDT(reviewOrder.leaseEnd)}</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">已租时长</div>
                  <div className="detail-value">{rentedHours(reviewOrder)} 小时</div>
                </div>
                <div className="detail-item">
                  <div className="detail-label">原定租期</div>
                  <div className="detail-value">
                    {Math.max(1, Math.round((new Date(reviewOrder.leaseEnd).getTime() - new Date(reviewOrder.leaseStart).getTime()) / 36e5))} 小时
                  </div>
                </div>
              </div>

              <div className="field-hint" style={{ marginTop: 12 }}>
                <Icon name="info" size={14} />通过即验车完成，按实际用车时长结算（多退少补），结算单当场生成；
                顾客可在自己的订单页选择在线支付或到店缴纳补缴款。驳回则订单继续按原租期执行，驳回原因顾客可见。
              </div>

              <div className="form-group" style={{ marginTop: 6 }}>
                <label>验车损坏费（元，无损坏填 0）</label>
                <input
                  type="number"
                  min={0}
                  step="0.01"
                  value={reviewDamageFee}
                  onChange={e => { setReviewDamageFee(Math.max(0, parseFloat(e.target.value) || 0)); setReviewError('') }}
                />
                <div className="field-hint">
                  押金不足以覆盖时会并入补缴金额；金额由顾客在结算单上可见，请如实录入。
                </div>
                <div className={`field-hint${reviewDamageFee > 0 && damageThreshold > 0 && reviewDamageFee >= damageThreshold ? ' text-warning' : ''}`}>
                  {damageThresholdHint(reviewDamageFee)}
                </div>
              </div>

              <div className="form-group">
                <label>结算备注（可选，顾客可见）</label>
                <input
                  value={reviewRemark}
                  onChange={e => setReviewRemark(e.target.value)}
                  placeholder="例如：车身完好、随车头盔 1 顶已收回"
                />
              </div>

              <div className="form-group" style={{ marginTop: 6 }}>
                <label>驳回原因（仅驳回时必填，顾客可见）</label>
                <textarea
                  className={`field-textarea ${reviewError ? 'has-error' : ''}`}
                  value={rejectReason}
                  rows={5}
                  style={{ minHeight: 130 }}
                  onChange={e => { setRejectReason(e.target.value); setReviewError('') }}
                  placeholder={'例如：车辆尚未归还，请先到店交车再申请。\n可写明还车要求、联系方式等，顾客能看到这段话。'}
                />
                {reviewError && <div className="field-error">{reviewError}</div>}
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-danger" onClick={() => handleReview(false)} disabled={reviewing}>
                <Icon name="close" size={13} />驳回申请
              </button>
              <button className="btn-sm btn-sm-primary" onClick={() => handleReview(true)} disabled={reviewing}>
                <Icon name="success" size={13} color="#fff" />{reviewing ? '处理中…' : '通过并结算'}
              </button>
            </div>
          </div>
        </div>
      )}

      {showModal && (
        <div className="modal-overlay" onClick={() => { if (!settling) setShowModal(false) }}>
          <div className="modal" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>归还结算</span>
              <button className="close-btn" onClick={() => setShowModal(false)} disabled={settling}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="form-group">
                <label>选择待结算订单 <span className="req">*</span></label>
                <div className="field-with-scan">
                  <select
                    className={errors.orderId ? 'has-error' : ''}
                    value={form.orderId}
                    onChange={e => { setForm({ ...form, orderId: parseInt(e.target.value) }); setErrors({ ...errors, orderId: '' }) }}
                  >
                    <option value={0}>请选择订单</option>
                    {orders.map((o: any) => (
                      <option key={o.orderId} value={o.orderId}>
                        {o.orderNo} - {o.customerName} - {o.vehicleNo}
                        {o.isOverdue ? '（已到期）' : ''}
                        {o.earlyReturnStatus === '待审核' ? '（还车申请待审核）' : ''}
                      </option>
                    ))}
                  </select>
                  <button type="button" className="btn-sm btn-sm-default scan-btn scan-pick-btn" onClick={() => setShowScan(true)}>
                    <Icon name="qrcode" size={15} /><span>扫码选单</span>
                  </button>
                </div>
                {errors.orderId && <div className="field-error">{errors.orderId}</div>}
                {
}
                {settleTarget?.earlyReturnStatus === '待审核' && (
                  <div className="callout callout-warning" style={{ marginTop: 10 }}>
                    <Icon name="clock" size={16} chip />
                    <span>
                      该订单有顾客提交的还车申请待审核。本次结算将<strong>同时视为通过审核并关闭该申请单</strong>，
                      结算后无需再单独审核；若顾客申请的还车时间与实际不符，请先驳回申请再按实际情况结算。
                    </span>
                  </div>
                )}
                {orders.length === 0 && <div className="field-hint">暂无可结算订单（仅「已支付 / 租赁中」的订单可结算）</div>}
                {orders.length > 0 && (
                  <div className="field-hint">列表已按「已到期 / 还车申请」排在最前；结算按实际用车小时数多退少补，超时部分按系统倍数计。</div>
                )}
              </div>
              <div className="form-group">
                <label>逾期费（系统自动核算）</label>
                {form.orderId === 0 ? (
                  <div className="field-hint" style={{ marginTop: 6 }}>
                    选定订单后，系统按「超出小时数 × 小时租金 × 超时倍数」自动核算；
                    未逾期的订单同样会显示金额，即 ¥0.00。
                  </div>
                ) : previewLoading ? (
                  <div className="field-hint" style={{ marginTop: 6 }}>正在核算…</div>
                ) : preview ? (
                  <>
                    {
}
                    <div className={`settle-fee${preview.overdueFee > 0 ? ' is-overdue' : ''}`}>
                      <strong className="settle-fee-amount">¥{preview.overdueFee.toFixed(2)}</strong>
                      <span className="settle-fee-tag">
                        {preview.isOverdue ? `已逾期 ${preview.overdueHours} 小时` : '未逾期'}
                      </span>
                    </div>
                    <div className="field-hint">
                      {preview.isOverdue
                        ? `算式：${preview.overdueHours} 小时 × 小时租金 ¥${preview.hourlyRent.toFixed(2)} × 超时倍数 ${preview.multiplier}`
                        : '未逾期不收；已逾期的订单由系统按超出小时数 × 小时租金 × 超时倍数自动计收。'}
                    </div>
                    {}
                    <div className="field-hint">
                      <Icon name="info" size={14} />
                      {preview.priceFromSnapshot
                        ? '计价依据：下单时锁定的价格快照'
                        : '计价依据：该单为历史订单，无价格快照，按车辆当前价结算'}
                      （日租金 ¥{Number(preview.dailyRent || 0).toFixed(2)}
                      {Number(preview.priceFactor || 1) !== 1 ? ` × 动态系数 ${Number(preview.priceFactor).toFixed(2)}` : ''}
                      ，小时租金 ¥{Number(preview.hourlyRent || 0).toFixed(2)}）。
                    </div>
                    {previewNet > 0 && (
                      <div className="refund-confirm-box">
                        <div className="refund-confirm-head">
                          <Icon name="refund" size={16} chip />
                          <span>本单应退 <strong>¥{previewNet.toFixed(2)}</strong></span>
                          <span className="status-tag status-default">{preview.payType || '原支付方式'}</span>
                        </div>
                        <label className="refund-confirm-check">
                          <input
                            type="checkbox"
                            checked={form.refundConfirmed}
                            onChange={e => { setForm({ ...form, refundConfirmed: e.target.checked }); setErrors({ ...errors, refundConfirmed: '' }) }}
                          />
                          <span>
                            已当面与顾客确认退款去向（{String(preview.payType || '').includes('现金') || String(preview.payType || '').includes('模拟')
                              ? '当面现金退还'
                              : '按原支付渠道退回'}），本次结算可以继续
                          </span>
                        </label>
                        {errors.refundConfirmed && <div className="field-error">{errors.refundConfirmed}</div>}
                      </div>
                    )}
                  </>
                ) : (
                  <div className="field-hint" style={{ marginTop: 6 }}>试算失败，可稍后重试或直接结算。</div>
                )}
              </div>
              <div className="form-group">
                <label>损坏费（元）</label>
                <input
                  type="number"
                  className={errors.damageFee ? 'has-error' : ''}
                  value={form.damageFee}
                  onChange={e => setForm({ ...form, damageFee: parseFloat(e.target.value) || 0 })}
                />
                {errors.damageFee && <div className="field-error">{errors.damageFee}</div>}
                <div className={`field-hint${form.damageFee > 0 && damageThreshold > 0 && form.damageFee >= damageThreshold ? ' text-warning' : ''}`}>
                  {damageThresholdHint(form.damageFee)}
                </div>
              </div>

              {
}
              <div className="form-group">
                <label>归还验车 <span className="field-hint-inline">电量 / 车况 / 照片（收损坏费必填车况）</span></label>
                <div className="ho-inputs">
                  <input
                    type="number"
                    min={0}
                    max={100}
                    className={errors.batteryLevel ? 'has-error' : ''}
                    placeholder="归还电量 %"
                    value={form.batteryLevel}
                    onChange={e => { setForm({ ...form, batteryLevel: e.target.value }); setErrors({ ...errors, batteryLevel: '' }) }}
                  />
                  <input
                    type="text"
                    className={errors.conditionNote ? 'has-error' : ''}
                    placeholder="车况备注：划痕位置 / 损坏部位 / 随车配件"
                    value={form.conditionNote}
                    onChange={e => { setForm({ ...form, conditionNote: e.target.value }); setErrors({ ...errors, conditionNote: '' }) }}
                  />
                </div>
                {errors.batteryLevel && <div className="field-error">{errors.batteryLevel}</div>}
                {errors.conditionNote && <div className="field-error">{errors.conditionNote}</div>}
                <div className="ho-photos">
                  {form.hoPhotos.map(url => (
                    <span key={url} className="ho-photo">
                      <img src={url} alt="验车照片" />
                      <button
                        type="button"
                        className="ho-photo-del"
                        onClick={() => setForm({ ...form, hoPhotos: form.hoPhotos.filter(p => p !== url) })}
                        aria-label="移除照片"
                      >×</button>
                    </span>
                  ))}
                  {form.hoPhotos.length < 3 && (
                    <label className="ho-photo-add">
                      <Icon name="camera" size={16} />
                      <span>{hoUploading ? '上传中…' : '拍照上传'}</span>
                      <input
                        type="file"
                        accept="image/jpeg,image/png,image/webp"
                        hidden
                        disabled={hoUploading}
                        onChange={e => { uploadHoPhoto(e.target.files?.[0], 'settle'); e.target.value = '' }}
                      />
                    </label>
                  )}
                </div>
                <div className="field-hint">照片会与本次结算单绑定，最多 3 张、单张 5MB 以内；顾客对损坏费有异议时可当场调出。</div>
              </div>

              {
}
              {settleTarget && (
                <div className="settle-snap">
                  <div className="settle-snap-head">
                    <Icon name="orders" size={14} chip />订单 {settleTarget.orderNo} · {settleTarget.vehicleNo}
                  </div>
                  <div className="settle-summary">
                    <div><span>起租时间</span><strong className="snap-time">{fmtDT(settleTarget.leaseStart)}</strong></div>
                    <div><span>约定还车</span><strong className="snap-time">{fmtDT(settleTarget.leaseEnd)}</strong></div>
                    <div><span>约定时长</span><strong>{plannedHours} 小时</strong></div>
                  </div>
                  <div className="field-hint">
                    下方按<strong>实际归还时间</strong>重算租金，与预收的差额即多退少补。
                  </div>
                </div>
              )}

              {
}
            {preview && (
              <>
                {}
                <div className="settle-summary">
                  <div><span>约定内计费</span><strong>{preview.actualHours} 小时</strong></div>
                  <div><span>实际租金</span><strong>¥{preview.actualRent.toFixed(2)}</strong></div>
                  <div><span>租金合计</span><strong>¥{preview.rentTotal.toFixed(2)}</strong></div>
                  <div><span>预收租金（预估）</span><strong>¥{preview.prepaidRent.toFixed(2)}</strong></div>
                  <div>
                    {}
                    <span>预收与实际差额</span>
                    <strong className={preview.rentDiff < 0 ? 'text-danger' : 'text-success'}>
                      {preview.rentDiff >= 0 ? '+' : '-'}
                      ¥{Math.abs(preview.rentDiff).toFixed(2)}
                    </strong>
                  </div>
                  <div><span>押金</span><strong>¥{preview.deposit.toFixed(2)}</strong></div>
                  <div>
                    {}
                    <span>{previewNet >= 0 ? '预计退还' : '预计补缴'}</span>
                    <strong>¥{Math.abs(previewNet).toFixed(2)}</strong>
                  </div>
                </div>
                <div className="field-hint" style={{ marginTop: 6 }}>
                  <Icon name="info" size={14} />
                  租金合计 = 实际租金 + 逾期费（逾期费是超出约定还车时间那一段的租金，属租金的特殊形式）；
                  退还 / 补缴按租金合计与押金、损坏费一起核算。
                </div>
              </>
            )}
              {
}
              {preview && previewNet < 0 && (
                <div className="form-group">
                  <label>补缴收款方式</label>
                  <div className="pay-methods is-grid" style={{ marginTop: 6 }}>
                    {SUPPLEMENT_CHANNELS.map(name => {
                      const meta = supplementMeta(name)
                      return (
                        <div
                          key={name}
                          className={`pay-method ${form.supplementPayMethod === name ? 'active' : ''}`}
                          onClick={() => setForm({ ...form, supplementPayMethod: name })}
                        >
                          <span className="pay-method-icon" style={{ background: meta.tint }}>
                            <PayBrandIcon brand={meta.brand} icon={meta.icon} color={meta.color} size={22} />
                          </span>
                          <div className="pay-method-text">
                            <strong>{name}</strong>
                            <small>{meta.desc}</small>
                          </div>
                          <span className={`pay-radio ${form.supplementPayMethod === name ? 'on' : ''}`} />
                        </div>
                      )
                    })}
                  </div>
                  <div className="field-hint" style={{ marginTop: 8 }}>
                    <Icon name="info" size={14} />
                    {form.supplementPayMethod === '现金'
                      ? '结算完成后立刻弹出收款窗，收到现金点「确认已收现金」即落账；顾客说等下再交也没关系——「待收款」入口会一直保留到他缴清。'
                      : `选${form.supplementPayMethod}会预生成一张待支付补缴单（顾客端「待补缴」也能自己付），结算后立刻弹出收款码。`}
                  </div>
                </div>
              )}

              <div className="form-group">
                <label>结算备注</label>
                <textarea
                  rows={3}
                  value={form.remark}
                  onChange={e => setForm({ ...form, remark: e.target.value })}
                  placeholder="例如：车辆外观良好，押金全额退还"
                />
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setShowModal(false)} disabled={settling}>取消</button>
              <button className="btn-sm btn-sm-primary" onClick={handleSettle} disabled={settling}>
                {settling ? <><Icon name="refresh" size={13} color="#fff" />结算中…</> : '确认结算'}
              </button>
            </div>

            {
}
            {settling && (
              <div className="settle-busy" role="status" aria-live="polite">
                <div className="settle-busy-card">
                  <div className="settle-ring"><span /></div>
                  <div className="settle-busy-title">正在结算并退还押金…</div>
                  <div className="settle-busy-desc">等待支付通道原路退款，请稍候</div>
                  <div className="settle-busy-meta">
                    <span className="settle-elapsed">已用时 {settleSec} 秒</span>
                    <span className="settle-busy-warn">请勿关闭页面或重复提交</span>
                  </div>
                </div>
              </div>
            )}
          </div>
        </div>
      )}

      {receipt !== null && (
        <ReceiptModal
          title="结算小票"
          content={receipt}
          onClose={() => setReceipt(null)}
          hint="小票含实际租金、逾期费、损坏费与押金退还/补缴金额，可直接打印交付客户。"
        />
      )}

      {}
      {showScan && (
        <VehicleQrLookup
          onClose={() => setShowScan(false)}
          onPick={handleScanPick}
          pickLabel="选定该订单"
        />
      )}

      {}
      {showBills && (
        <div className="modal-overlay" onClick={() => setShowBills(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>待收款 · 补缴账单{bills.length > 0 && `（${bills.length} 笔）`}</span>
              <button className="close-btn" onClick={() => setShowBills(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {billsLoading ? (
                <div className="loading-line"><Icon name="refresh" size={16} />账单加载中…</div>
              ) : bills.length === 0 ? (
                <div className="empty">
                  <Icon name="success" size={32} chip />
                  <div>所有补缴款都已收清</div>
                </div>
              ) : (
                <div className="table-wrap">
                  <table className="data-table nowrap-table">
                    <thead>
                      <tr>
                        <th>订单号</th><th>客户</th><th>车辆</th>
                        <th className="col-hide-md">逾期</th>
                        <th className="num">应收补缴</th>
                        <th>状态</th><th>操作</th>
                      </tr>
                    </thead>
                    <tbody>
                      {bills.map((b: any) => (
                        <tr key={b.settleId}>
                          <td className="mono">{b.orderNo || '—'}</td>
                          <td>{b.customerName || '—'}</td>
                          <td>{b.vehicleNo || '—'}</td>
                          <td className="col-hide-md">
                            {b.overdueHours > 0
                              ? <span className="text-danger">{b.overdueHours} 小时</span>
                              : '—'}
                          </td>
                          <td className="num"><span className="text-danger">¥{Number(b.amount).toFixed(2)}</span></td>
                          <td>
                            {b.collected
                              ? <span className="status-tag status-success">已收清</span>
                              : <span className="status-tag status-warning">待收款</span>}
                          </td>
                          <td>
                            <div className="row-actions">
                              {!b.collected && (
                                <>
                                  <button
                                    className="btn-sm btn-sm-primary"
                                    onClick={() => { setShowBills(false); setCollect({ settleId: b.settleId, amount: Number(b.amount) || 0 }) }}
                                  >
                                    <Icon name="settlements" size={13} color="#fff" />收款
                                  </button>
                                  <button
                                    className="btn-sm btn-sm-default"
                                    disabled={reminding === b.settleId}
                                    onClick={() => handleRemind(b)}
                                  >
                                    <Icon name="bell" size={13} />
                                    {reminding === b.settleId ? '催缴中…' : '催缴'}
                                  </button>
                                </>
                              )}
                            </div>
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              <div className="field-hint" style={{ marginTop: 12 }}>
                <Icon name="info" size={14} />
                只列出「补缴未收清」的结算单：现金收讫或线上到账后会自动从这里消失，无需手工清理。
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => { loadBills(); }} disabled={billsLoading}>
                <Icon name="refresh" size={13} />刷新
              </button>
            </div>
          </div>
        </div>
      )}

      {}
      {handover && (
        <div className="modal-overlay" onClick={() => setHandover(null)}>
          <div className="modal modal-lg" ref={handoverModalRef} role="dialog" aria-modal="true" aria-labelledby="handover-title" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span id="handover-title">验车记录 · 订单 {handover.orderNo}</span>
              <button className="close-btn" onClick={() => setHandover(null)} aria-label="关闭验车记录"><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              {handoverLoading ? (
                <div className="loading-line"><Icon name="refresh" size={16} />验车记录加载中…</div>
              ) : (
                <>
                  {(() => {
                    const pickup = handoverList.find(h => h.phase === '取车')
                    const drop = handoverList.find(h => h.phase === '还车')
                    if (!pickup && !drop) return null
                    const pPhoto = pickup?.photos?.[0]
                    const dPhoto = drop?.photos?.[0]
                    const pBattery = pickup?.batteryLevel
                    const dBattery = drop?.batteryLevel
                    const delta = (pBattery != null && dBattery != null) ? Number(dBattery) - Number(pBattery) : null
                    return (
                      <div className="ho-compare">
                        <div className="ho-compare-item">
                          <div className="ho-compare-label">取车</div>
                          {pPhoto
                            ? <a href={pPhoto} target="_blank" rel="noreferrer"><img src={pPhoto} alt="取车对比图" /></a>
                            : <div className="ho-compare-empty">无照片</div>}
                          <div className="ho-compare-meta">{pBattery != null ? `电量 ${pBattery}%` : '电量未记录'}</div>
                        </div>
                        <div className="ho-compare-mid">
                          <span className="ho-compare-arrow">→</span>
                          {delta != null && (
                            <span className={`ho-compare-delta ${delta < 0 ? 'is-down' : 'is-up'}`}>
                              {delta > 0 ? '+' : ''}{delta}%
                            </span>
                          )}
                        </div>
                        <div className="ho-compare-item">
                          <div className="ho-compare-label">还车</div>
                          {dPhoto
                            ? <a href={dPhoto} target="_blank" rel="noreferrer"><img src={dPhoto} alt="还车对比图" /></a>
                            : <div className="ho-compare-empty">无照片</div>}
                          <div className="ho-compare-meta">{dBattery != null ? `电量 ${dBattery}%` : '电量未记录'}</div>
                        </div>
                      </div>
                    )
                  })()}
                  {['取车', '还车'].map(phase => {
                    const rec = handoverList.find(h => h.phase === phase)
                    return (
                      <div className="ho-card" key={phase}>
                        <div className="ho-card-head">
                          <strong>{phase}验车</strong>
                          {rec
                            ? <span className="card-title-count">{fmtDT(rec.createTime)} · 电量 {rec.batteryLevel ?? '未记录'}%</span>
                            : <span className="card-title-count">未登记</span>}
                        </div>
                        {rec ? (
                          <>
                            {rec.conditionNote && <div className="ho-note">车况：{rec.conditionNote}</div>}
                            {rec.photos?.length > 0 ? (
                              <div className="ho-photos">
                                {rec.photos.map((u: string) => (
                                  <a key={u} className="ho-photo" href={u} target="_blank" rel="noreferrer">
                                    <img src={u} alt={`${phase}验车照片`} />
                                  </a>
                                ))}
                              </div>
                            ) : <div className="field-hint">未上传照片（照片是损坏费最直接的说服力，下次建议随手拍两张）</div>}
                          </>
                        ) : (
                          <div className="field-hint">
                            {phase === '取车'
                              ? '交车时没有留证：顾客还车后若对划痕提出异议，门店拿不出「交车时就有的证据」。'
                              : '还车时没有留证：这笔结算的损坏费无法回溯现场。'}
                          </div>
                        )}
                      </div>
                    )
                  })}

                  {canOperate && (
                    <div className="form-group" style={{ marginTop: 16 }}>
                      <label htmlFor="handover-phase">补登 / 更新验车记录</label>
                      <div className="ho-inputs">
                        <select id="handover-phase" aria-label="验车阶段" value={hoForm.phase} onChange={e => setHoForm({ ...hoForm, phase: e.target.value })}>
                          <option value="取车">取车</option>
                          <option value="还车">还车</option>
                        </select>
                        <input
                          id="handover-battery" type="number" min={0} max={100} placeholder="电量 %"
                          aria-label="电瓶电量（0-100%）"
                          value={hoForm.battery}
                          onChange={e => setHoForm({ ...hoForm, battery: e.target.value })}
                        />
                        <input
                          id="handover-note" type="text" placeholder="车况备注：划痕位置 / 随车配件"
                          aria-label="车况备注（划痕位置、损坏部位、随车配件）"
                          value={hoForm.note}
                          onChange={e => setHoForm({ ...hoForm, note: e.target.value })}
                        />
                      </div>
                      <div className="ho-photos">
                        {hoForm.photos.map(url => (
                          <span key={url} className="ho-photo">
                            <img src={url} alt="待登记照片" />
                            <button type="button" className="ho-photo-del"
                              onClick={() => setHoForm({ ...hoForm, photos: hoForm.photos.filter(p => p !== url) })}
                              aria-label="移除照片">×</button>
                          </span>
                        ))}
                        {hoForm.photos.length < 3 && (
                            <label className="ho-photo-add" aria-label="上传整车照或仪表盘照片">
                            <Icon name="camera" size={16} />
                            <span>{hoUploading ? '上传中…' : '上传照片'}</span>
                            <input type="file" accept="image/jpeg,image/png,image/webp" hidden disabled={hoUploading}
                              aria-label="选择整车照或仪表盘照片"
                              onChange={e => { uploadHoPhoto(e.target.files?.[0], 'modal'); e.target.value = '' }} />
                          </label>
                        )}
                      </div>
                      <div className="field-hint">照片请包含整车与仪表盘电量读数；同一阶段重复提交会覆盖原记录，照片按追加合并。</div>
                    </div>
                  )}
                </>
              )}
            </div>
            <div className="modal-footer">
              {canOperate && (
                <button className="btn-sm btn-sm-primary" onClick={saveHandover} disabled={hoSaving}>
                  <Icon name="success" size={13} color="#fff" />{hoSaving ? '保存中…' : '保存验车记录'}
                </button>
              )}
            </div>
          </div>
        </div>
      )}

      {}
      {collect && (
        <SupplementCollectModal
          settleId={collect.settleId}
          preview={{ amount: collect.amount }}
          onClose={() => setCollect(null)}
          onCollected={() => { loadBills(true); load() }}
        />
      )}
      {showInvoices && <InvoiceQueueModal onClose={() => setShowInvoices(false)} />}
    </div>
  )
}
