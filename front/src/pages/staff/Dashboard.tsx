import { useEffect, useState } from 'react'
import ReactEChartsCore from 'echarts-for-react/lib/core'
import echarts, { chartTheme } from '@/utils/chart'
import { fmtD } from '@/utils/datetime'
import { useTheme } from '@/hooks/useTheme'
import { reportApi, orderApi, paymentApi, messageApi, opsApi } from '@/api'
import { useUI } from '@/components/UIProvider'
import { useNavigate } from 'react-router-dom'
import { useAuth, ROLE } from '@/hooks/useAuth'
import { canAccess } from '@/permissions'
import Icon, { type IconName } from '@/components/Icon'
import type { DashboardStats, NotificationItem } from '@/types'
import { ForecastPanel, PerformancePanel, FinanceWatchCard } from './components/OpsExtAssets'

interface StatCard {
  label: string
  value: string | number
  icon: IconName
  tone: string
  hint?: string
  link?: string
}

const BINDABLE_CHANNELS = ['alipay', 'wechat', 'bank']

function summarizeBalances(overview: any) {
  const items: any[] = overview?.items || []
  const okItems = items.filter(i => i?.status === 'ok' && i?.availableAmount != null)
  const total = okItems.reduce((s, i) => s + Number(i.availableAmount || 0), 0)
  const failed = items.filter(i => i?.status !== 'ok')
  const channels = items.map((i: any) => {
    const ok = i?.status === 'ok' && i?.availableAmount != null
    const status: string = i?.status || ''
    return {
      key: i?.channel || i?.channelName || 'unknown',
      name: i?.channelName || '未知渠道',
      amount: Number(i?.availableAmount || 0),
      ok,
      label: ok ? '' : status === 'not_configured' ? '未配置' : status === 'timeout' ? '查询超时' : '未计入',
      message: i?.message || '未返回原因',
    }
  })
  return {
    total,
    okCount: okItems.length,
    total_channel: items.length,
    failedNames: failed.map(i => i?.channelName).filter(Boolean),
    failedReasons: failed.map((i: any) => `${i?.channelName}：${i?.message || '未返回原因'}`),
    channels,
  }
}

function fmtMoney(v: number) {
  return v.toLocaleString('zh-CN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })
}

export default function Dashboard() {
  const { toast } = useUI()
  const { theme } = useTheme()
  const tc = chartTheme(theme)
  const navigate = useNavigate()
  const [stats, setStats] = useState<DashboardStats | null>(null)
  const [notifications, setNotifications] = useState<NotificationItem[]>([])
  const [recentOrders, setRecentOrders] = useState<any[]>([])
  const [loading, setLoading] = useState(true)
  const [opsByKind, setOpsByKind] = useState<Record<string, number>>({})

  const [balanceBusy, setBalanceBusy] = useState(false)
  const [balanceSum, setBalanceSum] = useState<ReturnType<typeof summarizeBalances> | null>(null)

  const [showBind, setShowBind] = useState(false)
  const [bindForm, setBindForm] = useState({
    prodPid: '', sandboxPid: '',
    wechatMchId: '', wechatCertSerial: '', wechatPrivateKey: '',
    bankMerchantNo: '', bankGateway: '', bankSignKey: '',
  })
  const [bindSaving, setBindSaving] = useState(false)
  const [bindOpen, setBindOpen] = useState<Record<string, boolean>>({})
  const [bindChannels, setBindChannels] = useState<{ key: string; name: string; bound: boolean; detail: string }[]>([])

  const goBind = (channel: string) => {
    setShowBind(false)
    navigate(`/config?tab=pay&channel=${channel}`)
  }

  const loadBalance = async (force = false) => {
    setBalanceBusy(true)
    try {
      const res: any = await paymentApi.balances(force)
      setBalanceSum(summarizeBalances(res?.data))
    } catch {
      setBalanceSum({ total: 0, okCount: 0, total_channel: 0, failedNames: [], failedReasons: ['余额接口暂时不可用'], channels: [] })
    } finally {
      setBalanceBusy(false)
    }
  }

  const openBind = async (focus?: string, keepOpen = false) => {
    try {
      const res: any = await paymentApi.getConfig()
      const d = res?.data || {}
      setBindForm({
        prodPid: d.prodPid || '',
        sandboxPid: d.sandboxPid || '',
        wechatMchId: d.wechatMchId || '',
        wechatCertSerial: '',
        wechatPrivateKey: '',
        bankMerchantNo: d.bankMerchantNo || '',
        bankGateway: d.bankGateway || '',
        bankSignKey: '',
      })
      const channels = [
        {
          key: 'alipay',
          name: '支付宝',
          bound: !!(d.prodPid || d.sandboxPid),
          detail: d.prodPid ? `PID ${d.prodPid}` : d.sandboxPid ? `沙箱 PID ${d.sandboxPid}` : '未填写会员 ID（PID）',
        },
        {
          key: 'wechat',
          name: '微信支付',
          bound: !!(d.wechatMchId && d.wechatCertSerialMasked && d.wechatPrivateKeySet),
          detail: d.wechatMchId ? `商户号 ${d.wechatMchId}` : '未填写商户号与证书',
        },
        {
          key: 'bank',
          name: '银行卡',
          bound: !!(d.bankMerchantNo && d.bankGateway && d.bankSignKeySet),
          detail: d.bankMerchantNo ? `商户号 ${d.bankMerchantNo}` : '未填写商户号与签名密钥',
        },
      ]
      setBindChannels(channels)
      if (!keepOpen) {
        setBindOpen(Object.fromEntries(channels.map(c => [c.key, focus === c.key])))
      }
    } catch {  }
    setShowBind(true)
  }

  const saveBind = async () => {
    setBindSaving(true)
    try {
      const f = bindForm
      const payload: Record<string, unknown> = {
        prodPid: f.prodPid.trim(), sandboxPid: f.sandboxPid.trim(),
        wechatMchId: f.wechatMchId.trim(), wechatCertSerial: f.wechatCertSerial.trim(),
        bankMerchantNo: f.bankMerchantNo.trim(), bankGateway: f.bankGateway.trim(),
      }
      for (const [k, v] of [
        ['wechatPrivateKey', f.wechatPrivateKey],
        ['bankSignKey', f.bankSignKey],
      ] as const) {
        if (v.trim()) payload[k] = v.trim()
      }
      await paymentApi.saveConfig(payload)
      toast('绑定信息已保存', 'success')
      await openBind(undefined, true)
      loadBalance(true)
    } catch (e: any) {
      toast(e?.message || '保存失败', 'error')
    } finally {
      setBindSaving(false)
    }
  }

  const { user, hasRole } = useAuth()
  const roleName = user?.roleName || ''
  const canViewOrders = hasRole([ROLE.ADMIN, ROLE.RECEPTION])
  const isAdmin = hasRole([ROLE.ADMIN])

  const safeLink = (link?: string) => (link && canAccess(link, roleName) ? link : undefined)

  useEffect(() => {
    Promise.all([
      reportApi.dashboard(),
      messageApi.list(),
      canViewOrders ? orderApi.list() : Promise.resolve({ data: [] }),
      opsApi.tasks().catch(() => ({ data: { byKind: {} } })),
    ])
      .then(([d, n, o, t]: any[]) => {
        setStats(d.data)
        setNotifications(n.data?.items || [])
        setRecentOrders((o.data || []).slice(0, 6))
        setOpsByKind((t?.data?.byKind || {}) as Record<string, number>)
      })
      .catch((e: any) => toast(e?.message || '看板数据加载失败', 'error'))
      .finally(() => setLoading(false))
  }, [])

  useEffect(() => { if (isAdmin) loadBalance(false) }, [isAdmin])

  const getGreeting = () => {
    const h = new Date().getHours()
    if (h < 6) return '夜深了'
    if (h < 12) return '早上好'
    if (h < 14) return '中午好'
    if (h < 18) return '下午好'
    return '晚上好'
  }

  const statCards: StatCard[] = [
    { label: '今日净营收', value: `¥${(stats?.todayRevenue ?? 0).toFixed(2)}`, icon: 'settlements', tone: 'indigo', hint: `已扣退款 · 今日新增订单 ${stats?.todayOrders ?? 0} 笔`, link: safeLink('/settlements') },
    { label: '在租车辆', value: stats?.rentedCount ?? 0, icon: 'vehicles', tone: 'emerald', hint: `空闲可租 ${stats?.freeCount ?? 0} 台`, link: safeLink('/vehicles') },
    { label: '进行中订单', value: stats?.activeOrderCount ?? 0, icon: 'orders', tone: 'amber', hint: `待支付 ${stats?.pendingPayCount ?? 0} 笔`, link: safeLink('/orders') },
    { label: '客户总数', value: stats?.totalCustomers ?? 0, icon: 'customers', tone: 'violet', hint: `资料待完善 ${stats?.incompleteProfileCount ?? 0} 位`, link: safeLink('/customers') },
  ]

  const alarms: StatCard[] = [
    { label: '待支付超时', value: stats?.pendingPayCount ?? 0, icon: 'clock', tone: 'rose', link: safeLink('/orders?status=待支付') },
    { label: '逾期未还', value: stats?.overdueCount ?? 0, icon: 'error', tone: 'rose', link: safeLink('/orders') },
    { label: '24 小时内到期', value: stats?.expiringCount ?? 0, icon: 'clock', tone: 'amber', link: safeLink('/orders') },
    { label: '维保中车辆', value: stats?.maintenanceCount ?? 0, icon: 'maintenance', tone: 'orange', link: safeLink('/vehicles?view=maintenance') },
    { label: '保养到期', value: stats?.maintenanceDueCount ?? 0, icon: 'maintenance', tone: 'orange', link: safeLink('/vehicles?view=maintenance') },
    { label: '资料待完善客户', value: stats?.incompleteProfileCount ?? 0, icon: 'customers', tone: 'violet', link: safeLink('/customers') },
  ]

  const alarmOf = (label: string) => Number(alarms.find(a => a.label === label)?.value ?? 0)

  const opsChips = [
    { key: 'supplement', label: '待收补缴', link: safeLink('/settlements') },
    { key: 'approval', label: '待审批', link: safeLink('/operations') },
    { key: 'invoice', label: '待开票', link: safeLink('/settlements') },
    { key: 'stock', label: '低库存服务', link: safeLink('/operations') },
  ].filter(x => Number(opsByKind[x.key] || 0) > 0 && x.link)

  const vehicleStatusData = Object.entries(stats?.vehicleStatusStats || {}).map(([name, value]) => ({ name, value }))
  const totalVehicles = vehicleStatusData.reduce((s, d) => s + Number(d.value), 0)

  const revenueKeys = Object.keys(stats?.monthlyRevenue || {})
  const revenueValues = Object.values(stats?.monthlyRevenue || {}).map(v => Number(v))
  const orderValues = revenueKeys.map(k => Number(stats?.orderTrend?.[k] ?? 0))

  const revenueOption = {
    grid: { left: 52, right: 22, top: 30, bottom: 34 },
    tooltip: { trigger: 'axis', valueFormatter: (v: number) => `¥${Number(v).toFixed(2)}` },
    xAxis: {
      type: 'category',
      data: revenueKeys,
      boundaryGap: false,
      axisLine: { lineStyle: { color: tc.axisLine } },
      axisLabel: { color: tc.axisLabel, interval: 0, fontSize: 11, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      name: '元',
      nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } },
      axisLabel: { color: tc.axisLabel },
    },
    series: [{
      type: 'line',
      smooth: true,
      symbolSize: 7,
      data: revenueValues,
      lineStyle: { width: 3, color: '#dc2626' },
      itemStyle: { color: '#dc2626', borderColor: tc.gap, borderWidth: 2 },
      areaStyle: {
        color: {
          type: 'linear', x: 0, y: 0, x2: 0, y2: 1,
          colorStops: [{ offset: 0, color: 'rgba(220,38,38,0.28)' }, { offset: 1, color: 'rgba(220,38,38,0.02)' }],
        },
      },
    }],
  }

  const orderOption = {
    grid: { left: 44, right: 18, top: 30, bottom: 34 },
    tooltip: { trigger: 'axis', valueFormatter: (v: number) => `${Number(v)} 笔` },
    xAxis: {
      type: 'category',
      data: revenueKeys,
      boundaryGap: true,
      axisLine: { lineStyle: { color: tc.axisLine } },
      axisLabel: { color: tc.axisLabel, interval: 0, fontSize: 11, hideOverlap: true },
    },
    yAxis: {
      type: 'value',
      name: '笔',
      minInterval: 1,
      nameTextStyle: { color: tc.nameText },
      splitLine: { lineStyle: { color: tc.splitLine } },
      axisLabel: { color: tc.axisLabel },
    },
    series: [{
      type: 'bar',
      data: orderValues,
      barMaxWidth: 26,
      itemStyle: { color: '#f59e0b', borderRadius: [6, 6, 0, 0] },
    }],
  }

  const pieOption = {
    tooltip: { trigger: 'item' },
    legend: { bottom: 4, icon: 'circle', itemWidth: 8, itemHeight: 8, textStyle: { color: tc.pieText } },
    series: [{
      type: 'pie',
      radius: ['50%', '72%'],
      center: ['50%', '38%'],
      itemStyle: { borderRadius: 8, borderColor: tc.gap, borderWidth: 3 },
      label: { show: false },
      data: vehicleStatusData,
      color: ['#dc2626', '#ea580c', '#f59e0b', '#16a34a', '#94a3b8'],
    }],
  }

  if (loading) {
    return <div className="loading-line"><Icon name="refresh" size={18} />看板数据加载中…</div>
  }

  return (
    <div>
      {}
      <div className="welcome-banner">
        <div className="welcome-text">
          <h2>{getGreeting()}，欢迎回来</h2>
          <p>
            今天是 {new Date().toLocaleDateString('zh-CN', { year: 'numeric', month: 'long', day: 'numeric', weekday: 'long' })}
            ，当前有 <strong>{alarmOf('逾期未还')}</strong> 笔订单逾期、<strong>{alarmOf('24 小时内到期')}</strong> 笔即将到期待跟进。
          </p>
        </div>
        <div className="welcome-icon"><Icon name="vehicles" size={64} color="#ffffff" /></div>
      </div>

      {
}
      <div className="dash-layout">
        {}
        <div className="dash-primary">
          {
}
          <div className="stats-grid">
            {statCards.map(s => (
              <div
                key={s.label}
                className={`stat-card tone-${s.tone} ${s.link ? 'is-link' : ''}`}
                onClick={s.link ? () => navigate(s.link!) : undefined}
                role={s.link ? 'button' : undefined}
                tabIndex={s.link ? 0 : undefined}
                onKeyDown={s.link ? e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); navigate(s.link!) } } : undefined}
              >
                <div className="label">{s.label}</div>
                <div className="value">{s.value}</div>
                {s.hint && <div className="hint">{s.hint}</div>}
                <div className="icon-bg"><Icon name={s.icon} size={24} chip /></div>
              </div>
            ))}
          </div>

          {
}
          <div className="card">
            <div className="card-title">
              <Icon name="reports" size={16} chip />近 7 日经营走势
              <span className="card-title-count">净营收（已扣退款，元） / 订单量（笔）</span>
            </div>
            <div className="dash-chart-pair">
              <div className="chart-container"><ReactEChartsCore echarts={echarts} option={revenueOption} style={{ height: '100%' }} /></div>
              <div className="chart-container"><ReactEChartsCore echarts={echarts} option={orderOption} style={{ height: '100%' }} /></div>
            </div>
          </div>

          {}
          {isAdmin && (
            <div className="card balance-widget">
              {}
              <div className="balance-widget-top">
                <div className="balance-widget-label">
                  <Icon name="settlements" size={16} chip />支付账户余额
                  <span className="balance-widget-hint">支付宝 + 微信 + 银行卡 可用余额合计</span>
                </div>
                <div className="balance-widget-actions">
                  <button className="btn-sm btn-sm-default" onClick={() => loadBalance(true)} disabled={balanceBusy}>
                    <Icon name="refresh" size={14} />{balanceBusy ? '刷新中…' : '刷新'}
                  </button>
                  <button className="btn-sm btn-sm-default" onClick={() => openBind()}>
                    <Icon name="shield" size={14} />账户绑定
                  </button>
                </div>
              </div>
              {
}
              <div className="balance-widget-body">
                <div className="balance-widget-left">
                  <div className="balance-widget-value">
                    {balanceBusy && !balanceSum
                      ? <span className="text-muted"><Icon name="refresh" size={16} />查询中…</span>
                      : <>¥{fmtMoney(Number(balanceSum?.total || 0))}</>}
                  </div>
                  <div className="balance-widget-sub">
                    {balanceSum && balanceSum.total_channel > 0
                      ? `已接通 ${balanceSum.okCount}/${balanceSum.total_channel} 个渠道`
                      : '暂无可用渠道'}
                    {balanceSum && balanceSum.failedNames.length > 0 && (
                      <span className="balance-widget-warn" title={balanceSum.failedReasons.join('；')}>
                        <Icon name="warning" size={12} />
                        {balanceSum.failedNames.join('、')}未计入
                      </span>
                    )}
                  </div>
                </div>
                {balanceSum && balanceSum.channels.length > 0 && (
                  <div className="balance-channel-list">
                    {balanceSum.channels.map(c => (
                      <div key={c.key} className={`balance-channel ${c.ok ? 'is-ok' : 'is-fail'}`}
                        title={c.ok ? `${c.name}可用余额` : `${c.name}：${c.message}`}>
                        <span className="balance-channel-name">
                          <Icon name={c.ok ? 'success' : 'warning'} size={13} chip />{c.name}
                        </span>
                        <span className="balance-channel-amount">
                          {c.ok ? `¥${fmtMoney(c.amount)}` : c.label || '未计入'}
                        </span>
                        {
}
                        {!c.ok && BINDABLE_CHANNELS.includes(c.key) && (
                          <button className="balance-channel-bind"
                            onClick={() => (c.label === '未配置' ? openBind(c.key) : goBind(c.key))}
                            title={c.label === '未配置' ? `绑定${c.name}账户信息` : `打开${c.name}支付配置`}>
                            {c.label === '未配置' ? '去绑定' : '去配置'}
                          </button>
                        )}
                      </div>
                    ))}
                  </div>
                )}
              </div>
            </div>
          )}
          <ForecastPanel />
          {hasRole([ROLE.ADMIN]) && <PerformancePanel />}
        </div>
        <div className="dash-secondary">
          {}
          <div className="card">
            <div className="card-title">
              <Icon name="bell" size={16} chip />预警提醒
              <span className="card-title-count">{notifications.length} 条待处理</span>
            </div>
            {
}
            <div className="alarm-grid">
              {alarms.map(a => (
                <div
                  key={a.label}
                  className={`alarm-card tone-${a.tone} ${Number(a.value) > 0 ? 'is-active' : ''} ${a.link ? 'is-link' : ''}`}
                  onClick={a.link ? () => navigate(a.link!) : undefined}
                  role={a.link ? 'button' : undefined}
                  tabIndex={a.link ? 0 : undefined}
                  title={a.link ? `查看${a.label}明细` : undefined}
                  onKeyDown={a.link ? e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); navigate(a.link!) } } : undefined}
                >
                  <Icon name={a.icon} size={22} chip />
                  <span className="alarm-value">{a.value}</span>
                  <span className="alarm-label">{a.label}</span>
                </div>
              ))}
            </div>
            {opsChips.length > 0 && (
              <div className="ops-task-chips">
                {opsChips.map(x => (
                  <button key={x.key} className="ops-task-chip" onClick={() => navigate(x.link!)}>
                    {x.label} <b>{opsByKind[x.key]}</b>
                  </button>
                ))}
              </div>
            )}
            {notifications.length > 0 && (
              <div className="alarm-list">
                {notifications.slice(0, 5).map(n => {
                  const target = safeLink(n.link)
                  return (
                    <div
                      key={n.id}
                      className={`alarm-item notify-${n.level} ${target ? 'is-link' : ''}`}
                      onClick={target ? () => navigate(target) : undefined}
                      role={target ? 'button' : undefined}
                      tabIndex={target ? 0 : undefined}
                      onKeyDown={target ? e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); navigate(target) } } : undefined}
                    >
                      <Icon name={n.level === 'danger' ? 'error' : n.level === 'warning' ? 'warning' : 'info'} size={16} chip />
                      <span className="alarm-item-title">{n.title}</span>
                      <span className="alarm-item-desc">{n.description}</span>
                      {target && (
                        <button className="btn-sm btn-sm-default" onClick={e => { e.stopPropagation(); navigate(target) }}>去处理</button>
                      )}
                    </div>
                  )
                })}
              </div>
            )}
          </div>

          <FinanceWatchCard />

          {}
          <div className="card">
            <div className="card-title">
              <Icon name="vehicles" size={16} chip />车辆状态分布
              <span className="card-title-count">共 {totalVehicles} 台</span>
            </div>
            {totalVehicles === 0
              ? <div className="empty"><Icon name="empty" size={36} chip /><div>暂无车辆数据</div></div>
              : <div className="chart-container"><ReactEChartsCore echarts={echarts} option={pieOption} style={{ height: '100%' }} /></div>}
          </div>
        </div>
      </div>

      {canViewOrders && (
      <div className="card">
        <div className="card-title">
          <Icon name="orders" size={16} chip />最近订单
          <button className="card-title-action" onClick={() => navigate('/orders')}>查看全部</button>
        </div>
        {recentOrders.length === 0 ? (
          <div className="empty"><Icon name="empty" size={40} chip /><div>暂无订单</div></div>
        ) : (
          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>订单号</th><th>客户</th><th>车辆</th>
                  <th className="num">租金</th><th>起租时间</th><th>状态</th>
                </tr>
              </thead>
              <tbody>
                {recentOrders.map(o => (
                  <tr key={o.orderId}>
                    <td className="mono">{o.orderNo}</td>
                    <td>{o.customerName || '—'}</td>
                    <td>{o.vehicleNo || '—'}</td>
                    <td className="num">¥{o.totalRent}</td>
                    <td>{o.leaseStart ? fmtD(o.leaseStart) : '—'}</td>
                    <td>
                      <span className={`status-tag ${
                        o.orderStatus === '已完成' || o.orderStatus === '已完结' ? 'status-success'
                          : o.orderStatus === '待支付' ? 'status-warning'
                            : o.orderStatus === '已取消' ? 'status-default' : 'status-primary'
                      }`}>{o.orderStatus}</span>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </div>
      )}

      {
}
      {showBind && (
        <div className="modal-overlay" onClick={() => setShowBind(false)}>
          <div className="modal modal-bind" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>账户绑定</span>
              <button className="close-btn" onClick={() => setShowBind(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="field-hint" style={{ marginBottom: 14 }}>
                这里只填<b>查余额要用的项</b>：支付宝会员 ID、微信的商户号 / 证书序列号 / 私钥、
                银行卡的商户号 / 网关 / 签名密钥。填完保存即可，密钥留空表示保持原值；
                下单与回调相关的其它配置请用各块右侧的「去配置」。
              </div>

              <div className="bind-list">
                {bindChannels.map(c => (
                  <div className={`bind-block ${bindOpen[c.key] ? 'is-open' : ''}`} key={c.key}>
                    <div className="bind-block-head">
                      <span className="bind-row-name">{c.name}</span>
                      <span className={`status-tag ${c.bound ? 'status-success' : 'status-default'}`}>
                        {c.bound ? '已绑定' : '未绑定'}
                      </span>
                      <span className="bind-row-detail" title={c.detail}>{c.detail}</span>
                      <div className="bind-block-actions">
                        <button
                          className="btn-sm btn-sm-default btn-icon-sm"
                          onClick={() => setBindOpen(o => ({ ...o, [c.key]: !o[c.key] }))}
                          title={bindOpen[c.key] ? '收起填写区' : '展开填写'}
                        >
                          <Icon name="chevron-right" size={13} className={`bind-chev${bindOpen[c.key] ? ' is-open' : ''}`} />
                          <span className="btn-label">{bindOpen[c.key] ? '收起' : '填写'}</span>
                        </button>
                        <button className="btn-sm btn-sm-default btn-icon-sm" onClick={() => goBind(c.key)} title={`打开${c.name}完整配置（含开关与自检）`}>
                          <Icon name="config" size={13} /><span className="btn-label">去配置</span>
                        </button>
                      </div>
                    </div>

                    {bindOpen[c.key] && c.key === 'alipay' && (
                      <div className="bind-fields">
                        <label className="bind-field">
                          <span>生产环境 会员 ID（PID）</span>
                          <input
                            className="mono"
                            value={bindForm.prodPid}
                            onChange={e => setBindForm({ ...bindForm, prodPid: e.target.value })}
                            placeholder="2088xxxxxxxxxxxx（开放平台「账号中心」可见）"
                          />
                        </label>
                        <label className="bind-field">
                          <span>沙箱环境 会员 ID（PID）</span>
                          <input
                            className="mono"
                            value={bindForm.sandboxPid}
                            onChange={e => setBindForm({ ...bindForm, sandboxPid: e.target.value })}
                            placeholder="2088xxxxxxxxxxxx（沙箱控制台可见）"
                          />
                        </label>
                        <div className="bind-fields-note">
                          PID 与 AppId 不是一回事：AppId 标识应用，PID 标识收款账户，查余额必须填 PID。
                        </div>
                      </div>
                    )}

                    {bindOpen[c.key] && c.key === 'wechat' && (
                      <div className="bind-fields">
                        <label className="bind-field">
                          <span>商户号 MchId</span>
                          <input className="mono" value={bindForm.wechatMchId}
                            onChange={e => setBindForm({ ...bindForm, wechatMchId: e.target.value })}
                            placeholder="1600000000" />
                        </label>
                        <label className="bind-field">
                          <span>证书序列号</span>
                          <input className="mono" value={bindForm.wechatCertSerial}
                            onChange={e => setBindForm({ ...bindForm, wechatCertSerial: e.target.value })}
                            placeholder="40 位十六进制（留空保持不变）" />
                        </label>
                        <label className="bind-field is-wide">
                          <span>商户 API 私钥</span>
                          <textarea className="mono" rows={3} value={bindForm.wechatPrivateKey}
                            onChange={e => setBindForm({ ...bindForm, wechatPrivateKey: e.target.value })}
                            placeholder="-----BEGIN PRIVATE KEY----- 开头的整段私钥（留空保持不变）" />
                        </label>
                        <div className="bind-fields-note">
                          余额接口是 GET，只用「商户号 + 证书序列号 + 商户私钥」做 APIv3 请求头签名，填这三项就能查余额。
                          下单用的 AppId 与回调解密用的 APIv3 密钥不在此收，需要收款时到支付配置页补。
                        </div>
                      </div>
                    )}

                    {bindOpen[c.key] && c.key === 'bank' && (
                      <div className="bind-fields">
                        <label className="bind-field">
                          <span>商户号</span>
                          <input className="mono" value={bindForm.bankMerchantNo}
                            onChange={e => setBindForm({ ...bindForm, bankMerchantNo: e.target.value })}
                            placeholder="收单机构分配的商户号" />
                        </label>
                        <label className="bind-field">
                          <span>收单网关</span>
                          <input className="mono" value={bindForm.bankGateway}
                            onChange={e => setBindForm({ ...bindForm, bankGateway: e.target.value })}
                            placeholder="https://…/pay" />
                        </label>
                        <label className="bind-field is-wide">
                          <span>签名密钥（HMAC-SHA256）</span>
                          <input className="mono" type="password" value={bindForm.bankSignKey}
                            onChange={e => setBindForm({ ...bindForm, bankSignKey: e.target.value })}
                            placeholder="机构下发的签名密钥（留空保持不变）" autoComplete="new-password" />
                        </label>
                        <div className="bind-fields-note">
                          余额与查单地址由网关地址推导（/pay → /balance、/query），所以网关也要填；
                          回调地址、退款地址等其它项在支付配置页。
                        </div>
                      </div>
                    )}
                  </div>
                ))}
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => setShowBind(false)}>退出</button>
              <button className="btn-sm btn-sm-primary" onClick={saveBind} disabled={bindSaving}>
                <Icon name={bindSaving ? 'refresh' : 'save'} size={14} />{bindSaving ? '保存中…' : '保存绑定'}
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
