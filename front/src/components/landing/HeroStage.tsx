import { useEffect, useMemo, useState } from 'react'
import Icon from '@/components/Icon'
import CustomerLoginPanel from '../login/CustomerLoginPanel'
import RegisterPanel from '../login/RegisterPanel'
import StaffLoginPanel from '../login/StaffLoginPanel'
import Scooter from './Scooter'

export type LoginSide = 'customer' | 'staff'
export type StageFace = LoginSide | 'register'
export type StageMode = 'none' | StageFace

function seeded(seed: number) {
  let s = seed
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296
    return s / 4294967296
  }
}

const CITY: [number, number, number][] = [
  [0, 62, 96], [64, 44, 148], [110, 74, 78], [186, 52, 122], [240, 38, 62],
  [280, 68, 138], [350, 46, 88], [398, 58, 158], [458, 42, 104], [502, 84, 70],
  [588, 50, 130], [640, 64, 92], [706, 40, 146], [748, 76, 76], [826, 54, 118],
  [882, 46, 96], [930, 68, 152], [1000, 44, 84], [1046, 58, 126], [1106, 94, 100],
]

export default function HeroStage({
  mode,
  onIgnite,
  onExtinguish,
  autoFocus,
  allowed = ['customer', 'staff'],
}: {
  mode: StageMode
  onIgnite: (face: StageFace) => void
  onExtinguish: () => void
  autoFocus: boolean
  allowed?: LoginSide[]
}) {
  const showCustomer = allowed.includes('customer')
  const showStaff = allowed.includes('staff')

  const modeView: StageMode =
    (mode === 'staff' && !showStaff) || ((mode === 'customer' || mode === 'register') && !showCustomer)
      ? 'none'
      : mode

  const customerSide = modeView === 'customer' || modeView === 'register'

  const [prefill, setPrefill] = useState('')

  const windows = useMemo(() => {
    const rnd = seeded(777)
    const out: { x: number; y: number; on: boolean }[] = []
    for (const [bx, bw, bh] of CITY) {
      const cols = Math.max(2, Math.floor(bw / 13))
      const rows = Math.max(2, Math.floor(bh / 18))
      for (let c = 0; c < cols; c++) {
        for (let r = 0; r < rows; r++) {
          if (rnd() > 0.42) continue
          out.push({
            x: bx + 6 + c * ((bw - 12) / cols),
            y: 180 - bh + 12 + r * ((bh - 18) / rows),
            on: rnd() > 0.45,
          })
        }
      }
    }
    return out
  }, [])

  useEffect(() => {
    if (modeView === 'none') return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !document.querySelector('.modal-overlay')) onExtinguish()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [modeView, onExtinguish])

  return (
    <div className="stage" data-mode={modeView}>
      {}
      <div className="stage-sky" onClick={onExtinguish} aria-hidden="true">
        <svg className="stage-city" viewBox="0 0 1200 180" preserveAspectRatio="none">
          {CITY.map(([x, w, h], i) => (
            <rect key={i} className="stage-bld" x={x} y={180 - h} width={w} height={h} />
          ))}
          {windows.map((w, i) => (
            <rect
              key={i}
              className="stage-win"
              x={w.x}
              y={w.y}
              width={3.4}
              height={4.6}
              opacity={w.on ? 0.72 : 0.16}
            />
          ))}
        </svg>
        <div className="stage-road" />
      </div>

      {}
      {showCustomer && (
        <Scooter
          variant="customer"
          side="left"
          lit={customerSide}
          onIgnite={() => (customerSide ? onExtinguish() : onIgnite('customer'))}
          tag="顾客"
          tagSub="在线选车下单"
          icon="rent"
          hint="进入顾客登录"
        />
      )}

      {}
      <div className="stage-core">
        <span className="stage-pool" aria-hidden="true" />
        {}
        <span className="stage-lamp-flash" key={`flash-${modeView}`} aria-hidden="true" />
        <div className="stage-card" data-ui key={`card-${modeView}`}>
          {modeView === 'none' && (
            <div className="stage-idle">
              <span className="stage-idle-icon">
                <Icon name="vehicles" size={26} color="#fff" />
              </span>
              <h3>{showCustomer && showStaff ? '请选择登录身份' : showCustomer ? '顾客登录' : '员工登录'}</h3>
              <p>
                {showCustomer && showStaff
                  ? '顾客登录后可在线选车、下单与支付；门店员工请使用岗位账号登录。'
                  : showCustomer
                    ? '登录后可在线选车、下单与支付，到店扫码取车。'
                    : '请使用门店岗位账号登录，处理订单、车辆与结算事务。'}
              </p>
              <div className="stage-idle-actions">
                {showCustomer && (
                  <button type="button" className="stage-idle-btn" onClick={() => onIgnite('customer')}>
                    顾客登录
                  </button>
                )}
                {showStaff && (
                  <button type="button" className="stage-idle-btn" onClick={() => onIgnite('staff')}>
                    员工登录
                  </button>
                )}
              </div>
              <p className="stage-idle-note">登录后可继续；下方流程演示不会写入真实订单。</p>
            </div>
          )}
          {modeView === 'customer' && (
            <div className="stage-lit">
              <CustomerLoginPanel
                key={prefill || 'blank'}
                initialAccount={prefill}
                autoFocus={autoFocus}
                onSwitchRole={showStaff ? () => onIgnite('staff') : undefined}
                onGoRegister={() => onIgnite('register')}
              />
            </div>
          )}
          {modeView === 'staff' && (
            <div className="stage-lit">
              <StaffLoginPanel
                autoFocus={autoFocus}
                onSwitchRole={showCustomer ? () => onIgnite('customer') : undefined}
              />
            </div>
          )}
          {modeView === 'register' && (
            <div className="stage-lit">
              <RegisterPanel
                autoFocus={autoFocus}
                onBackToLogin={() => onIgnite('customer')}
                onRegistered={acc => {
                  setPrefill(acc)
                  onIgnite('customer')
                }}
              />
            </div>
          )}
        </div>
      </div>

      {}
      {showStaff && (
        <Scooter
          variant="staff"
          side="right"
          lit={modeView === 'staff'}
          onIgnite={() => (modeView === 'staff' ? onExtinguish() : onIgnite('staff'))}
          tag="门店员工"
          tagSub="订单 · 车辆 · 结算"
          icon="shield"
          hint="进入员工登录"
        />
      )}
    </div>
  )
}

export function resolveInitialMode(as: string | null): StageMode {
  if (as === 'staff') return 'staff'
  if (as === 'customer') return 'customer'
  if (as === 'register') return 'register'
  return 'none'
}
