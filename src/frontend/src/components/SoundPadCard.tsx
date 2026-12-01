import { useMemo } from 'react'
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

export function SoundPadCard({ clip, activeVoice, viewMode, onContextMenu }: SoundPadCardProps) {
  const settings = useVoxDeckStore((s) => s.settings)
  const playClip = useVoxDeckStore((s) => s.playClip)
  const releaseHoldClip = useVoxDeckStore((s) => s.releaseHoldClip)
  const stopClip = useVoxDeckStore((s) => s.stopClip)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const setEditingClipId = useVoxDeckStore((s) => s.setEditingClipId)
  const t = useT(settings.language)

  const isPlaying = Boolean(activeVoice)
  const effectiveStart = clip.trimStartSec || 0
  const effectiveEnd = clip.trimEndSec > 0 ? clip.trimEndSec : clip.durationSec
  const effectiveDur = Math.max(0.05, effectiveEnd - effectiveStart)

  const progressPct = useMemo(() => {
    if (!activeVoice) return 0
    const rel = activeVoice.positionSec - activeVoice.trimStartSec
    const span = Math.max(0.05, activeVoice.trimEndSec - activeVoice.trimStartSec)
    return Math.max(0, Math.min(100, (rel / span) * 100))
  }, [activeVoice])

  const miniBars = useMemo(() => {
    const src = clip.waveformPeaks
    if (!src || src.length === 0) return new Array(28).fill(0.22)
    const count = 28
    const out: number[] = []
    for (let i = 0; i < count; i++) {
      const idx = Math.floor((i / count) * src.length)
      out.push(Math.max(0.12, src[idx] ?? 0.2))
    }
    return out
  }, [clip.waveformPeaks])

  const handlePointerDown = (e: React.PointerEvent) => {
    if (e.button !== 0) return
    if ((e.target as HTMLElement).closest('button')) return
    if (clip.playMode === 'Hold') {
      void playClip(clip.id, false)
    }
  }

  const handlePointerUp = () => {
    if (clip.playMode === 'Hold') {
      void releaseHoldClip(clip.id)
    }
  }

  const handleClick = (e: React.MouseEvent) => {
    if ((e.target as HTMLElement).closest('button')) return
    if (clip.playMode !== 'Hold') {
      void playClip(clip.id, false)
    }
  }

  if (viewMode === 'list') {
    return (
      <div
        draggable
        onDragStart={(e) => e.dataTransfer.setData('application/x-voxdeck-clip-id', clip.id)}
        onPointerDown={handlePointerDown}
        onPointerUp={handlePointerUp}
        onPointerLeave={() => {
          if (clip.playMode === 'Hold' && isPlaying) void releaseHoldClip(clip.id)
        }}
        onClick={handleClick}
        onContextMenu={(e) => onContextMenu(e, clip)}
        className={`group relative flex items-center justify-between gap-3 px-3.5 py-2.5 rounded-xl border transition-all cursor-pointer overflow-hidden ${
          isPlaying
            ? 'bg-elevated border-indigo-400/70 shadow-sm shadow-indigo-500/20'
            : 'bg-surface border-subtle hover:border-strong hover-surface'
        }`}
      >
        {isPlaying && (
          <div
            className="absolute bottom-0 left-0 h-0.5 transition-all duration-75"
            style={{ width: `${progressPct}%`, backgroundColor: clip.color }}
          />
        )}

        <div className="flex items-center gap-3 min-w-0 flex-1">
          <div
            className="w-8 h-8 rounded-lg flex items-center justify-center shrink-0 text-white"
            style={{ backgroundColor: `${clip.color}33`, border: `1px solid ${clip.color}66` }}
          >
            {isPlaying ? <Square className="w-3.5 h-3.5 fill-current" /> : <Play className="w-3.5 h-3.5 fill-current" />}
          </div>
          <div className="min-w-0">
            <div className="text-xs font-semibold text-primary truncate">{clip.name}</div>
            <div className="text-[11px] text-muted flex items-center gap-2">
              <span>{formatSec(effectiveDur)}</span>
              <span>·</span>
              <span>{t.playModes[clip.playMode]}</span>
              {clip.loop && <Repeat className="w-3 h-3 text-emerald-400" />}
            </div>
          </div>
        </div>

        <div className="flex items-center gap-2 shrink-0">
          {clip.hotkey && (
            <span className="px-2 py-0.5 rounded-md text-[11px] font-mono bg-app border border-strong text-secondary">
              {clip.hotkey}
            </span>
          )}
          <button
            type="button"
            onClick={() => void playClip(clip.id, true)}
            title={t.localPreview}
            className="p-1.5 rounded-lg opacity-0 group-hover:opacity-100 hover:bg-white/10 text-secondary hover:text-primary cursor-pointer"
          >
            <Headphones className="w-3.5 h-3.5" />
          </button>
          <button
            type="button"
            onClick={() => setEditingClipId(clip.id)}
            title={t.editTrim}
            className="p-1.5 rounded-lg opacity-0 group-hover:opacity-100 hover:bg-white/10 text-secondary hover:text-primary cursor-pointer"
          >
            <SlidersHorizontal className="w-3.5 h-3.5" />
          </button>
          {isPlaying && (
            <button
              type="button"
              onClick={() => void stopClip(clip.id)}
              title="停止"
              className="p-1.5 rounded-lg bg-rose-500/20 text-rose-400 hover:bg-rose-500/30 cursor-pointer"
            >
              <Square className="w-3.5 h-3.5 fill-current" />
            </button>
          )}
        </div>
      </div>
    )
  }

  return (
    <div
      draggable
      onDragStart={(e) => e.dataTransfer.setData('application/x-voxdeck-clip-id', clip.id)}
      onPointerDown={handlePointerDown}
      onPointerUp={handlePointerUp}
      onPointerLeave={() => {
        if (clip.playMode === 'Hold' && isPlaying) void releaseHoldClip(clip.id)
      }}
      onClick={handleClick}
      onContextMenu={(e) => onContextMenu(e, clip)}
      style={{
        boxShadow: isPlaying ? `0 0 22px -6px ${clip.color}66` : undefined,
        borderColor: isPlaying ? clip.color : undefined,
      }}
      className={`group relative flex flex-col justify-between p-3.5 rounded-2xl border transition-all duration-150 cursor-pointer overflow-hidden h-[138px] ${
        isPlaying ? 'bg-elevated' : 'bg-surface border-subtle hover:border-strong hover-surface'
      }`}
    >
      {/* Top color strip */}
      <div
        className="absolute top-0 left-0 right-0 h-1 opacity-85"
        style={{ backgroundColor: clip.color }}
      />

      {/* Playing progress bar */}
      {isPlaying && (
        <div
          className="absolute bottom-0 left-0 h-1 transition-all duration-75"
          style={{ width: `${progressPct}%`, backgroundColor: clip.color }}
        />
      )}

      {/* Header row */}
      <div className="flex items-start justify-between gap-2 pt-0.5">
        <div className="min-w-0 flex-1">
          <div className="text-[13px] font-semibold text-primary truncate leading-snug">
            {clip.name}
          </div>
          <div className="mt-0.5 flex items-center gap-1.5 text-[11px] text-muted">
            <span>{formatSec(effectiveDur)}</span>
            <span className="px-1.5 py-0.2 rounded bg-white/5 text-[10px]">
              {t.playModes[clip.playMode]}
            </span>
            {clip.loop && <Repeat className="w-3 h-3 text-emerald-400" />}
          </div>
        </div>

        {/* Hover action controls */}
        <div className="flex items-center gap-0.5 shrink-0">
          <button
            type="button"
            onClick={() => void updateClip({ ...clip, favorite: !clip.favorite })}
            className={`p-1 rounded-md transition-opacity cursor-pointer ${
              clip.favorite
                ? 'text-amber-400 opacity-100'
                : 'text-muted opacity-0 group-hover:opacity-100 hover:text-amber-400'
            }`}
          >
            <Star className={`w-3.5 h-3.5 ${clip.favorite ? 'fill-current' : ''}`} />
          </button>

          <button
            type="button"
            onClick={() => void playClip(clip.id, true)}
            title={t.localPreview}
            className="p-1 rounded-md text-secondary opacity-0 group-hover:opacity-100 hover:bg-white/10 hover:text-primary cursor-pointer"
          >
            <Headphones className="w-3.5 h-3.5" />
          </button>

          <button
            type="button"
            onClick={() => setEditingClipId(clip.id)}
            title={t.editTrim}
            className="p-1 rounded-md text-secondary opacity-0 group-hover:opacity-100 hover:bg-white/10 hover:text-primary cursor-pointer"
          >
            <SlidersHorizontal className="w-3.5 h-3.5" />
          </button>
        </div>
      </div>

      {/* Mini Waveform Silhouette */}
      <div className="flex items-center gap-[2px] h-7 my-1 opacity-75">
        {miniBars.map((val, i) => {
          const playedBar = isPlaying && (i / miniBars.length) * 100 <= progressPct
          return (
            <div
              key={i}
              className="flex-1 rounded-full transition-colors"
              style={{
                height: `${Math.round(val * 100)}%`,
                backgroundColor: playedBar ? clip.color : 'rgba(148, 163, 184, 0.28)',
              }}
            />
          )
        })}
      </div>

      {/* Bottom row: Hotkey keycap + Play/Stop indicator */}
      <div className="flex items-center justify-between gap-2">
        {clip.hotkey ? (
          <span className="px-2 py-0.5 rounded-md text-[10px] font-mono font-medium bg-app border border-strong text-secondary truncate max-w-[125px]">
            {clip.hotkey}
          </span>
        ) : (
          <span className="text-[10px] text-muted">无热键</span>
        )}

        {isPlaying ? (
          <button
            type="button"
            onClick={() => void stopClip(clip.id)}
            className="px-2 py-0.5 rounded-full bg-rose-500/20 text-rose-400 text-[10px] font-semibold flex items-center gap-1 hover:bg-rose-500/30 cursor-pointer"
          >
            <Square className="w-2.5 h-2.5 fill-current" />
            <span>停止</span>
          </button>
        ) : (
          <span className="w-6 h-6 rounded-full bg-white/5 group-hover:bg-indigo-500/25 flex items-center justify-center text-muted group-hover:text-indigo-300 transition-colors">
            <Play className="w-3 h-3 fill-current ml-0.5" />
          </span>
        )}
      </div>
    </div>
  )
}
