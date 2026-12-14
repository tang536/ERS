import { useEffect, useRef, useState } from 'react'
import { useUI } from '@/components/UIProvider'
import { useSearchParams } from 'react-router-dom'
import { orderApi, renewalApi, printApi, settleApi } from '@/api'
import type { Order } from '@/types'
import Icon from '@/components/Icon'
import DateRangeCalendar from '@/components/DateRangeCalendar'
import ReceiptModal from '@/components/ReceiptModal'
import CopyText from '@/components/CopyText'
import RowActions from '@/components/RowActions'
import SkeletonRows from '@/components/SkeletonRows'
import SortTh, { type SortDir } from '@/components/SortTh'
import { useAuth, ROLE } from '@/hooks/useAuth'
import { ORDER_BADGE } from '@/utils/statusBadges'
import { fmtDT, recentDateRange } from '@/utils/datetime'
import { compressImage } from '@/utils/image'
import { downloadBlob, todayStamp } from '@/utils/download'
import CreateOrderPanel from './components/CreateOrderPanel'
import OrderDetailModal from './components/OrderDetailModal'
import OrderChangeModal from './components/OrderChangeModal'
import { AppointmentPanel, ReturnRequestPanel } from './components/OpsExtPanels'
import Pagination from '@/components/Pagination'

const DEFAULT_PAGE_SIZE = 10
const SORT_KEYS = ['createtime', 'leasestart', 'leaseend', 'totalrent', 'deposit', 'orderno']

const statusMap = ORDER_BADGE

const STATUS_OPTIONS = ['待支付', '已支付', '租赁中', '已完结', '已取消']

type OrderWarning = {
  orderId: number
  orderNo: string
  customerName: string
  contactPhone?: string | null
  vehicleNo: string
  leaseEnd: string
  orderStatus: string
  warningType: '已逾期' | '即将到期'
  overdueHours: number
  remainingHours: number
}

type WarningSummary = {
  total: number
  overdueCount: number
  soonCount: number
  warnDays: number
  items: OrderWarning[]
}

export default function Orders() {
  const { toast, confirm, prompt } = useUI()
  const { hasRole } = useAuth()
  const canOperate = hasRole([ROLE.RECEPTION])
  const isFinance = hasRole([ROLE.FINANCE]) && !hasRole([ROLE.ADMIN, ROLE.RECEPTION])
  const [searchParams, setSearchParams] = useSearchParams()
  const [list, setList] = useState<Order[]>([])
  const [keyword, setKeyword] = useState(searchParams.get('q') || '')
  const [status, setStatus] = useState(searchParams.get('status') || '')
  const defaultRangeRef = useRef(recentDateRange(30))
  const DEF_FROM = defaultRangeRef.current.from
  const DEF_TO = defaultRangeRef.current.to
  const [dateFrom, setDateFrom] = useState(searchParams.get('from') || DEF_FROM)
  const [dateTo, setDateTo] = useState(searchParams.get('to') || DEF_TO)
  const [sortBy, setSortBy] = useState(() => {
    const s = searchParams.get('sort') || ''
    return SORT_KEYS.includes(s) ? s : 'createtime'
  })
  const [sortDir, setSortDir] = useState<SortDir>(searchParams.get('dir') === 'asc' ? 'asc' : 'desc')
  const [loading, setLoading] = useState(true)
  const [receipt, setReceipt] = useState<string | null>(null)
  const [detailOrder, setDetailOrder] = useState<Order | null>(null)
  const [changeOrder, setChangeOrder] = useState<Order | null>(null)
  const [appointmentsOpen, setAppointmentsOpen] = useState(false)
  const [exporting, setExporting] = useState(false)
  const [warn, setWarn] = useState<WarningSummary | null>(null)
  const [page, setPage] = useState(() => Math.max(1, Number(searchParams.get('page')) || 1))
  const [pageSize, setPageSize] = useState(() => Number(searchParams.get('size')) || DEFAULT_PAGE_SIZE)
  const [total, setTotal] = useState(0)
  const [view, setView] = useState<'list' | 'create'>(() =>
    searchParams.get('view') === 'create' && hasRole([ROLE.RECEPTION]) ? 'create' : 'list'
  )
  const [pickup, setPickup] = useState<Order | null>(null)
  const [pickupForm, setPickupForm] = useState<{ battery: string; note: string; photos: string[] }>(
    { battery: '', note: '', photos: [] })
  const [pickupLoading, setPickupLoading] = useState(false)
  const [pickupSaving, setPickupSaving] = useState(false)
  const [pickupUploading, setPickupUploading] = useState(false)

  const load = async () => {
    setLoading(true)
    try {
      const res: any = await orderApi.page({
        status: status || undefined,
        keyword: keyword || undefined,
        dateFrom: dateFrom || undefined,
        dateTo: dateTo || undefined,
        sortBy,
        sortDesc: sortDir === 'desc',
        page,
        pageSize,
      })
      setList(res.data?.items || [])
      setTotal(res.data?.total || 0)
    } catch (e: any) {
      toast(e?.message || '订单加载失败', 'error')
    } finally {
      setLoading(false)
    }
  }

  const loadWarnings = async () => {
    try {
      const res: any = await orderApi.warnings(3)
      setWarn(res.data ?? null)
    } catch {
      setWarn(null)
    }
  }

  useEffect(() => { load() }, [status, keyword, dateFrom, dateTo, sortBy, sortDir, page, pageSize])

  useEffect(() => {
    if (hasRole([ROLE.ADMIN, ROLE.RECEPTION])) loadWarnings()
    else setWarn(null)
  }, [hasRole])

  useEffect(() => {
    const next = new URLSearchParams()
    if (view === 'create') next.set('view', 'create')
    if (keyword) next.set('q', keyword)
    if (status) next.set('status', status)
    if (dateFrom && dateFrom !== DEF_FROM) next.set('from', dateFrom)
    if (dateTo && dateTo !== DEF_TO) next.set('to', dateTo)
    if (sortBy !== 'createtime') next.set('sort', sortBy)
    if (sortDir !== 'desc') next.set('dir', sortDir)
    if (page > 1) next.set('page', String(page))
    if (pageSize !== DEFAULT_PAGE_SIZE) next.set('size', String(pageSize))
    setSearchParams(next, { replace: true })
  }, [view, keyword, status, dateFrom, dateTo, sortBy, sortDir, page, pageSize, setSearchParams])

  const tableTopRef = useRef<HTMLDivElement>(null)
  const prevPageRef = useRef(page)
  useEffect(() => {
    if (prevPageRef.current === page) return
    prevPageRef.current = page
    tableTopRef.current?.scrollIntoView({ block: 'start', behavior: 'smooth' })
  }, [page])

  const toggleSort = (key: string) => {
    if (key === sortBy) {
      setSortDir(d => (d === 'asc' ? 'desc' : 'asc'))
    } else {
      setSortBy(key)
      setSortDir('desc')
    }
    setPage(1)
  }

  const hasFilter = !!(keyword || status || dateFrom !== DEF_FROM || dateTo !== DEF_TO || sortBy !== 'createtime' || sortDir !== 'desc')
  const resetAll = () => {
    setKeyword(''); setStatus(''); setDateFrom(DEF_FROM); setDateTo(DEF_TO)
    setSortBy('createtime'); setSortDir('desc'); setPage(1)
  }

  const handleCancel = async (o: Order) => {
    const ok = await confirm({
      title: '取消订单',
      message: `确定取消订单 ${o.orderNo} 吗？取消后车辆将恢复为空闲状态。`,
      type: 'warning',
      danger: true,
      confirmText: '确认取消',
    })
    if (!ok) return
    const reason = await prompt({
      title: '取消订单',
      message: '请填写取消原因（将记入订单档案）',
      placeholder: '例如：客户临时改变行程',
      validate: v => (v.trim() ? null : '取消原因不能为空'),
    })
    if (!reason) return
    try {
      await orderApi.cancel(o.orderId, reason.trim())
      toast('订单已取消', 'success')
      load()
    } catch (e: any) { toast(e?.message || '操作失败', 'error') }
  }

  const handleRenewal = async (id: number) => {
    const daysStr = await prompt({
      title: '订单续租',
      message: '请输入续租天数（按日租金与会员折扣自动核算）',
      placeholder: '例如：7',
      inputType: 'number',
      validate: v => (Number(v) > 0 ? null : '请输入大于 0 的天数'),
    })
    if (!daysStr) return
    const days = parseInt(daysStr)
    try {
      const res: any = await renewalApi.create({ orderId: id, days })
      toast(`续租成功，延长 ${days} 天，续租费用 ¥${res.data?.renewalFee ?? '--'}`, 'success')
      load()
    } catch (e: any) { toast(e?.message || '续租失败', 'error') }
  }

  const handlePrint = async (id: number) => {
    try {
      const res: any = await printApi.orderReceipt(id)
      setReceipt(res.content)
    } catch (e: any) { toast(e?.message || '获取小票失败', 'error') }
  }

  const openPickup = async (o: Order) => {
    setPickup(o)
    setPickupForm({ battery: '', note: '', photos: [] })
    setPickupLoading(true)
    try {
      const res: any = await settleApi.handovers(o.orderId)
      const rec = (res?.data || []).find((h: any) => h.phase === '取车')
      if (rec) {
        setPickupForm({
          battery: rec.batteryLevel == null ? '' : String(rec.batteryLevel),
          note: rec.conditionNote || '',
          photos: rec.photos || [],
        })
      }
    } catch {
    } finally {
      setPickupLoading(false)
    }
  }

  const uploadPickupPhoto = async (file?: File | null) => {
    if (!file || !pickup) return
    if (pickupForm.photos.length >= 3) { toast('取车验车最多 3 张照片', 'warning'); return }
    setPickupUploading(true)
    try {
      const compressed = await compressImage(file)
      const res: any = await settleApi.uploadHandoverPhoto(compressed, pickup.orderId, '取车')
      const url = res?.data?.url
      if (!url) throw new Error('照片上传失败')
      setPickupForm(f => ({ ...f, photos: [...f.photos, url] }))
    } catch (e: any) {
      toast(e?.message || '照片上传失败', 'error')
    } finally {
      setPickupUploading(false)
    }
  }

  const submitPickup = async (confirmStart: boolean) => {
    if (!pickup) return
    if (confirmStart) {
      if (!pickupForm.photos.length) { toast('请先拍至少 1 张整车照（要能看清车牌与车身）', 'warning'); return }
      if (pickupForm.battery === '') { toast('请填写交车时电量（0-100）', 'warning'); return }
    }
    setPickupSaving(true)
    try {
      await settleApi.saveHandover({
        orderId: pickup.orderId,
        phase: '取车',
        batteryLevel: pickupForm.battery === '' ? null : Number(pickupForm.battery),
        photoPaths: pickupForm.photos.join(',') || null,
        conditionNote: pickupForm.note || null,
      })
      if (!confirmStart) {
        toast('取车验车已保存', 'success')
        setPickup(null)
        return
      }
      const res: any = await orderApi.pickup(pickup.orderId)
      toast(res?.message || '取车成功，已开始计费', 'success')
      setPickup(null)
      load()
      loadWarnings()
    } catch (e: any) {
      toast(e?.message || '取车失败', 'error')
    } finally {
      setPickupSaving(false)
    }
  }

  const handleExport = async () => {
    setExporting(true)
    try {
      const res: any = await printApi.exportOrders({
        status: status || undefined,
        keyword: keyword || undefined,
        dateFrom: dateFrom || undefined,
        dateTo: dateTo || undefined,
      })
      downloadBlob(res, `订单明细_${todayStamp()}.csv`)
      toast('订单明细已导出', 'success')
    } catch (e: any) { toast(e?.message || '导出失败', 'error') }
    finally { setExporting(false) }
  }

  return (
    <div className="card">
      <div className="card-title">
        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 8 }}>
          <Icon name="orders" size={18} chip />订单列表
        </span>
        {view === 'list' && (
          <div style={{ marginLeft: 'auto', display: 'flex', gap: 8 }}>
            <button className="btn-sm btn-sm-default" onClick={() => setAppointmentsOpen(true)} title="查看顾客到店预约">
              <Icon name="clock" size={14} /><span className="btn-label">到店预约</span>
            </button>
            <button className="btn-sm btn-sm-default" onClick={handleExport} disabled={exporting} title="导出明细">
              <Icon name="download" size={14} /><span className="btn-label">{exporting ? '导出中…' : '导出明细'}</span>
            </button>
          </div>
        )}
      </div>

      {isFinance && (
        <div className="callout callout-info">
          <Icon name="info" size={18} chip />
          <div>
            <strong>财务查看模式（只读）</strong>
            <p>这里可核对每笔订单的租金、押金、状态与支付情况；开单、改期、取消等操作由前台办理。</p>
          </div>
        </div>
      )}

      {
}
      {view === 'list' && warn && warn.total > 0 && (
        <div className={`callout ${warn.overdueCount > 0 ? 'callout-danger' : 'callout-warning'}`}
             style={{ marginBottom: 12, alignItems: 'flex-start' }}>
          <Icon name="clock" size={18} chip />
          <div className="callout-body">
            <div className="callout-head order-warn-head">
              <span className="order-warn-summary">
                订单到期预警：已逾期 <strong>{warn.overdueCount}</strong> 笔，
                {warn.warnDays} 天内到期 <strong>{warn.soonCount}</strong> 笔
              </span>
              <button type="button" className="link-btn"
                      onClick={() => { setStatus('租赁中'); setPage(1) }}>
                只看在租订单
              </button>
            </div>
            <ul style={{ margin: '6px 0 0', paddingLeft: 18, lineHeight: 1.9 }}>
              {warn.items.slice(0, 5).map(w => (
                <li key={w.orderId}>
                  <button type="button" className="link-btn order-warn-no"
                          onClick={() => { setKeyword(w.orderNo); setStatus(''); setPage(1) }}>
                    {w.orderNo}
                  </button>
                  {' '}
                  {w.customerName}
                  {w.contactPhone ? `（${w.contactPhone}）` : ''} · {w.vehicleNo} · 到期 {fmtDT(w.leaseEnd)} ·{' '}
                  <strong style={{ color: w.warningType === '已逾期' ? 'var(--danger, #C0392B)' : 'inherit' }}>
                    {w.warningType === '已逾期' ? `已逾期 ${w.overdueHours} 小时` : `剩 ${w.remainingHours} 小时`}
                  </strong>
                </li>
              ))}
              {warn.items.length > 5 && (
                <li>另有 {warn.items.length - 5} 笔，点上方「只看在租订单」查看全部</li>
              )}
            </ul>
          </div>
        </div>
      )}

      <div className="toolbar">
        {}
        {canOperate && (
          <div className="tab-switch">
            <button className={`tab-btn ${view === 'list' ? 'active' : ''}`} onClick={() => setView('list')}>
              订单列表
            </button>
            <button className={`tab-btn ${view === 'create' ? 'active' : ''}`} onClick={() => setView('create')}>
              创建订单
            </button>
          </div>
        )}
        {view === 'list' && (
          <div className="filter-bar">
            <div className="filter-inputs">
              <Icon name="search" size={14} className="filter-icon" />
              <input
                className="filter-kw"
                placeholder="订单号 / 客户 / 车牌"
                value={keyword}
                onChange={e => { setKeyword(e.target.value); setPage(1) }}
              />
              <select value={status} onChange={e => { setStatus(e.target.value); setPage(1) }}>
                <option value="">全部状态</option>
                {STATUS_OPTIONS.map(s => <option key={s} value={s}>{s}</option>)}
              </select>
              <DateRangeCalendar
                className="filter-date-range"
                start={dateFrom}
                end={dateTo}
                placeholder="起租日期"
                onChange={(s, e) => { setDateFrom(s); setDateTo(e); setPage(1) }}
              />
              {hasFilter && (
                <button className="btn-sm btn-sm-default" onClick={resetAll} title="重置筛选条件">
                  <Icon name="refresh" size={14} /><span className="btn-label">重置</span>
                </button>
              )}
            </div>
            <span className="filter-count">
              {loading && total === 0 ? '统计中…' : `筛选出 ${total} 条`}
            </span>
          </div>
        )}
      </div>

      {view === 'create' ? (
        <CreateOrderPanel onBack={() => setView('list')} />
      ) : (
        <>
          <div className="table-wrap" ref={tableTopRef}>
            <table className="data-table">
              <thead>
                <tr>
                  <SortTh label="订单号" active={sortBy === 'orderno'} dir={sortDir} onClick={() => toggleSort('orderno')} />
                  <th>客户</th>
                  <th>车辆</th>
                  <SortTh label="起租时间" active={sortBy === 'leasestart'} dir={sortDir} onClick={() => toggleSort('leasestart')} />
                  <SortTh label="到期时间" active={sortBy === 'leaseend'} dir={sortDir} onClick={() => toggleSort('leaseend')} className="col-hide-md col-hide-xl" />
                  <SortTh label="租金" active={sortBy === 'totalrent'} dir={sortDir} onClick={() => toggleSort('totalrent')} className="num" />
                  <SortTh label="押金" active={sortBy === 'deposit'} dir={sortDir} onClick={() => toggleSort('deposit')} className="num" />
                  <th>状态</th><th>操作</th>
                </tr>
              </thead>
              <tbody>
                {}
                {loading && list.length === 0 && <SkeletonRows cols={9} rows={6} />}
                {list.map(o => (
                  <tr key={o.orderId}>
                    <td className="mono"><CopyText text={o.orderNo} label="复制订单号" /></td>
                    <td>{o.customerName}</td>
                    <td>
                      <span className="vehicle-cell vehicle-cell-thumb">
                        {o.vehicleImageUrl
                          ? <img className="vehicle-thumb-sm" src={o.vehicleImageUrl} alt="" loading="lazy" />
                          : <span className="vehicle-thumb-sm is-empty"><Icon name="vehicles" size={18} /></span>}
                        <span className="vehicle-cell-text">
                          <CopyText text={o.vehicleNo} label="复制车牌号" />
                          {o.vehicleBrand ? <span className="vehicle-brand-sub">（{o.vehicleBrand}）</span> : null}
                        </span>
                      </span>
                    </td>
                    <td className="cell-time">{fmtDT(o.leaseStart)}</td>
                    <td className="cell-time col-hide-md col-hide-xl">{fmtDT(o.leaseEnd)}</td>
                    <td className="num">¥{o.totalRent}</td>
                    <td className="num">¥{o.deposit}</td>
                    <td><span className={`status-tag ${statusMap[o.orderStatus] || 'status-default'}`}>{o.orderStatus}</span></td>
                    <td>
                      {(() => {
                        const ops: any[] = []
                        ops.push({ key: 'detail', label: '详情', icon: 'orders', tone: 'default', onClick: () => setDetailOrder(o) })
                        if (canOperate && o.orderStatus === '已支付')
                          ops.push({ key: 'pickup', label: '取车', icon: 'camera', tone: 'primary', onClick: () => openPickup(o) })
                        if (canOperate && (o.orderStatus === '已支付' || o.orderStatus === '租赁中'))
                          ops.push({ key: 'renew', label: '续租', icon: 'refresh', tone: 'primary', onClick: () => handleRenewal(o.orderId) })
                        if (canOperate && (o.orderStatus === '待支付' || o.orderStatus === '已支付'))
                          ops.push({ key: 'change', label: '变更', icon: 'refresh', tone: 'default', onClick: () => setChangeOrder(o) })
                        ops.push({ key: 'receipt', label: '小票', icon: 'print', tone: 'default', onClick: () => handlePrint(o.orderId) })
                        if (canOperate && (o.orderStatus === '待支付' || o.orderStatus === '已支付'))
                          ops.push({ key: 'cancel', label: '取消', icon: 'close', tone: 'danger', onClick: () => handleCancel(o) })
                        return <RowActions items={ops} />
                      })()}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>

          {!loading && total > 0 && (
            <Pagination
              total={total} page={page} pageSize={pageSize} onChange={setPage}
              onPageSizeChange={n => { setPageSize(n); setPage(1) }}
            />
          )}
          {loading && list.length > 0 && <div className="loading-line"><Icon name="refresh" size={18} />正在刷新…</div>}
          {!loading && list.length === 0 && (
            <div className="empty">
              <Icon name="empty" size={40} chip />
              <div>{hasFilter ? '没有符合条件的订单，试试调整筛选条件' : '暂无订单数据'}</div>
              {hasFilter && (
                <button className="btn-sm btn-sm-default" onClick={resetAll} title="清除全部筛选">
                  <Icon name="refresh" size={14} /><span className="btn-label">清除全部筛选</span>
                </button>
              )}
            </div>
          )}
        </>
      )}

      {detailOrder && (
        <OrderDetailModal
          order={detailOrder}
          onClose={() => setDetailOrder(null)}
          onPrint={handlePrint}
        />
      )}

      {changeOrder && (
        <OrderChangeModal
          order={changeOrder}
          onClose={() => setChangeOrder(null)}
          onDone={load}
        />
      )}

      {receipt !== null && (
        <ReceiptModal
          title="订单小票"
          content={receipt}
          onClose={() => setReceipt(null)}
          hint="小票含订单号、车辆信息、租期与费用明细，可直接打印交付客户。"
        />
      )}

      {}
      {pickup && (
        <div className="modal-overlay" onClick={() => !pickupSaving && setPickup(null)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>取车验车 · 订单 {pickup.orderNo}</span>
              <button className="close-btn" onClick={() => setPickup(null)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="callout callout-info" style={{ marginBottom: 14 }}>
                <Icon name="info" size={18} chip />
                <div className="callout-body">
                  <div className="callout-head">交车必须留证：整车照 + 交车电量</div>
                  <div className="field-hint">
                    还车时的损坏费全靠这组照片比对。没有交车原样，顾客一句「我拿到时就这样」就能让赔偿作废，
                    所以照片与电量缺一项，系统不会把车放出去。
                  </div>
                </div>
              </div>

              {pickupLoading ? (
                <div className="loading-line"><Icon name="refresh" size={16} />正在读取已有验车记录…</div>
              ) : (
                <>
                  <div className="form-group">
                    <label>交车电量（%） <span className="req">*</span></label>
                    <input
                      type="number" min={0} max={100} placeholder="例如 88"
                      style={{ maxWidth: 160 }}
                      value={pickupForm.battery}
                      onChange={e => setPickupForm(f => ({ ...f, battery: e.target.value }))}
                      aria-label="交车电量"
                    />
                  </div>
                  <div className="form-group">
                    <label>车况备注（现有划痕 / 随车配件）</label>
                    <input
                      type="text" placeholder="例如：左后视镜有旧划痕；随车头盔 1 个、充电器 1 个"
                      value={pickupForm.note}
                      onChange={e => setPickupForm(f => ({ ...f, note: e.target.value }))}
                      aria-label="车况备注"
                    />
                  </div>
                  <div className="ho-photos">
                    {pickupForm.photos.map(url => (
                      <span key={url} className="ho-photo">
                        <img src={url} alt="取车验车照片" />
                        <button type="button" className="ho-photo-del" aria-label="移除照片"
                          onClick={() => setPickupForm(f => ({ ...f, photos: f.photos.filter(p => p !== url) }))}>
                          <Icon name="close" size={12} />
                        </button>
                      </span>
                    ))}
                    {pickupForm.photos.length < 3 && (
                      <label className="ho-photo-add">
                        <Icon name={pickupUploading ? 'refresh' : 'camera'} size={16} />
                        <span>{pickupUploading ? '上传中…' : '拍整车照'}</span>
                        <input type="file" accept="image/*" hidden disabled={pickupUploading}
                          onChange={e => { uploadPickupPhoto(e.target.files?.[0]); e.target.value = '' }} />
                      </label>
                    )}
                  </div>
                  <div className="field-hint" style={{ marginTop: 8 }}>
                    建议拍 2–3 张：整车 45°、仪表盘（含电量读数）、已存在的划痕特写。最多 3 张。
                  </div>
                </>
              )}
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => submitPickup(false)} disabled={pickupSaving}>
                仅保存验车
              </button>
              <button className="btn-sm btn-sm-primary" onClick={() => submitPickup(true)} disabled={pickupSaving || pickupLoading}>
                <Icon name="check" size={13} color="#fff" />{pickupSaving ? '处理中…' : '确认取车并开始计费'}
              </button>
            </div>
          </div>
        </div>
      )}

      {appointmentsOpen && (
        <div className="modal-overlay" onClick={() => setAppointmentsOpen(false)}>
          <div className="modal modal-lg" role="dialog" aria-modal="true" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>到店预约 / 还车登记</span>
              <button className="close-btn" onClick={() => setAppointmentsOpen(false)} aria-label="关闭"><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <AppointmentPanel />
              <div style={{ height: 16 }} />
              <ReturnRequestPanel />
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
