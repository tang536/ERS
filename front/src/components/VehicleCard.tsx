import Icon from './Icon'
import type { PopularVehicle } from '../types'

export default function VehicleCard({
  vehicle,
  active = false,
  onClick,
}: {
  vehicle: PopularVehicle
  active?: boolean
  onClick?: () => void
}) {
  const idle = vehicle.vehicleStatus === '空闲'
  return (
    <div
      className={`popular-card${active ? ' active' : ''}`}
      onClick={onClick}
      role="button"
      tabIndex={0}
      onKeyDown={e => { if (e.key === 'Enter' || e.key === ' ') { e.preventDefault(); onClick?.() } }}
    >
      <div className="popular-photo">
        {vehicle.imageUrl
          ? <img src={vehicle.imageUrl} alt={vehicle.vehicleNo} />
          : <Icon name="vehicles" size={26} />}
      </div>
      <div className="popular-name">{vehicle.vehicleNo}</div>
      <div className="popular-brand">{vehicle.brand || '未知品牌'}</div>
      <div className="popular-price">¥{vehicle.hourlyRent}<small>/小时</small></div>
      <div className="popular-meta">押金 ¥{vehicle.deposit} · 近 30 天 {vehicle.orderCount} 单</div>
      <span className={`status-tag ${idle ? 'status-success' : 'status-warning'}`}>
        {idle ? '可租' : vehicle.vehicleStatus}
      </span>
    </div>
  )
}
