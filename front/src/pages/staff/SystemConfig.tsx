import { useEffect, useMemo, useState } from 'react'
import { useSearchParams } from 'react-router-dom'
import { useUI } from '@/components/UIProvider'
import { configApi, logApi } from '@/api'
import Icon from '@/components/Icon'
import DateRangeCalendar from '@/components/DateRangeCalendar'
import Pagination from '@/components/Pagination'
import PayConfigPanel from './components/PayConfigPanel'
import { ApiKeyPanel } from './components/OpsExtPanels'
import { StorePanel, NotificationOutboxPanel } from './components/OpsExtAssets'
import { fmtDT, recentDateRange } from '@/utils/datetime'

const CONFIG_LABEL: Record<string, string> = {
  daily_rent: '日租金',
  deposit: '默认押金',
  overdue_multiplier: '超时租金倍数',
  max_login_fail: '单IP最大登录失败次数',
  lock_minutes: 'IP锁定时长（分钟）',
  maintain_cycle_days: '保养周期（天）',
  member_default_price: '会员默认价格',
}

const CORE_KEYS = ['daily_rent', 'deposit', 'overdue_multiplier', 'max_login_fail', 'lock_minutes', 'maintain_cycle_days', 'member_default_price']

const CONFIG_GROUPS = [
  { key: 'rent', name: '租车计费与押金', prefix: ['daily_rent', 'deposit', 'overdue_multiplier', 'pending_pay_timeout_minutes'] },
  { key: 'credit', name: '信用与登录安全', prefix: ['credit_', 'max_login_fail', 'lock_minutes'] },
  { key: 'vehicle', name: '车辆运维', prefix: ['maintain_cycle_days', 'damage_maintenance_threshold', 'upload_archive_days'] },
  { key: 'member', name: '会员价格', prefix: ['member_default_price'] },
  { key: 'site', name: '站点与登录方式', prefix: ['site.', 'login.modes', 'theme.options'] },
  { key: 'ai', name: 'AI 生图', prefix: ['ai.'] },
] as const

const groupOfConfig = (key: string) =>
  CONFIG_GROUPS.find(g => g.prefix.some(p => p.endsWith('_') || p.endsWith('.') ? key.startsWith(p) : key === p))?.key || 'other'
const GROUP_NAME: Record<string, string> = {
  ...Object.fromEntries(CONFIG_GROUPS.map(g => [g.key, g.name])),
  other: '其他参数',
}

const DEFAULT_LOG_DAYS = 30

const makeLogFilter = () => {
  const range = recentDateRange(DEFAULT_LOG_DAYS)
  return {
    keyword: '',
    from: range.from,
    to: range.to,
    module: '',
    result: '',
  }
}
type LogFilter = ReturnType<typeof makeLogFilter>

type TabKey = 'config' | 'pay' | 'log' | 'api' | 'store'

export default function SystemConfig() {
  const { toast, confirm } = useUI()
  const [searchParams] = useSearchParams()
  const [tab, setTab] = useState<TabKey>(() => {
    const t = searchParams.get('tab')
    return t === 'pay' || t === 'log' ? (t as TabKey) : 'config'
  })
  const focusChannel = searchParams.get('channel') || undefined
  const [list, setList] = useState<any[]>([])
  const [openGroups, setOpenGroups] = useState<Record<string, boolean>>(() =>
    typeof window !== 'undefined' && window.innerWidth >= 768
      ? Object.fromEntries([...CONFIG_GROUPS.map(g => g.key), 'other'].map(k => [k, true]))
      : {})

  const [logs, setLogs] = useState<any[]>([])
  const [page, setPage] = useState(1)
  const [logTotal, setLogTotal] = useState(0)
  const [logModules, setLogModules] = useState<string[]>([])
  const [logFilter, setLogFilter] = useState<LogFilter>(makeLogFilter)
  const [logPageSize, setLogPageSize] = useState(20)
  const [logRefreshedAt, setLogRefreshedAt] = useState<Date | null>(null)

  const defaultLogFilter = useMemo<LogFilter>(makeLogFilter, [])
  const [drafts, setDrafts] = useState<Record<string, string>>({})
  const [savingCfg, setSavingCfg] = useState(false)
  const [loading, setLoading] = useState(true)
  const [backingUp, setBackingUp] = useState(false)
  const [resetting, setResetting] = useState(false)
  const [backups, setBackups] = useState<any[]>([])
  const [backupOpen, setBackupOpen] = useState(false)
  const [restoring, setRestoring] = useState('')

  const [comfy, setComfy] = useState<any>(null)
  const [comfyUrl, setComfyUrl] = useState('')
  const [comfySaving, setComfySaving] = useState(false)
  const [comfyTesting, setComfyTesting] = useState(false)

  const loadComfy = async () => {
    try {
      const res: any = await configApi.comfyuiGet()
      setComfy(res.data || null)
      setComfyUrl(res.data?.url || '')
    } catch (e: any) { toast(e?.message || 'ComfyUI 配置读取失败', 'error') }
  }

  const handleComfySave = async () => {
    const url = comfyUrl.trim()
    if (!url) { toast('请填写 ComfyUI 服务地址', 'warning'); return }
    setComfySaving(true)
    try {
      await configApi.comfyuiSet(url)
      toast('ComfyUI 地址已保存，即时生效', 'success')
      loadComfy()
    } catch (e: any) { toast(e?.message || '保存失败', 'error') }
    finally { setComfySaving(false) }
  }

  const handleComfyTest = async () => {
    const url = comfyUrl.trim()
    if (!url) { toast('请先填写要测试的地址', 'warning'); return }
    setComfyTesting(true)
    try {
      const res: any = await configApi.comfyuiTest(url)
      const d = res.data || {}
      toast(res?.message || (d.ok ? '连接成功：ComfyUI 在线' : '连接失败'), d.ok ? 'success' : 'error')
      loadComfy()
    } catch (e: any) { toast(e?.message || '测试失败', 'error') }
    finally { setComfyTesting(false) }
  }

  const loadConfig = async () => {
    try {
      const res: any = await configApi.list()
      setList(res.data || [])
    } catch (e: any) { toast(e?.message || '系统配置加载失败', 'error') }
  }

  const loadLogs = async (p = page, silent = false) => {
    if (!silent) setLoading(true)
    try {
      const res: any = await logApi.list({
        page: p,
        size: logPageSize,
        from: logFilter.from || undefined,
        to: logFilter.to || undefined,
        module: logFilter.module || undefined,
        result: logFilter.result || undefined,
        keyword: logFilter.keyword.trim() || undefined,
      })
      setLogs(res.data?.items || [])
      setLogTotal(res.data?.total ?? 0)
      setLogRefreshedAt(new Date())
    } catch (e: any) { if (!silent) toast(e?.message || '日志加载失败', 'error') }
    finally { if (!silent) setLoading(false) }
  }

  const handleRefreshLogs = async () => {
    await loadLogs(page)
    toast(`日志已刷新 · ${new Date().toLocaleTimeString('zh-CN', { hour12: false })}`, 'success')
  }

  const loadLogModules = () => {
    logApi.modules().then((r: any) => setLogModules(r.data || [])).catch(() => setLogModules([]))
  }

  const patchLogFilter = (patch: Partial<LogFilter>) => {
    setLogFilter(prev => ({ ...prev, ...patch }))
    setPage(1)
  }

  const resetLogFilter = () => {
    setLogFilter(makeLogFilter())
    setPage(1)
  }

  const configGroups = useMemo(() => {
    const map = new Map<string, any[]>()
    list.forEach(item => {
      const key = groupOfConfig(String(item.configKey || ''))
      if (!map.has(key)) map.set(key, [])
      map.get(key)!.push(item)
    })
    return [...CONFIG_GROUPS.map(g => g.key), 'other']
      .filter(key => map.has(key))
      .map(key => ({ key, name: GROUP_NAME[key], items: map.get(key)! }))
  }, [list])

  const hasLogFilter = useMemo(() => {
    const d = defaultLogFilter
    return logFilter.keyword.trim() !== ''
      || logFilter.module !== ''
      || logFilter.result !== ''
      || logFilter.from !== d.from
      || logFilter.to !== d.to
  }, [logFilter, defaultLogFilter])

  useEffect(() => { loadConfig(); loadComfy() }, [])

  useEffect(() => {
    if (tab === 'log') { loadLogModules(); loadBackups() }
  }, [tab])

  useEffect(() => {
    if (tab === 'log') loadLogs(page)
  }, [tab, page, logFilter, logPageSize])

  useEffect(() => {
    if (tab !== 'log') return
    const id = window.setInterval(() => loadLogs(page, true), 15000)
    return () => window.clearInterval(id)
  }, [tab, page, logFilter, logPageSize])

  const dirtyKeys = Object.keys(drafts)

  const setDraft = (c: any, v: string) => {
    setDrafts(prev => {
      const next = { ...prev }
      if (v === String(c.configValue)) delete next[c.configKey]
      else next[c.configKey] = v
      return next
    })
  }

  const undoOne = (key: string) => setDrafts(prev => {
    const next = { ...prev }
    delete next[key]
    return next
  })

  const saveDrafts = async () => {
    if (dirtyKeys.length === 0) return
    for (const key of dirtyKeys) {
      const v = drafts[key].trim()
      const label = CONFIG_LABEL[key] || key
      if (!v) { toast(`「${label}」不能为空`, 'warning'); return }
      if (Number.isNaN(Number(v)) || Number(v) < 0) { toast(`「${label}」需为不小于 0 的数字`, 'warning'); return }
    }
    const preview = dirtyKeys.slice(0, 4)
      .map(k => `「${CONFIG_LABEL[k] || k}」→ ${drafts[k].trim()}`).join('；')
    const ok = await confirm({
      title: `保存 ${dirtyKeys.length} 项参数`,
      message: `${preview}${dirtyKeys.length > 4 ? ` 等 ${dirtyKeys.length} 项` : ''}。修改后对新订单立即生效。`,
      type: 'question',
      confirmText: '确认保存',
    })
    if (!ok) return
    setSavingCfg(true)
    try {
      for (const key of dirtyKeys) await configApi.update(key, drafts[key].trim())
      toast(`${dirtyKeys.length} 项参数已保存`, 'success')
      setDrafts({})
      loadConfig()
    } catch (e: any) { toast(e?.message || '保存失败', 'error') }
    finally { setSavingCfg(false) }
  }

  const handleDelete = async (c: any) => {
    const ok = await confirm({
      title: '删除配置项',
      message: `确定删除配置「${c.configKey}」（${CONFIG_LABEL[c.configKey] || c.configDesc || '自定义项'} = ${c.configValue}）吗？删除后不可恢复。`,
      type: 'warning',
      danger: true,
      confirmText: '确认删除',
    })
    if (!ok) return
    try {
      await configApi.remove(c.configKey)
      toast('配置项已删除', 'success')
      loadConfig()
    } catch (e: any) { toast(e?.message || '删除失败', 'error') }
  }

  const handleResetDb = async () => {
    const ok = await confirm({
      title: '数据库初始化',
      message: '将清空：订单、支付、结算、续租、维保、盘点、报废、操作日志、客户与车辆档案，以及会员类型、数据字典和管理员以外的登录账号。管理员账号、系统配置（租金、押金等参数）与支付配置完好保留。此操作不可恢复，建议先执行数据库备份！',
      type: 'warning',
      danger: true,
      confirmText: '我已知晓，执行初始化',
    })
    if (!ok) return
    setResetting(true)
    try {
      const res: any = await configApi.resetDb()
      toast(res?.message || '数据库初始化完成', 'success')
      loadConfig()
      loadLogs(1)
      setPage(1)
    } catch (e: any) { toast(e?.message || '初始化失败', 'error') }
    finally { setResetting(false) }
  }

  const handleBackup = async () => {
    const ok = await confirm({
      title: '数据库备份',
      message: '确定立即执行全库备份吗？备份文件将保存到服务器 backups 目录（AES-256-GCM 加密），包含全部 17 张业务表数据。',
      type: 'question',
      confirmText: '开始备份',
    })
    if (!ok) return
    setBackingUp(true)
    try {
      const res: any = await logApi.backup()
      const d = res?.data || {}
      const cost = d.elapsedMs < 1000 ? `${d.elapsedMs}ms` : `${(d.elapsedMs / 1000).toFixed(1)}s`
      toast(`备份成功：${d.fileName}（${d.sizeKB}KB，共 ${d.tableCount} 张表，已加密，耗时 ${cost}）`, 'success')
      loadLogs(1)
      setPage(1)
      loadBackups()
    } catch (e: any) { toast(e?.message || '备份失败', 'error') }
    finally { setBackingUp(false) }
  }

  const loadBackups = () => {
    logApi.backups().then((r: any) => setBackups(r.data || [])).catch(() => setBackups([]))
  }

  const handleDownloadBackup = async (fileName: string) => {
    try {
      const blob: any = await logApi.downloadBackup(fileName)
      const url = URL.createObjectURL(blob)
      const a = document.createElement('a')
      a.href = url
      a.download = fileName
      a.click()
      URL.revokeObjectURL(url)
    } catch (e: any) { toast(e?.message || '下载失败', 'error') }
  }

  const handleRestore = async (fileName: string) => {
    const ok = await confirm({
      title: '用备份覆盖当前数据库',
      message: `将用 ${fileName} 覆盖当前全部业务数据（订单、支付、客户、车辆、日志等）。系统会先自动做一份"恢复前快照"，但仍建议在停业时段执行。`,
      type: 'warning',
      danger: true,
      confirmText: '覆盖恢复',
    })
    if (!ok) return
    setRestoring(fileName)
    try {
      const res: any = await logApi.restore(fileName)
      toast(res?.message || '恢复完成', 'success')
      loadLogs(1)
      setPage(1)
      loadBackups()
    } catch (e: any) { toast(e?.message || '恢复失败', 'error') }
    finally { setRestoring('') }
  }

  return (
    <div className={`card system-config-card${dirtyKeys.length > 0 ? ' has-cfg-bar' : ''}`}>
      <div className="card-title">
        <Icon name="config" size={18} chip />配置与日志
        {tab === 'log' && (
          <div className="toolbar-actions" style={{ marginLeft: 'auto' }}>
            <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={handleBackup} disabled={backingUp || resetting}>
              <Icon name={backingUp ? 'refresh' : 'save'} size={14} /><span className="btn-label">{backingUp ? '备份中…' : '数据库备份'}</span>
            </button>
            <button className="btn-sm btn-sm-default btn-icon-sm" onClick={() => { loadBackups(); setBackupOpen(true) }}>
              <Icon name="download" size={14} /><span className="btn-label">备份文件{backups.length > 0 ? `（${backups.length}）` : ''}</span>
            </button>
            <button className="btn-sm btn-sm-danger btn-icon-sm" onClick={handleResetDb} disabled={backingUp || resetting}>
              <Icon name={resetting ? 'refresh' : 'empty'} size={14} /><span className="btn-label">{resetting ? '初始化中…' : '数据库初始化'}</span>
            </button>
            <button className="btn-sm btn-sm-default btn-icon-sm" onClick={handleRefreshLogs}>
              <Icon name="refresh" size={14} /><span className="btn-label">刷新</span>
            </button>
          </div>
        )}
      </div>

      <div className="toolbar">
        <div className="tab-switch">
          <button className={`tab-btn ${tab === 'config' ? 'active' : ''}`} onClick={() => setTab('config')}>
            参数配置<span className="tab-count">{list.length}</span>
          </button>
          <button className={`tab-btn ${tab === 'pay' ? 'active' : ''}`} onClick={() => setTab('pay')}>
            支付配置
          </button>
          <button className={`tab-btn ${tab === 'log' ? 'active' : ''}`} onClick={() => setTab('log')}>
            操作日志
          </button>
          <button className={`tab-btn ${tab === 'api' ? 'active' : ''}`} onClick={() => setTab('api')}>
            开放 API
          </button>
          <button className={`tab-btn ${tab === 'store' ? 'active' : ''}`} onClick={() => setTab('store')}>
            门店网点
          </button>
        </div>
      </div>

      {tab === 'pay' && <PayConfigPanel focusChannel={focusChannel} />}
      {tab === 'api' && <><ApiKeyPanel /><NotificationOutboxPanel /></>}
      {tab === 'store' && <StorePanel />}

      {tab === 'config' && (
        <>
          <div className="callout callout-info">
            <Icon name="info" size={18} chip />
            <span>这里的日租金、押金、超时倍数等参数会直接参与订单费用的自动核算，修改后对新订单立即生效。</span>
          </div>

          {}
          <div className="comfy-card">
            <div className="comfy-card-title">
              <Icon name="image" size={16} chip />
              ComfyUI 设置（AI 生图）
              {comfy && (
                <span className={`status-tag ${comfy.online ? 'status-success' : 'status-danger'}`}>
                  {comfy.online ? '在线' : '离线'}
                </span>
              )}
            </div>
            <div className="comfy-card-body">
              <div className="form-group">
                <label>服务地址</label>
                <input
                  value={comfyUrl}
                  onChange={e => setComfyUrl(e.target.value)}
                  onKeyDown={e => { if (e.key === 'Enter') handleComfySave() }}
                  placeholder="http://127.0.0.1:8188"
                  disabled={comfySaving || comfyTesting}
                />
              </div>
              <div className="btn-group">
                <button className="btn-sm btn-sm-primary" onClick={handleComfySave} disabled={comfySaving || comfyTesting}>
                  <Icon name="save" size={13} />{comfySaving ? '保存中…' : '保存'}
                </button>
                <button className="btn-sm btn-sm-default" onClick={handleComfyTest} disabled={comfySaving || comfyTesting}>
                  <Icon name="refresh" size={13} />{comfyTesting ? '测试中…' : '测试连接'}
                </button>
              </div>
            </div>
            <div className="comfy-card-tips">
              当前生效地址：<b>{comfy?.url || '—'}</b>（{comfy?.source === 'db' ? '来自本页配置' : '出厂默认，尚未配置过'}）。
              ComfyUI 桌面版换端口、换机器或换 IP 后，在这里改成新地址保存即可，生图功能会自动连过去；
              不确定通不通，先点「测试连接」验一下再保存。
            </div>
          </div>
          {configGroups.map(group => {
            const open = !!openGroups[group.key]
            return (
              <section className="cfg-group" key={group.key}>
                <button
                  type="button"
                  className="cfg-group-head"
                  aria-expanded={open}
                  aria-controls={`cfg-group-${group.key}`}
                  onClick={() => setOpenGroups(prev => ({ ...prev, [group.key]: !prev[group.key] }))}
                >
                  <Icon name="chevron-right" size={16} className={`cfg-group-chevron ${open ? 'open' : ''}`} />
                  <strong>{group.name}</strong>
                  <span className="cfg-group-count">{group.items.length} 项</span>
                  <span className="cfg-group-preview">
                    {group.items.slice(0, 3).map(c => `${CONFIG_LABEL[c.configKey] || c.configKey}=${c.configValue}`).join(' · ')}
                    {group.items.length > 3 ? ' …' : ''}
                  </span>
                </button>
                {open && (
                  <div className="table-wrap" id={`cfg-group-${group.key}`}>
                    <table className="data-table config-table">
                      <thead>
                        <tr>
                          <th>参数名</th><th>参数含义</th><th className="num">参数值</th>
                          <th>配置说明</th><th>更新时间</th><th>操作</th>
                        </tr>
                      </thead>
                      <tbody>
                        {group.items.map(c => {
                          const dirty = c.configKey in drafts
                          return (
                            <tr key={c.configId} className={dirty ? 'cfg-row-dirty' : undefined}>
                              <td className="mono">{c.configKey}</td>
                              <td>{CONFIG_LABEL[c.configKey] || '—'}</td>
                              <td className="num">
                                <div className="cfg-value">
                                  <input
                                    className="cfg-input"
                                    value={dirty ? drafts[c.configKey] : String(c.configValue)}
                                    inputMode="decimal"
                                    aria-label={`${CONFIG_LABEL[c.configKey] || c.configKey} 参数值`}
                                    onChange={e => setDraft(c, e.target.value)}
                                    onKeyDown={e => {
                                      if (e.key === 'Enter') saveDrafts()
                                      if (e.key === 'Escape') undoOne(c.configKey)
                                    }}
                                  />
                                  {dirty && (
                                    <button className="cfg-undo" title="撤销这一项修改" onClick={() => undoOne(c.configKey)}>
                                      <Icon name="refresh" size={12} />
                                    </button>
                                  )}
                                </div>
                              </td>
                              <td>{c.configDesc}</td>
                              <td className="cell-time">{fmtDT(c.updateTime)}</td>
                              <td>
                                {CORE_KEYS.includes(c.configKey)
                                  ? <span className="cfg-core" title="核心业务参数：参与费用核算，不允许删除">核心</span>
                                  : <button className="btn-sm btn-sm-danger" onClick={() => handleDelete(c)}>删除</button>}
                              </td>
                            </tr>
                          )
                        })}
                      </tbody>
                    </table>
                  </div>
                )}
              </section>
            )
          })}
          {list.length === 0 && <div className="empty"><Icon name="empty" size={40} chip /><div>暂无系统参数</div></div>}

          {}
          {dirtyKeys.length > 0 && (
            <div className="cfg-save-bar">
              <span className="cfg-save-tip">
                <Icon name="info" size={15} chip />
                已修改 <strong>{dirtyKeys.length}</strong> 项，尚未保存
              </span>
              <div className="btn-group">
                <button className="btn-sm btn-sm-default" onClick={() => setDrafts({})} disabled={savingCfg}>
                  撤销全部
                </button>
                <button className="btn-sm btn-sm-primary" onClick={saveDrafts} disabled={savingCfg}>
                  <Icon name="save" size={13} />{savingCfg ? '保存中…' : '保存全部'}
                </button>
              </div>
            </div>
          )}
        </>
      )}

      {tab === 'log' && (
        <>
          {
}
          <div className="filter-bar">
            <div className="filter-inputs log-filter-inputs">
              <Icon name="search" size={14} className="filter-icon" />
              <input
                className="filter-kw"
                placeholder="搜索操作人 / 操作内容…"
                value={logFilter.keyword}
                onChange={e => patchLogFilter({ keyword: e.target.value })}
              />
              <select value={logFilter.module}
                onChange={e => patchLogFilter({ module: e.target.value })}>
                <option value="">全部模块</option>
                {logModules.map(m => <option key={m} value={m}>{m}</option>)}
              </select>
              <select value={logFilter.result}
                onChange={e => patchLogFilter({ result: e.target.value })}>
                <option value="">全部结果</option>
                <option value="成功">成功</option>
                <option value="失败">失败</option>
              </select>
              <DateRangeCalendar
                className="filter-date-range"
                start={logFilter.from}
                end={logFilter.to}
                placeholder="操作日期"
                onChange={(s, e) => patchLogFilter({ from: s, to: e })}
              />
              {hasLogFilter && (
                <button className="btn-sm btn-sm-default" onClick={resetLogFilter}
                  title={`重置为近 ${DEFAULT_LOG_DAYS} 天`} aria-label={`重置为近 ${DEFAULT_LOG_DAYS} 天`}>
                  <Icon name="refresh" size={14} />
                </button>
              )}
            </div>
            <span className="filter-count">
              {loading ? '统计中…' : `筛选出 ${logTotal} 条`}
              {logRefreshedAt && !loading && (
                <span className="filter-refreshed"> · 更新于 {logRefreshedAt.toLocaleTimeString('zh-CN', { hour12: false })}</span>
              )}
            </span>
          </div>

          {
}

          <div className="table-wrap">
            <table className="data-table">
              <thead>
                <tr>
                  <th>日志ID</th><th>操作人</th><th>操作模块</th><th>操作内容</th>
                  <th>结果</th><th>IP 地址</th><th>操作时间</th>
                </tr>
              </thead>
              <tbody>
                {logs.map(l => (
                  <tr key={l.logId}>
                    <td className="mono">{l.logId}</td>
                    {}
                    <td>
                      {l.operatorName || l.operatorAccount ? (
                        <span className="op-cell">
                          <strong>{l.operatorName || l.operatorAccount}</strong>
                          <span className="op-sub">
                            {l.operatorAccount && l.operatorName ? l.operatorAccount : ''}
                            {l.operatorType === 'customer' ? '顾客' : l.operatorType === 'staff' ? '工作人员' : ''}
                          </span>
                        </span>
                      ) : (
                        <span className="op-cell">
                          <strong>{l.userId != null ? `#${l.userId}` : '系统'}</strong>
                          {l.operatorType === 'unknown' && <span className="op-sub">账号已删除</span>}
                        </span>
                      )}
                    </td>
                    <td>{l.operateModule || '—'}</td>
                    <td>{l.operateContent || '—'}</td>
                    <td>
                      <span className={`status-tag ${l.operateResult === '成功' ? 'status-success' : 'status-danger'}`}>
                        {l.operateResult || '—'}
                      </span>
                    </td>
                    <td className="mono">{l.ipAddress || '—'}</td>
                    <td className="cell-time">{fmtDT(l.operateTime)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {loading && <div className="loading-line"><Icon name="refresh" size={18} />数据加载中…</div>}
          {!loading && logs.length === 0 && (
            <div className="empty"><Icon name="empty" size={40} chip /><div>没有符合条件的操作日志</div></div>
          )}
          <Pagination
            total={logTotal} page={page} pageSize={logPageSize}
            onChange={setPage}
            onPageSizeChange={n => { setLogPageSize(n); setPage(1) }}
          />
          <div className="log-immutable-tip">操作日志不可删除、不可篡改，实现全流程可追溯</div>
        </>
      )}

      {
}
      {backupOpen && (
        <div className="modal-overlay" onClick={() => setBackupOpen(false)}>
          <div className="modal modal-lg" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>备份文件（AES-256-GCM 加密）</span>
              <button className="close-btn" onClick={() => setBackupOpen(false)}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="callout callout-info" style={{ marginBottom: 12 }}>
                <Icon name="info" size={18} chip />
                <span>每日 02:30 自动备份；也可以点「数据库备份」立即生成一份。下载后请妥善保管，恢复操作会覆盖当前全部业务数据。</span>
              </div>
              <div className="table-wrap">
                <table className="data-table">
                  <thead>
                    <tr>
                      <th style={{ width: '44%' }}>备份文件</th>
                      <th>大小</th>
                      <th>生成时间</th>
                      <th style={{ width: 150 }}>操作</th>
                    </tr>
                  </thead>
                  <tbody>
                    {backups.length === 0 ? (
                      <tr><td colSpan={4} style={{ textAlign: 'center', color: 'var(--text-3)' }}>暂无备份文件，点右上角「数据库备份」可立即生成</td></tr>
                    ) : backups.map((b: any) => (
                      <tr key={b.fileName}>
                        <td className="mono">{b.fileName}</td>
                        <td className="num">{(b.sizeBytes / 1024).toFixed(1)} KB</td>
                        <td>{fmtDT(b.createdAt)}</td>
                        <td>
                          <button className="btn-sm" onClick={() => handleDownloadBackup(b.fileName)}>
                            <Icon name="download" size={14} />下载
                          </button>
                          <button
                            className="btn-sm btn-sm-danger" style={{ marginLeft: 6 }}
                            disabled={!!restoring}
                            onClick={() => handleRestore(b.fileName)}
                          >
                            <Icon name={restoring === b.fileName ? 'refresh' : 'refund'} size={14} />
                            {restoring === b.fileName ? '恢复中…' : '恢复'}
                          </button>
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={() => { loadBackups(); toast('备份列表已刷新', 'success') }}>
                <Icon name="refresh" size={14} />刷新列表
              </button>
            </div>
          </div>
        </div>
      )}
    </div>
  )
}
