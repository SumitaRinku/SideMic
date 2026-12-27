import { memo, useId, useMemo, useRef, useState } from 'react'
import { Check, Headphones, Play, Repeat, SlidersHorizontal, Square, Star, TriangleAlert } from 'lucide-react'
import { useT } from '../i18n/translations'
import { useClipColor } from '../lib/colors'
import { formatClock, formatSec } from '../lib/format'
import { useSideMicStore } from '../store/useSideMicStore'
import type { ActiveVoiceState, PadDensity, SoundClip } from '../types/sidemic'

interface SoundPadCardProps {
  clip: SoundClip
  viewMode: 'grid' | 'list'
  density?: PadDensity
  showWaveform: boolean
  selectMode?: boolean
  selected?: boolean
  onToggleSelect?: (clipId: string, shiftKey: boolean) => void
  onContextMenu: (e: React.MouseEvent, clip: SoundClip) => void
  onReorderDrop?: (draggedClipId: string, targetClipId: string) => void
  /** Shown on list rows and announced, when the view mixes sounds from several categories. */
  categoryName?: string
}

const MINI_BARS = 44

const GRID_METRICS: Record<
  PadDensity,
  {
    card: string
    withWave: string
    noWave: string
    header: string
    title: string
    actions: string
    waveWrap: string
    waveHeight: number
    footer: string
    footerLeft: string
    hotkey: string
  }
> = {
  compact: {
    card: 'p-2 pl-2.5 rounded-[10px]',
    withWave: 'min-h-[92px]',
    noWave: 'min-h-[64px] justify-between gap-0.5',
    header: 'min-h-5',
    title: 'text-(length:--fs-12-5)',
    actions: 'top-1.5 right-1.5',
    waveWrap: 'py-1',
    waveHeight: 18,
    footer: 'min-h-4 gap-1',
    footerLeft: 'gap-1',
    hotkey: 'max-w-[96px]',
  },
  comfortable: {
    card: 'p-3 pl-3.5 rounded-xl',
    withWave: 'min-h-[122px]',
    noWave: 'min-h-[84px] justify-between gap-1',
    header: 'min-h-6',
    title: 'text-(length:--fs-13-5)',
    actions: 'top-2.5 right-2',
    waveWrap: 'py-1.5',
    waveHeight: 26,
    footer: 'h-5 gap-2',
    footerLeft: 'gap-2',
    hotkey: 'max-w-[140px]',
  },
  spacious: {
    card: 'p-4 pl-4 rounded-xl',
    withWave: 'min-h-[144px]',
    noWave: 'min-h-[104px] justify-between gap-1.5',
    header: 'min-h-6',
    title: 'text-(length:--fs-14)',
    actions: 'top-3 right-2.5',
    waveWrap: 'py-2',
    waveHeight: 34,
    footer: 'min-h-5 gap-2',
    footerLeft: 'gap-2',
    hotkey: 'max-w-[168px]',
  },
}

const LIST_METRICS: Record<
  PadDensity,
  { row: string; playBtn: string; title: string; waveHeight: number }
> = {
  compact: {
    row: 'min-h-9 h-auto py-1 pl-2.5 pr-2 rounded-lg gap-2.5',
    playBtn: 'w-6 h-6',
    title: 'text-(length:--fs-12-5)',
    waveHeight: 16,
  },
  comfortable: {
    row: 'min-h-12 h-auto py-1.5 pl-3 pr-2 rounded-[10px] gap-3',
    playBtn: 'w-7 h-7',
    title: 'text-(length:--fs-13)',
    waveHeight: 22,
  },
  spacious: {
    row: 'min-h-14 h-auto py-2 pl-3.5 pr-2.5 rounded-xl gap-3.5',
    playBtn: 'w-8 h-8',
    title: 'text-(length:--fs-13-5)',
    waveHeight: 28,
  },
}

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
          <g fill="var(--pad-ink)" clipPath={`url(#${clipPathId})`}>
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
  density = 'comfortable',
  showWaveform,
  selectMode = false,
  selected = false,
  onToggleSelect,
  onContextMenu,
  onReorderDrop,
  categoryName,
}: SoundPadCardProps) {
  const color = useClipColor(clip)
  const language = useSideMicStore((s) => s.settings.language)
  const playClip = useSideMicStore((s) => s.playClip)
  const releaseHoldClip = useSideMicStore((s) => s.releaseHoldClip)
  const stopClip = useSideMicStore((s) => s.stopClip)
  const updateClip = useSideMicStore((s) => s.updateClip)
  const setEditingClipId = useSideMicStore((s) => s.setEditingClipId)
  const isMissing = useSideMicStore((s) => s.missingClipIds.includes(clip.id))
  const t = useT(language)

  const activeVoice = useClipVoice(clip.id)
  // Only set when this pointer actually started a hold, so pressing a nested button or the pad
  // re-rendering under a stationary pointer cannot trigger a release.
  const holdActiveRef = useRef(false)
  const [dragOver, setDragOver] = useState(false)
  // Keyboard presses get the same pushed-in look a pointer press gets from :active.
  const [keyPressed, setKeyPressed] = useState(false)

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

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.target !== e.currentTarget) return
    if (e.key !== 'Enter' && e.key !== ' ') return
    e.preventDefault()
    if (e.repeat) return
    setKeyPressed(true)
    if (selectMode || e.ctrlKey || e.metaKey || e.shiftKey) {
      onToggleSelect?.(clip.id, e.shiftKey)
      return
    }
    if (clip.playMode === 'Hold') holdActiveRef.current = true
    void playClip(clip.id, false)
  }

  const handleKeyUp = (e: React.KeyboardEvent) => {
    if (e.key !== 'Enter' && e.key !== ' ') return
    setKeyPressed(false)
    releaseHold()
  }

  const common = {
    role: 'button' as const,
    tabIndex: 0,
    'aria-label': [clip.name, categoryName, clip.hotkey].filter(Boolean).join(', '),
    'aria-pressed': selectMode ? selected : undefined,
    'data-playing': isActivelyPlaying,
    'data-fading': isFadingOut,
    'data-pressed': keyPressed,
    'data-selected': selected,
    'data-select': selectMode,
    'data-dropping': dragOver && !selected,
    style: { '--pad-color': color } as React.CSSProperties,
    onKeyDown: handleKeyDown,
    onKeyUp: handleKeyUp,
    onBlur: () => {
      if (keyPressed) setKeyPressed(false)
      releaseHold()
    },
    draggable: !selectMode && clip.playMode !== 'Hold',
    onDragStart: (e: React.DragEvent) => e.dataTransfer.setData('application/x-sidemic-clip-id', clip.id),
    onDragOver: (e: React.DragEvent) => {
      if (!onReorderDrop || !e.dataTransfer.types.includes('application/x-sidemic-clip-id')) return
      e.preventDefault()
      if (!dragOver) setDragOver(true)
    },
    onDragLeave: (e: React.DragEvent) => {
      if (dragOver && !e.currentTarget.contains(e.relatedTarget as Node)) setDragOver(false)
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
    onPointerCancel: releaseHold,
    onClick: handleClick,
    onContextMenu: (e: React.MouseEvent) => onContextMenu(e, clip),
  }

  // A fresh element per voice restarts the one-shot flash each time the pad is hit.
  const hitFlash = isActivelyPlaying && activeVoice ? <span key={activeVoice.voiceId} className="pad-hit" aria-hidden /> : null

  // Overlap is the default, so only the other play modes earn a label.
  const modeInfo =
    clip.loop || clip.playMode !== 'Overlap' ? (
      <span className="flex items-center gap-1.5 text-(length:--fs-11) text-secondary whitespace-nowrap min-w-0">
        {clip.loop && <Repeat className="w-3 h-3 shrink-0" aria-label={t.loop} />}
        {clip.playMode !== 'Overlap' && <span className="truncate">{t.playModes[clip.playMode]}</span>}
      </span>
    ) : null

  // While the sound plays the clock counts up against its length instead of only stating it.
  const elapsedSec = activeVoice ? Math.max(0, activeVoice.positionSec - activeVoice.trimStartSec) : 0
  const useShortFmt = effectiveDur < 1
  const timeInfo = (
    <span className="text-(length:--fs-11) text-muted tnum whitespace-nowrap shrink-0">
      {isPlaying ? (
        <>
          <span className="text-primary">{useShortFmt ? formatSec(elapsedSec) : formatClock(elapsedSec)}</span>/
          {useShortFmt ? formatSec(effectiveDur) : formatClock(effectiveDur)}
        </>
      ) : (
        formatSec(effectiveDur)
      )}
    </span>
  )

  const meta = (
    <span className="flex items-center gap-2">
      {modeInfo}
      {timeInfo}
    </span>
  )

  const favoriteButton = (
    <button
      type="button"
      tabIndex={-1}
      onClick={() => void updateClip({ ...clip, favorite: !clip.favorite })}
      title={clip.favorite ? t.favoriteRemove : t.favoriteAdd}
      aria-pressed={clip.favorite}
      className={`icon-btn w-6 h-6 ${clip.favorite ? '!text-warning' : ''}`}
    >
      <Star className={`w-3.5 h-3.5 ${clip.favorite ? 'fill-current' : ''}`} />
    </button>
  )

  // Pointer shortcuts only: the keyboard reaches the same actions through the pad's context menu
  // (Menu key / Shift+F10), so each pad stays a single Tab stop.
  const hoverActions = (
    <>
      <button
        type="button"
        tabIndex={-1}
        onClick={() => void playClip(clip.id, true)}
        title={t.preview}
        className="icon-btn w-6 h-6 opacity-40 group-hover:opacity-100"
      >
        <Headphones className="w-3.5 h-3.5" />
      </button>
      <button
        type="button"
        tabIndex={-1}
        onClick={() => setEditingClipId(clip.id)}
        title={t.edit}
        className="icon-btn w-6 h-6 opacity-40 group-hover:opacity-100"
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
      className="w-6 h-6 rounded-md flex items-center justify-center text-white bg-[var(--onair)] hover:bg-[var(--onair-hover)] cursor-pointer shadow-sm transition-transform active:scale-90"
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
    const lm = LIST_METRICS[density]
    return (
      <div {...common} className={`pad group ${lm.row} flex items-center cursor-pointer overflow-hidden`}>
        <span className="pad-strip" aria-hidden />
        {hitFlash}
        {selectMode && selectCheckbox}
        <button
          type="button"
          tabIndex={-1}
          onPointerDown={(e) => {
            if (e.button !== 0 || selectMode || clip.playMode !== 'Hold' || isActivelyPlaying) return
            e.stopPropagation()
            holdActiveRef.current = true
            void playClip(clip.id, false)
          }}
          onPointerUp={releaseHold}
          onPointerLeave={releaseHold}
          onPointerCancel={releaseHold}
          onClick={(e) => {
            e.stopPropagation()
            if (isActivelyPlaying) void stopClip(clip.id)
            else if (clip.playMode !== 'Hold') void playClip(clip.id, false)
          }}
          title={isActivelyPlaying ? t.stop : t.play}
          className={`${lm.playBtn} rounded-lg flex items-center justify-center shrink-0 cursor-pointer transition-[transform,background-color,color] active:scale-90 ${
            isActivelyPlaying
              ? 'bg-[var(--onair)] text-white hover:bg-[var(--onair-hover)]'
              : 'bg-[var(--bg-inset)] text-secondary hover:text-primary'
          }`}
        >
          {isActivelyPlaying ? <Square className="w-2.5 h-2.5 fill-current" /> : <Play className="w-3 h-3 fill-current ml-px" />}
        </button>

        <div className={showWaveform ? 'w-[180px] min-w-0 shrink-0' : 'flex-1 min-w-0'}>
          <div className="flex items-center gap-1.5 min-w-0">
            {isMissing && (
              <span title={t.fileMissingHint} className="inline-flex text-warning shrink-0">
                <TriangleAlert className="w-3.5 h-3.5" aria-label={t.fileMissingHint} />
              </span>
            )}
            <span className={`${lm.title} font-medium text-primary truncate leading-snug`} title={clip.name}>
              {clip.name}
            </span>
          </div>
          {categoryName && (
            <div className="text-(length:--fs-11) text-muted truncate leading-tight" title={categoryName}>
              {categoryName}
            </div>
          )}
        </div>

        {showWaveform && (
          <div className="flex-1 min-w-0 hidden md:block">
            <MiniWave clip={clip} progress={progress} playing={isActivelyPlaying} height={lm.waveHeight} />
          </div>
        )}

        <div className="flex items-center gap-3 shrink-0">
          {/* Fixed width, so every row's waveform starts and ends in the same place. */}
          <span className="w-[150px] flex justify-end">{meta}</span>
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
            <div className="h-full bg-[var(--pad-ink)] transition-[width] duration-75" style={{ width: `${progress * 100}%` }} />
          </div>
        )}
      </div>
    )
  }

  const gm = GRID_METRICS[density]

  return (
    <div
      {...common}
      title={categoryName ? `${clip.name} · ${categoryName}` : undefined}
      className={`pad group ${gm.card} flex flex-col cursor-pointer overflow-hidden ${
        showWaveform ? gm.withWave : gm.noWave
      }`}
    >
      <span className="pad-strip" aria-hidden />
      {hitFlash}
      {/*
        The name gets the full width; actions only appear on hover, over the end of the name.
        Without a waveform the card has room for a second line, so long names wrap instead of
        being cut off.
      */}
      <div
        className={`flex gap-2 min-w-0 ${showWaveform ? `items-center ${gm.header}` : `items-start ${gm.header} pt-0.5`} ${
          isActivelyPlaying ? 'pr-7' : ''
        }`}
      >
        {selectMode ? (
          <span className={showWaveform ? 'contents' : 'mt-0.5'}>{selectCheckbox}</span>
        ) : null}
        {isMissing && (
          <span title={t.fileMissingHint} className={`inline-flex text-warning shrink-0 ${showWaveform ? '' : 'mt-0.5'}`}>
            <TriangleAlert className="w-3.5 h-3.5" aria-label={t.fileMissingHint} />
          </span>
        )}
        <span
          className={`${gm.title} font-semibold text-primary leading-snug min-w-0 ${
            showWaveform ? 'truncate' : 'line-clamp-2 break-words'
          }`}
          title={clip.name}
        >
          {clip.name}
        </span>
        {clip.favorite && !isActivelyPlaying && (
          <Star
            className={`w-3 h-3 shrink-0 text-warning fill-current transition-opacity duration-150 group-hover:opacity-0 ${
              showWaveform ? '' : 'mt-1'
            }`}
          />
        )}
      </div>

      <div className={`absolute ${gm.actions} flex items-center gap-1`}>
        <div className="flex items-center gap-0.5 pl-6 rounded-md bg-[linear-gradient(90deg,transparent,var(--pad-top)_40%)] opacity-0 translate-x-1 pointer-events-none group-hover:opacity-100 group-hover:translate-x-0 group-hover:pointer-events-auto group-focus-within:opacity-100 group-focus-within:translate-x-0 group-focus-within:pointer-events-auto transition-all duration-150">
          {hoverActions}
          {favoriteButton}
        </div>
        {isActivelyPlaying && stopButton}
      </div>

      {showWaveform && (
        <div className={`flex-1 flex items-center ${gm.waveWrap}`}>
          <MiniWave clip={clip} progress={progress} playing={isActivelyPlaying} height={gm.waveHeight} />
        </div>
      )}

      {/* Hotkey and play mode share the left; the clock keeps the right edge. */}
      <div className={`flex items-center justify-between ${gm.footer} min-w-0`}>
        <span className={`flex items-center ${gm.footerLeft} min-w-0`}>
          {clip.hotkey && <span className={`keycap truncate min-w-0 ${gm.hotkey}`}>{clip.hotkey}</span>}
          {modeInfo}
        </span>
        {timeInfo}
      </div>

      {!showWaveform && isPlaying && (
        <div className="absolute inset-x-0 bottom-0 h-[2px] bg-[var(--border-subtle)] pointer-events-none">
          <div className="h-full bg-[var(--pad-ink)] transition-[width] duration-75" style={{ width: `${progress * 100}%` }} />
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
