import { Check } from 'lucide-react'
import { useT } from '../i18n/translations'
import { PALETTE } from '../lib/colors'
import { useSideMicStore } from '../store/useSideMicStore'

/**
 * The palette as a row of swatches. With `followColor`, a first swatch stands for "no color of its own, use the
 * category's", which is what the empty value means.
 */
export function ColorSwatches({
  value,
  onChange,
  followColor,
  label,
}: {
  value: string
  onChange: (color: string) => void
  /** The category's color, offered as the "follow the category" choice. */
  followColor?: string
  label: string
}) {
  const language = useSideMicStore((s) => s.settings.language)
  const t = useT(language)
  const current = value.toLowerCase()

  const swatch = (key: string, color: string, name: string, checked: boolean, choose: () => void, ring = false) => (
    <button
      key={key}
      type="button"
      role="radio"
      aria-checked={checked}
      aria-label={name}
      title={name}
      onClick={choose}
      style={{ backgroundColor: color, '--tw-ring-color': color } as React.CSSProperties}
      className={`relative w-4 h-4 rounded-full cursor-pointer transition-transform flex items-center justify-center ${
        checked ? 'ring-2 ring-offset-1 ring-offset-[var(--bg-surface)]' : 'hover:scale-110'
      } ${ring ? 'outline outline-1 outline-offset-1 outline-dashed outline-[var(--border-strong)]' : ''}`}
    >
      {checked && <Check className="w-2.5 h-2.5 text-white drop-shadow" strokeWidth={3} />}
    </button>
  )

  return (
    <div role="radiogroup" aria-label={label} className="flex items-center gap-1 flex-wrap">
      {followColor !== undefined && (
        <>
          {swatch('follow', followColor, t.followCategory, value === '', () => onChange(''), true)}
          <span className="w-px h-4 bg-[var(--border-subtle)] mx-0.5" aria-hidden />
        </>
      )}
      {PALETTE.map((hex, i) =>
        swatch(hex, hex, t.colorNames[i], value !== '' && current === hex.toLowerCase(), () => onChange(hex))
      )}
    </div>
  )
}
