export function formatSec(sec: number): string {
  if (!Number.isFinite(sec) || sec <= 0) return '0:00'
  const m = Math.floor(sec / 60)
  const s = Math.floor(sec % 60)
  if (m > 0) return `${m}:${s.toString().padStart(2, '0')}`
  return sec < 10 ? `${sec.toFixed(1)}s` : `0:${s.toString().padStart(2, '0')}`
}
