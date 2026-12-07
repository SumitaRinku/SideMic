export function formatSec(sec: number): string {
  if (!Number.isFinite(sec) || sec <= 0) return '0:00'
  const m = Math.floor(sec / 60)
  const s = Math.floor(sec % 60)
  if (m > 0) return `${m}:${s.toString().padStart(2, '0')}`
  return sec < 10 ? `${sec.toFixed(1)}s` : `0:${s.toString().padStart(2, '0')}`
}

/** Always m:ss, for playback positions where both sides of "0:31/1:32" must read alike. */
export function formatClock(sec: number): string {
  const total = Number.isFinite(sec) && sec > 0 ? Math.floor(sec) : 0
  return `${Math.floor(total / 60)}:${(total % 60).toString().padStart(2, '0')}`
}

/** 1536 → "1.5 KB", 52_320_303 → "49.9 MB". */
export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes <= 0) return '0 B'
  const units = ['B', 'KB', 'MB', 'GB']
  let v = bytes
  let i = 0
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024
    i++
  }
  return `${v >= 100 || i === 0 ? Math.round(v) : v.toFixed(1)} ${units[i]}`
}

/** Seconds left as "45 秒" / "3 分 05 秒" style parts: [minutes, seconds]. */
export function splitDuration(totalSec: number): [number, number] {
  const s = Math.max(0, Math.ceil(totalSec))
  return [Math.floor(s / 60), s % 60]
}
