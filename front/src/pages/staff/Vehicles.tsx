import { useEffect, useRef, useState } from 'react'
import { useUI } from '@/components/UIProvider'
import { useSearchParams } from 'react-router-dom'
import { vehicleApi, configApi, checkApi } from '@/api'
import type { Vehicle } from '@/types'
import Icon from '@/components/Icon'
import DictThFilter from '@/components/DictThFilter'
import ImageLightbox from '@/components/ImageLightbox'
import OverflowMenu from '@/components/OverflowMenu'
import RowActions from '@/components/RowActions'
import Pagination from '@/components/Pagination'
import SortTh, { type SortDir } from '@/components/SortTh'
import VehicleQrModal from './components/VehicleQrModal'
import VehicleArchiveModal from './components/VehicleArchiveModal'
import VehicleCalendarModal from './components/VehicleCalendarModal'
import VehicleQrLookup from './components/VehicleQrLookup'
import VehicleCheckPanel from './components/VehicleCheckPanel'
import MaintenancePanel from './components/MaintenancePanel'
import MaintenancePlanPanel from './components/MaintenancePlanPanel'
import { SparePartPanel } from './components/OpsExtPanels'
import { VehicleAssetPanel } from './components/OpsExtAssets'
import AiImagePanel from './components/AiImagePanel'
import BatchCreateModal from './components/BatchCreateModal'
import BatchEditModal from './components/BatchEditModal'
import { useAuth, ROLE } from '@/hooks/useAuth'
import { todayInput, toDateInputFrom, fmtD } from '@/utils/datetime'
import { VEHICLE_BADGE } from '@/utils/statusBadges'

const STATUSES = ['空闲', '在租', '维保', '报废']
const DEFAULT_PAGE_SIZE = 10
const SELECTABLE_STATUSES = ['空闲', '维保', '报废']
const emptyVehicle = () => ({
  vehicleNo: '', brand: '', frameNumber: '',
  buyTime: todayInput(), buyPrice: '', vehicleStatus: '空闲',
  dailyRent: '', deposit: ''
})

const IMG_EXTS = ['jpg', 'jpeg', 'png', 'webp', 'gif']
const MAX_IMG_MB = 5
const MAX_IMAGES = 5

const validateFiles = (files: File[]): string => {
  for (const f of files) {
    const ext = f.name.split('.').pop()?.toLowerCase() || ''
    if (!IMG_EXTS.includes(ext)) return `不支持的图片格式：${f.name}（仅限 jpg / png / webp / gif）`
    if (f.size > MAX_IMG_MB * 1024 * 1024) return `「${f.name}」超过 ${MAX_IMG_MB}MB，请压缩后再选择`
  }
  return ''
}

type PendingImage = { key: string; preview: string; file: File }
const newKey = () => `${Date.now().toString(36)}-${Math.random().toString(36).slice(2, 8)}`

const thumb = (v: Vehicle, onZoom: (src: string) => void) => v.imageUrl
  ? <img className="vehicle-thumb is-clickable" src={v.imageUrl} alt={v.vehicleNo}
      title="点击放大" onClick={() => onZoom(v.imageUrl!)} />
  : <span className="vehicle-thumb vehicle-thumb-empty"><Icon name="vehicles" size={16} /></span>

const isCustomPriced = (v: Vehicle) => v.dailyRent != null || v.deposit != null

type ViewKey = 'list' | 'check' | 'maintenance'

export default function Vehicles() {
  const { toast, confirm, prompt } = useUI()
  const { hasRole } = useAuth()
  const isAdmin = hasRole([ROLE.ADMIN])
  const [searchParams] = useSearchParams()
  const [list, setList] = useState<Vehicle[]>([])
  const [keyword, setKeyword] = useState(searchParams.get('q') || '')
  const [status, setStatus] = useState('')
  const [loading, setLoading] = useState(true)
  const [showModal, setShowModal] = useState(false)
  const [editId, setEditId] = useState<number | null>(null)
  const [editStatus0, setEditStatus0] = useState('')
  const [form, setForm] = useState(emptyVehicle())
  const [errors, setErrors] = useState<Record<string, string>>({})
  const [qrVehicle, setQrVehicle] = useState<Vehicle | null>(null)
  const [archiveVehicle, setArchiveVehicle] = useState<Vehicle | null>(null)
  const [showLookup, setShowLookup] = useState(false)
  const [showCalendar, setShowCalendar] = useState(false)
  const [selected, setSelected] = useState<number[]>([])
  const [showBatchCreate, setShowBatchCreate] = useState(false)
  const [showBatchEdit, setShowBatchEdit] = useState(false)
  const [imageUrl, setImageUrl] = useState<string>('')
  const [uploading, setUploading] = useState(false)
  const [pendingImages, setPendingImages] = useState<PendingImage[]>([])
  const [imgError, setImgError] = useState('')
  const [lightbox, setLightbox] = useState<string | null>(null)
  const fileInputRef = useRef<HTMLInputElement | null>(null)
  const replaceKey = useRef<string | null>(null)

  const [brandOptions, setBrandOptions] = useState<string[]>([])
  const [brandFilter, setBrandFilter] = useState('')
  const [page, setPage] = useState(1)
  const [total, setTotal] = useState(0)
  const [pageSize, setPageSize] = useState(DEFAULT_PAGE_SIZE)
  const [sortBy, setSortBy] = useState('')
  const [sortDir, setSortDir] = useState<SortDir>('desc')
  const [counts, setCounts] = useState<Record<string, number>>({})
  const [view, setView] = useState<ViewKey>(() => {
    const v = searchParams.get('view')
    if (v === 'maintenance') return 'maintenance'
    if (v === 'check' && hasRole([ROLE.ADMIN])) return 'check'
    return hasRole([ROLE.ADMIN]) ? 'list' : 'maintenance'
  })
  const [maintTab, setMaintTab] = useState<'work' | 'plan' | 'parts' | 'assets'>('work')

  const load = async () => {
    setLoading(true)
    try {
      const res: any = await vehicleApi.page({
        status: status || undefined,
        keyword: keyword || undefined,
        brand: brandFilter || undefined,
        sortBy: sortBy || undefined,
        sortDesc: sortDir === 'desc',
        page,
        pageSize,
      })
      setList(res.data?.items || [])
      setTotal(res.data?.total || 0)
    } catch (e: any) {
      toast(e?.message || '车辆列表加载失败', 'error')
    } finally {
      setLoading(false)
    }
  }

  useEffect(() => { load() }, [status, keyword, brandFilter, sortBy, sortDir, page, pageSize])

  useEffect(() => {
    (async () => {
      try {
        const res: any = await vehicleApi.stats({ keyword: keyword || undefined, brand: brandFilter || undefined })
        setCounts(res.data || {})
      } catch {  }
    })()
  }, [keyword, brandFilter, status])

  useEffect(() => {
    (async () => {
      try {
        const res: any = await configApi.dictList()
        const g = (res.data || []).find((x: any) => x.group === 'brand')
        setBrandOptions((g?.items || []).map((i: any) => i.value as string))
      } catch {  }
    })()
  }, [])

  const validate = () => {
    const e: Record<string, string> = {}
    if (!form.vehicleNo.trim()) e.vehicleNo = '请输入车牌号/车辆编号'
    if (!form.brand.trim()) e.brand = '请输入车辆品牌'
    if (form.buyPrice && Number(form.buyPrice) < 0) e.buyPrice = '购入价不能为负数'
    if (form.dailyRent !== '' && Number(form.dailyRent) < 0) e.dailyRent = '日租金不能为负数'
    if (form.deposit !== '' && Number(form.deposit) < 0) e.deposit = '押金不能为负数'
    setErrors(e)
    return Object.keys(e).length === 0
  }

  const disposePending = (items: PendingImage[]) =>
    items.forEach(p => { if (p.file) URL.revokeObjectURL(p.preview) })

  const closeAndReset = () => {
    setShowModal(false)
    disposePending(pendingImages)
    setPendingImages([])
    setImgError('')
  }

  const askAdminPassword = (message: string) => prompt({
    title: '管理员密码校验',
    message,
    inputType: 'password',
    placeholder: '请输入当前管理员登录密码',
    confirmText: '确认变更',
    validate: v => (v.trim() ? null : '请输入登录密码'),
  })

  const handleSave = async () => {
    if (!validate()) return
    let attachFail: string | null = null
    try {
      const payload = {
        ...form,
        vehicleNo: form.vehicleNo.trim(),
        brand: form.brand.trim(),
        buyTime: form.buyTime || null,
        buyPrice: form.buyPrice === '' ? 0 : Number(form.buyPrice),
        dailyRent: form.dailyRent === '' ? null : Number(form.dailyRent),
        deposit: form.deposit === '' ? null : Number(form.deposit),
      }
      if (editId) {
        let opPwd: string | undefined
        if (form.vehicleStatus !== editStatus0) {
          const pwd = await askAdminPassword(
            `本次保存将把车辆「${form.vehicleNo}」的状态由「${editStatus0}」改为「${form.vehicleStatus}」，需管理员密码确认。`)
          if (pwd == null) return
          opPwd = pwd
        }
        await vehicleApi.update(editId, payload, opPwd)
        toast('车辆信息已更新', 'success')
      } else {
        const created: any = await vehicleApi.create(payload)
        const newId = created?.data?.vehicleId
        if (newId && pendingImages.length) {
          for (const p of [...pendingImages].reverse()) {
            try {
              await vehicleApi.uploadImage(newId, p.file)
            } catch (e: any) { attachFail = e?.message || '图片保存失败' }
          }
        }
        toast(attachFail ? `车辆已入库，但图片保存失败：${attachFail}，可在编辑弹窗重试` : '车辆已入库',
          attachFail ? 'warning' : 'success')
      }
      closeAndReset()
      load()
    } catch (e: any) { toast(e?.message || '操作失败', 'error') }
  }

  const handleUpload = async (file?: File | null) => {
    if (!file || !editId) return
    const err = validateFiles([file])
    if (err) { setImgError(err); return }
    setImgError('')
    setUploading(true)
    try {
      const res: any = await vehicleApi.uploadImage(editId, file)
      setImageUrl(res?.data?.url || '')
      toast('车辆图片已上传', 'success')
      load()
    } catch (e: any) {
      toast(e?.message || '图片上传失败', 'error')
    } finally {
      setUploading(false)
    }
  }

  const handleRemoveImage = async () => {
    if (!editId) return
    try {
      await vehicleApi.removeImage(editId)
      setImageUrl('')
      toast('车辆图片已清除', 'success')
      load()
    } catch (e: any) { toast(e?.message || '清除失败', 'error') }
  }

  const addFiles = (files: File[]) => {
    const err = validateFiles(files)
    if (err) { setImgError(err); return }
    setImgError('')
    setPendingImages(prev => {
      const room = Math.max(MAX_IMAGES - prev.length, 0)
      if (files.length > room) toast(`最多选择 ${MAX_IMAGES} 张，已保留前 ${room} 张`, 'warning')
      const added = files.slice(0, room)
        .map(f => ({ key: newKey(), preview: URL.createObjectURL(f), file: f }))
      return [...prev, ...added]
    })
  }

  const replaceFile = (key: string, file: File) => {
    const err = validateFiles([file])
    if (err) { setImgError(err); return }
    setImgError('')
    setPendingImages(prev => prev.map(p => {
      if (p.key !== key) return p
      if (p.file) URL.revokeObjectURL(p.preview)
      return { key: p.key, preview: URL.createObjectURL(file), file }
    }))
  }

  const removePending = (key: string) =>
    setPendingImages(prev => {
      const item = prev.find(p => p.key === key)
      if (item?.file) URL.revokeObjectURL(item.preview)
      return prev.filter(p => p.key !== key)
    })

  const handleAiUse = (url: string, file?: File) => {
    if (editId) { setImageUrl(url); load(); return }
    if (!file) return
    if (pendingImages.length >= MAX_IMAGES) { toast(`最多 ${MAX_IMAGES} 张图片`, 'warning'); return }
    setPendingImages(prev => [...prev, { key: newKey(), preview: URL.createObjectURL(file), file }])
  }

  const ingestFiles = (files: File[]) => {
    if (files.length === 0) return
    if (editId) { handleUpload(files[0]); return }
    const target = replaceKey.current
    replaceKey.current = null
    if (target) replaceFile(target, files[0])
    else addFiles(files)
  }

  const onFileInputChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const files = Array.from(e.target.files || [])
    e.target.value = ''
    ingestFiles(files)
  }

  const handleEdit = (v: Vehicle) => {
    setEditId(v.vehicleId)
    setEditStatus0(v.vehicleStatus)
    setImageUrl(v.imageUrl || '')
    setForm({
      vehicleNo: v.vehicleNo,
      brand: v.brand || '',
      frameNumber: v.frameNumber || '',
      buyTime: toDateInputFrom(v.buyTime) || todayInput(),
      buyPrice: v.buyPrice != null ? String(v.buyPrice) : '',
      vehicleStatus: v.vehicleStatus,
      dailyRent: v.dailyRent != null ? String(v.dailyRent) : '',
      deposit: v.deposit != null ? String(v.deposit) : '',
    })
    setErrors({})
    setImgError('')
    setShowModal(true)
  }

  const handleDelete = async (v: Vehicle) => {
    const ok = await confirm({
      title: '删除车辆',
      message: `确定要删除车辆 ${v.vehicleNo} 吗？车辆档案与租赁记录将一并清理，该操作不可恢复。`,
      type: 'warning',
      danger: true,
      confirmText: '确认删除',
    })
    if (!ok) return
    try {
      await vehicleApi.remove(v.vehicleId)
      toast('车辆已删除', 'success')
      load()
    } catch (e: any) { toast(e?.message || '删除失败', 'error') }
  }

  const handleStatus = async (v: Vehicle, next: string) => {
    if (next === v.vehicleStatus) return
    if (next === '报废' && (v.vehicleStatus === '在租' || v.vehicleStatus === '报废')) {
      toast(`车辆 ${v.vehicleNo} 当前为「${v.vehicleStatus}」，不可报废`, 'warning')
      return
    }
    const pwd = await askAdminPassword(
      `将车辆「${v.vehicleNo}」的状态由「${v.vehicleStatus}」改为「${next}」，需管理员密码确认。`)
    if (pwd == null) return
    try {
      await vehicleApi.updateStatus(v.vehicleId, next, pwd)
      toast(`车辆 ${v.vehicleNo} 状态已更新为「${next}」`, 'success')
      load()
    } catch (e: any) {
      toast(e?.message || '状态更新失败', 'error')
      load()
    }
  }

  const countsRows = STATUSES.map(s => ({ s, n: counts[s] || 0 }))

  const paged = list
  const pageCount = Math.max(1, Math.ceil(total / pageSize))
  const visibleIds = list.map(v => v.vehicleId)
  const allSelected = visibleIds.length > 0 && visibleIds.every(id => selected.includes(id))
  const toggleSelect = (id: number) =>
    setSelected(prev => prev.includes(id) ? prev.filter(x => x !== id) : [...prev, id])
  const toggleSelectAll = () =>
    setSelected(prev => allSelected
      ? prev.filter(id => !visibleIds.includes(id))
      : Array.from(new Set([...prev, ...visibleIds])))
  const clearSelection = () => setSelected([])

  const toggleSort = (key: string) => {
    if (key === sortBy) setSortDir(d => (d === 'asc' ? 'desc' : 'asc'))
    else { setSortBy(key); setSortDir('desc') }
  }

  useEffect(() => { setPage(p => Math.min(p, pageCount)) }, [pageCount])
  useEffect(() => { setPage(1) }, [status, keyword, brandFilter, sortBy, sortDir, pageSize])

  const shownImages = editId
    ? (imageUrl ? [{ key: 'server', preview: imageUrl, primary: true, pending: false }] : [])
    : pendingImages.map((p, i) => ({ key: p.key, preview: p.preview, primary: i === 0, pending: true }))

  const [checkRefresh, setCheckRefresh] = useState(0)
  const [checkReporting, setCheckReporting] = useState(false)
  const genCheckReport = async () => {
    const ok = await confirm({
      title: '生成盘点报表',
      message: '将基于今日全部盘点记录生成盘点报表，是否继续？',
      type: 'question',
      confirmText: '生成报表',
    })
    if (!ok) return
    setCheckReporting(true)
    try {
      const res: any = await checkApi.generateReport(new Date().toISOString())
      toast(`盘点报表已生成：${res.data?.reportNo || ''}`, 'success')
      setCheckRefresh(n => n + 1)
    } catch (e: any) {
      toast(e?.message || '生成失败', 'error')
    } finally {
      setCheckReporting(false)
    }
  }

  return (
    <div className="card">
      <div className="card-title veh-card-title">
        <Icon name="vehicles" size={18} chip />
        {view === 'check' ? '车辆盘点' : view === 'maintenance' ? '维保管理' : '车辆台账'}
        {
}
        {view === 'list' && <span className="card-title-count">共 {total} 台</span>}
        <div className="toolbar-actions" style={{ marginLeft: 'auto' }}>
          {}
          {view === 'list' && (
            <>
              <button className="btn-sm btn-sm-default btn-icon-sm" onClick={load} disabled={loading}>
                <Icon name="refresh" size={15} /><span className="btn-label">刷新</span>
              </button>
              <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={() => {
                setEditId(null); setEditStatus0(''); setImageUrl(''); setForm(emptyVehicle()); setErrors({})
                setImgError('')
                setShowModal(true)
              }}>
                <Icon name="create-order" size={15} color="#fff" /><span className="btn-label">新增车辆</span>
              </button>
              <OverflowMenu
                items={[
                  { key: 'lookup', label: '扫码查询', icon: 'qrcode', onClick: () => setShowLookup(true) },
                  { key: 'calendar', label: '档期日历', icon: 'reports', onClick: () => setShowCalendar(true) },
                  { key: 'batch-create', label: '批量新增', icon: 'create-order', onClick: () => setShowBatchCreate(true) },
                ]}
              />
            </>
          )}
          {
}
          {view === 'check' && (
            <button
              className="btn-sm btn-sm-primary btn-icon-sm"
              onClick={genCheckReport}
              disabled={checkReporting}
              title="生成盘点报表"
            >
              <Icon name="reports" size={15} color="#fff" />
              <span className="btn-label">{checkReporting ? '生成中…' : '生成报表'}</span>
            </button>
          )}
          {}
          {view === 'maintenance' && maintTab === 'work' && (
            <>
              <button className="btn-sm btn-sm-primary btn-icon-sm" onClick={() => window.dispatchEvent(new CustomEvent('maintenance-add-work'))}>
                <Icon name="create-order" size={15} color="#fff" /><span className="btn-label">新增工单</span>
              </button>
            </>
          )}
        </div>
      </div>

      <div className="toolbar">
        <div className="tab-switch">
          {}
          {isAdmin && (
            <>
              <button className={`tab-btn ${view === 'list' ? 'active' : ''}`} onClick={() => setView('list')}>
                车辆台账
              </button>
              <button className={`tab-btn ${view === 'check' ? 'active' : ''}`} onClick={() => setView('check')}>
                车辆盘点
              </button>
            </>
          )}
          {}
          <button className={`tab-btn ${view === 'maintenance' ? 'active' : ''}`} onClick={() => setView('maintenance')}>
            维保管理
          </button>
        </div>
        {view === 'list' && (
          <span className="title-chips">
            {countsRows.map(c => (
              <span key={c.s} className={`status-tag ${VEHICLE_BADGE[c.s] || 'status-default'}`}>{c.s} {c.n}</span>
            ))}
          </span>
        )}
        {view === 'list' && (
        <>
        <div className="search-box">
          <input placeholder="搜索车牌号 / 品牌" value={keyword} onChange={e => setKeyword(e.target.value)} />
          <select value={status} onChange={e => setStatus(e.target.value)}>
            <option value="">全部状态</option>
            {STATUSES.map(s => <option key={s} value={s}>{s}</option>)}
          </select>
          {(keyword || status) && (
            <button className="btn-sm btn-sm-default" title="重置筛选条件"
              onClick={() => { setKeyword(''); setStatus('') }}>
              <Icon name="refresh" size={14} /><span className="btn-label">重置</span>
            </button>
          )}
        </div>
        </>
        )}
      </div>

      {}
      {view === 'check' ? (
        <VehicleCheckPanel refreshToken={checkRefresh} />
      ) : view === 'maintenance' ? (
        <>
          <div className="tab-switch maint-subtabs">
            <button className={`tab-btn ${maintTab === 'work' ? 'active' : ''}`} onClick={() => setMaintTab('work')}>维保工单</button>
            <button className={`tab-btn ${maintTab === 'plan' ? 'active' : ''}`} onClick={() => setMaintTab('plan')}>保养计划</button>
            <button className={`tab-btn ${maintTab === 'parts' ? 'active' : ''}`} onClick={() => setMaintTab('parts')}>配件库存</button>
            <button className={`tab-btn ${maintTab === 'assets' ? 'active' : ''}`} onClick={() => setMaintTab('assets')}>车辆档案</button>
          </div>
          {maintTab === 'plan' ? <MaintenancePlanPanel /> : maintTab === 'parts' ? <SparePartPanel /> : maintTab === 'assets' ? <VehicleAssetPanel /> : <MaintenancePanel />}
        </>
      ) : (
      <>
      {isAdmin && selected.length > 0 && (
        <div className="batch-bar">
          <span className="batch-bar-info">已选 <strong>{selected.length}</strong> 辆车辆</span>
          <div className="batch-bar-actions">
            <button className="btn-sm btn-sm-primary" onClick={() => setShowBatchEdit(true)}>
              <Icon name="vehicles" size={14} color="#fff" />批量编辑
            </button>
            <button className="btn-sm btn-sm-default" onClick={clearSelection}>
              <Icon name="close" size={13} />取消选择
            </button>
          </div>
        </div>
      )}
      <div className="table-wrap">
        <table className="data-table with-checkbox vehicle-table">
          <thead>
            <tr>
              {isAdmin && <th className="col-check"><input type="checkbox" checked={allSelected} onChange={toggleSelectAll} aria-label="全选" /></th>}
              <th>车辆</th>
              <th className="col-hide-sm">
                <span className="th-with-filter">品牌</span>
                <DictThFilter options={brandOptions} value={brandFilter} onChange={setBrandFilter} />
              </th>
              <th className="col-hide-lg col-hide-sm">车架号</th>
              <SortTh label="采购时间" active={sortBy === 'buyTime'} dir={sortDir}
                      onClick={() => toggleSort('buyTime')} className="col-hide-lg col-hide-sm" />
              <SortTh label="购入价" active={sortBy === 'buyPrice'} dir={sortDir}
                      onClick={() => toggleSort('buyPrice')} className="num col-hide-md col-hide-sm" />
              <SortTh label="日租金" active={sortBy === 'dailyRent'} dir={sortDir}
                      onClick={() => toggleSort('dailyRent')} className="num" />
              <SortTh label="押金" active={sortBy === 'deposit'} dir={sortDir}
                      onClick={() => toggleSort('deposit')} className="num col-hide-sm" />
              <th>状态</th><th>操作</th>
            </tr>
          </thead>
          <tbody>
            {paged.map(v => (
              <tr key={v.vehicleId}>
                {isAdmin && <td className="col-check" data-label="选择"><input type="checkbox" checked={selected.includes(v.vehicleId)} onChange={() => toggleSelect(v.vehicleId)} aria-label={`选择车辆 ${v.vehicleNo}`} /></td>}
                <td>
                  <span className="vehicle-name-cell">
                    {thumb(v, setLightbox)}
                    <span className="vehicle-name-text">
                      <strong>{v.vehicleNo}</strong>
                      <small>{v.brand || '未填写品牌'}</small>
                    </span>
                  </span>
                </td>
                <td className="col-hide-sm">{v.brand || '—'}</td>
                <td className="mono col-hide-lg col-hide-sm">{v.frameNumber || '—'}</td>
                <td className="cell-time col-hide-lg col-hide-sm">{fmtD(v.buyTime)}</td>
                <td className="num col-hide-md col-hide-sm">¥{v.buyPrice ?? '—'}</td>
                {}
                <td className="num">
                  {v.dailyRent != null
                    ? `¥${v.dailyRent}/天`
                    : <span className="text-muted">默认价</span>}
                </td>
                <td className="num col-hide-sm">
                  {v.deposit != null
                    ? `¥${v.deposit}`
                    : <span className="text-muted">默认价</span>}
                </td>
                <td>
                  <select
                    className={`inline-select status-select-${VEHICLE_BADGE[v.vehicleStatus]?.replace('status-', '') || 'default'}`}
                    value={v.vehicleStatus}
                    onChange={e => handleStatus(v, e.target.value)}
                  >
                    {STATUSES.map(s => <option key={s} value={s}>{s}</option>)}
                  </select>
                </td>
                <td>
                  {}
                  <RowActions items={[
                    { key: 'archive', label: '档案', icon: 'orders', tone: 'default', onClick: () => setArchiveVehicle(v) },
                    { key: 'qr', label: '二维码', icon: 'qrcode', tone: 'default', onClick: () => setQrVehicle(v) },
                    { key: 'edit', label: '编辑', icon: 'replace', tone: 'default', onClick: () => handleEdit(v) },
                    { key: 'delete', label: '删除', icon: 'trash', tone: 'danger', onClick: () => handleDelete(v) },
                  ]} />
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      {}
      {!loading && total > 0 && (
        <Pagination
          total={total} page={page} pageSize={pageSize} onChange={setPage}
          onPageSizeChange={n => { setPageSize(n); setPage(1) }}
        />
      )}

      {loading && <div className="loading-line"><Icon name="refresh" size={18} />数据加载中…</div>}
      {!loading && total === 0 && (
        <div className="empty">
          <Icon name="empty" size={40} chip />
          <div>{list.length === 0 ? '暂无车辆数据' : '没有符合条件的车辆'}</div>
        </div>
      )}
      </>
      )}

      {showModal && (
        <div className="modal-overlay" onClick={closeAndReset}>
          <div className="modal" onClick={e => e.stopPropagation()}>
            <div className="modal-header">
              <span>{editId ? '编辑车辆' : '新增车辆'}</span>
              <button className="close-btn" onClick={closeAndReset}><Icon name="close" size={15} /></button>
            </div>
            <div className="modal-body">
              <div className="form-group">
                <label>车牌号 / 车辆编号 <span className="req">*</span></label>
                <input
                  className={errors.vehicleNo ? 'has-error' : ''}
                  value={form.vehicleNo}
                  onChange={e => setForm({ ...form, vehicleNo: e.target.value })}
                  placeholder="例如：桂A001"
                />
                <div className="field-hint">
                  车辆上路的法定牌照号，<strong>全店唯一</strong>：订单、小票、收款二维码都按它识别车辆，重号会导致账目张冠李戴。
                </div>
                {errors.vehicleNo && <div className="field-error">{errors.vehicleNo}</div>}
              </div>
              <div className="form-group">
                <label>品牌 <span className="req">*</span></label>
                <input
                  className={errors.brand ? 'has-error' : ''}
                  value={form.brand}
                  onChange={e => setForm({ ...form, brand: e.target.value })}
                  placeholder="例如：雅迪、爱玛"
                />
                <div className="field-hint">
                  品牌<strong>可以重复</strong>：同一品牌可以有很多辆车（如两台阿斯顿马丁），靠车牌号 / 车架号区分，无需唯一。
                </div>
                {errors.brand && <div className="field-error">{errors.brand}</div>}
              </div>
              <div className="form-group">
                <label>车架号</label>
                <input value={form.frameNumber} onChange={e => setForm({ ...form, frameNumber: e.target.value })} placeholder="可选" />
                <div className="field-hint">
                  厂家出厂编号（VIN），<strong>一车一号</strong>，是区分同品牌同型号不同车辆的最终依据；选填，填后不能与其它车辆重复。
                </div>
              </div>
              <div className="form-row">
                <div className="form-group">
                  <label>采购时间</label>
                  <input
                    type="date"
                    value={form.buyTime}
                    onChange={e => setForm({ ...form, buyTime: e.target.value })}
                  />
                </div>
                <div className="form-group">
                  <label>购入价（元）</label>
                  <input
                    type="number"
                    className={errors.buyPrice ? 'has-error' : ''}
                    value={form.buyPrice}
                    onChange={e => setForm({ ...form, buyPrice: e.target.value })}
                  />
                  {errors.buyPrice && <div className="field-error">{errors.buyPrice}</div>}
                </div>
              </div>
              <div className="form-row">
                <div className="form-group">
                  <label>日租金（元/天）</label>
                  <input
                    type="number"
                    className={errors.dailyRent ? 'has-error' : ''}
                    value={form.dailyRent}
                    onChange={e => setForm({ ...form, dailyRent: e.target.value })}
                    placeholder="留空用系统默认价"
                  />
                  {errors.dailyRent && <div className="field-error">{errors.dailyRent}</div>}
                </div>
                <div className="form-group">
                  <label>押金（元）</label>
                  <input
                    type="number"
                    className={errors.deposit ? 'has-error' : ''}
                    value={form.deposit}
                    onChange={e => setForm({ ...form, deposit: e.target.value })}
                    placeholder="留空用系统默认价"
                  />
                  {errors.deposit && <div className="field-error">{errors.deposit}</div>}
                </div>
              </div>
              <div className="field-hint">
                每辆车可以有自己的租金与押金，下单、结算、续租都按本车价格核算；留空则回退到「系统配置」里的默认价。
              </div>

              {}
              <div className="form-group">
                <label>车辆图片</label>
                <div className="photo-box">
                  {shownImages.length > 0 ? (
                    <div className="picker-thumbs">
                      {shownImages.map(img => (
                        <div key={img.key} className={`picker-thumb ${img.primary ? 'is-primary' : ''}`}>
                          <img src={img.preview} alt="车辆图片" onClick={() => setLightbox(img.preview)} title="点击放大" />
                          {img.primary && <span className="picker-badge">主图</span>}
                          <div className="picker-ops">
                            <button className="picker-op" onClick={() => {
                              if (editId) { fileInputRef.current?.click(); return }
                              replaceKey.current = img.key
                              fileInputRef.current?.click()
                            }}>
                              <Icon name="replace" size={11} />替换
                            </button>
                            {!editId && (
                              <button className="picker-op" onClick={() => removePending(img.key)}>
                                <Icon name="close" size={11} />删除
                              </button>
                            )}
                          </div>
                        </div>
                      ))}
                    </div>
                  ) : (
                    <div className="photo-box-empty">
                      <Icon name="camera" size={22} />
                      <span>暂无照片，点击下方按钮上传</span>
                    </div>
                  )}
                </div>
                <div className="img-picker-row">
                  <label className={`upload-trigger ${uploading ? 'is-loading' : ''}`}>
                    <Icon name={uploading ? 'refresh' : 'upload'} size={15} color="#fff" />
                    {uploading ? '上传中…' : editId && imageUrl ? '替换图片' : '选择图片'}
                    <input
                      ref={fileInputRef}
                      type="file"
                      accept="image/jpeg,image/png,image/webp,image/gif"
                      multiple={!editId}
                      disabled={uploading}
                      onChange={onFileInputChange}
                      style={{ display: 'none' }}
                    />
                  </label>
                  {}
                  <label className="upload-trigger camera-trigger">
                    <Icon name="camera" size={15} color="#fff" />
                    拍照上传
                    <input
                      type="file"
                      accept="image/*"
                      capture="environment"
                      disabled={uploading}
                      onChange={onFileInputChange}
                      style={{ display: 'none' }}
                    />
                  </label>
                  {
}
                  <AiImagePanel editId={editId} vehicle={form} onUse={handleAiUse} />
                  <span className="upload-hint">
                    支持 jpg / png / webp / gif，单张不超过 {MAX_IMG_MB}MB
                    {!editId && `，最多 ${MAX_IMAGES} 张，第一张为主图`}
                  </span>
                  {editId && imageUrl && (
                    <button className="btn-sm btn-sm-default" onClick={handleRemoveImage} disabled={uploading}>
                      <Icon name="close" size={13} />清除图片
                    </button>
                  )}
                </div>
                {imgError && <div className="field-error">{imgError}</div>}
                {!editId && pendingImages.length >= MAX_IMAGES && (
                  <div className="field-hint">已达 {MAX_IMAGES} 张上限，可先删除再添加。</div>
                )}
              </div>

              <div className="form-group">
                <label>车辆状态</label>
                <select value={form.vehicleStatus} onChange={e => setForm({ ...form, vehicleStatus: e.target.value })}>
                  {
}
                  {(form.vehicleStatus === '在租' ? STATUSES : SELECTABLE_STATUSES)
                    .map(s => <option key={s} value={s}>{s}</option>)}
                </select>
                {}
                <div className="field-hint">「在租」由开单流程自动生成，不可手工选择；如需出租请在「租赁订单 → 创建订单」中开单。</div>
                {}
                {editId && (
                  <div className="field-hint">更改车辆状态需二次输入管理员登录密码，保存时会弹出校验。</div>
                )}
              </div>
            </div>
            <div className="modal-footer">
              <button className="btn-sm btn-sm-default" onClick={closeAndReset}>取消</button>
              <button className="btn-sm btn-sm-primary" onClick={handleSave}>保存</button>
            </div>
          </div>
        </div>
      )}

      {}
      {qrVehicle && <VehicleQrModal vehicle={qrVehicle} onClose={() => setQrVehicle(null)} />}
      {archiveVehicle && (
        <VehicleArchiveModal
          vehicleId={archiveVehicle.vehicleId}
          vehicleNo={archiveVehicle.vehicleNo}
          onClose={() => setArchiveVehicle(null)}
        />
      )}

      {showCalendar && <VehicleCalendarModal onClose={() => setShowCalendar(false)} />}

      {}
      {showLookup && <VehicleQrLookup onClose={() => setShowLookup(false)} />}

      {}
      {lightbox && <ImageLightbox src={lightbox} alt="车辆图片" onClose={() => setLightbox(null)} />}

      {}
      {showBatchCreate && (
        <BatchCreateModal
          onClose={() => setShowBatchCreate(false)}
          onDone={load}
        />
      )}
      {showBatchEdit && (
        <BatchEditModal
          ids={selected}
          onClose={() => setShowBatchEdit(false)}
          onDone={() => { setSelected([]); load() }}
        />
      )}
    </div>
  )
}
