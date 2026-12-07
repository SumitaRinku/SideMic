import { useT } from '../i18n/translations'
import { formatBytes, splitDuration } from '../lib/format'
import { useSideMicStore } from '../store/useSideMicStore'
import type { UpdateState } from '../types/sidemic'

/** Share of the download that is done, 0–1: from bytes when the size is known, else Velopack's percent. */
export function downloadRatio(u: UpdateState): number {
  if (u.finishing) return 1
  if (u.totalBytes && u.totalBytes > 0) return Math.min(1, (u.downloadedBytes ?? 0) / u.totalBytes)
  return Math.min(1, u.progress / 100)
}

/** Progress bar plus "12.3 MB / 49.9 MB · 2.1 MB/s · about 18 s left" for the settings page. */
export function UpdateProgress({ state }: { state: UpdateState }) {
  const language = useSideMicStore((s) => s.settings.language)
  const t = useT(language)
  const ratio = downloadRatio(state)
  const total = state.totalBytes ?? 0
  const done = state.downloadedBytes ?? 0
  const speed = state.bytesPerSecond ?? 0

  let detail: string
  if (state.finishing) {
    detail = t.updateFinishing
  } else {
    const parts: string[] = []
    parts.push(total > 0 ? `${formatBytes(done)} / ${formatBytes(total)}` : `${Math.round(ratio * 100)}%`)
    if (speed > 0) {
      parts.push(`${formatBytes(speed)}/s`)
      if (total > done) parts.push(t.updateEta(...splitDuration((total - done) / speed)))
    } else if (done > 0) {
      parts.push(t.updateStalled)
    }
    detail = parts.join(' · ')
  }

  return (
    <div className="flex flex-col gap-1.5 pb-1">
      <div
        className="h-1.5 rounded-full bg-[var(--border-strong)] overflow-hidden"
        role="progressbar"
        aria-valuemin={0}
        aria-valuemax={100}
        aria-valuenow={Math.round(ratio * 100)}
      >
        <div
          className={`h-full rounded-full bg-[var(--accent)] transition-[width] duration-500 ${state.finishing ? 'animate-pulse' : ''}`}
          style={{ width: `${Math.max(2, ratio * 100)}%` }}
        />
      </div>
      <div className="flex items-center justify-between gap-3 text-(length:--fs-11-5) tnum text-muted">
        <span className="truncate">{detail}</span>
        <span className="text-secondary shrink-0">{Math.round(ratio * 100)}%</span>
      </div>
    </div>
  )
}
