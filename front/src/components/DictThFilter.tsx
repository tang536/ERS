import Icon from './Icon'

interface DictThFilterProps {
  options: string[]
  value: string
  onChange: (v: string) => void
}

export default function DictThFilter({ options, value, onChange }: DictThFilterProps) {
  return (
    <span className="th-filter-wrap">
      <select
        className={`th-filter ${value ? 'is-active' : ''}`}
        value={value}
        title="按数据字典筛选项过滤"
        onClick={e => e.stopPropagation()}
        onChange={e => onChange(e.target.value)}
      >
        <option value="">全部</option>
        {options.map(o => <option key={o} value={o}>{o}</option>)}
      </select>
      {value ? (
        <span className="th-filter-clear" title="清除筛选" onClick={() => onChange('')}>
          <Icon name="close" size={11} />
        </span>
      ) : null}
    </span>
  )
}
