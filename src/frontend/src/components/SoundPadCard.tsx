import { memo, useMemo } from 'react'
import { Headphones, Play, Repeat, SlidersHorizontal, Square, Star } from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { ActiveVoiceState, SoundClip } from '../types/voxdeck'

interface SoundPadCardProps {
  clip: SoundClip
  activeVoice?: ActiveVoiceState
  viewMode: 'grid' | 'list'
  onContextMenu: (e: React.MouseEvent, clip: SoundClip) => void
}

export function formatSec(sec: number): string {
  if (!Number.isFinite(sec) || sec <= 0) return '0:00'
  const m = Math.floor(sec / 60)
  const s = Math.floor(sec % 60)
  if (m > 0) return `${m}:${s.toString().padStart(2, '0')}`
  return sec < 10 ? `${sec.toFixed(1)}s` : `0:${s.toString().padStart(2, '0')}`
}

const MINI_BARS = 44

/** Downsamples the clip's 240 stored peaks to the trimmed region as a compact bar strip. */
function MiniWave({
  clip,
  progress,
  playing,
  height = 26,
}: {
  clip: SoundClip
  progress: number
  playing: boolean
  height?: number
}) {
  const bars = useMemo(() => {
    const peaks = clip.waveformPeaks
    const out = new Array<number>(MINI_BARS).fill(0.18)
    if (!peaks || peaks.length === 0) return out
    const dur = Math.max(0.05, clip.durationSec)
    const start = Math.max(0, Math.floor(((clip.trimStartSec || 0) / dur) * peaks.length))
    const endSec = clip.trimEndSec > 0 ? clip.trimEndSec : dur
    const end = Math.min(peaks.length, Math.max(start + 1, Math.ceil((endSec / dur) * peaks.length)))
    const span = end - start
    for (let i = 0; i < MINI_BARS; i++) {
      const a = start + Math.floor((i / MINI_BARS) * span)
      const b = Math.max(a + 1, start + Math.floor(((i + 1) / MINI_BARS) * span))
      let m = 0
      for (let j = a; j < b && j < end; j++) m = Math.max(m, peaks[j])
      out[i] = Math.max(0.08, Math.min(1, m))
    }
    return out
  }, [clip.waveformPeaks, clip.durationSec, clip.trimStartSec, clip.trimEndSec])

  const step = 3
  const w = MINI_BARS * step
  const clipId = `mw-${clip.id}`

  const rects = bars.map((v, i) => {
    const h = Math.max(1.5, v * (height - 2))
    return <rect key={i} x={i * step} y={(height - h) / 2} width={1.8} height={h} rx={0.9} />
  })

  return (
    <svg viewBox={`0 0 ${w} ${height}`} preserveAspectRatio="none" className="w-full block" style={{ height }} aria-hidden>
      <g fill={clip.color} style={{ opacity: playing ? 'var(--wave-dim)' : 'var(--wave-idle)' }}>
        {rects}
      </g>
      {playing && (
        <>
          <defs>
            <clipPath id={clipId}>
              <rect x={0} y={0} width={w * progress} height={height} />
            </clipPath>
          </defs>
          <g fill={clip.color} clipPath={`url(#${clipId})`}>
            {rects}
          </g>
        </>
      )}
    </svg>
  )
}

function SoundPadCardImpl({ clip, activeVoice, viewMode, onContextMenu }: SoundPadCardProps) {
  const language = useVoxDeckStore((s) => s.settings.language)
  const playClip = useVoxDeckStore((s) => s.playClip)
  const releaseHoldClip = useVoxDeckStore((s) => s.releaseHoldClip)
  const stopClip = useVoxDeckStore((s) => s.stopClip)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const setEditingClipId = useVoxDeckStore((s) => s.setEditingClipId)
  const t = useT(language)

  const isPlaying = Boolean(activeVoice)
  const effectiveStart = clip.trimStartSec || 0
  const effectiveEnd = clip.trimEndSec > 0 ? clip.trimEndSec : clip.durationSec
  const effectiveDur = Math.max(0.05, effectiveEnd - effectiveStart)

  let progress = 0
  if (activeVoice) {
    const rel = activeVoice.positionSec - activeVoice.trimStartSec
    const span = Math.max(0.05, activeVoice.trimEndSec - activeVoice.trimStartSec)
    progress = Math.max(0, Math.min(1, rel / span))
  }

  const handlePointerDown = (e: React.PointerEvent) => {
    if (e.button !== 0) return
    if ((e.target as HTMLElement).closest('button')) return
    if (clip.playMode === 'Hold') void playClip(clip.id, false)
  }

  const handlePointerUp = () => {
    if (clip.playMode === 'Hold') void releaseHoldClip(clip.id)
  }

  const handleClick = (e: React.MouseEvent) => {
    if ((e.target as HTMLElement).closest('button')) return
    if (clip.playMode !== 'Hold') void playClip(clip.id, false)
  }

  const common = {
    draggable: true,
    onDragStart: (e: React.DragEvent) => e.dataTransfer.setData('application/x-voxdeck-clip-id', clip.id),
    onPointerDown: handlePointerDown,
    onPointerUp: handlePointerUp,
    onPointerLeave: () => {
      if (clip.playMode === 'Hold' && isPlaying) void releaseHoldClip(clip.id)
    },
    onClick: handleClick,
    onContextMenu: (e: React.MouseEvent) => onContextMenu(e, clip),
  }

  const playingStyle: React.CSSProperties | undefined = isPlaying
    ? {
        borderColor: `color-mix(in srgb, ${clip.color} 55%, transparent)`,
        backgroundImage: `linear-gradient(180deg, color-mix(in srgb, ${clip.color} 11%, transparent), transparent 70%)`,
        boxShadow: `0 0 0 1px color-mix(in srgb, ${clip.color} 18%, transparent), 0 8px 24px -12px color-mix(in srgb, ${clip.color} 60%, transparent)`,
      }
    : undefined

  const meta = (
    <span className="flex items-center gap-1.5 text-[11px] text-muted tnum whitespace-nowrap">
      {clip.loop && <Repeat className="w-3 h-3" />}
      <span>{t.playModes[clip.playMode]}</span>
      <span className="opacity-50">·</span>
      <span>{formatSec(effectiveDur)}</span>
    </span>
  )

  const hoverActions = (
    <>
      <button
        type="button"
        onClick={() => void playClip(clip.id, true)}
        title={t.preview}
        className="icon-btn w-6 h-6 opacity-0 group-hover:opacity-100"
      >
        <Headphones className="w-3.5 h-3.5" />
      </button>
      <button
        type="button"
        onClick={() => setEditingClipId(clip.id)}
        title={t.edit}
        className="icon-btn w-6 h-6 opacity-0 group-hover:opacity-100"
      >
        <SlidersHorizontal className="w-3.5 h-3.5" />
      </button>
    </>
  )

  const stopButton = (
    <button
      type="button"
      onClick={() => void stopClip(clip.id)}
      title={t.stop}
      className="w-6 h-6 rounded-md flex items-center justify-center text-white cursor-pointer shadow-sm"
      style={{ backgroundColor: clip.color }}
    >
      <Square className="w-2.5 h-2.5 fill-current" />
    </button>
  )

  if (viewMode === 'list') {
    return (
      <div
        {...common}
        style={playingStyle}
        className="pad group relative h-12 pl-3 pr-2 rounded-[10px] flex items-center gap-3 cursor-pointer overflow-hidden"
      >
        <span
          className="w-7 h-7 rounded-lg flex items-center justify-center shrink-0"
          style={{ backgroundColor: `color-mix(in srgb, ${clip.color} 16%, transparent)`, color: clip.color }}
        >
          {isPlaying ? <Square className="w-2.5 h-2.5 fill-current" /> : <Play className="w-3 h-3 fill-current ml-px" />}
        </span>

        <div className="w-[180px] min-w-0 shrink-0">
          <div className="text-[13px] font-medium text-primary truncate">{clip.name}</div>
        </div>

        <div className="flex-1 min-w-0 hidden md:block">
          <MiniWave clip={clip} progress={progress} playing={isPlaying} height={22} />
        </div>

        <div className="flex items-center gap-3 shrink-0">
          {meta}
          <span className="w-[110px] flex justify-end">
            {clip.hotkey && <span className="keycap truncate max-w-[110px]">{clip.hotkey}</span>}
          </span>
          <div className="flex items-center gap-0.5 w-[78px] justify-end">
            <button
              type="button"
              onClick={() => void updateClip({ ...clip, favorite: !clip.favorite })}
              className={`icon-btn w-6 h-6 ${clip.favorite ? '!text-amber-400' : 'opacity-0 group-hover:opacity-100'}`}
            >
              <Star className={`w-3.5 h-3.5 ${clip.favorite ? 'fill-current' : ''}`} />
            </button>
            {isPlaying ? stopButton : hoverActions}
          </div>
        </div>
      </div>
    )
  }

  return (
    <div
      {...common}
      style={playingStyle}
      className="pad group relative h-[122px] p-3 rounded-xl flex flex-col cursor-pointer overflow-hidden"
    >
      <div className="flex items-start justify-between gap-2 h-6">
        <div className="min-w-0 flex items-center gap-2 pt-0.5">
          <span
            className={`w-1.5 h-1.5 rounded-full shrink-0 ${isPlaying ? 'animate-vox-pulse' : ''}`}
            style={{ backgroundColor: clip.color }}
          />
          <span className="text-[13px] font-medium text-primary truncate leading-5">{clip.name}</span>
        </div>

        <div className="flex items-center gap-0.5 shrink-0 -mr-1 -mt-0.5">
          {isPlaying ? (
            stopButton
          ) : (
            <>
              {hoverActions}
              <button
                type="button"
                onClick={() => void updateClip({ ...clip, favorite: !clip.favorite })}
                className={`icon-btn w-6 h-6 ${clip.favorite ? '!text-amber-400' : 'opacity-0 group-hover:opacity-100'}`}
              >
                <Star className={`w-3.5 h-3.5 ${clip.favorite ? 'fill-current' : ''}`} />
              </button>
            </>
          )}
        </div>
      </div>

      <div className="flex-1 flex items-center py-1.5">
        <MiniWave clip={clip} progress={progress} playing={isPlaying} />
      </div>

      <div className="flex items-center justify-between gap-2 h-5">
        {clip.hotkey ? (
          <span className="keycap truncate max-w-[60%]">{clip.hotkey}</span>
        ) : (
          <span className="text-[11px] text-muted opacity-0 group-hover:opacity-100 transition-opacity">
            {t.clickToPlay}
          </span>
        )}
        {meta}
      </div>
    </div>
  )
}

/**
 * Memoized: playback state arrives ~16×/s while anything plays. With a stable onContextMenu and
 * per-clip voice lookup, only the pads that are actually playing re-render on each tick.
 */
export const SoundPadCard = memo(SoundPadCardImpl)
