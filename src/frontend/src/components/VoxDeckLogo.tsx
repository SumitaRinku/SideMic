import { useId } from 'react'

/** Shared app emblem matching IconGenerator.RenderAppBitmap (rounded gradient tile + 4-bar waveform). */
export function VoxDeckLogo({ className = 'w-6 h-6' }: { className?: string }) {
  const gradId = useId()
  return (
    <svg viewBox="4.5 4.5 91 91" className={className} aria-hidden="true">
      <defs>
        <linearGradient id={gradId} x1="0%" y1="0%" x2="100%" y2="100%">
          <stop offset="0%" stopColor="#f97316" />
          <stop offset="100%" stopColor="#ea580c" />
        </linearGradient>
      </defs>
      <rect x="4.5" y="4.5" width="91" height="91" rx="24" fill={`url(#${gradId})`} />
      <rect x="21.25" y="35" width="9.5" height="30" rx="4.75" fill="#ffffff" />
      <rect x="37.25" y="22" width="9.5" height="56" rx="4.75" fill="#ffffff" />
      <rect x="53.25" y="14" width="9.5" height="72" rx="4.75" fill="#ffffff" />
      <rect x="69.25" y="28" width="9.5" height="44" rx="4.75" fill="#ffffff" />
    </svg>
  )
}
