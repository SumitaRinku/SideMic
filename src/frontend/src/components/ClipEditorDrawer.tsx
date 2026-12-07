import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { FolderOpen, Headphones, Play, Repeat, Square, Trash2, TriangleAlert, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { resolveClipColor } from '../lib/colors'
import { findClipHotkeyConflict } from '../lib/hotkeyConflicts'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'
import type { PlayMode, SoundClip } from '../types/sidemic'
import { ColorSwatches } from './ColorSwatches'
import { HotkeyInput } from './HotkeyInput'
import { Select } from './Select'
import { StudioSlider } from './StudioSlider'
import { WaveformCanvas } from './WaveformCanvas'


/** Edits are flushed to the host at most this often; the host writes the whole library per call. */
const SAVE_DEBOUNCE_MS = 300

function Field({ label, value, children }: { label: string; value?: string; children: React.ReactNode }) {
  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between text-(length:--fs-12)">
        <span className="text-secondary">{label}</span>
        {value && <span className="tnum text-primary">{value}</span>}
      </div>
      {children}
    </div>
  )
}

export function ClipEditorDrawer() {
  const editingClipId = useSideMicStore((s) => s.editingClipId)
  const clips = useSideMicStore((s) => s.clips)
  const categories = useSideMicStore((s) => s.categories)
  const settings = useSideMicStore((s) => s.settings)
  const language = settings.language
  const randomizeSharedHotkeys = settings.randomizeSharedHotkeys
  const scopeHotkeysToCategory = settings.scopeHotkeysToCategory
  const activeVoices = useSideMicStore((s) => s.activeVoices)
  const modalOpen = useSideMicStore(
    (s) => s.showRoutingModal || s.showSettingsModal || s.showMusicModal || s.showCloseModal || s.showOnboardingWizard
  )

  const setEditingClipId = useSideMicStore((s) => s.setEditingClipId)
  const isMissing = useSideMicStore((s) => Boolean(editingClipId && s.missingClipIds.includes(editingClipId)))
  const updateClip = useSideMicStore((s) => s.updateClip)
  const normalizeClip = useSideMicStore((s) => s.normalizeClip)
  const deleteClip = useSideMicStore((s) => s.deleteClip)
  const playClip = useSideMicStore((s) => s.playClip)
  const stopClip = useSideMicStore((s) => s.stopClip)

  const clip = clips.find((c) => c.id === editingClipId) ?? null
  const [draft, setDraft] = useState<SoundClip | null>(null)
  const lastDraftRef = useRef<SoundClip | null>(null)
  if (draft) lastDraftRef.current = draft
  const isOpen = Boolean(editingClipId && draft)
  const { mounted, state } = usePresence(isOpen, 160)
  const activeDraft = draft ?? lastDraftRef.current
  const [startText, setStartText] = useState('')
  const [endText, setEndText] = useState('')
  const [confirmDelete, setConfirmDelete] = useState(false)
  const confirmDeleteTimerRef = useRef<number | undefined>(undefined)
  const startFocusedRef = useRef(false)
  const endFocusedRef = useRef(false)
  const skipStartCommitRef = useRef(false)
  const skipEndCommitRef = useRef(false)
  const t = useT(language)

  const pendingClipRef = useRef<SoundClip | null>(null)
  const flushTimerRef = useRef<number | undefined>(undefined)

  const clearFlushTimer = useCallback(() => {
    if (flushTimerRef.current !== undefined) {
      window.clearTimeout(flushTimerRef.current)
      flushTimerRef.current = undefined
    }
  }, [])

  const flushPending = useCallback(() => {
    clearFlushTimer()
    const pending = pendingClipRef.current
    pendingClipRef.current = null
    if (pending) void updateClip(pending)
  }, [clearFlushTimer, updateClip])

  const discardPending = useCallback(() => {
    clearFlushTimer()
    pendingClipRef.current = null
  }, [clearFlushTimer])

  // Switching clips or closing the drawer must not lose the last edit.
  useEffect(() => flushPending, [editingClipId, flushPending])

  useEffect(() => {
    window.clearTimeout(confirmDeleteTimerRef.current)
    setConfirmDelete(false)
  }, [editingClipId])

  useEffect(() => () => window.clearTimeout(confirmDeleteTimerRef.current), [])

  useEffect(() => {
    const current = useSideMicStore.getState().clips.find((c) => c.id === editingClipId) ?? null
    setDraft(current ? { ...current } : null)
    if (!current || (current.waveformPeaks && current.waveformPeaks.length > 0)) return

    let cancelled = false
    void callSafe(api.getClipWaveform(current.id)).then((updated) => {
      if (cancelled || !updated) return
      setDraft((prev) => (prev && prev.id === updated.id ? { ...prev, waveformPeaks: updated.waveformPeaks } : prev))
      if (pendingClipRef.current && pendingClipRef.current.id === updated.id) {
        pendingClipRef.current = { ...pendingClipRef.current, waveformPeaks: updated.waveformPeaks }
      } else {
        const latest = useSideMicStore.getState().clips.find((c) => c.id === updated.id)
        if (latest) void updateClip({ ...latest, waveformPeaks: updated.waveformPeaks })
      }
    })
    return () => {
      cancelled = true
    }
  }, [editingClipId, updateClip])

  useEffect(() => {
    setDraft((prev) =>
      prev && clip && prev.id === clip.id
        ? { ...prev, gainDb: clip.gainDb, peakDb: clip.peakDb, rmsDb: clip.rmsDb }
        : prev
    )
  }, [clip?.id, clip?.gainDb, clip?.peakDb, clip?.rmsDb])

  const endSec = draft ? (draft.trimEndSec > 0 ? draft.trimEndSec : draft.durationSec) : 0
  useEffect(() => {
    if (!draft) return
    if (!startFocusedRef.current) setStartText(draft.trimStartSec.toFixed(2))
    if (!endFocusedRef.current) setEndText(endSec.toFixed(2))
  }, [draft?.id, draft?.trimStartSec, endSec])

  useEffect(() => {
    if (!editingClipId) return
    // Esc is also handled by the modals and the context menu; only the topmost layer should react.
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape' && !e.defaultPrevented && !modalOpen) {
        e.preventDefault()
        setEditingClipId(null)
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [editingClipId, modalOpen, setEditingClipId])

  const activeVoice = useMemo(() => activeVoices.find((v) => v.clipId === activeDraft?.id), [activeVoices, activeDraft?.id])

  const sharedClips = useMemo(() => {
    if (!activeDraft?.hotkey) return []
    const lower = activeDraft.hotkey.toLowerCase()
    return clips.filter(
      (c) =>
        c.id !== activeDraft.id &&
        c.hotkey.toLowerCase() === lower &&
        (!scopeHotkeysToCategory || c.categoryId === activeDraft.categoryId)
    )
  }, [activeDraft?.hotkey, activeDraft?.id, activeDraft?.categoryId, clips, scopeHotkeysToCategory])

  const hotkeyConflict = useMemo(() => {
    if (!activeDraft?.hotkey) return null
    return findClipHotkeyConflict(activeDraft.hotkey, activeDraft.id, activeDraft.categoryId, settings, clips, categories, t)
  }, [activeDraft?.hotkey, activeDraft?.id, activeDraft?.categoryId, settings, clips, categories, t])

  if (!mounted || !activeDraft) return null

  const patchDraft = (partial: Partial<SoundClip>) => {
    if (!draft) return
    const next = { ...draft, ...partial }
    setDraft(next)
    pendingClipRef.current = next
    if (flushTimerRef.current === undefined) {
      flushTimerRef.current = window.setTimeout(flushPending, SAVE_DEBOUNCE_MS)
    }
  }

  const handleDelete = () => {
    if (!draft) return
    discardPending()
    void deleteClip(draft.id)
  }

  const signed = (v: number, digits = 1) => `${v > 0 ? '+' : ''}${v.toFixed(digits)}`

  const commitStart = () => {
    if (!draft) return
    const parsed = Number.parseFloat(startText)
    if (!Number.isFinite(parsed)) {
      setStartText(draft.trimStartSec.toFixed(2))
      return
    }
    const clamped = Math.max(0, Math.min(Math.max(0, endSec - 0.05), Number(parsed.toFixed(2))))
    setStartText(clamped.toFixed(2))
    if (clamped !== draft.trimStartSec) patchDraft({ trimStartSec: clamped })
  }

  const commitEnd = () => {
    if (!draft) return
    const parsed = Number.parseFloat(endText)
    if (!Number.isFinite(parsed)) {
      setEndText(endSec.toFixed(2))
      return
    }
    const clamped = Math.min(draft.durationSec, Math.max(draft.trimStartSec + 0.05, Number(parsed.toFixed(2))))
    setEndText(clamped.toFixed(2))
    if (clamped !== endSec) patchDraft({ trimEndSec: clamped })
  }

  const shownEndSec = activeDraft.trimEndSec > 0 ? activeDraft.trimEndSec : activeDraft.durationSec
  const draftColor = resolveClipColor(activeDraft, categories)
  const categoryColor = resolveClipColor({ color: '', categoryId: activeDraft.categoryId }, categories)

  return (
    <div
      data-state={state}
      style={{ boxShadow: 'var(--shadow-pop)' }}
      className={`vox-drawer fixed top-11 bottom-0 right-0 w-[400px] max-w-full z-40 bg-surface flex flex-col ${
        state === 'exit' ? 'pointer-events-none' : ''
      }`}
    >
      <div className="h-[52px] pl-5 pr-3 border-b border-subtle flex items-center justify-between shrink-0">
        <h2 className="flex items-center gap-2.5 min-w-0 text-(length:--fs-15) font-semibold tracking-[-0.01em] text-primary">
          <span>{t.editClip}</span>
        </h2>
        <button type="button" onClick={() => setEditingClipId(null)} aria-label={t.winClose} title={t.winClose} className="icon-btn">
          <X className="w-4 h-4" />
        </button>
      </div>

      <div className="flex-1 overflow-y-auto">
        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.name}>
            <input
              type="text"
              value={activeDraft.name}
              onChange={(e) => patchDraft({ name: e.target.value })}
              className="field w-full"
              title={activeDraft.filePath}
            />
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.category}>
              <Select value={activeDraft.categoryId} onChange={(categoryId) => patchDraft({ categoryId })} className="w-full">
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label={t.color}>
              <div className="flex items-center min-h-[30px]">
                <ColorSwatches
                  label={t.color}
                  value={activeDraft.color}
                  followColor={categoryColor}
                  onChange={(color) => patchDraft({ color })}
                />
              </div>
            </Field>
          </div>

          <Field label={t.sourceFile}>
            <div className="flex items-center gap-2">
              <span
                className={`field flex-1 min-w-0 flex items-center gap-1.5 text-(length:--fs-12) truncate ${
                  isMissing ? 'text-warning border-[var(--warning)]/40' : 'text-muted'
                }`}
                title={isMissing ? `${t.fileMissingHint}: ${activeDraft.filePath}` : activeDraft.filePath}
              >
                {isMissing && <TriangleAlert className="w-3.5 h-3.5 shrink-0" />}
                <span className="truncate">{activeDraft.filePath.split(/[\\/]/).pop() || activeDraft.filePath}</span>
              </span>
              <button
                type="button"
                disabled={isMissing}
                onClick={() => void callSafe(api.revealFile(activeDraft.filePath))}
                title={isMissing ? t.fileMissingHint : t.revealFile}
                className="btn btn-outline h-[30px] shrink-0"
              >
                <FolderOpen className="w-3.5 h-3.5" />
                <span>{t.revealFile}</span>
              </button>
            </div>
          </Field>
        </div>

        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.trim} value={`${activeDraft.durationSec.toFixed(2)}s`}>
            <WaveformCanvas
              peaks={activeDraft.waveformPeaks}
              durationSec={activeDraft.durationSec}
              trimStartSec={activeDraft.trimStartSec}
              trimEndSec={shownEndSec}
              fadeInSec={activeDraft.fadeInSec}
              fadeOutSec={activeDraft.fadeOutSec}
              playheadSec={activeVoice ? activeVoice.positionSec : null}
              accentColor={draftColor}
              onTrimChange={(start, end) => patchDraft({ trimStartSec: start, trimEndSec: end })}
              onSeek={(sec) => {
                if (activeVoice) void callSafe(api.seekVoice(activeVoice.voiceId, sec))
              }}
            />
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.start}>
              <input
                type="number"
                step="0.05"
                min={0}
                max={Math.max(0, shownEndSec - 0.05)}
                value={startText}
                onFocus={(e) => {
                  startFocusedRef.current = true
                  e.currentTarget.select()
                }}
                onChange={(e) => setStartText(e.target.value)}
                onBlur={() => {
                  startFocusedRef.current = false
                  if (skipStartCommitRef.current) {
                    skipStartCommitRef.current = false
                    return
                  }
                  commitStart()
                }}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    e.currentTarget.blur()
                  } else if (e.key === 'Escape') {
                    e.preventDefault()
                    e.stopPropagation()
                    skipStartCommitRef.current = true
                    setStartText(activeDraft.trimStartSec.toFixed(2))
                    e.currentTarget.blur()
                  }
                }}
                className="field w-full tnum"
              />
            </Field>
            <Field label={t.end}>
              <input
                type="number"
                step="0.05"
                min={activeDraft.trimStartSec + 0.05}
                max={activeDraft.durationSec}
                value={endText}
                onFocus={(e) => {
                  endFocusedRef.current = true
                  e.currentTarget.select()
                }}
                onChange={(e) => setEndText(e.target.value)}
                onBlur={() => {
                  endFocusedRef.current = false
                  if (skipEndCommitRef.current) {
                    skipEndCommitRef.current = false
                    return
                  }
                  commitEnd()
                }}
                onKeyDown={(e) => {
                  if (e.key === 'Enter') {
                    e.currentTarget.blur()
                  } else if (e.key === 'Escape') {
                    e.preventDefault()
                    e.stopPropagation()
                    skipEndCommitRef.current = true
                    setEndText(shownEndSec.toFixed(2))
                    e.currentTarget.blur()
                  }
                }}
                className="field w-full tnum"
              />
            </Field>
            <Field label={t.fadeIn} value={`${activeDraft.fadeInSec.toFixed(2)}s`}>
              <StudioSlider
                min={0}
                max={3}
                step={0.05}
                value={activeDraft.fadeInSec}
                onChange={(fadeInSec) => patchDraft({ fadeInSec })}
                className="w-full"
              />
            </Field>
            <Field label={t.fadeOut} value={`${activeDraft.fadeOutSec.toFixed(2)}s`}>
              <StudioSlider
                min={0}
                max={3}
                step={0.05}
                value={activeDraft.fadeOutSec}
                onChange={(fadeOutSec) => patchDraft({ fadeOutSec })}
                className="w-full"
              />
            </Field>
          </div>
        </div>

        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.gain} value={`${signed(activeDraft.gainDb)} dB`}>
            <div className="flex items-center gap-3">
              <StudioSlider
                min={-24}
                max={18}
                step={0.5}
                value={activeDraft.gainDb}
                onChange={(gainDb) => patchDraft({ gainDb })}
                onDoubleClick={() => patchDraft({ gainDb: 0 })}
                className="flex-1"
              />
              <button type="button" onClick={() => void normalizeClip(activeDraft.id)} className="btn btn-outline h-7 shrink-0">
                {t.normalize}
              </button>
            </div>
            {activeDraft.peakDb > -90 && (
              <div className="flex items-center justify-between gap-2 pt-0.5">
                <span className="text-(length:--fs-11) text-muted tnum">
                  {t.clipPeakRms(activeDraft.peakDb.toFixed(1), activeDraft.rmsDb.toFixed(1))}
                </span>
                {(activeDraft.rmsDb > -9 || activeDraft.peakDb >= -0.2) && activeDraft.gainDb > -0.5 && (
                  <span className="text-(length:--fs-11) text-warning">{t.clipTooLoudHint}</span>
                )}
              </div>
            )}
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.speed} value={`${activeDraft.speed.toFixed(2)}×`}>
              <StudioSlider
                min={0.5}
                max={2.0}
                step={0.05}
                value={activeDraft.speed}
                onChange={(speed) => patchDraft({ speed })}
                onDoubleClick={() => patchDraft({ speed: 1 })}
                className="w-full"
              />
            </Field>
            <Field label={t.pitch} value={t.semitones(signed(activeDraft.pitchSemitones, 0))}>
              <StudioSlider
                min={-12}
                max={12}
                step={1}
                value={activeDraft.pitchSemitones}
                onChange={(pitchSemitones) => patchDraft({ pitchSemitones })}
                onDoubleClick={() => patchDraft({ pitchSemitones: 0 })}
                className="w-full"
              />
            </Field>
          </div>
        </div>

        <div className="p-5 space-y-4">
          <Field label={t.playMode}>
            <div className="flex items-center gap-2">
              <div className="seg flex-1">
                {(['Overlap', 'Restart', 'Exclusive', 'Hold'] as PlayMode[]).map((mode) => (
                  <button
                    key={mode}
                    type="button"
                    data-active={activeDraft.playMode === mode}
                    onClick={() => patchDraft({ playMode: mode })}
                    className="seg-item flex-1"
                  >
                    {t.playModes[mode]}
                  </button>
                ))}
              </div>
              <button
                type="button"
                data-active={activeDraft.loop}
                onClick={() => patchDraft({ loop: !activeDraft.loop })}
                title={t.loop}
                className="icon-btn w-[30px] h-[30px] border border-subtle"
              >
                <Repeat className="w-3.5 h-3.5" />
              </button>
            </div>
          </Field>

          <div className="flex items-start justify-between gap-3">
            <span className="text-(length:--fs-12) text-secondary pt-1.5">{t.hotkey}</span>
            <div className="flex flex-col items-end gap-1">
              <HotkeyInput
                value={activeDraft.hotkey}
                onChange={(hotkey) => patchDraft({ hotkey })}
                conflictLabel={hotkeyConflict}
                width={200}
              />
              {!hotkeyConflict && randomizeSharedHotkeys && sharedClips.length > 0 && (
                <p className="text-(length:--fs-11-5) text-accent">{t.hotkeySharedPool(sharedClips.length + 1)}</p>
              )}
            </div>
          </div>
        </div>
      </div>

      <div className="h-14 px-4 border-t border-subtle flex items-center justify-between gap-2 shrink-0">
        <button
          type="button"
          onClick={() => {
            if (!confirmDelete) {
              setConfirmDelete(true)
              window.clearTimeout(confirmDeleteTimerRef.current)
              confirmDeleteTimerRef.current = window.setTimeout(() => setConfirmDelete(false), 3000)
              return
            }
            window.clearTimeout(confirmDeleteTimerRef.current)
            setConfirmDelete(false)
            handleDelete()
          }}
          title={t.delete}
          className={confirmDelete ? 'btn btn-danger h-7 text-(length:--fs-12)' : 'icon-btn hover:!text-danger'}
        >
          <Trash2 className={confirmDelete ? 'w-3.5 h-3.5' : 'w-4 h-4'} />
          {confirmDelete && <span>{t.deleteConfirm}</span>}
        </button>

        <div className="flex items-center gap-2">
          {activeVoice ? (
            <button type="button" onClick={() => void stopClip(activeDraft.id)} className="btn btn-outline">
              <Square className="w-3 h-3 fill-current" />
              <span>{t.stop}</span>
            </button>
          ) : (
            <>
              <button type="button" onClick={() => void playClip(activeDraft.id, true)} className="btn btn-outline">
                <Headphones className="w-3.5 h-3.5" />
                <span>{t.preview}</span>
              </button>
              <button type="button" onClick={() => void playClip(activeDraft.id, false)} className="btn btn-primary">
                <Play className="w-3.5 h-3.5 fill-current" />
                <span>{t.play}</span>
              </button>
            </>
          )}
        </div>
      </div>
    </div>
  )
}
