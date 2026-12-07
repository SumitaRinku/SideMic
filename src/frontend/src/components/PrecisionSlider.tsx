import { memo, useCallback, useEffect, useRef, useState } from 'react'
import { Minus, Plus } from 'lucide-react'

interface PrecisionSliderProps {
  value: number
  min: number
  max: number
  step: number
  fineStep?: number
  coarseStep: number
  defaultValue: number
  format: (v: number) => string
  formatEdit: (v: number) => string
  parseEdit: (raw: string) => number | null
  readoutWidthClass?: string
  ariaLabel?: string
  decreaseTitle: string
  increaseTitle: string
  readoutTitle: string
  onChange: (v: number) => void
  onCommit: (v: number) => void
}

export const PrecisionSlider = memo(function PrecisionSlider({
  value,
  min,
  max,
  step,
  fineStep,
  coarseStep,
  defaultValue,
  format,
  formatEdit,
  parseEdit,
  readoutWidthClass = 'w-12',
  ariaLabel,
  decreaseTitle,
  increaseTitle,
  readoutTitle,
  onChange,
  onCommit,
}: PrecisionSliderProps) {
  const wrapRef = useRef<HTMLDivElement | null>(null)
  const [editing, setEditing] = useState(false)
  const [editText, setEditText] = useState('')

  const effectiveFine = fineStep ?? step

  const clampRound = useCallback(
    (raw: number) => {
      const clamped = Math.min(max, Math.max(min, raw))
      const decimals = (step.toString().split('.')[1] ?? '').length
      const snapped = Math.round(clamped / step) * step
      return Number(Math.min(max, Math.max(min, snapped)).toFixed(decimals))
    },
    [min, max, step]
  )

  // Callers pass inline arrows and the value changes on every drag tick, so keeping both in refs
  // lets the wheel listener stay mounted instead of being torn down and re-added each render.
  const valueRef = useRef(value)
  valueRef.current = value
  const onCommitRef = useRef(onCommit)
  onCommitRef.current = onCommit

  useEffect(() => {
    const el = wrapRef.current
    if (!el) return
    const onWheel = (e: WheelEvent) => {
      if (editing) return
      e.preventDefault()
      const delta = e.deltaY < 0 ? 1 : -1
      const inc = e.shiftKey ? coarseStep : effectiveFine
      onCommitRef.current(clampRound(valueRef.current + delta * inc))
    }
    el.addEventListener('wheel', onWheel, { passive: false })
    return () => el.removeEventListener('wheel', onWheel)
  }, [editing, coarseStep, effectiveFine, clampRound])

  const startEdit = () => {
    setEditText(formatEdit(value))
    setEditing(true)
  }

  const commitEdit = () => {
    const parsed = parseEdit(editText)
    setEditing(false)
    if (parsed !== null && Number.isFinite(parsed)) {
      onCommit(clampRound(parsed))
    }
  }

  const pct = max > min ? Math.max(0, Math.min(100, ((value - min) / (max - min)) * 100)) : 0

  return (
    <div ref={wrapRef} className="flex items-center gap-1 flex-1 min-w-0">
      <button
        type="button"
        title={decreaseTitle}
        onClick={(e) => onCommit(clampRound(value - (e.shiftKey ? coarseStep : effectiveFine)))}
        className="w-5 h-5 rounded flex items-center justify-center text-muted hover:text-primary hover-surface cursor-pointer shrink-0"
      >
        <Minus className="w-3 h-3" />
      </button>

      <input
        type="range"
        min={min}
        max={max}
        step={step}
        value={value}
        aria-label={ariaLabel}
        style={{ '--fill': `${pct}%` } as React.CSSProperties}
        onChange={(e) => onChange(Number(e.target.value))}
        onDoubleClick={() => onCommit(defaultValue)}
        className="flex-1 min-w-[48px] studio-slider"
      />

      <button
        type="button"
        title={increaseTitle}
        onClick={(e) => onCommit(clampRound(value + (e.shiftKey ? coarseStep : effectiveFine)))}
        className="w-5 h-5 rounded flex items-center justify-center text-muted hover:text-primary hover-surface cursor-pointer shrink-0"
      >
        <Plus className="w-3 h-3" />
      </button>

      {editing ? (
        <input
          type="text"
          autoFocus
          value={editText}
          onFocus={(e) => e.currentTarget.select()}
          onChange={(e) => setEditText(e.target.value)}
          onBlur={commitEdit}
          onKeyDown={(e) => {
            if (e.key === 'Enter') {
              e.currentTarget.blur()
            } else if (e.key === 'Escape') {
              e.preventDefault()
              e.stopPropagation()
              setEditing(false)
            }
          }}
          className={`${readoutWidthClass} h-6 px-1 text-right text-(length:--fs-11-5) tnum bg-inset border border-[var(--accent)]/60 rounded text-primary outline-none shrink-0`}
        />
      ) : (
        <button
          type="button"
          onClick={startEdit}
          title={readoutTitle}
          className={`${readoutWidthClass} h-6 px-1 text-right text-(length:--fs-11-5) tnum text-secondary hover:text-primary hover-surface rounded cursor-text shrink-0`}
        >
          {format(value)}
        </button>
      )}
    </div>
  )
})
