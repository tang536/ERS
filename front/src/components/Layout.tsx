import { Suspense, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { flushSync } from 'react-dom'
import { Outlet, useNavigate, useLocation } from 'react-router-dom'
import { useAuth, homePathOf, ROLE } from '../hooks/useAuth'
import { setTheme, type Theme } from '../hooks/useTheme'
import { ROUTE_ROLES, canAccess } from '../permissions'
import { useUI } from './UIProvider'
import Icon, { type IconName } from './Icon'
import ThemeMenu from './ThemeMenu'
import Avatar from './Avatar'
import { authApi, customerApi, orderApi, reportApi, vehicleApi, messageApi } from '../api'
import { logoutEverywhere } from '../utils/session'
import { fmtDT } from '../utils/datetime'
import { GITHUB_URL } from '../utils/links'
import type { NotificationItem } from '../types'

interface MenuItem {
  key: string
  label: string
  icon: IconName
  path: string
  roles: string[]
  group: string
}

const ALL_MENUS: MenuItem[] = ([
  { key: 'dashboard', label: '数据看板', icon: 'dashboard', path: '/dashboard', group: '工作台' },
  { key: 'orders', label: '租赁订单', icon: 'orders', path: '/orders', group: '租赁业务' },
  { key: 'settlements', label: '归还结算', icon: 'settlements', path: '/settlements', group: '租赁业务' },
  { key: 'customers', label: '客户管理', icon: 'customers', path: '/customers', group: '资源管理' },
  { key: 'members', label: '会员管理', icon: 'settlements', path: '/members', group: '资源管理' },
  { key: 'vehicles', label: '车辆管理', icon: 'vehicles', path: '/vehicles', group: '资源管理' },
  { key: 'operations', label: '运营配置', icon: 'settlements', path: '/operations', group: '运营管理' },
  { key: 'shifts', label: '交接班', icon: 'settlements', path: '/shifts', group: '运营管理' },
  { key: 'reports', label: '统计报表', icon: 'reports', path: '/reports', group: '数据分析' },
  { key: 'coupon-verify', label: '优惠券核销', icon: 'scan', path: '/coupon-verify', group: '运营管理' },
  { key: 'users', label: '账号管理', icon: 'users', path: '/users', group: '系统管理' },
  { key: 'config', label: '系统配置', icon: 'config', path: '/config', group: '系统管理' },
  { key: 'dict', label: '数据字典', icon: 'dict', path: '/dict', group: '系统管理' },
  { key: 'rent', label: '线上租车', icon: 'rent', path: '/rent', group: '我的服务' },
  { key: 'my-orders', label: '我的订单', icon: 'my-orders', path: '/my-orders', group: '我的服务' },
  { key: 'membership', label: '会员中心', icon: 'settlements', path: '/membership', group: '我的服务' },
  { key: 'profile', label: '个人中心', icon: 'profile', path: '/profile', group: '我的服务' },
] as Omit<MenuItem, 'roles'>[]).map(m => ({ ...m, roles: ROUTE_ROLES[m.path] || [] }))

const GROUP_ORDER = ['工作台', '租赁业务', '资源管理', '运营管理', '数据分析', '系统管理', '我的服务']

const CUSTOMER_NAV: Array<{ key: string; label: string; path: string; icon: IconName }> = [
  { key: 'rent', label: '线上租车', path: '/rent', icon: 'rent' },
  { key: 'profile', label: '个人中心', path: '/profile', icon: 'profile' },
]

const MENU_ALIAS: Record<string, string> = {
  '/vehicle-catalog': '/rent',
  '/coupons': '/profile',
  '/my-settlements': '/my-orders',
}

const PAGE_TITLE_OVERRIDE: Record<string, string> = {
  '/coupons': '我的优惠券',
  '/vehicle-catalog': '全部车辆',
  '/notifications': '消息通知',
  '/my-settlements': '归还结算单',
}

const MENU_PREFIX_ALIAS: Array<[string, string]> = [
  ['/pay/', '/my-orders'],
  ['/supplement-pay/', '/my-orders'],
  ['/rent/', '/rent'],
]

interface SearchHit {
  type: 'order' | 'customer' | 'vehicle'
  id: number
  title: string
  desc: string
  link: string
  icon: IconName
}

export default function Layout() {
  const navigate = useNavigate()
  const location = useLocation()
  const { user, hasRole, login } = useAuth()
  const { toast, confirm } = useUI()

  useEffect(() => {
    let saved: Theme | null = null
    let fallback = 0
    const restore = () => {
      if (!saved) return
      const back = saved
      saved = null
      window.clearTimeout(fallback)
      flushSync(() => setTheme(back))
    }
    const onBefore = () => {
      const active = (document.documentElement.dataset.theme || 'light') as Theme
      if (active === 'light') return
      saved = active
      flushSync(() => setTheme('light'))
      fallback = window.setTimeout(restore, 4000)
    }
    window.addEventListener('beforeprint', onBefore)
    window.addEventListener('afterprint', restore)
    return () => {
      window.removeEventListener('beforeprint', onBefore)
      window.removeEventListener('afterprint', restore)
      window.clearTimeout(fallback)
    }
  }, [])

  const [collapsed, setCollapsed] = useState(false)
  const [scrolled, setScrolled] = useState(false)

  const [isMobile, setIsMobile] = useState(() =>
    typeof window !== 'undefined' && window.matchMedia('(max-width: 860px)').matches
  )
  const [mobileOpen, setMobileOpen] = useState(false)
  useEffect(() => {
    const mq = window.matchMedia('(max-width: 860px)')
    const onChange = (e: MediaQueryListEvent) => {
      setIsMobile(e.matches)
      if (!e.matches) setMobileOpen(false)
    }
    mq.addEventListener('change', onChange)
    return () => mq.removeEventListener('change', onChange)
  }, [])

  const [keyword, setKeyword] = useState('')
  const [hits, setHits] = useState<SearchHit[]>([])
  const [searching, setSearching] = useState(false)
  const [searchOpen, setSearchOpen] = useState(false)
  const [mobileSearchOpen, setMobileSearchOpen] = useState(false)

  const [notifications, setNotifications] = useState<NotificationItem[]>([])
  const [notifyOpen, setNotifyOpen] = useState(false)
  const [notifyLoading, setNotifyLoading] = useState(false)
  const [unread, setUnread] = useState(0)

  const [userMenuOpen, setUserMenuOpen] = useState(false)

  const searchBoxRef = useRef<HTMLDivElement>(null)
  const searchInputRef = useRef<HTMLInputElement>(null)
  const mobileSearchInputRef = useRef<HTMLInputElement>(null)
  const notifyBoxRef = useRef<HTMLDivElement>(null)
  const userBoxRef = useRef<HTMLDivElement>(null)

  const roleName = user?.roleName || ''
  const isCustomer = user?.userType === 'customer'

  const canSearchCustomers = hasRole([ROLE.ADMIN, ROLE.RECEPTION])
  const canSearchVehicles = hasRole([ROLE.ADMIN, ROLE.RECEPTION])
  const showSearch = isCustomer || canSearchCustomers

  const menus = useMemo(
    () => ALL_MENUS.filter(m => m.roles.includes(roleName)),
    [roleName]
  )

  const groupedMenus = useMemo(() => {
    const map = new Map<string, MenuItem[]>()
    menus.forEach(m => {
      if (!map.has(m.group)) map.set(m.group, [])
      map.get(m.group)!.push(m)
    })
    return GROUP_ORDER.filter(g => map.has(g)).map(g => ({ group: g, items: map.get(g)! }))
  }, [menus])

  const activeMenu = useMemo<MenuItem | null>(() => {
    const raw = location.pathname
    const path = MENU_ALIAS[raw]
      || MENU_PREFIX_ALIAS.find(([prefix]) => raw.startsWith(prefix))?.[1]
      || raw
    const matches = menus.filter(
      m => path === m.path || path.startsWith(m.path + '/')
    )
    if (matches.length === 0) return null
    return matches.reduce((a, b) => (b.path.length > a.path.length ? b : a))
  }, [menus, location.pathname])

  const subPageBack = useMemo<string | null>(() => {
    const p = location.pathname
    if (p === '/') return null
    const direct = menus.some(m => p === m.path || p.startsWith(m.path + '/'))
    if (direct) return null
    return MENU_ALIAS[p]
      || MENU_PREFIX_ALIAS.find(([prefix]) => p.startsWith(prefix))?.[1]
      || (p === '/notifications' ? (isCustomer ? '/profile' : homePathOf(user)) : null)
  }, [location.pathname, menus, isCustomer, roleName, user])

  useEffect(() => {
    const onScroll = () => setScrolled(window.scrollY > 4)
    window.addEventListener('scroll', onScroll)
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  useEffect(() => {
    const pageLabel = PAGE_TITLE_OVERRIDE[location.pathname] || activeMenu?.label
    document.title = pageLabel ? `${pageLabel} · 途电驿站` : '途电驿站'
  }, [activeMenu, location.pathname])

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (!showSearch) return
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') {
        e.preventDefault()
        if (isMobile) {
          setMobileSearchOpen(true)
          return
        }
        searchInputRef.current?.focus()
        searchInputRef.current?.select()
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [showSearch, isMobile])

  const closeMobileSearch = useCallback(() => {
    setMobileSearchOpen(false)
    setKeyword('')
    setHits([])
    setSearchOpen(false)
  }, [])

  useEffect(() => {
    if (!mobileSearchOpen) return
    const focusTimer = window.setTimeout(() => mobileSearchInputRef.current?.focus(), 80)
    const prevOverflow = document.body.style.overflow
    document.body.style.overflow = 'hidden'
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') closeMobileSearch() }
    window.addEventListener('keydown', onKey)
    return () => {
      window.clearTimeout(focusTimer)
      document.body.style.overflow = prevOverflow
      window.removeEventListener('keydown', onKey)
    }
  }, [mobileSearchOpen, closeMobileSearch])

  useEffect(() => {
    if (!isMobile) setMobileSearchOpen(false)
  }, [isMobile])

  useEffect(() => {
    const onDocDown = (e: MouseEvent) => {
      const t = e.target as Node
      if (searchBoxRef.current && !searchBoxRef.current.contains(t)) setSearchOpen(false)
      if (notifyBoxRef.current && !notifyBoxRef.current.contains(t)) setNotifyOpen(false)
      if (userBoxRef.current && !userBoxRef.current.contains(t)) setUserMenuOpen(false)
    }
    document.addEventListener('mousedown', onDocDown)
    return () => document.removeEventListener('mousedown', onDocDown)
  }, [])

  useEffect(() => {
    const kw = keyword.trim()
    if (!kw || !showSearch) {
      setHits([])
      setSearching(false)
      return
    }
    setSearching(true)
    const timer = window.setTimeout(async () => {
      const results: SearchHit[] = []
      try {
        const orderRes: any = await orderApi.list(undefined, kw)
        ;(orderRes.data || []).slice(0, 6).forEach((o: any) => results.push({
          type: 'order',
          id: o.orderId,
          title: `订单 ${o.orderNo}`,
          desc: `${o.customerName || ''} · ${o.vehicleNo || ''} · ${o.orderStatus}`,
          link: isCustomer ? '/my-orders' : '/orders',
          icon: 'orders',
        }))
      } catch {  }

      if (canSearchCustomers) {
        try {
          const custRes: any = await customerApi.list(kw)
          ;(custRes.data || []).slice(0, 5).forEach((c: any) => results.push({
            type: 'customer',
            id: c.customerId,
            title: c.fullName,
            desc: [c.loginAccount && `用户名 ${c.loginAccount}`, c.idCard, c.contactPhone].filter(Boolean).join(' · ') || '资料待完善',
            link: '/customers',
            icon: 'customers',
          }))
        } catch {  }
      }

      if (canSearchVehicles) {
        try {
          const vehRes: any = await vehicleApi.list(undefined, kw)
          ;(vehRes.data || []).slice(0, 5).forEach((v: any) => results.push({
            type: 'vehicle',
            id: v.vehicleId,
            title: v.vehicleNo,
            desc: `${v.brand || ''} · ${v.vehicleStatus}`,
            link: '/vehicles',
            icon: 'vehicles',
          }))
        } catch {  }
      }

      setHits(results)
      setSearching(false)
      setSearchOpen(true)
    }, 320)

    return () => window.clearTimeout(timer)
  }, [keyword, isCustomer, showSearch, canSearchCustomers, canSearchVehicles])

  const loadNotifications = useCallback(async (showSpinner = false) => {
    if (showSpinner) setNotifyLoading(true)
    try {
      const res: any = await messageApi.list()
      const data = res.data || {}
      setNotifications(data.items || [])
      setUnread(data.unread || 0)
    } catch {
      if (showSpinner) toast(isCustomer ? '消息加载失败' : '通知加载失败', 'error')
    } finally {
      if (showSpinner) setNotifyLoading(false)
    }
  }, [isCustomer, toast])

  useEffect(() => {
    loadNotifications()
    const timer = window.setInterval(() => loadNotifications(), 60000)
    return () => window.clearInterval(timer)
  }, [loadNotifications])

  const openNotify = () => {
    setNotifyOpen(true)
    loadNotifications(true)
  }

  const markAllRead = async () => {
    try {
      await messageApi.markAllRead()
      setNotifications(prev => prev.map(n => ({ ...n, isRead: true, readTime: new Date().toISOString() })))
      setUnread(0)
      toast(isCustomer ? '已将全部消息标记为已读' : '已将全部通知标记为已读', 'success')
    } catch (e: any) {
      toast(e?.message || '操作失败', 'error')
    }
  }

  const delNotification = async (n: NotificationItem) => {
    if (n.messageId == null) return
    try {
      await messageApi.remove([n.messageId])
      setNotifications(prev => prev.filter(x => x.messageId !== n.messageId))
      if (!n.isRead) setUnread(c => Math.max(0, c - 1))
      toast('已删除 1 条', 'success')
    } catch (e: any) {
      toast(e?.message || '删除失败，请稍后重试', 'error')
    }
  }

  const clearNotifications = async () => {
    try {
      await messageApi.remove([])
      setNotifications([])
      setUnread(0)
      toast(isCustomer ? '已清空全部消息' : '已清空全部通知', 'success')
    } catch (e: any) {
      toast(e?.message || '清空失败，请稍后重试', 'error')
    }
  }

  const openNotification = (n: NotificationItem) => {
    setNotifyOpen(false)
    if (!n.isRead && n.messageId != null) {
      setNotifications(prev => prev.map(x => (x.messageId === n.messageId ? { ...x, isRead: true, readTime: new Date().toISOString() } : x)))
      setUnread(c => Math.max(0, c - 1))
      messageApi.markRead([n.messageId]).catch(() => loadNotifications(true))
    }
    if (n.link && canAccess(n.link, roleName)) navigate(n.link)
    else if (!isCustomer) navigate(notificationTarget(n))
  }

  const openHit = (hit: SearchHit) => {
    setSearchOpen(false)
    setKeyword('')
    navigate(`${hit.link}?q=${encodeURIComponent(hit.title.replace(/^订单\s*/, ''))}`)
  }

  const submitSearch = () => {
    const kw = keyword.trim()
    if (!kw) return
    setSearchOpen(false)
    const fallback = isCustomer ? '/my-orders' : (roleName === ROLE.FINANCE ? '/reports' : '/orders')
    navigate(`${fallback}?q=${encodeURIComponent(kw)}`)
  }

  const handleLogout = async () => {
    const ok = await confirm({
      title: '退出登录',
      message: '确定要退出当前账号吗？',
      type: 'question',
      confirmText: '退出',
    })
    if (!ok) return
    logoutEverywhere()
    toast('已安全退出', 'success')
    navigate('/login', { replace: true })
  }

  const notificationTarget = (n: NotificationItem) =>
    n.link && canAccess(n.link, roleName) ? n.link : homePathOf(user)

  const displayName = user?.userName || '未登录'
  const roleLabel = isCustomer ? `顾客 · ${user?.memberLevel || '普通会员'}` : roleName

  const [uploadingAvatar, setUploadingAvatar] = useState(false)
  const avatarInputRef = useRef<HTMLInputElement>(null)

  const handlePickAvatar = async (e: React.ChangeEvent<HTMLInputElement>) => {
    const f = e.target.files?.[0]
    e.target.value = ''
    if (!f) return
    setUploadingAvatar(true)
    try {
      const res: any = await authApi.uploadAvatar(f)
      const url = res?.data?.url
      if (url && user) login({ ...user, avatarUrl: url })
      setUserMenuOpen(false)
      toast('头像已更新', 'success')
    } catch (err: any) {
      toast(err?.message || '头像上传失败', 'error')
    } finally {
      setUploadingAvatar(false)
    }
  }

  if (!user) return null

  return (
    <div className={`layout ${isCustomer ? 'is-customer' : ''} ${collapsed ? 'is-collapsed' : ''} ${mobileOpen ? 'is-mobile-open' : ''}`}>
      {}
      {!isCustomer && mobileOpen && <div className="sidebar-mask" onClick={() => setMobileOpen(false)} />}
      {!isCustomer && (
        <aside className="sidebar">
          <div className="sidebar-brand" onClick={() => { setMobileOpen(false); navigate(homePathOf(user)) }} title="返回首页">
            <span className="sidebar-brand-logo"><Icon name="vehicles" size={22} color="#ffffff" /></span>
            {!collapsed && <span className="sidebar-brand-text">途电驿站</span>}
          </div>

          <nav className="sidebar-menu">
            {groupedMenus.map(({ group, items }) => (
              <div className="menu-group" key={group}>
                {!collapsed && <div className="menu-group-title">{group}</div>}
                {items.map(m => (
                  <button
                    key={m.key}
                    className={`menu-item ${activeMenu?.key === m.key ? 'active' : ''}`}
                    onClick={() => { setMobileOpen(false); navigate(m.path) }}
                    title={collapsed ? m.label : undefined}
                  >
                    <Icon name={m.icon} size={20} />
                    {!collapsed && <span className="menu-label">{m.label}</span>}
                  </button>
                ))}
              </div>
            ))}
          </nav>

          <div className="sidebar-foot">
            <button className="sidebar-collapse" onClick={() => setCollapsed(v => !v)}>
              <Icon name={collapsed ? 'chevron-right' : 'chevron-left'} size={18} />
              {!collapsed && <span>收起菜单</span>}
            </button>
          </div>
        </aside>
      )}

      <div className="main">
        <header className={`header ${isCustomer ? 'is-customer-header' : ''} ${scrolled ? 'is-scrolled' : ''}`}>
          {isCustomer ? (
            <div className="customer-header-left">
              <button className="customer-brand" onClick={() => navigate('/rent')} aria-label="返回线上租车">
                <span className="customer-brand-logo"><Icon name="vehicles" size={20} color="#fff" /></span>
                <span className="customer-brand-text">途电驿站</span>
              </button>
              <nav className="customer-nav" aria-label="顾客功能导航">
                {CUSTOMER_NAV.map(item => (
                  <button
                    key={item.key}
                    className={`customer-nav-item ${activeMenu?.key === item.key ? 'active' : ''}`}
                    aria-current={activeMenu?.key === item.key ? 'page' : undefined}
                    onClick={() => navigate(item.path)}
                  >
                    {item.label}
                  </button>
                ))}
              </nav>
            </div>
          ) : (
            <div className="header-left">
              {isMobile && (
                <button className="header-burger" title="打开菜单" onClick={() => setMobileOpen(true)}>
                  <Icon name="menu" size={20} />
                </button>
              )}
              {subPageBack && (
                <button
                  className="header-back-btn"
                  title="返回上一级"
                  aria-label="返回上一级"
                  onClick={() => navigate(subPageBack)}
                >
                  <Icon name="chevron-left" size={18} />
                </button>
              )}
              <h1 className="header-title">{PAGE_TITLE_OVERRIDE[location.pathname] || activeMenu?.label || '工作台'}</h1>
              {
}
              <span className="header-breadcrumb">{activeMenu?.group}</span>
            </div>
          )}

          <div className="header-right">
            {}
            {showSearch && (
            <div className="search-bar" ref={searchBoxRef}>
              <Icon name="search" size={16} className="search-icon" />
              <input
                ref={searchInputRef}
                value={keyword}
                onChange={e => setKeyword(e.target.value)}
                onFocus={() => keyword.trim() && setSearchOpen(true)}
                onKeyDown={e => {
                  if (e.key === 'Enter') submitSearch()
                  if (e.key === 'Escape') setSearchOpen(false)
                }}
                placeholder={isCustomer ? '搜索我的订单号 / 车辆' : '搜索订单号、客户、车辆…'}
              />
              {keyword ? (
                <button className="search-clear" onClick={() => { setKeyword(''); setHits([]) }}>
                  <Icon name="close" size={12} />
                </button>
              ) : (
                <kbd className="search-kbd" aria-hidden="true">Ctrl K</kbd>
              )}

              {searchOpen && keyword.trim() && (
                <div className="dropdown search-dropdown">
                  <div className="dropdown-head">
                    <span>搜索“{keyword.trim()}”</span>
                    {searching && <span className="dropdown-loading"><Icon name="refresh" size={13} />查询中</span>}
                  </div>
                  {hits.length === 0 && !searching ? (
                    <div className="dropdown-empty">
                      <Icon name="empty" size={26} chip />
                      <span>没有匹配的结果</span>
                    </div>
                  ) : (
                    <div className="dropdown-list">
                      {hits.map(h => (
                        <button key={`${h.type}-${h.id}`} className="dropdown-item" onClick={() => openHit(h)}>
                          <Icon name={h.icon} size={18} chip />
                          <span className="dropdown-item-main">
                            <span className="dropdown-item-title">{h.title}</span>
                            <span className="dropdown-item-desc">{h.desc}</span>
                          </span>
                          <Icon name="chevron-right" size={14} />
                        </button>
                      ))}
                    </div>
                  )}
                  <div className="dropdown-foot" onClick={submitSearch}>
                    查看全部结果<Icon name="chevron-right" size={13} />
                  </div>
                </div>
              )}
            </div>
            )}

            {}
            {isMobile && showSearch && (
              <button
                className={`header-icon-btn header-search-btn ${mobileSearchOpen ? 'active' : ''}`}
                title="搜索"
                aria-label="搜索"
                onClick={() => setMobileSearchOpen(true)}
              >
                <Icon name="search" size={19} />
              </button>
            )}

            {}
            <ThemeMenu />

            {}
            {!isCustomer && (
              <a
                className="header-icon-btn header-github"
                href={GITHUB_URL}
                target="_blank"
                rel="noopener noreferrer"
                title="我的 GitHub"
                aria-label="我的 GitHub"
              >
                <Icon name="github" size={19} strokeWidth={0.7} />
              </a>
            )}

            {}
            <div className="notify-wrap" ref={notifyBoxRef}>
              <button
                className={`header-icon-btn ${notifyOpen ? 'active' : ''}`}
                title={isCustomer ? '我的消息' : '通知与预警'}
                onClick={() => {
                  if (notifyOpen) setNotifyOpen(false)
                  else openNotify()
                }}
              >
                <Icon name="bell" size={19} />
                {unread > 0 && <span className="badge">{unread > 99 ? '99+' : unread}</span>}
              </button>

              {notifyOpen && (
                <div className="dropdown notify-dropdown">
                  <div className="dropdown-head">
                    <span>{isCustomer ? '我的消息' : '通知与预警'}</span>
                    <div className="dropdown-head-actions">
                      <button title="刷新" onClick={() => loadNotifications(true)}><Icon name="refresh" size={14} /></button>
                      <button title="全部已读" onClick={markAllRead}><Icon name="check" size={14} /></button>
                      <button title={isCustomer ? '清空消息' : '清空通知'} onClick={clearNotifications}><Icon name="trash" size={14} /></button>
                    </div>
                  </div>
                  {notifyLoading ? (
                    <div className="dropdown-empty"><Icon name="refresh" size={22} chip /><span>加载中…</span></div>
                  ) : notifications.length === 0 ? (
                    <div className="dropdown-empty"><Icon name="success" size={26} chip /><span>{isCustomer ? '暂无消息' : '暂无待处理的预警'}</span></div>
                  ) : (
                    <div className="dropdown-list notify-list">
                      {notifications.map(n => (
                        <div
                          key={n.messageId ?? n.id}
                          className={`notify-item notify-${n.level} ${n.isRead ? 'is-read' : 'is-unread'}`}
                          role="button"
                          tabIndex={0}
                          onClick={() => openNotification(n)}
                          onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); openNotification(n) } }}
                        >
                          <Icon
                            name={n.level === 'danger' ? 'error' : n.level === 'warning' ? 'warning' : n.level === 'success' ? 'success' : 'info'}
                            size={18}
                            chip
                          />
                          <span className="notify-main">
                            <span className="notify-title">
                              {n.category && <span className="notify-cat">{n.category}</span>}{n.title}
                              <span className={`notify-read-tag ${n.isRead ? 'read' : 'unread'}`}>{n.isRead ? '已读' : '未读'}</span>
                            </span>
                            <span className="notify-desc">{n.description}</span>
                            <span className="notify-time">
                              {n.time ? fmtDT(n.time) : ''}
                              {n.isRead && n.readTime && <em>（已读于 {fmtDT(n.readTime)}）</em>}
                            </span>
                          </span>
                          <span
                            className="notify-del"
                            title="删除这条"
                            onClick={e => { e.stopPropagation(); delNotification(n) }}
                          ><Icon name="trash" size={14} /></span>
                        </div>
                      ))}
                    </div>
                  )}
                  <div
                    className="dropdown-foot notify-foot"
                    role="button"
                    tabIndex={0}
                    onClick={() => { setNotifyOpen(false); navigate('/notifications') }}
                    onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); setNotifyOpen(false); navigate('/notifications') } }}
                  >
                    查看全部消息（未读 {unread} 条）<Icon name="chevron-right" size={13} />
                  </div>
                </div>
              )}
            </div>

            {}
            <div className="account-wrap" ref={userBoxRef}>
              <button
                className={`header-user ${userMenuOpen ? 'is-open' : ''}`}
                title="账号菜单"
                onClick={() => setUserMenuOpen(v => !v)}
              >
                <Avatar
                  className="avatar"
                  name={user?.userName}
                  src={user?.avatarUrl || undefined}
                />
                <div className="user-info">
                  <span className="user-name">{displayName}</span>
                  <span className="user-role">{roleLabel}</span>
                </div>
                <Icon name={userMenuOpen ? 'chevron-left' : 'chevron-right'} size={15} className="header-user-caret" />
              </button>

              {userMenuOpen && (
                <div className="dropdown account-dropdown">
                  <div className="dropdown-head"><span>账号</span></div>
                  <div className="dropdown-list">
                    {isCustomer && (
                      <button
                        className="dropdown-item"
                        onClick={() => { setUserMenuOpen(false); navigate('/profile') }}
                      >
                        <Icon name="profile" size={18} chip />
                        <span className="dropdown-item-main">
                          <span className="dropdown-item-title">个人中心</span>
                          <span className="dropdown-item-desc">完善租车资料 / 查看会员权益</span>
                        </span>
                      </button>
                    )}
                    {}
                    {!isCustomer && (
                      <button
                        className="dropdown-item"
                        onClick={() => avatarInputRef.current?.click()}
                        disabled={uploadingAvatar}
                      >
                        <Icon name="camera" size={18} chip />
                        <span className="dropdown-item-main">
                          <span className="dropdown-item-title">{uploadingAvatar ? '上传中…' : '更换头像'}</span>
                          <span className="dropdown-item-desc">支持 jpg / png / webp，2MB 以内</span>
                        </span>
                      </button>
                    )}
                    <button className="dropdown-item" onClick={handleLogout}>
                      <Icon name="logout" size={18} chip />
                      <span className="dropdown-item-main">
                        <span className="dropdown-item-title">退出登录</span>
                        <span className="dropdown-item-desc">保留账号，下次可继续登录</span>
                      </span>
                    </button>
                  </div>
                  <div className="dropdown-foot notify-foot" style={{ cursor: 'default' }}>
                    {isCustomer
                      ? '注销账号请前往「个人中心 → 账号安全」'
                      : roleName === ROLE.ADMIN
                        ? '注销账号请前往「账号管理」页'
                        : '如需停用账号请联系管理员'}
                  </div>
                </div>
              )}

              {}
              {!isCustomer && (
                <input
                  ref={avatarInputRef}
                  type="file"
                  accept="image/jpeg,image/png,image/webp"
                  style={{ display: 'none' }}
                  onChange={handlePickAvatar}
                />
              )}
            </div>
          </div>
        </header>

        <main className={`content ${isCustomer ? 'customer-content' : ''}`}>
          {
}
          <Suspense
            fallback={
              <div
                role="status"
                aria-live="polite"
                style={{
                  display: 'flex',
                  alignItems: 'center',
                  justifyContent: 'center',
                  minHeight: '40vh',
                  fontSize: 14,
                  opacity: 0.7,
                }}
              >
                正在加载…
              </div>
            }
          >
            <Outlet />
          </Suspense>
        </main>

        {
}
        {isCustomer && (
          <nav className="customer-tabbar" aria-label="顾客底部导航">
            {CUSTOMER_NAV.map(item => (
              <button
                key={item.key}
                className={`customer-tab ${activeMenu?.key === item.key ? 'active' : ''}`}
                aria-current={activeMenu?.key === item.key ? 'page' : undefined}
                onClick={() => navigate(item.path)}
              >
                <Icon name={item.icon} size={18} />
                <span>{item.label}</span>
              </button>
            ))}
          </nav>
        )}

        {
}
        {isMobile && mobileSearchOpen && (
          <div className="msearch" role="dialog" aria-modal="true" aria-label="全局搜索">
            <div className="msearch-head">
              <div className="msearch-field">
                <Icon name="search" size={17} className="msearch-icon" />
                <input
                  ref={mobileSearchInputRef}
                  value={keyword}
                  onChange={e => setKeyword(e.target.value)}
                  onKeyDown={e => {
                    if (e.key === 'Enter') { submitSearch(); closeMobileSearch() }
                  }}
                  placeholder={isCustomer ? '搜索我的订单号 / 车辆' : '搜索订单号、客户、车辆…'}
                  enterKeyHint="search"
                  autoComplete="off"
                />
                {keyword && (
                  <button
                    className="search-clear"
                    aria-label="清空关键词"
                    onClick={() => { setKeyword(''); setHits([]); mobileSearchInputRef.current?.focus() }}
                  >
                    <Icon name="close" size={13} />
                  </button>
                )}
              </div>
              <button className="msearch-cancel" onClick={closeMobileSearch}>取消</button>
            </div>

            <div className="msearch-body">
              {!keyword.trim() ? (
                <div className="msearch-hint">
                  <Icon name="search" size={26} chip />
                  <span>{isCustomer ? '输入订单号或车辆编号' : '输入订单号、客户姓名或车牌'}</span>
                  <span className="msearch-hint-sub">订单 · 客户 · 车辆</span>
                </div>
              ) : searching ? (
                <div className="dropdown-empty">
                  <Icon name="refresh" size={22} chip />
                  <span>查询中…</span>
                </div>
              ) : hits.length === 0 ? (
                <div className="dropdown-empty">
                  <Icon name="empty" size={26} chip />
                  <span>没有匹配的结果</span>
                </div>
              ) : (
                <>
                  <div className="msearch-count">找到 {hits.length} 条</div>
                  <div className="dropdown-list msearch-list">
                    {hits.map(h => (
                      <button
                        key={`${h.type}-${h.id}`}
                        className="dropdown-item"
                        onClick={() => { openHit(h); setMobileSearchOpen(false) }}
                      >
                        <Icon name={h.icon} size={18} chip />
                        <span className="dropdown-item-main">
                          <span className="dropdown-item-title">{h.title}</span>
                          <span className="dropdown-item-desc">{h.desc}</span>
                        </span>
                        <Icon name="chevron-right" size={14} />
                      </button>
                    ))}
                  </div>
                  <button className="msearch-all" onClick={() => { submitSearch(); closeMobileSearch() }}>
                    查看全部结果<Icon name="chevron-right" size={13} />
                  </button>
                </>
              )}
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
