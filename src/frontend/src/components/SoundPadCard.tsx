import { memo, useId, useMemo, useRef, useState } from 'react'
import { Check, Headphones, Play, Repeat, SlidersHorizontal, Square, Star } from 'lucide-react'
import { useT } from '../i18n/translations'
import { formatSec } from '../lib/format'
import { useSideMicStore } from '../store/useSideMicStore'
import type { ActiveVoiceState, SoundClip } from '../types/sidemic'

interface SoundPadCardProps {
  clip: SoundClip
  viewMode: 'grid' | 'list'
  showWaveform: boolean
  selectMode?: boolean
  selected?: boolean
  onToggleSelect?: (clipId: string, shiftKey: boolean) => void
  onContextMenu: (e: React.MouseEvent, clip: SoundClip) => void
  onReorderDrop?: (draggedClipId: string, targetClipId: string) => void
}

const MINI_BARS = 44

/**
 * Subscribes to just this clip's voice so the grid never re-renders on playback ticks.
 * Returns the voice object itself (or undefined) to keep the reference stable.
 */
function useClipVoice(clipId: string): ActiveVoiceState | undefined {
  return useSideMicStore((s) => {
    let found: ActiveVoiceState | undefined
    for (const v of s.activeVoices) {
      if (v.clipId !== clipId || v.isLocalPreviewOnly) continue
      if (!found || (found.isFadingOut && !v.isFadingOut)) found = v
    }
    return found
  })
}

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
  const clipPathId = useId()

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

  const rects = useMemo(
    () =>
      bars.map((v, i) => {
        const h = Math.max(1.5, v * (height - 2))
        return <rect key={i} x={i * step} y={(height - h) / 2} width={1.8} height={h} rx={0.9} />
      }),
    [bars, height]
  )

  return (
    <svg viewBox={`0 0 ${w} ${height}`} preserveAspectRatio="none" className="w-full block" style={{ height }} aria-hidden>
      {/* Idle waveforms stay neutral; a sound's color only shows while it plays. */}
      <g fill="var(--text-muted)" style={{ opacity: playing ? 'var(--wave-dim)' : 'var(--wave-idle)' }}>
        {rects}
      </g>
      {playing && (
        <>
          <defs>
            <clipPath id={clipPathId}>
              <rect x={0} y={0} width={w * progress} height={height} />
            </clipPath>
          </defs>
          <g fill={clip.color} clipPath={`url(#${clipPathId})`}>
            {rects}
          </g>
        </>
      )}
    </svg>
  )
}

function SoundPadCardImpl({
  clip,
  viewMode,
  showWaveform,
  selectMode = false,
  selected = false,
  onToggleSelect,
  onContextMenu,
  onReorderDrop,
}: SoundPadCardProps) {
  const language = useSideMicStore((s) => s.settings.language)
  const playClip = useSideMicStore((s) => s.playClip)
  const releaseHoldClip = useSideMicStore((s) => s.releaseHoldClip)
  const stopClip = useSideMicStore((s) => s.stopClip)
  const updateClip = useSideMicStore((s) => s.updateClip)
  const setEditingClipId = useSideMicStore((s) => s.setEditingClipId)
  const t = useT(language)

  const activeVoice = useClipVoice(clip.id)
  // Only set when this pointer actually started a hold, so pressing a nested button or the pad
  // re-rendering under a stationary pointer cannot trigger a release.
  const holdActiveRef = useRef(false)
  const [dragOver, setDragOver] = useState(false)

  const isPlaying = Boolean(activeVoice)
  const isFadingOut = Boolean(activeVoice?.isFadingOut)
  const isActivelyPlaying = isPlaying && !isFadingOut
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
    if (selectMode || e.ctrlKey || e.metaKey || e.shiftKey) return
    if (clip.playMode === 'Hold') {
      holdActiveRef.current = true
      void playClip(clip.id, false)
    }
  }

  const releaseHold = () => {
    if (!holdActiveRef.current) return
    holdActiveRef.current = false
    void releaseHoldClip(clip.id)
  }

  const handleClick = (e: React.MouseEvent) => {
    if ((e.target as HTMLElement).closest('button')) return
    if (selectMode || e.ctrlKey || e.metaKey || e.shiftKey) {
      e.preventDefault()
      onToggleSelect?.(clip.id, e.shiftKey)
      return
    }
    if (clip.playMode !== 'Hold') void playClip(clip.id, false)
  }

  const common = {
    draggable: !selectMode && clip.playMode !== 'Hold',
    onDragStart: (e: React.DragEvent) => e.dataTransfer.setData('application/x-sidemic-clip-id', clip.id),
    onDragOver: (e: React.DragEvent) => {
      if (!onReorderDrop || !e.dataTransfer.types.includes('application/x-sidemic-clip-id')) return
      e.preventDefault()
      if (!dragOver) setDragOver(true)
    },
    onDragLeave: () => {
      if (dragOver) setDragOver(false)
    },
    onDrop: (e: React.DragEvent) => {
      if (!onReorderDrop) return
      const draggedId = e.dataTransfer.getData('application/x-sidemic-clip-id')
      if (!draggedId) return
      e.preventDefault()
      e.stopPropagation()
      setDragOver(false)
      if (draggedId !== clip.id) onReorderDrop(draggedId, clip.id)
    },
    onPointerDown: handlePointerDown,
    onPointerUp: releaseHold,
    onPointerLeave: releaseHold,
    onClick: handleClick,
    onContextMenu: (e: React.MouseEvent) => onContextMenu(e, clip),
  }

  // A plain colored edge marks what is playing; no glow or tinted gradient.
  const playingStyle: React.CSSProperties | undefined = isActivelyPlaying
    ? { borderColor: `color-mix(in srgb, ${clip.color} 70%, transparent)` }
    : isFadingOut
      ? { borderColor: `color-mix(in srgb, ${clip.color} 30%, transparent)` }
      : undefined

  // Overlap is the default, so only the other play modes earn a label.
  const meta = (
    <span className="flex items-center gap-1.5 text-[11px] text-muted tnum whitespace-nowrap">
      {clip.loop && <Repeat className="w-3 h-3" aria-label={t.loop} />}
      {clip.playMode !== 'Overlap' && (
        <>
          <span className="text-secondary">{t.playModes[clip.playMode]}</span>
          <span className="opacity-50">·</span>
        </>
      )}
      <span>{formatSec(effectiveDur)}</span>
    </span>
  )

  const favoriteButton = (
    <button
      type="button"
      onClick={() => void updateClip({ ...clip, favorite: !clip.favorite })}
      title={t.favorites}
      className={`icon-btn w-6 h-6 ${clip.favorite ? '!text-warning' : ''}`}
    >
      <Star className={`w-3.5 h-3.5 ${clip.favorite ? 'fill-current' : ''}`} />
    </button>
  )

  const hoverActions = (
    <>
      <button
        type="button"
        onClick={() => void playClip(clip.id, true)}
        title={t.preview}
        className="icon-btn w-6 h-6 opacity-40 group-hover:opacity-100 focus-visible:opacity-100"
      >
        <Headphones className="w-3.5 h-3.5" />
      </button>
      <button
        type="button"
        onClick={() => setEditingClipId(clip.id)}
        title={t.edit}
        className="icon-btn w-6 h-6 opacity-40 group-hover:opacity-100 focus-visible:opacity-100"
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

  const selectCheckbox = (
    <span
      className={`w-4 h-4 rounded flex items-center justify-center shrink-0 border transition-colors ${
        selected
          ? 'bg-[var(--accent)] border-[var(--accent)] text-white'
          : 'border-[var(--border-strong)] bg-[var(--bg-app)]'
      }`}
    >
      {selected && <Check className="w-3 h-3" strokeWidth={2.5} />}
    </span>
  )

  if (viewMode === 'list') {
    return (
      <div
        {...common}
        style={playingStyle}
        className={`pad group relative h-12 pl-3 pr-2 rounded-[10px] flex items-center gap-3 cursor-pointer overflow-hidden ${
          selected
            ? '!border-[var(--accent)] ring-1 ring-inset ring-[var(--accent)] bg-[var(--accent-soft)]/25'
            : dragOver
              ? '!border-[var(--accent)] ring-1 ring-inset ring-[var(--accent)]'
              : ''
        }`}
      >
        {selectMode && selectCheckbox}
        <button
          type="button"
          onClick={(e) => {
            e.stopPropagation()
            if (isActivelyPlaying) void stopClip(clip.id)
            else void playClip(clip.id, false)
          }}
          title={isActivelyPlaying ? t.stop : t.play}
          className="w-7 h-7 rounded-lg flex items-center justify-center shrink-0 cursor-pointer transition-transform active:scale-95"
          style={{ backgroundColor: `color-mix(in srgb, ${clip.color} 16%, transparent)`, color: clip.color }}
        >
          {isActivelyPlaying ? <Square className="w-2.5 h-2.5 fill-current" /> : <Play className="w-3 h-3 fill-current ml-px" />}
        </button>

        <div className={showWaveform ? 'w-[180px] min-w-0 shrink-0' : 'flex-1 min-w-0'}>
          <div className="text-[13px] font-medium text-primary truncate" title={clip.name}>
            {clip.name}
          </div>
        </div>

        {showWaveform && (
          <div className="flex-1 min-w-0 hidden md:block">
            <MiniWave clip={clip} progress={progress} playing={isActivelyPlaying} height={22} />
          </div>
        )}

        <div className="flex items-center gap-3 shrink-0">
          {meta}
          <span className="w-[110px] flex justify-end">
            {clip.hotkey && <span className="keycap truncate max-w-[110px]">{clip.hotkey}</span>}
          </span>
          <div className="flex items-center gap-0.5 w-[78px] justify-end">
            <span className="flex items-center gap-0.5 opacity-0 pointer-events-none group-hover:opacity-100 group-hover:pointer-events-auto group-focus-within:opacity-100 group-focus-within:pointer-events-auto transition-opacity duration-150">
              {hoverActions}
            </span>
            <span
              className={
                clip.favorite
                  ? 'contents'
                  : 'flex opacity-0 pointer-events-none group-hover:opacity-100 group-hover:pointer-events-auto group-focus-within:opacity-100 group-focus-within:pointer-events-auto transition-opacity duration-150'
              }
            >
              {favoriteButton}
            </span>
          </div>
        </div>

        {!showWaveform && isPlaying && (
          <div className="absolute inset-x-0 bottom-0 h-[2px] bg-[var(--border-subtle)] pointer-events-none">
            <div className="h-full transition-[width] duration-75" style={{ width: `${progress * 100}%`, backgroundColor: clip.color }} />
          </div>
        )}
      </div>
    )
  }

  return (
    <div
      {...common}
      style={playingStyle}
      className={`pad group relative p-3 rounded-xl flex flex-col cursor-pointer overflow-hidden ${
        showWaveform ? 'h-[122px]' : 'h-[78px] justify-between'
      } ${
        selected
          ? '!border-[var(--accent)] ring-1 ring-inset ring-[var(--accent)] bg-[var(--accent-soft)]/25'
          : dragOver
            ? '!border-[var(--accent)] ring-1 ring-inset ring-[var(--accent)]'
            : ''
      }`}
    >
      {/* The name gets the full width; actions only appear on hover, over the end of the name. */}
      <div className={`flex items-center gap-2 h-6 min-w-0 ${isActivelyPlaying ? 'pr-7' : ''}`}>
        {selectMode ? (
          selectCheckbox
        ) : (
          <span
            className={`w-1.5 h-1.5 rounded-full shrink-0 ${isActivelyPlaying ? 'animate-vox-pulse' : ''}`}
            style={{ backgroundColor: clip.color }}
          />
        )}
        <span className="text-[13px] font-medium text-primary truncate leading-5" title={clip.name}>
          {clip.name}
        </span>
        {clip.favorite && !isActivelyPlaying && (
          <Star className="w-3 h-3 shrink-0 text-warning fill-current transition-opacity duration-150 group-hover:opacity-0" />
        )}
      </div>

      <div className="absolute top-2.5 right-2 flex items-center gap-1">
        <div className="flex items-center gap-0.5 pl-6 rounded-md bg-[linear-gradient(90deg,transparent,var(--bg-elevated)_40%)] opacity-0 translate-x-1 pointer-events-none group-hover:opacity-100 group-hover:translate-x-0 group-hover:pointer-events-auto group-focus-within:opacity-100 group-focus-within:translate-x-0 group-focus-within:pointer-events-auto transition-all duration-150">
          {hoverActions}
          {favoriteButton}
        </div>
        {isActivelyPlaying && stopButton}
      </div>

      {showWaveform && (
        <div className="flex-1 flex items-center py-1.5">
          <MiniWave clip={clip} progress={progress} playing={isActivelyPlaying} />
        </div>
      )}

      <div className="flex items-center justify-between gap-2 h-5">
        {clip.hotkey ? <span className="keycap truncate max-w-[60%]">{clip.hotkey}</span> : <span />}
        {meta}
      </div>

      {!showWaveform && isPlaying && (
        <div className="absolute inset-x-0 bottom-0 h-[2px] bg-[var(--border-subtle)] pointer-events-none">
          <div className="h-full transition-[width] duration-75" style={{ width: `${progress * 100}%`, backgroundColor: clip.color }} />
        </div>
      )}
    </div>
  )
}

/**
 * Memoized: playback state arrives ~16×/s while anything plays. Each card subscribes to its own
 * voice, so the grid keeps a stable element list and only the playing pads re-render per tick.
 */
export const SoundPadCard = memo(SoundPadCardImpl)
