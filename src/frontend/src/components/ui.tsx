import { useEffect } from 'react'
import { X } from 'lucide-react'
import { StudioSlider } from './StudioSlider'

export function Modal({
  title,
  onClose,
  width = 520,
  headerRight,
  footer,
  children,
}: {
  title: string
  onClose?: () => void
  width?: number
  headerRight?: React.ReactNode
  footer?: React.ReactNode
  children: React.ReactNode
}) {
  useEffect(() => {
    if (!onClose) return
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && onClose()
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onClose])

  return (
    <div
      className="fixed inset-0 z-50 bg-black/55 flex items-center justify-center p-6"
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose?.()
      }}
    >
      <div
        style={{ width, boxShadow: 'var(--shadow-pop)' }}
        className="max-w-full max-h-[86vh] rounded-xl bg-surface flex flex-col overflow-hidden"
      >
        <div className="h-12 pl-5 pr-3 flex items-center justify-between border-b border-subtle shrink-0">
          <h2 className="text-[14px] font-semibold text-primary">{title}</h2>
          <div className="flex items-center gap-1">
            {headerRight}
            {onClose && (
              <button type="button" onClick={onClose} className="icon-btn">
                <X className="w-4 h-4" />
              </button>
            )}
          </div>
        </div>
        <div className="flex-1 overflow-y-auto">{children}</div>
        {footer && (
          <div className="h-14 px-5 flex items-center justify-between border-t border-subtle shrink-0">{footer}</div>
        )}
      </div>
    </div>
  )
}

export function Section({ title, action, children }: { title?: string; action?: React.ReactNode; children: React.ReactNode }) {
  return (
    <section className="px-5 py-4 border-b border-subtle last:border-b-0">
      {(title || action) && (
        <div className="flex items-center justify-between mb-2.5 min-h-6">
          {title && <h3 className="section-label">{title}</h3>}
          {action}
        </div>
      )}
      <div className="space-y-1">{children}</div>
    </section>
  )
}

/** Label on the left, control on the right. */
export function Row({ label, hint, children }: { label: React.ReactNode; hint?: React.ReactNode; children?: React.ReactNode }) {
  return (
    <div className="min-h-9 flex items-center justify-between gap-4">
      <div className="min-w-0">
        <div className="text-[12.5px] text-primary">{label}</div>
        {hint && <div className="text-[11.5px] text-muted truncate">{hint}</div>}
      </div>
      <div className="flex items-center gap-2 shrink-0">{children}</div>
    </div>
  )
}

export function Toggle({ checked, onChange }: { checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      onClick={() => onChange(!checked)}
      className={`relative w-8 h-[18px] rounded-full transition-colors cursor-pointer ${
        checked ? 'bg-[var(--accent)]' : 'bg-[var(--border-strong)]'
      }`}
    >
      <span
        className={`absolute top-[2px] left-[2px] w-[14px] h-[14px] rounded-full bg-white shadow-sm transition-transform ${
          checked ? 'translate-x-[14px]' : ''
        }`}
      />
    </button>
  )
}

/** Slider with a right-aligned value readout. */
export function SliderRow({
  label,
  hint,
  value,
  min,
  max,
  step,
  format,
  disabled = false,
  onChange,
  onDoubleClick,
}: {
  label: React.ReactNode
  hint?: React.ReactNode
  value: number
  min: number
  max: number
  step: number
  format: (v: number) => string
  disabled?: boolean
  onChange: (v: number) => void
  onDoubleClick?: () => void
}) {
  return (
    <Row label={label} hint={hint}>
      <div className={`flex items-center gap-2 ${disabled ? 'opacity-45 pointer-events-none' : ''}`}>
        <StudioSlider
          value={value}
          min={min}
          max={max}
          step={step}
          disabled={disabled}
          onChange={onChange}
          onDoubleClick={onDoubleClick}
          className="w-40"
        />
        <span className="w-16 text-right text-[12px] tnum text-secondary">{format(value)}</span>
      </div>
    </Row>
  )
}

export function Select({
  value,
  onChange,
  children,
  className = '',
}: {
  value: string
  onChange: (v: string) => void
  children: React.ReactNode
  className?: string
}) {
  return (
    <select value={value} onChange={(e) => onChange(e.target.value)} className={`field cursor-pointer ${className}`}>
      {children}
    </select>
  )
}

export function StatusNote({ tone, children }: { tone: 'ok' | 'error' | 'warn'; children: React.ReactNode }) {
  const dot = { ok: 'bg-success', error: 'bg-danger', warn: 'bg-warning' }[tone]
  return (
    <div className="flex items-start gap-2 text-[12px] text-secondary">
      <span className={`w-1.5 h-1.5 rounded-full mt-[6px] shrink-0 ${dot}`} />
      <span>{children}</span>
    </div>
  )
}
