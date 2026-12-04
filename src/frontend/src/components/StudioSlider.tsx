import type { CSSProperties } from 'react'

interface StudioSliderProps {
  value: number
  min: number
  max: number
  step: number
  onChange: (v: number) => void
  onDoubleClick?: () => void
  disabled?: boolean
  className?: string
}

/**
 * Range input that keeps its filled-track `--fill` in sync inline, so no global observer has to
 * watch the document for slider mutations.
 */
export function StudioSlider({
  value,
  min,
  max,
  step,
  onChange,
  onDoubleClick,
  disabled,
  className = '',
}: StudioSliderProps) {
  const pct = max > min ? Math.max(0, Math.min(100, ((value - min) / (max - min)) * 100)) : 0

  return (
    <input
      type="range"
      min={min}
      max={max}
      step={step}
      value={value}
      disabled={disabled}
      onChange={(e) => onChange(Number(e.target.value))}
      onDoubleClick={onDoubleClick}
      style={{ '--fill': `${pct}%` } as CSSProperties}
      className={`studio-slider ${className}`}
    />
  )
}
