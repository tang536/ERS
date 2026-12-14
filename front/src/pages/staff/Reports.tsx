import { useCallback, useEffect, useState } from 'react'
import { useUI } from '@/components/UIProvider'
import ReactEChartsCore from 'echarts-for-react/lib/core'
import echarts, { chartTheme } from '@/utils/chart'
import { useTheme } from '@/hooks/useTheme'
import { reportApi, paymentApi, printApi, opsApi } from '@/api'
import { useAuth, ROLE } from '@/hooks/useAuth'
import { useAsyncAction, errMessage } from '@/hooks/useAsyncAction'
import Icon from '@/components/Icon'
import DateRangeCalendar from '@/components/DateRangeCalendar'
import OverflowMenu, { type OverflowItem } from '@/components/OverflowMenu'
import RowActions from '@/components/RowActions'
import { money } from '@/utils/money'
import { PAYMENT_BADGE, VEHICLE_BADGE } from '@/utils/statusBadges'
import { fmtDT, recentDateRange, shiftDateInput, todayInput } from '@/utils/datetime'
import { downloadBlob, todayStamp } from '@/utils/download'
type Range = { from: string; to: string }
type Dim = 'time' | 'order' | 'merchant'

const EMPTY_RANGE: Range = { from: '', to: '' }

const DIMS: { key: Dim; label: string; hint: string }[] = [
  { key: 'time', label: '按时间', hint: '哪一天收了多少钱，定位波动发生的日期' },
  { key: 'order', label: '按订单', hint: '逐单看应收/实收/退款，定位差在哪一单' },
  { key: 'merchant', label: '按商户', hint: '按收单渠道（支付宝/微信/银行卡）看金额构成与占比' },
]

const makeDefaultRange = (): Range => recentDateRange(30)

const PRESETS: { key: string; label: string; make: () => Range }[] = [
  { key: 'today', label: '今日', make: () => ({ from: todayInput(), to: todayInput() }) },
  { key: '7d', label: '近 7 天', make: () => ({ from: shiftDateInput(todayInput(), -6), to: todayInput() }) },
  { key: '30d', label: '近 30 天', make: () => makeDefaultRange() },
  {
    key: 'month',
    label: '本月',
    make: () => {
      const t = todayInput()
      return { from: `${t.slice(0, 7)}-01`, to: t }
    },
  },
  { key: 'all', label: '全部', make: () => ({ ...EMPTY_RANGE }) },
]

function BlockState({
  loading, error, empty, emptyText, onRetry, retrying, height,
}: {
  loading: boolean; error: string | null; empty: boolean
  emptyText: string; onRetry?: () => void; retrying?: boolean; height?: number
}) {
  if (loading) return (
    <div className="empty" style={{ minHeight: height }}>
      <Icon name="refresh" size={26} chip /><div>加载中…</div>
    </div>
  )
  if (error) return (
    <div className="empty" style={{ minHeight: height }}>
      <Icon name="error" size={30} chip />
      <div style={{ color: 'var(--danger-text)', fontWeight: 600 }}>{error}</div>
      {onRetry && (
        <button className="btn-sm btn-sm-default" style={{ marginTop: 10 }} onClick={onRetry} disabled={retrying}>
          <Icon name="refresh" size={14} />{retrying ? '重试中…' : '重新加载'}
        </button>
      )}
    </div>
  )
  if (empty) return (
    <div className="empty" style={{ minHeight: height }}>
      <Icon name="empty" size={38} chip /><div>{emptyText}</div>
    </div>
  )
  return null
}

export default function Reports() {
  const { toast, confirm, prompt } = useUI()
  const { hasRole } = useAuth()
  const { theme } = useTheme()
  const tc = chartTheme(theme)
  const isFinance = hasRole([ROLE.FINANCE])

  const [dashboard, setDashboard] = useState<any>(null)
  const [payments, setPayments] = useState<any[]>([])
  const [paymentTotal, setPaymentTotal] = useState(0)
  const [loading, setLoading] = useState(true)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [reconcile, setReconcile] = useState<any>(null)

  const [drill, setDrill] = useState<any>(null)
  const [drillLoading, setDrillLoading] = useState(false)
  const [drillError, setDrillError] = useState<string | null>(null)
  const [dim, setDim] = useState<Dim>('time')

  const [draft, setDraft] = useState<Range>(() => makeDefaultRange())
  const [range, setRange] = useState<Range>(() => makeDefaultRange())

  const exportAct = useAsyncAction()
  const reconcileAct = useAsyncAction()
  const reloadAct = useAsyncAction()
  const drillAct = useAsyncAction()
  const printAct = useAsyncAction()
  const refundAct = useAsyncAction()

  const hasRange = !!range.from || !!range.to

  const load = useCallback((r: Range) => {
    setLoading(true)
    setLoadError(null)
    const params = { from: r.from || undefined, to: r.to || undefined }
    const jobs: Promise<any>[] = [reportApi.summary(params.from, params.to)]
    if (isFinance) jobs.push(paymentApi.list({ ...params, page: 1, size: 50 }))
    Promise.all(jobs)
      .then(([res, p]: any[]) => {
        setDashboard(res.data)
        const payload = p?.data
        const rows = Array.isArray(payload) ? payload : (payload?.items || [])
        setPayments(isFinance ? rows : [])
        setPaymentTotal(isFinance ? (Number(payload?.total) || rows.length) : 0)
      })
      .catch((e: any) => setLoadError(errMessage(e, '报表数据加载失败')))
      .finally(() => setLoading(false))
  }, [isFinance])

  useEffect(() => { load(range) }, [load, range])

  const loadDrill = useCallback(async (d: Dim, r: Range) => {
    if (!isFinance) return
    setDrillLoading(true)
    setDrillError(null)
    try {
      const res: any = await reportApi.drill(d, r.from || undefined, r.to || undefined)
      if (res?.data?.success === false) { setDrillError(res?.data?.message || '下钻数据加载失败'); setDrill(null); return }
      setDrill(res.data)
    } catch (e: any) {
      setDrillError(errMessage(e, '下钻数据加载失败'))
      setDrill(null)
    } finally {
      setDrillLoading(false)
    }
  }, [isFinance])

  useEffect(() => { if (isFinance) loadDrill(dim, range) }, [isFinance, loadDrill, dim, range])

  const [vehStats, setVehStats] = useState<any>(null)
  const [vehLoading, setVehLoading] = useState(false)
  const [vehError, setVehError] = useState<string | null>(null)
  const [vehDraft, setVehDraft] = useState({ keyword: '', status: '' })
  const [vehFilter, setVehFilter] = useState({ keyword: '', status: '' })

  const [maintStats, setMaintStats] = useState<any>(null)
  const [maintLoading, setMaintLoading] = useState(false)
  const [maintError, setMaintError] = useState<string | null>(null)
  const [damageStats, setDamageStats] = useState<any>(null)
  const [damageLoading, setDamageLoading] = useState(false)
  const [damageError, setDamageError] = useState<string | null>(null)

  const loadVehStats = useCallback(async (r: Range, f: { keyword: string; status: string }) => {
    setVehLoading(true)
    setVehError(null)
    try {
      const res: any = await reportApi.vehicleStats({
        keyword: f.keyword || undefined,
        status: f.status || undefined,
        from: r.from || undefined,
        to: r.to || undefined,
      })
      if (res?.data?.success === false) { setVehError(res?.data?.message || '车辆运营统计加载失败'); setVehStats(null); return }
      setVehStats(res.data)
    } catch (e: any) {
      setVehError(errMessage(e, '车辆运营统计加载失败'))
      setVehStats(null)
    } finally {
      setVehLoading(false)
    }
  }, [])

  const loadMaintStats = useCallback(async (r: Range) => {
    setMaintLoading(true)
    setMaintError(null)
    try {
      const res: any = await reportApi.maintenanceStats({ from: r.from || undefined, to: r.to || undefined })
      if (res?.data?.success === false) { setMaintError(res?.data?.message || '维保费用统计加载失败'); setMaintStats(null); return }
      setMaintStats(res.data)
    } catch (e: any) {
      setMaintError(errMessage(e, '维保费用统计加载失败'))
      setMaintStats(null)
    } finally {
      setMaintLoading(false)
    }
  }, [])

  const loadDamageStats = useCallback(async (r: Range) => {
    setDamageLoading(true)
    setDamageError(null)
    try {
      const res: any = await reportApi.damageCost({ from: r.from || undefined, to: r.to || undefined })
      if (res?.data?.success === false) { setDamageError(res?.data?.message || '赔付成本统计加载失败'); setDamageStats(null); return }
      setDamageStats(res.data)
    } catch (e: any) {
      setDamageError(errMessage(e, '赔付成本统计加载失败'))
      setDamageStats(null)
    } finally {
      setDamageLoading(false)
    }
  }, [])

  useEffect(() => { loadVehStats(range, vehFilter) }, [loadVehStats, range, vehFilter])
  useEffect(() => { loadMaintStats(range) }, [loadMaintStats, range])
  useEffect(() => { loadDamageStats(range) }, [loadDamageStats, range])

  const applyRange = (r: Range) => {
    if (r.from && r.to && r.from > r.to) {
      toast('开始日期不能晚于结束日期', 'warning')
      return
    }
    setDraft(r)
    setRange(r)
  }

  const handleRefund = (p: any) => refundAct.run(async () => {
    const paid = Number(p.payAmount) || 0
    const refunded = Number(p.refundAmount) || 0
    const remain = Math.round((paid - refunded) * 100) / 100
    if (remain <= 0) {
      toast('这笔支付已全额退款', 'warning')
      return
    }
    const input = await prompt({
      title: `退款 · ${p.orderNo || `支付单 #${p.payId}`}`,
      message: `支付 ${money(paid)}，已退 ${money(refunded)}，最多可退 ${money(remain)}。请输入本次退款金额：`,
      defaultValue: remain.toFixed(2),
      inputType: 'number',
      confirmText: '下一步',
      validate: (v) => {
        const n = Number(v)
        if (!v.trim() || !Number.isFinite(n)) return '请输入有效金额'
        if (n <= 0) return '退款金额需大于 0'
        if (n > remain + 0.001) return `最多可退 ${money(remain)}`
        return null
      },
    })
    if (input == null) return

    const amount = Number(input)
    if (amount >= 1000) {
      await opsApi.createApproval({
        bizType: '退款', amount, reason: `${p.orderNo || `支付单 #${p.payId}`} 原路退款`,
        refType: 'payment', refId: String(p.payId),
      })
      toast(`退款 ${money(amount)} 已提交金额审批，请在「运营配置 → 金额审批」处理后再退款`, 'success')
      return
    }
    const ok = await confirm({
      title: '确认退款',
      message: `将向「${p.payType}」原路退回 ${money(amount)}。该操作会写入支付流水与审计日志，且无法撤销。`,
      type: 'warning',
      danger: true,
      confirmText: '确认退款',
    })
    if (!ok) return

    const r: any = await paymentApi.refund(p.payId, amount, `报表手工退款（${p.orderNo || `支付流水 #${p.payId}`}）`)
    toast(r?.message || '退款已提交', 'success')
    try { await load(range) }
    catch {  }
  }).catch((e: any) => toast(errMessage(e, '退款失败'), 'error'))

  const handleExport = () => exportAct.run(async () => {
    const res: any = await printApi.exportRevenue(range.from || undefined, range.to || undefined)
    downloadBlob(res, `营收报表_${range.from || '全部'}_${range.to || '至今'}_${todayStamp()}.csv`)
    toast('营收报表已导出', 'success')
  }).catch((e: any) => toast(errMessage(e, '导出失败'), 'error'))

  const handlePrintStandard = () => printAct.run(async () => {
    const html: any = await printApi.reportView(range.from || undefined, range.to || undefined)
    const text = typeof html === 'string' ? html : String(html ?? '')
    const frame = document.createElement('iframe')
    frame.setAttribute('aria-hidden', 'true')
    frame.style.cssText = 'position:fixed;right:0;bottom:0;width:0;height:0;border:0'
    document.body.appendChild(frame)
    const cleanup = () => { try { frame.remove() } catch {  } }
    const win = frame.contentWindow
    if (!win) {
      cleanup()
      toast('当前浏览器不支持内嵌打印，请改用「打印当前页」', 'warning')
      return
    }
    const doc = win.document
    doc.open()
    doc.write(text)
    doc.close()
    setTimeout(() => {
      try { win.focus(); win.print() } catch { toast('打印被浏览器拦截，请改用「打印当前页」', 'warning') }
      setTimeout(cleanup, 1000)
    }, 300)
  }).catch((e: any) => toast(errMessage(e, '报表打印失败'), 'error'))

  const handlePrintPage = () => {
    const cleanup = () => document.body.classList.remove('print-report')
    window.addEventListener('afterprint', cleanup, { once: true })
    document.body.classList.add('print-report')
    window.print()
    cleanup()
  }

  const handleReconcile = () => {
    if (!range.from || !range.to) {
      toast('请先选择对账的开始和结束日期', 'warning')
      return
    }
    reconcileAct.run(async () => {
      const res: any = await reportApi.reconcile(range.from, range.to)
      setReconcile(res.data)
      toast('对账完成', 'success')
    }).catch((e: any) => toast(errMessage(e, '对账失败'), 'error'))
  }

  const handleRetryAll = () => reloadAct.run(async () => {
    load(range)
    await loadDrill(dim, range)
    await Promise.all([loadVehStats(range, vehFilter), loadMaintStats(range)])
    toast('报表数据已刷新', 'success')
  })

  if (loading) return <div className="loading-line"><Icon name="refresh" size={18} />报表数据加载中…</div>
  if (loadError) return (
    <div className="card">
      <div className="card-title"><Icon name="error" size={16} chip />报表数据加载失败</div>
      <BlockState loading={false} error={loadError} empty={false} emptyText="" height={180}
        onRetry={handleRetryAll} retrying={reloadAct.pending} />
    </div>
  )
  if (!dashboard) return (
    <div className="card">
      <div className="card-title"><Icon name="reports" size={16} chip />统计报表</div>
      <BlockState loading={false} error={null} empty emptyText="当前条件下暂无可用报表数据" height={180}
        onRetry={handleRetryAll} retrying={reloadAct.pending} />
    </div>
  )

  const rangeText = hasRange
    ? `${range.from || '最早'} ~ ${range.to || '至今'}`
    : '全部（累计口径）'
  const trendTitle = hasRange ? '净营收趋势（所选区间）' : '近 7 日净营收趋势'
  const trendCardTitle = isFinance ? trendTitle : (hasRange ? '订单趋势（所选区间）' : '近 7 日订单趋势')

  const revenueOption = {
    grid: { left: 48, right: 24, top: 24, bottom: 36 },
    tooltip: {
      trigger: 'axis', valueFormatter: (v: number) => `¥${Number(v).toFixed(2)}`,
      backgroundColor: tc.tooltipBg, borderColor: tc.tooltipBorder, textStyle: { color: tc.tooltipText },
    },
    xAxis: {
      type: 'category',
      data: Object.keys(dashboard.monthlyRevenue || {}),
      axisLine: { lineStyle: { color: tc.axisLine } },
      axisLabel: { color: tc.axisLabel },
    },
    yAxis: {
      type: 'value', name: '元', nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } }, axisLabel: { color: tc.axisLabel },
    },
    series: [{
      type: 'bar',
      data: Object.values(dashboard.monthlyRevenue || {}),
      barWidth: '46%',
      itemStyle: {
        borderRadius: [8, 8, 0, 0],
        color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: '#f87171' }, { offset: 1, color: '#b91c1c' }] },
      },
    }],
  }

  const statusData = Object.entries(dashboard.vehicleStatusStats || {})
  const PIE_COLORS = ['#dc2626', '#ea580c', '#f59e0b', '#16a34a', '#0891b2', '#94a3b8']

  const orderTrendOption = {
    grid: { left: 48, right: 24, top: 24, bottom: 36 },
    tooltip: {
      trigger: 'axis', valueFormatter: (v: number) => `${Number(v)} 单`,
      backgroundColor: tc.tooltipBg, borderColor: tc.tooltipBorder, textStyle: { color: tc.tooltipText },
    },
    xAxis: {
      type: 'category', data: Object.keys(dashboard.orderTrend || {}),
      axisLine: { lineStyle: { color: tc.axisLine } }, axisLabel: { color: tc.axisLabel },
    },
    yAxis: {
      type: 'value', name: '单', minInterval: 1, nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } }, axisLabel: { color: tc.axisLabel },
    },
    series: [{
      type: 'line', smooth: true, symbolSize: 7,
      data: Object.values(dashboard.orderTrend || {}),
      lineStyle: { width: 3, color: '#0891b2' },
      itemStyle: { color: '#0891b2', borderColor: tc.gap, borderWidth: 2 },
      areaStyle: {
        color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(8,145,178,0.26)' }, { offset: 1, color: 'rgba(8,145,178,0.02)' }] },
      },
    }],
  }
  const serviceOption = {
    tooltip: {
      trigger: 'item',
      backgroundColor: tc.tooltipBg, borderColor: tc.tooltipBorder, textStyle: { color: tc.tooltipText },
    },
    legend: { bottom: 0, icon: 'circle', textStyle: { color: tc.pieText } },
    series: [{
      type: 'pie', radius: ['52%', '76%'], center: ['50%', '44%'],
      itemStyle: { borderRadius: 8, borderColor: tc.gap, borderWidth: 3 },
      label: { show: false },
      data: statusData.map(([name, value]) => ({ name, value })),
      color: PIE_COLORS,
    }],
  }

  const operationCards = [
    { label: '车辆使用率', value: `${dashboard.vehicleUsageRate ?? 0}%`, icon: 'vehicles' as const, tone: 'emerald', hint: `${dashboard.rentedVehicleCount ?? 0}/${dashboard.totalVehicleCount ?? 0} 台被租出` },
    { label: '单台车平均产出', value: `¥${(dashboard.revenuePerVehicle ?? 0).toFixed(2)}`, icon: 'reports' as const, tone: 'indigo', hint: '区间营收 ÷ 车辆总数' },
    { label: '平均租期', value: `${dashboard.avgRentHours ?? 0} 小时`, icon: 'clock' as const, tone: 'sky', hint: '区间内订单平均时长' },
    { label: '订单取消率', value: `${dashboard.cancelRate ?? 0}%`, icon: 'error' as const, tone: 'rose', hint: '已取消 ÷ 区间订单' },
  ]

  const financeCards = [
    { label: hasRange ? '区间净营收' : '累计净营收', value: money(dashboard.totalRevenue), icon: 'settlements' as const, tone: 'indigo', hint: '实收流水 − 退款（净额）' },
    { label: hasRange ? '区间订单' : '累计订单', value: dashboard.totalOrders ?? 0, icon: 'orders' as const, tone: 'sky', hint: '区间内新建订单' },
    { label: '维保总费用', value: money(dashboard.totalMaintenanceFee), icon: 'maintenance' as const, tone: 'amber', hint: '已完工工单支出' },
    { label: '客户总数', value: dashboard.totalCustomers ?? 0, icon: 'customers' as const, tone: 'violet', hint: '建档客户数' },
  ]

  const cards = isFinance ? financeCards : operationCards

  const maintTrendOption = {
    grid: { left: 48, right: 24, top: 24, bottom: 32 },
    tooltip: {
      trigger: 'axis', valueFormatter: (v: number) => `¥${Number(v).toFixed(2)}`,
      backgroundColor: tc.tooltipBg, borderColor: tc.tooltipBorder, textStyle: { color: tc.tooltipText },
    },
    xAxis: {
      type: 'category',
      data: Object.keys(maintStats?.monthlyFee || {}),
      axisLine: { lineStyle: { color: tc.axisLine } },
      axisLabel: { color: tc.axisLabel },
    },
    yAxis: {
      type: 'value', name: '元', nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } }, axisLabel: { color: tc.axisLabel },
    },
    series: [{
      type: 'line', smooth: true, symbolSize: 7,
      data: Object.values(maintStats?.monthlyFee || {}),
      lineStyle: { width: 3, color: '#d97706' },
      itemStyle: { color: '#d97706', borderColor: tc.gap, borderWidth: 2 },
      areaStyle: {
        color: { type: 'linear', x: 0, y: 0, x2: 0, y2: 1, colorStops: [{ offset: 0, color: 'rgba(217,119,6,0.26)' }, { offset: 1, color: 'rgba(217,119,6,0.02)' }] },
      },
    }],
  }

  const vehRows: any[] = vehStats?.rows || []
  const faultRows: any[] = maintStats?.faultTypes || []
  const rankRows: any[] = maintStats?.topVehicles || []
  const damageMonthly: any[] = damageStats?.monthly || []
  const damageOption = {
    grid: { left: 52, right: 24, top: 30, bottom: 32 },
    tooltip: {
      trigger: 'axis', valueFormatter: (v: number) => `¥${Number(v).toFixed(2)}`,
      backgroundColor: tc.tooltipBg, borderColor: tc.tooltipBorder, textStyle: { color: tc.tooltipText },
    },
    legend: { data: ['损坏赔付收入', '维修成本'], textStyle: { color: tc.axisLabel }, top: 0 },
    xAxis: {
      type: 'category', data: damageMonthly.map(m => m.month),
      axisLine: { lineStyle: { color: tc.axisLine } }, axisLabel: { color: tc.axisLabel },
    },
    yAxis: {
      type: 'value', name: '元', nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } }, axisLabel: { color: tc.axisLabel },
    },
    series: [
      { name: '损坏赔付收入', type: 'bar', barMaxWidth: 22, itemStyle: { color: '#2563eb', borderRadius: [3, 3, 0, 0] }, data: damageMonthly.map(m => m.damageIncome) },
      { name: '维修成本', type: 'bar', barMaxWidth: 22, itemStyle: { color: '#d97706', borderRadius: [3, 3, 0, 0] }, data: damageMonthly.map(m => m.repairCost) },
    ],
  }

  const drillRows: any[] = drill?.rows || []
  const drillCols: string[] = drill?.columns || []

  const renderDrillCell = (r: any, col: string) => {
    if (col === '订单号') return <td className="mono">{r.key}</td>
    if (col.includes('/')) return <td>{r.ext || '—'}</td>
    if (col === '占比') return <td className="num">{r.share}%</td>
    if (col === '关联订单' || col === '支付笔数') return <td className="num">{col === '关联订单' ? r.orderCount : r.payCount}</td>
    if (col.includes('租金')) return <td className="num">{money(r.rent)}</td>
    if (col.includes('押金')) return <td className="num">{money(r.deposit)}</td>
    if (col === '实收') return <td className="num">{money(r.received)}</td>
    if (col === '退款') return <td className="num">{money(r.refund)}</td>
    if (col === '净额') return <td className="num" style={{ fontWeight: 600 }}>{money(r.net)}</td>
    if (col === '月份' || col === '日期') return <td className="mono">{r.key}</td>
    if (col === '收单渠道') return <td>{r.label}</td>
    return <td>{r.label ?? '—'}</td>
  }

  return (
    <div>
      {}
      <div className="print-header">
        <div className="print-header-title">电动车出租店出租管理系统 — 统计报表（{isFinance ? '财务口径' : '管理员运营口径'}）</div>
        <div className="print-header-meta">统计区间：{rangeText} ｜ 打印时间：{fmtDT(new Date().toISOString())}</div>
      </div>
      <div className="card-title">
        <Icon name="reports" size={18} chip />经营概览
        <div className="toolbar-actions" style={{ marginLeft: 'auto' }}>
          <button className="btn-sm btn-sm-default btn-icon-sm" onClick={handleRetryAll} disabled={reloadAct.pending}>
            <Icon name="refresh" size={14} /><span className="btn-label">{reloadAct.pending ? '刷新中…' : '刷新'}</span>
          </button>
          {}
          {isFinance && (
            <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={handleExport} disabled={exportAct.pending}>
              <Icon name="download" size={14} color="#fff" /><span className="btn-label">{exportAct.pending ? '导出中…' : '导出营收报表'}</span>
            </button>
          )}
          <OverflowMenu
            items={[
              { key: 'print', label: printAct.pending ? '生成中…' : '打印报表（标准版）', icon: 'print', disabled: printAct.pending, onClick: handlePrintStandard },
              { key: 'print-page', label: '打印当前页', icon: 'print', onClick: handlePrintPage },
              ...(isFinance
                ? [{
                    key: 'reconcile',
                    label: reconcileAct.pending ? '对账中…' : '财务对账',
                    icon: 'settlements' as const,
                    disabled: reconcileAct.pending,
                    onClick: handleReconcile,
                  }]
                : []),
            ] as OverflowItem[]}
          />
        </div>
      </div>

      {}
      <div className="callout callout-info">
        <Icon name="info" size={18} chip />
        <span>
          当前为<strong>{isFinance ? '财务' : '管理员'}</strong>口径。
          {isFinance
            ? '财务具有最大的报表查看范围：资金指标（营收 / 维保费用 / 客户数）与运营指标（使用率 / 租期 / 取消率）均可见，并可下钻到「时间 / 订单 / 商户」三个维度查看逐笔明细，支持财务对账与营收导出。'
            : '管理员关注车队周转与订单效率（使用率 / 平均租期 / 取消率等运营指标）。营收、逐笔资金明细、对账与支付流水属资金口径，由财务查看，此处不展示。'}
        </span>
      </div>

      {}
      <div className="card filter-card">
        <div className="card-title"><Icon name="reports" size={16} chip />统计时间段</div>
        <div className="filter-row">
          <label className="field-inline field-date-inline">
            <span>统计时间段</span>
            <DateRangeCalendar
              start={draft.from}
              end={draft.to}
              placeholder="选择统计区间"
              onChange={(s, e) => setDraft(d => ({ ...d, from: s, to: e }))}
            />
          </label>
          <button className="btn-sm btn-sm-primary" onClick={() => applyRange(draft)} title="查询">
            <Icon name="search" size={14} /><span className="btn-label">查询</span>
          </button>
          <button className="btn-sm btn-sm-default" title="重置为近 30 天"
            onClick={() => { const d = makeDefaultRange(); setDraft(d); setRange(d) }}>
            <Icon name="refresh" size={14} /><span className="btn-label">重置为近 30 天</span>
          </button>
        </div>
        <div className="filter-presets">
          {PRESETS.map(p => {
            const r = p.make()
            const active = hasRange ? range.from === r.from && range.to === r.to : p.key === 'all'
            return (
              <button key={p.key} className={`chip-btn${active ? ' chip-btn-active' : ''}`} onClick={() => applyRange(r)}>
                {p.label}
              </button>
            )
          })}
          <span className="filter-hint">当前区间：{rangeText}</span>
        </div>
      </div>

      <div className="stats-grid">
        {cards.map(c => (
          <div key={c.label} className={`stat-card tone-${c.tone}`}>
            <div className="label">{c.label}</div>
            <div className="value">{c.value}</div>
            {c.hint && <div className="hint">{c.hint}</div>}
            <div className="icon-bg"><Icon name={c.icon} size={24} chip /></div>
          </div>
        ))}
      </div>

      {
}
      {isFinance && reconcile && (
        <div className="card">
          <div className="card-title">
            <Icon name="settlements" size={16} chip />财务对账结果
            <span className="card-title-count">{reconcile.startDate} ~ {reconcile.endDate}</span>
            <span className={`status-tag ${reconcile.isBalanced ? 'status-success' : 'status-danger'}`}>
              {reconcile.isBalanced ? '账目平衡' : '存在差额'}
            </span>
          </div>
          <div className="stats-grid">
            <div className="stat-card tone-indigo"><div className="label">应收（租金+押金）</div><div className="value">{money(reconcile.expectedTotal)}</div></div>
            <div className="stat-card tone-sky"><div className="label">实收（支付记录）</div><div className="value">{money(reconcile.actualReceived)}</div></div>
            <div className="stat-card tone-amber"><div className="label">退款总额</div><div className="value">{money(reconcile.totalRefund)}</div></div>
            <div className="stat-card tone-emerald"><div className="label">净收入</div><div className="value">{money(reconcile.netIncome)}</div></div>
          </div>
          <div className="table-wrap" style={{ marginTop: 16 }}>
            <table className="data-table">
              <thead>
                <tr>
                  <th>订单数</th><th>已支付笔数</th><th>结算笔数</th>
                  <th className="num">应收租金</th><th className="num">应收押金</th>
                  <th className="num">补缴金额</th><th className="num">对账差异</th><th>备注</th>
                </tr>
              </thead>
              <tbody>
                <tr>
                  <td>{reconcile.orderCount}</td>
                  <td>{reconcile.paidCount}</td>
                  <td>{reconcile.settleCount}</td>
                  <td className="num">{money(reconcile.expectedRent)}</td>
                  <td className="num">{money(reconcile.expectedDeposit)}</td>
                  <td className="num">{money(reconcile.totalSupplement)}</td>
                  <td className="num">
                    <span style={{ color: Math.abs(Number(reconcile.difference)) < 0.01 ? 'var(--success-text)' : 'var(--danger-text)', fontWeight: 600 }}>
                      {money(reconcile.difference)}
                    </span>
                  </td>
                  <td>{reconcile.remark}</td>
                </tr>
              </tbody>
            </table>
          </div>

          {
}
          {(reconcile.channels?.length ?? 0) > 0 && (
            <div className="table-wrap" style={{ marginTop: 16 }}>
              <table className="data-table">
                <thead>
                  <tr>
                    <th>收款渠道</th>
                    <th className="num">系统收款</th>
                    <th className="num">渠道流水</th>
                    <th className="num">退款</th>
                    <th className="num">净收款</th>
                    <th className="num">差异</th>
                    <th>说明</th>
                  </tr>
                </thead>
                <tbody>
                  {reconcile.channels.map((c: any) => {
                    const diff = Number(c.difference ?? 0)
                    return (
                      <tr key={c.channel}>
                        <td>{c.channel}{c.isElectronic ? '' : <span style={{ color: 'var(--text-muted)', marginLeft: 4 }}>（线下）</span>}</td>
                        <td className="num">{money(c.systemAmount)}<span style={{ color: 'var(--text-muted)', marginLeft: 4 }}>{c.systemCount} 笔</span></td>
                        <td className="num">{money(c.flowAmount)}<span style={{ color: 'var(--text-muted)', marginLeft: 4 }}>{c.flowCount} 笔</span></td>
                        <td className="num">{money(c.refundAmount)}</td>
                        <td className="num">{money(c.netAmount)}</td>
                        <td className="num">
                          <span style={{ color: Math.abs(diff) < 0.01 ? 'var(--success-text)' : 'var(--danger-text)', fontWeight: 600 }}>
                            {c.isElectronic ? money(diff) : '—'}
                          </span>
                        </td>
                        <td>{c.note}</td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}

          {
}
          <div className="table-wrap" style={{ marginTop: 16 }}>
            <table className="data-table">
              <thead>
                <tr>
                  <th>异常类型</th>
                  <th>订单号</th>
                  <th>渠道</th>
                  <th className="num">系统金额</th>
                  <th className="num">应有金额</th>
                  <th>说明</th>
                </tr>
              </thead>
              <tbody>
                {(reconcile.issues ?? []).length === 0 ? (
                  <tr>
                    <td colSpan={6} style={{ color: 'var(--success-text)', textAlign: 'center' }}>
                      未发现凭据或金额异常
                    </td>
                  </tr>
                ) : (reconcile.issues as any[]).slice(0, 50).map((it, idx) => (
                  <tr key={`${it.kind}-${it.orderNo}-${idx}`}>
                    <td><span className="status-tag status-warning">{it.kind}</span></td>
                    <td>{it.orderNo}</td>
                    <td>{it.channel}</td>
                    <td className="num">{money(it.amount)}</td>
                    <td className="num">{Number(it.expected ?? 0) > 0 ? money(it.expected) : '—'}</td>
                    <td>{it.detail}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {(reconcile.issues?.length ?? 0) > 50 && (
              <div style={{ padding: '8px 12px', color: 'var(--text-muted)' }}>
                仅展示前 50 条，共 {reconcile.issues.length} 条异常；请缩小日期范围后复查。
              </div>
            )}
          </div>
        </div>
      )}

      {}
      {isFinance && (
        <div className="card">
          <div className="card-title">
            <Icon name="vehicles" size={16} chip />运营效率明细
            <span className="card-title-count">财务附加口径</span>
          </div>
          <div className="stats-grid">
            {operationCards.map(c => (
              <div key={c.label} className={`stat-card tone-${c.tone}`}>
                <div className="label">{c.label}</div>
                <div className="value">{c.value}</div>
                <div className="hint">{c.hint}</div>
                <div className="icon-bg"><Icon name={c.icon} size={24} chip /></div>
              </div>
            ))}
          </div>
        </div>
      )}

      {
}
      <div className="dash-layout">
        <div className="dash-primary">
          <div className="card">
            <div className="card-title"><Icon name="reports" size={16} chip />{trendCardTitle}</div>
            <div className="chart-container">
              <ReactEChartsCore echarts={echarts} option={isFinance ? revenueOption : orderTrendOption} style={{ height: '100%' }} />
            </div>
          </div>
          {}
          {isFinance && (
            <div className="card">
              <div className="card-title"><Icon name="orders" size={16} chip />订单趋势</div>
              <div className="chart-container"><ReactEChartsCore echarts={echarts} option={orderTrendOption} style={{ height: '100%' }} /></div>
            </div>
          )}
        </div>
        <div className="dash-secondary">
          <div className="card">
            <div className="card-title">
              <Icon name="vehicles" size={16} chip />车辆状态构成（存量）
            </div>
            {statusData.length === 0
              ? <div className="empty"><Icon name="empty" size={36} chip /><div>暂无车辆数据</div></div>
              : <div className="chart-container"><ReactEChartsCore echarts={echarts} option={serviceOption} style={{ height: '100%' }} /></div>}
          </div>
        </div>
      </div>

      {}
      <div className="card">
        <div className="card-title">
          <Icon name="vehicles" size={16} chip />车辆运营统计
          <span className="card-title-count">{rangeText}</span>
          <div className="card-title-actions">
            <button className="card-title-action" onClick={() => loadVehStats(range, vehFilter)} disabled={vehLoading}>
              <Icon name="refresh" size={14} />{vehLoading ? '加载中…' : '刷新'}
            </button>
          </div>
        </div>
        <div className="field-hint" style={{ marginBottom: 10 }}>
          按营收降序排列：越靠前越是高价值车辆；订单数为 0 的是这段区间里闲置没出过车的。
        </div>
        {
}
        <div className="toolbar">
          <div className="search-box">
            <input
              value={vehDraft.keyword}
              placeholder="搜索车辆编号 / 品牌"
              onChange={e => setVehDraft({ ...vehDraft, keyword: e.target.value })}
              onKeyDown={e => { if (e.key === 'Enter') setVehFilter(vehDraft) }}
            />
            <select value={vehDraft.status} onChange={e => setVehDraft({ ...vehDraft, status: e.target.value })}>
              <option value="">全部状态</option>
              <option value="空闲">空闲</option>
              <option value="在租">在租</option>
              <option value="维保">维保</option>
              <option value="报废">报废</option>
            </select>
            <button className="btn-sm btn-sm-primary" onClick={() => setVehFilter(vehDraft)}>
              <Icon name="search" size={14} color="#fff" />查询
            </button>
            {(vehDraft.keyword || vehDraft.status) && (
              <button className="btn-sm btn-sm-default" onClick={() => {
                const empty = { keyword: '', status: '' }
                setVehDraft(empty)
                setVehFilter(empty)
              }}>
                <Icon name="refresh" size={14} />重置
              </button>
            )}
          </div>
        </div>

        {
}
        <div className="dash-layout dash-layout--wide">
          <div className="dash-primary">
            <BlockState loading={vehLoading} error={vehError}
              empty={!vehLoading && !vehError && vehRows.length === 0}
              emptyText="当前筛选条件下没有车辆数据"
              onRetry={() => loadVehStats(range, vehFilter)} height={140} />

            {!vehLoading && !vehError && vehRows.length > 0 && (
              <div className="table-wrap">
                <table className="data-table report-veh-table">
                  <thead>
                    <tr>
                      <th>车辆编号</th><th>品牌</th><th>状态</th>
                      <th className="num">订单数</th><th className="num">累计时长(h)</th><th className="num">累计营收</th>
                      <th className="num">维保次数</th><th className="num">维保费用</th><th>最近租赁</th>
                    </tr>
                  </thead>
                  <tbody>
                    {vehRows.slice(0, 50).map((v: any) => (
                      <tr key={v.vehicleId}>
                        <td className="mono">{v.vehicleNo}</td>
                        <td>{v.brand || '—'}</td>
                        <td><span className={`status-tag ${VEHICLE_BADGE[v.vehicleStatus] || 'status-default'}`}>{v.vehicleStatus}</span></td>
                        <td className="num">{v.orderCount}</td>
                        <td className="num">{v.rentHours}</td>
                        <td className="num">{money(v.revenue)}</td>
                        <td className="num">{v.maintenanceCount}</td>
                        <td className="num">{money(v.maintenanceFee)}</td>
                        <td className="cell-time">{v.lastRentTime || '—'}</td>
                      </tr>
                    ))}
                  </tbody>
                </table>
                {vehRows.length > 50 && (
                  <div className="field-hint" style={{ marginTop: 8 }}>仅显示前 50 台，共 {vehRows.length} 台；用上方筛选缩小范围可看全。</div>
                )}
              </div>
            )}
          </div>

          <div className="dash-secondary">
            {vehStats && (
              <div className="stats-grid stats-rail">
                <div className="stat-card tone-sky"><div className="label">车辆数</div><div className="value">{vehStats.totalVehicles}</div><div className="hint">其中闲置 {vehStats.idleVehicles} 台</div></div>
                <div className="stat-card tone-indigo"><div className="label">累计净营收</div><div className="value">{money(vehStats.totalRevenue)}</div><div className="hint">实收流水 − 退款（净额）</div></div>
                <div className="stat-card tone-emerald"><div className="label">累计租赁时长</div><div className="value">{vehStats.totalRentHours} h</div></div>
                <div className="stat-card tone-amber"><div className="label">维保费用</div><div className="value">{money(vehStats.totalMaintenanceFee)}</div><div className="hint">{vehStats.totalMaintenanceCount} 次工单</div></div>
              </div>
            )}
          </div>
        </div>
      </div>

      {}
      <div className="card">
        <div className="card-title">
          <Icon name="maintenance" size={16} chip />维保费用统计
          <span className="card-title-count">{rangeText}</span>
          <div className="card-title-actions">
            <button className="card-title-action" onClick={() => loadMaintStats(range)} disabled={maintLoading}>
              <Icon name="refresh" size={14} />{maintLoading ? '加载中…' : '刷新'}
            </button>
          </div>
        </div>

        <BlockState loading={maintLoading} error={maintError}
          empty={!maintLoading && !maintError && !maintStats}
          emptyText="该区间内暂无维保数据"
          onRetry={() => loadMaintStats(range)} height={140} />

        {!maintLoading && !maintError && maintStats && (
          <>
            {
}
            <div className="dash-layout">
              <div className="dash-primary">
                <div className="chart-container">
                  <ReactEChartsCore echarts={echarts} option={maintTrendOption} style={{ height: '100%' }} />
                </div>
              </div>
              <div className="dash-secondary">
                <div className="stats-grid stats-rail">
                  <div className="stat-card tone-amber"><div className="label">维保总费用</div><div className="value">{money(maintStats.totalFee)}</div><div className="hint">已完工工单支出</div></div>
                  <div className="stat-card tone-sky"><div className="label">工单总数</div><div className="value">{maintStats.totalCount}</div><div className="hint">含未完工</div></div>
                </div>
              </div>
            </div>

            <div className="dash-layout" style={{ marginTop: 16 }}>
              <div className="dash-primary">
                <div className="card-title" style={{ marginBottom: 8 }}>故障类型费用分布</div>
                {faultRows.length === 0
                  ? <div className="empty"><Icon name="empty" size={34} chip /><div>该区间内暂无工单</div></div>
                  : (
                    <div className="table-wrap">
                      <table className="data-table">
                        <thead><tr><th>故障类型</th><th className="num">工单数</th><th className="num">费用</th><th className="num">费用占比</th></tr></thead>
                        <tbody>
                          {faultRows.map((f: any) => (
                            <tr key={f.faultType}>
                              <td>{f.faultType}</td>
                              <td className="num">{f.count}</td>
                              <td className="num">{money(f.fee)}</td>
                              <td className="num">{f.share}%</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
              </div>
              <div className="dash-secondary">
                <div className="card-title" style={{ marginBottom: 8 }}>单台车辆维保费用排行</div>
                {rankRows.length === 0
                  ? <div className="empty"><Icon name="empty" size={34} chip /><div>该区间内暂无工单</div></div>
                  : (
                    <div className="table-wrap">
                      <table className="data-table">
                        <thead><tr><th>车辆编号</th><th>品牌</th><th className="num">工单数</th><th className="num">费用</th></tr></thead>
                        <tbody>
                          {rankRows.map((r: any) => (
                            <tr key={r.vehicleId}>
                              <td className="mono">{r.vehicleNo}</td>
                              <td>{r.brand || '—'}</td>
                              <td className="num">{r.count}</td>
                              <td className="num">{money(r.fee)}</td>
                            </tr>
                          ))}
                        </tbody>
                      </table>
                    </div>
                  )}
              </div>
            </div>
          </>
        )}
      </div>

      {}
      <div className="card">
        <div className="card-title">
          <Icon name="maintenance" size={16} chip />赔付与维修成本对照
          <span className="card-title-count">{rangeText}</span>
          <div className="card-title-actions">
            <button className="card-title-action" onClick={() => loadDamageStats(range)} disabled={damageLoading}>
              <Icon name="refresh" size={14} />{damageLoading ? '加载中…' : '刷新'}
            </button>
          </div>
        </div>

        <BlockState loading={damageLoading} error={damageError}
          empty={!damageLoading && !damageError && !damageStats}
          emptyText="该区间内暂无损坏赔付与维修数据"
          onRetry={() => loadDamageStats(range)} height={140} />

        {!damageLoading && !damageError && damageStats && (
          <>
            <div className="dash-layout">
              <div className="dash-primary">
                <div className="chart-container">
                  <ReactEChartsCore echarts={echarts} option={damageOption} style={{ height: '100%' }} />
                </div>
              </div>
              <div className="dash-secondary">
                <div className="stats-grid stats-rail">
                  <div className="stat-card tone-sky">
                    <div className="label">损坏赔付收入</div>
                    <div className="value">{money(damageStats.damageIncome)}</div>
                    <div className="hint">{damageStats.damageSettleCount} 笔结算单</div>
                  </div>
                  <div className="stat-card tone-amber">
                    <div className="label">维修成本</div>
                    <div className="value">{money(damageStats.repairCost)}</div>
                    <div className="hint">{damageStats.repairOrderCount} 张归还损坏工单</div>
                  </div>
                  <div className={`stat-card ${Number(damageStats.gap) < 0 ? 'tone-rose' : 'tone-emerald'}`}>
                    <div className="label">{Number(damageStats.gap) < 0 ? '赔付缺口' : '结余'}</div>
                    <div className="value">{money(Math.abs(Number(damageStats.gap || 0)))}</div>
                    <div className="hint">
                      成本覆盖率 {damageStats.coverage}%
                      {Number(damageStats.gap) < 0 ? ' · 赔付不足以覆盖维修' : ' · 赔付可覆盖维修'}
                    </div>
                  </div>
                </div>
              </div>
            </div>

            {damageMonthly.length === 0
              ? <div className="empty" style={{ marginTop: 12 }}><Icon name="empty" size={34} chip /><div>该区间内没有赔付或维修记录</div></div>
              : (
                <div className="table-wrap" style={{ marginTop: 16 }}>
                  <table className="data-table">
                    <thead>
                      <tr><th>月份</th><th className="num">损坏赔付收入</th><th className="num">维修成本</th><th className="num">差额</th></tr>
                    </thead>
                    <tbody>
                      {damageMonthly.map((m: any) => (
                        <tr key={m.month}>
                          <td>{m.month}</td>
                          <td className="num">{money(m.damageIncome)}</td>
                          <td className="num">{money(m.repairCost)}</td>
                          <td className="num" style={{ color: Number(m.gap) < 0 ? 'var(--danger, #C0392B)' : undefined }}>
                            {Number(m.gap) < 0 ? `-${money(Math.abs(Number(m.gap)))}` : money(m.gap)}
                          </td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
            <div className="field-hint" style={{ marginTop: 8 }}>
              口径：赔付取结算单上的损坏费（按结算时间）；成本只认「归还损坏」类工单的实际维修费（按完工时间）。
              差值为负说明该月收到的赔偿不够修车，需要调整定损标准或押金策略。
            </div>
          </>
        )}
      </div>

      {}
      {isFinance && (
      <div className="card">
        <div className="card-title">
          <Icon name="settlements" size={16} chip />财务下钻明细
          <span className="card-title-count">{drill?.dimensionName || '按时间'} · {rangeText}</span>
          <div className="card-title-actions">
            {DIMS.map(d => (
              <button
                key={d.key}
                className={`chip-btn${dim === d.key ? ' chip-btn-active' : ''}`}
                onClick={() => drillAct.run(async () => { setDim(d.key) })}
                disabled={drillLoading}
              >
                {d.label}
              </button>
            ))}
            <button
              className="card-title-action"
              onClick={() => drillAct.run(async () => { await loadDrill(dim, range); toast('下钻数据已刷新', 'success') })}
              disabled={drillLoading || drillAct.pending}
            >
              <Icon name={drillLoading ? 'refresh' : 'refresh'} size={14} />
              {drillLoading ? '加载中…' : '刷新下钻'}
            </button>
          </div>
        </div>
        <div className="field-hint" style={{ marginBottom: 10 }}>
          {DIMS.find(d => d.key === dim)?.hint}
        </div>

        {drill && (
          <div className="stats-grid stats-grid--5" style={{ marginBottom: 14 }}>
            <div className="stat-card tone-indigo"><div className="label">应收租金</div><div className="value">{money(drill.totalRent)}</div></div>
            <div className="stat-card tone-sky"><div className="label">应收押金</div><div className="value">{money(drill.totalDeposit)}</div></div>
            <div className="stat-card tone-emerald"><div className="label">实收</div><div className="value">{money(drill.totalReceived)}</div></div>
            <div className="stat-card tone-amber"><div className="label">退款</div><div className="value">{money(drill.totalRefund)}</div></div>
            <div className="stat-card tone-violet"><div className="label">净额</div><div className="value">{money(drill.netIncome)}</div></div>
          </div>
        )}

        <BlockState
          loading={drillLoading}
          error={drillError}
          empty={!drillLoading && !drillError && drillRows.length === 0}
          emptyText="该区间、该维度下暂无可下钻的数据"
          onRetry={() => loadDrill(dim, range)}
          height={140}
        />

        {!drillLoading && !drillError && drillRows.length > 0 && (
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>{drillCols.map(c => <th key={c}>{c}</th>)}</tr>
              </thead>
              <tbody>
                {drillRows.slice(0, 50).map((r: any, i: number) => (
                  <tr key={`${r.key}-${i}`}>{drillCols.map(c => renderDrillCell(r, c))}</tr>
                ))}
              </tbody>
            </table>
            {drillRows.length > 50 && (
              <div className="field-hint" style={{ marginTop: 8 }}>仅显示前 50 行，共 {drillRows.length} 行；缩小统计区间可查看完整明细。</div>
            )}
          </div>
        )}
      </div>
      )}

      {}
      {isFinance && (
      <div className="card">
        <div className="card-title">
          <Icon name="settlements" size={16} chip />支付流水明细
          <span className="card-title-count">
            {hasRange ? `区间内共 ${paymentTotal} 笔，当前页 ${payments.length} 笔` : `共 ${paymentTotal} 笔，当前页 ${payments.length} 笔`}
          </span>
        </div>
        <div className="table-wrap">
          <table className="data-table">
            <thead>
              <tr>
                <th>支付ID</th><th>订单号</th><th>客户</th><th className="num">金额</th><th>方式</th>
                <th>状态</th><th className="num">退款</th><th>交易号</th><th>时间</th><th>操作</th>
              </tr>
            </thead>
            <tbody>
              {payments.map((p: any) => (
                <tr key={p.payId}>
                  <td className="mono">{p.payId}</td>
                  <td className="mono">{p.orderNo || '—'}</td>
                  <td>{p.customerName || '—'}</td>
                  <td className="num">{money(p.payAmount)}</td>
                  <td>{p.payType}</td>
                  <td><span className={`status-tag ${PAYMENT_BADGE[p.payStatus] || 'status-warning'}`}>{p.payStatus}</span></td>
                  <td className="num">{money(p.refundAmount)}</td>
                  <td className="mono">{p.transactionNo || '—'}</td>
                  <td className="cell-time">{fmtDT(p.payTime)}</td>
                  <td>
                    <RowActions
                      items={(Number(p.payAmount) || 0) - (Number(p.refundAmount) || 0) > 0
                        ? [{
                            key: 'refund',
                            label: '退款',
                            tone: 'danger' as const,
                            disabled: refundAct.pending,
                            onClick: () => handleRefund(p),
                          }]
                        : []}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
        {payments.length === 0 && (
          <div className="empty"><Icon name="empty" size={40} chip />
            <div>{hasRange ? '该时间段内暂无支付记录' : '暂无支付记录'}</div>
          </div>
        )}
      </div>
      )}
    </div>
  )
}
