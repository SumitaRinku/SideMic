import { HelpTip } from './HelpTip'
import { useEffect, useId, useRef } from 'react'
import { CircleCheck, CircleX, TriangleAlert, X } from 'lucide-react'
import { tFor } from '../i18n/translations'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'
import { StudioSlider } from './StudioSlider'

export function Modal({
  open = true,
  title,
  onClose,
  width = 520,
  height,
  headerRight,
  footer,
  children,
}: {
  open?: boolean
  title: string
  onClose?: () => void
  width?: number
  /** A fixed height (capped by the window), for modals whose content changes size, like tabbed ones. */
  height?: number
  headerRight?: React.ReactNode
  footer?: React.ReactNode
  children: React.ReactNode
}) {
  const titleId = useId()
  const dialogRef = useRef<HTMLDivElement>(null)
  const { mounted, state } = usePresence(open, 140)
  const closeLabel = tFor(useSideMicStore((s) => s.settings.language)).close

  useEffect(() => {
    if (!open) return
    const previousFocus = document.activeElement as HTMLElement | null
    const dialog = dialogRef.current
    if (dialog && !dialog.contains(previousFocus)) {
      dialog.focus({ preventScroll: true })
    }
    return () => {
      if (previousFocus && document.contains(previousFocus)) {
        previousFocus.focus({ preventScroll: true })
      }
    }
  }, [open])

  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !e.defaultPrevented && onClose) {
        onClose()
        return
      }
      if (e.key === 'Tab' && dialogRef.current) {
        const active = document.activeElement as HTMLElement | null
        // Allow interactions with portaled dropdowns (Select renders listbox into document.body).
        if (active?.closest('[role="listbox"]')) return
        const focusables = Array.from(
          dialogRef.current.querySelectorAll<HTMLElement>(
            'button:not([disabled]), [href], input:not([disabled]), select:not([disabled]), textarea:not([disabled]), [tabindex]:not([tabindex="-1"])',
          ),
        ).filter((el) => el.offsetParent !== null)
        if (focusables.length === 0) return
        const first = focusables[0]
        const last = focusables[focusables.length - 1]
        if (e.shiftKey) {
          if (!active || !dialogRef.current.contains(active) || active === first || active === dialogRef.current) {
            e.preventDefault()
            last.focus()
          }
        } else if (!active || !dialogRef.current.contains(active) || active === last) {
          e.preventDefault()
          first.focus()
        }
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open, onClose])

  if (!mounted) return null

  return (
    <div
      data-state={state}
      className={`vox-backdrop fixed inset-0 z-50 bg-[var(--scrim)] flex items-center justify-center p-6 ${
        state === 'exit' ? 'pointer-events-none' : ''
      }`}
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) onClose?.()
      }}
    >
      <div
        ref={dialogRef}
        role="dialog"
        aria-modal="true"
        aria-labelledby={titleId}
        tabIndex={-1}
        data-state={state}
        style={{ width, height, boxShadow: 'var(--shadow-pop)' }}
        className="vox-modal max-w-full max-h-[86vh] rounded-2xl bg-surface flex flex-col overflow-hidden outline-none"
      >
        <div className="h-[52px] px-6 flex items-center justify-between border-b border-subtle shrink-0">
          <h2 id={titleId} className="text-(length:--fs-16) font-semibold tracking-[-0.01em] text-primary">{title}</h2>
          <div className="flex items-center gap-1">
            {headerRight}
            {onClose && (
              <button type="button" onClick={onClose} aria-label={closeLabel} title={`${closeLabel} (Esc)`} className="icon-btn -mr-1.5">
                <X className="w-4 h-4" />
              </button>
            )}
          </div>
        </div>
        <div className={height ? 'flex-1 min-h-0 flex' : 'flex-1 overflow-y-auto'}>{children}</div>
        {footer && (
          <div className="h-14 px-6 flex items-center justify-between border-t border-subtle shrink-0">{footer}</div>
        )}
      </div>
    </div>
  )
}

export function Section({
  title,
  help,
  action,
  children,
}: {
  title?: string
  /** Fuller explanation behind a question mark next to the title. */
  help?: React.ReactNode
  action?: React.ReactNode
  children: React.ReactNode
}) {
  return (
    <section className="px-6 py-4 border-b border-subtle last:border-b-0">
      {(title || action) && (
        <div className="flex items-center justify-between mb-2 min-h-6">
          {title && (
            <h3 className="section-label">
              {title}
              {help && <HelpTip>{help}</HelpTip>}
            </h3>
          )}
          {action}
        </div>
      )}
      <div className="space-y-1">{children}</div>
    </section>
  )
}

/** Label on the left, control on the right. */
export function Row({
  label,
  hint,
  help,
  children,
}: {
  label: React.ReactNode
  /** Short status line under the label; for explanations use `help`. */
  hint?: React.ReactNode
  /** Fuller explanation behind a question mark next to the label. */
  help?: React.ReactNode
  children?: React.ReactNode
}) {
  return (
    <div className={`min-h-9 flex items-center justify-between gap-4 ${hint ? 'py-1' : ''}`}>
      <div className="min-w-0">
        <div className="text-(length:--fs-13) text-primary">
          {label}
          {help && <HelpTip>{help}</HelpTip>}
        </div>
        {hint && <div className="text-(length:--fs-12) text-muted leading-snug">{hint}</div>}
      </div>
      <div className="flex items-center gap-2 shrink-0">{children}</div>
    </div>
  )
}

export function Collapse({
  open,
  className = '',
  children,
}: {
  open: boolean
  className?: string
  children: React.ReactNode
}) {
  const { mounted } = usePresence(open, 200)
  return (
    <div className={`vox-collapse ${className}`} data-open={open} aria-hidden={!open || undefined}>
      <div className="vox-collapse-inner">{mounted ? children : null}</div>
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
      className={`relative w-8 h-[18px] rounded-full transition-colors duration-150 cursor-pointer active:scale-95 ${
        checked ? 'bg-[var(--accent)]' : 'bg-[var(--border-strong)]'
      }`}
    >
      <span
        className={`absolute top-[2px] left-[2px] w-[14px] h-[14px] rounded-full bg-white shadow-sm transition-transform duration-200 ease-[cubic-bezier(0.16,1,0.3,1)] ${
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
  help,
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
  help?: React.ReactNode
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
    <Row label={label} hint={hint} help={help}>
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
        <span className="w-16 text-right text-(length:--fs-12) tnum text-secondary">{format(value)}</span>
      </div>
    </Row>
  )
}

export { Select } from './Select'

export function StatusNote({ tone, children }: { tone: 'ok' | 'error' | 'warn'; children: React.ReactNode }) {
  const Icon = { ok: CircleCheck, error: CircleX, warn: TriangleAlert }[tone]
  const color = { ok: 'text-success', error: 'text-danger', warn: 'text-warning' }[tone]
  return (
    <div className="flex items-start gap-2 text-(length:--fs-12) text-secondary">
      <Icon className={`w-3.5 h-3.5 mt-[2px] shrink-0 ${color}`} />
      <span>{children}</span>
    </div>
  )
}
