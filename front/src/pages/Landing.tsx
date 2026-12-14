import { useCallback, useEffect, useRef, useState } from 'react'
import { useSearchParams, useLocation } from 'react-router-dom'
import Icon from '@/components/Icon'
import HeroStage, { resolveInitialMode, type StageFace, type StageMode, type LoginSide } from '../components/landing/HeroStage'
import RentDemo, { type DemoPricing } from '../components/landing/RentDemo'
import { ROLE } from '@/hooks/useAuth'
import { setThemeOptions } from '@/hooks/useTheme'
import ThemeMenu from '@/components/ThemeMenu'
import { authApi } from '@/api'
import { ROUTE_ROLES } from '@/permissions'
import { GITHUB_URL } from '@/utils/links'

export default function Landing() {
  const [params] = useSearchParams()
  const location = useLocation()
  const stageWrapRef = useRef<HTMLDivElement>(null)

  const [mode, setMode] = useState<StageMode>('none')
  const [autoFocus, setAutoFocus] = useState(false)
  const [scrolled, setScrolled] = useState(false)
  const [siteName, setSiteName] = useState('途电驿站')
  const [pricing, setPricing] = useState<DemoPricing>({
    dailyRent: 30,
    deposit: 500,
    overdueMultiplier: 1.5,
  })
  const [allowedModes, setAllowedModes] = useState<LoginSide[]>(['customer', 'staff'])

  useEffect(() => {
    let alive = true
    authApi
      .options()
      .then((res: any) => {
        const data = res?.data || {}
        const name = data['site.name']
        if (alive && typeof name === 'string' && name.trim()) setSiteName(name.trim())

        const modes = String(data['login.modes'] ?? '')
          .split(',')
          .map((s: string) => s.trim().toLowerCase())
          .filter((s: string): s is LoginSide => s === 'customer' || s === 'staff')
        if (alive && modes.length) setAllowedModes(Array.from(new Set(modes)) as LoginSide[])

        setThemeOptions(data['theme.options'])

        const dailyRent = Number(data['daily_rent'])
        const deposit = Number(data['deposit'])
        const multiplier = Number(data['overdue_multiplier'])
        if (alive) {
          setPricing({
            dailyRent: Number.isFinite(dailyRent) && dailyRent >= 0 ? dailyRent : 30,
            deposit: Number.isFinite(deposit) && deposit >= 0 ? deposit : 500,
            overdueMultiplier: Number.isFinite(multiplier) && multiplier > 0 ? multiplier : 1.5,
          })
        }
      })
      .catch(() => {
      })
    return () => {
      alive = false
    }
  }, [])

  const fromPath = (location.state as { from?: string } | null)?.from
  const fromRoles = fromPath ? ROUTE_ROLES[fromPath] : undefined
  const fromStaffRoute = !!fromRoles && !fromRoles.includes(ROLE.CUSTOMER)

  const deepLink = params.get('ref')
    ? 'register'
    : params.get('as')
      ? resolveInitialMode(params.get('as'))
      : fromStaffRoute ? 'staff' : 'none'

  useEffect(() => {
    const onScroll = () => setScrolled(window.scrollY > 40)
    onScroll()
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => window.removeEventListener('scroll', onScroll)
  }, [])

  useEffect(() => {
    if (deepLink === 'none') return
    const t = window.setTimeout(() => {
      setMode(deepLink)
      setAutoFocus(true)
    }, 320)
    return () => window.clearTimeout(t)
  }, [deepLink])

  const ignite = useCallback((face: StageFace) => {
    setMode(face)
    setAutoFocus(true)
  }, [])

  const extinguish = useCallback(() => {
    setMode('none')
    setAutoFocus(false)
  }, [])

  const igniteAndFocusStage = useCallback(
    (face: StageFace) => {
      ignite(face)
      stageWrapRef.current?.scrollIntoView({ behavior: 'smooth', block: 'center' })
    },
    [ignite]
  )

  const capabilities: { title: string; desc: string }[] = [
    { title: '一笔订单一条状态链', desc: '待支付 → 已支付 → 租赁中 → 已完结 / 已取消，五个合法状态由数据库触发器兜底，跳过中间态会被直接拒绝。' },
    { title: '一车只能租给一个人', desc: '开单事务里先原子占车再写订单：并发请求同时下单，只有一笔能把车辆从「空闲」改成「在租」。' },
    { title: '按小时计费，向上取整', desc: '日租金 ÷ 24 得小时价，租 61 分钟按 2 小时计；超时部分按配置倍数单收，不并进正常租金。' },
    { title: '押金与补缴分开结算', desc: '归还时先算实际租金与超时费，再与押金相抵：多收的退回，不足的生成补缴单，退款金额不会为负。' },
    { title: '三端同源，不各算一套', desc: '顾客、前台、财务读同一批视图（v_order_overview / v_settlement_bill），列表与结算单不会出现两个口径。' },
    { title: '权限写在接口上', desc: '管理员 / 前台 / 财务 / 顾客四类身份，路由与后端接口共用同一份角色表；顾客资料与支付凭据不会出现在员工列表里。' },
  ]

  return (
    <div className="landing-page">
      {}
      <header className={`landing-nav ${scrolled ? 'is-scrolled' : ''}`}>
        <div className="landing-nav-inner">
          <div className="landing-logo">
            <span className="landing-logo-icon">
              <Icon name="vehicles" size={20} color="#fff" />
            </span>
            <span className="landing-logo-text">
              {siteName}
              <em>TuDian Station</em>
            </span>
          </div>
          <nav className="landing-nav-links">
            <a href="#demo" className="landing-nav-link">费用试算</a>
            <a href="#features" className="landing-nav-link">系统规则</a>
          </nav>
          <div className="landing-nav-actions">
            {
}
            {}
            <ThemeMenu variant="landing" />
            {}
            <a
              className="landing-theme-btn"
              href={GITHUB_URL}
              target="_blank"
              rel="noopener noreferrer"
              title="我的 GitHub"
              aria-label="我的 GitHub"
            >
              <Icon name="github" size={17} strokeWidth={0.6} />
            </a>
          </div>
        </div>
      </header>

      {}
      <section className="hero">
        <div className="hero-inner">
          <div className="hero-copy">
            <h1>电动车租赁，<br className="hero-break" />全程线上办理</h1>
            <div className="hero-actions">
              {allowedModes.includes('customer') && (
                <button className="btn-primary hero-btn-primary" onClick={() => igniteAndFocusStage('customer')}>
                  <Icon name="rent" size={16} color="#fff" />
                  我要租车
                </button>
              )}
              {allowedModes.includes('staff') && (
                <button className="hero-btn-ghost" onClick={() => igniteAndFocusStage('staff')}>
                  门店员工入口
                  <Icon name="chevron-right" size={15} />
                </button>
              )}
            </div>
          </div>

          <div className="hero-stage-wrap" ref={stageWrapRef}>
            <HeroStage
              mode={mode}
              onIgnite={ignite}
              onExtinguish={extinguish}
              autoFocus={autoFocus}
              allowed={allowedModes}
            />
          </div>
        </div>
      </section>

      {}
      <RentDemo pricing={pricing} onTry={() => igniteAndFocusStage('customer')} />

      {}
      <section className="landing-rules" id="features">
        <div className="rules-head">
          <h2>系统里真实存在的六条规则</h2>
          <p>它们不是功能名词，而是上线后每天都会生效的约束，每条都能在代码或数据库对象里找到对应实现。</p>
        </div>
        <dl className="rules-list">
          {capabilities.map(c => (
            <div className="rule-item" key={c.title}>
              <dt>{c.title}</dt>
              <dd>{c.desc}</dd>
            </div>
          ))}
        </dl>
        <p className="rules-foot">
          当前门店配置：日租金 ¥{pricing.dailyRent.toFixed(2)} / 天，押金 ¥{pricing.deposit.toFixed(2)}，
          超时按小时租金的 {pricing.overdueMultiplier} 倍计。
        </p>
      </section>

      {}
      <section className="landing-cta">
        <h2>还没开始用车？</h2>
        <p>顾客注册后即可在线选车下单；门店账号由管理员在后台开通。</p>
        <div className="landing-cta-actions">
          {allowedModes.includes('customer') ? (
            <>
              <button className="btn-primary cta-btn-primary" onClick={() => igniteAndFocusStage('register')}>
                免费注册
              </button>
              <button className="cta-btn-ghost" onClick={() => igniteAndFocusStage('customer')}>
                已有账号，直接登录
              </button>
            </>
          ) : allowedModes.includes('staff') && (
            <button className="btn-primary cta-btn-primary" onClick={() => igniteAndFocusStage('staff')}>
              工作人员登录
            </button>
          )}
        </div>
      </section>

      <footer className="landing-footer">
        <span>{siteName} · 课程设计演示项目</span>
        <span className="landing-footer-sep" />
        <span>TuDianStation</span>
      </footer>
    </div>
  )
}
