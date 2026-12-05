import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { Headphones, Play, Repeat, Square, Trash2, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { PlayMode, SoundClip } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { Select } from './Select'
import { StudioSlider } from './StudioSlider'
import { WaveformCanvas } from './WaveformCanvas'

const SWATCHES = ['#F2702A', '#4F97C8', '#D9A43A', '#D9475C', '#8B7CF6', '#3FB68B', '#8E9AAF']

/** Edits are flushed to the host at most this often; the host writes the whole library per call. */
const SAVE_DEBOUNCE_MS = 300

function Field({ label, value, children }: { label: string; value?: string; children: React.ReactNode }) {
  return (
    <div className="space-y-1.5">
      <div className="flex items-center justify-between text-[12px]">
        <span className="text-secondary">{label}</span>
        {value && <span className="tnum text-primary">{value}</span>}
      </div>
      {children}
    </div>
  )
}

export function ClipEditorDrawer() {
  const editingClipId = useVoxDeckStore((s) => s.editingClipId)
  const clips = useVoxDeckStore((s) => s.clips)
  const categories = useVoxDeckStore((s) => s.categories)
  const language = useVoxDeckStore((s) => s.settings.language)
  const stopAllHotkey = useVoxDeckStore((s) => s.settings.stopAllHotkey)
  const toggleMicMuteHotkey = useVoxDeckStore((s) => s.settings.toggleMicMuteHotkey)
  const micPushToTalkHotkey = useVoxDeckStore((s) => s.settings.micPushToTalkHotkey)
  const toggleSoundboardMuteHotkey = useVoxDeckStore((s) => s.settings.toggleSoundboardMuteHotkey)
  const playRandomHotkey = useVoxDeckStore((s) => s.settings.playRandomHotkey)
  const randomizeSharedHotkeys = useVoxDeckStore((s) => s.settings.randomizeSharedHotkeys)
  const nextCategoryHotkey = useVoxDeckStore((s) => s.settings.nextCategoryHotkey)
  const previousCategoryHotkey = useVoxDeckStore((s) => s.settings.previousCategoryHotkey)
  const scopeHotkeysToCategory = useVoxDeckStore((s) => s.settings.scopeHotkeysToCategory)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)
  const modalOpen = useVoxDeckStore(
    (s) => s.showRoutingModal || s.showSettingsModal || s.showMusicModal || s.showCloseModal || s.showOnboardingWizard
  )

  const setEditingClipId = useVoxDeckStore((s) => s.setEditingClipId)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const normalizeClip = useVoxDeckStore((s) => s.normalizeClip)
  const deleteClip = useVoxDeckStore((s) => s.deleteClip)
  const playClip = useVoxDeckStore((s) => s.playClip)
  const stopClip = useVoxDeckStore((s) => s.stopClip)

  const clip = clips.find((c) => c.id === editingClipId) ?? null
  const [draft, setDraft] = useState<SoundClip | null>(null)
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
    const current = useVoxDeckStore.getState().clips.find((c) => c.id === editingClipId) ?? null
    setDraft(current ? { ...current } : null)
    if (!current || (current.waveformPeaks && current.waveformPeaks.length > 0)) return

    let cancelled = false
    void callSafe(api.getClipWaveform(current.id)).then((updated) => {
      if (cancelled || !updated) return
      setDraft(updated)
      void updateClip(updated)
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

  useEffect(() => {
    if (!editingClipId) return
    // Esc is also handled by the modals and the context menu; only the topmost layer should react.
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && !modalOpen && setEditingClipId(null)
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [editingClipId, modalOpen, setEditingClipId])

  const activeVoice = useMemo(() => activeVoices.find((v) => v.clipId === draft?.id), [activeVoices, draft?.id])

  const sharedClips = useMemo(() => {
    if (!draft?.hotkey) return []
    const lower = draft.hotkey.toLowerCase()
    return clips.filter(
      (c) =>
        c.id !== draft.id &&
        c.hotkey.toLowerCase() === lower &&
        (!scopeHotkeysToCategory || c.categoryId === draft.categoryId)
    )
  }, [draft?.hotkey, draft?.id, draft?.categoryId, clips, scopeHotkeysToCategory])

  const hotkeyConflict = useMemo(() => {
    if (!draft?.hotkey) return null
    const lower = draft.hotkey.toLowerCase()
    // With hotkeys following the category, the same key in another category is intended, not a clash.
    if (!randomizeSharedHotkeys && sharedClips.length > 0) return sharedClips[0].name
    const category = categories.find((c) => (c.hotkey ?? '').toLowerCase() === lower)
    if (category) return category.name
    if (stopAllHotkey.toLowerCase() === lower) return t.hkStopAll
    if (toggleMicMuteHotkey.toLowerCase() === lower) return t.hkMicMute
    if (micPushToTalkHotkey.toLowerCase() === lower) return t.hkMicPtt
    if (toggleSoundboardMuteHotkey.toLowerCase() === lower) return t.hkSoundboardMute
    if (playRandomHotkey.toLowerCase() === lower) return t.hkPlayRandom
    if (nextCategoryHotkey.toLowerCase() === lower) return t.hkNextPage
    if (previousCategoryHotkey.toLowerCase() === lower) return t.hkPreviousPage
    return null
  }, [
    draft?.hotkey,
    sharedClips,
    randomizeSharedHotkeys,
    categories,
    stopAllHotkey,
    toggleMicMuteHotkey,
    micPushToTalkHotkey,
    toggleSoundboardMuteHotkey,
    playRandomHotkey,
    nextCategoryHotkey,
    previousCategoryHotkey,
    t,
  ])

  if (!draft) return null

  const patchDraft = (partial: Partial<SoundClip>) => {
    const next = { ...draft, ...partial }
    setDraft(next)
    pendingClipRef.current = next
    if (flushTimerRef.current === undefined) {
      flushTimerRef.current = window.setTimeout(flushPending, SAVE_DEBOUNCE_MS)
    }
  }

  const handleDelete = () => {
    discardPending()
    void deleteClip(draft.id)
  }

  const endSec = draft.trimEndSec > 0 ? draft.trimEndSec : draft.durationSec
  const signed = (v: number, digits = 1) => `${v > 0 ? '+' : ''}${v.toFixed(digits)}`

  return (
    <div
      style={{ boxShadow: 'var(--shadow-pop)' }}
      className="fixed top-11 bottom-0 right-0 w-[400px] max-w-full z-40 bg-surface flex flex-col"
    >
      <div className="h-12 pl-5 pr-3 border-b border-subtle flex items-center justify-between shrink-0">
        <h2 className="text-[14px] font-semibold text-primary">{t.editClip}</h2>
        <button type="button" onClick={() => setEditingClipId(null)} className="icon-btn">
          <X className="w-4 h-4" />
        </button>
      </div>

      <div className="flex-1 overflow-y-auto">
        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.name}>
            <input
              type="text"
              value={draft.name}
              onChange={(e) => patchDraft({ name: e.target.value })}
              className="field w-full"
              title={draft.filePath}
            />
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.category}>
              <Select value={draft.categoryId} onChange={(categoryId) => patchDraft({ categoryId })} className="w-full">
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field label={t.color}>
              <div className="flex items-center gap-1.5 h-[30px]">
                {SWATCHES.map((hex) => (
                  <button
                    key={hex}
                    type="button"
                    onClick={() => patchDraft({ color: hex })}
                    style={{ backgroundColor: hex }}
                    className={`w-4 h-4 rounded-full cursor-pointer transition-transform ${
                      draft.color.toLowerCase() === hex.toLowerCase()
                        ? 'ring-2 ring-offset-2 ring-offset-[var(--bg-surface)] ring-[var(--text-secondary)]'
                        : 'hover:scale-110'
                    }`}
                  />
                ))}
              </div>
            </Field>
          </div>
        </div>

        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.trim} value={`${draft.durationSec.toFixed(2)}s`}>
            <WaveformCanvas
              peaks={draft.waveformPeaks}
              durationSec={draft.durationSec}
              trimStartSec={draft.trimStartSec}
              trimEndSec={endSec}
              fadeInSec={draft.fadeInSec}
              fadeOutSec={draft.fadeOutSec}
              playheadSec={activeVoice ? activeVoice.positionSec : null}
              accentColor={draft.color}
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
                max={Math.max(0, endSec - 0.05)}
                value={Number(draft.trimStartSec.toFixed(2))}
                onChange={(e) => patchDraft({ trimStartSec: Math.max(0, Number(e.target.value)) })}
                className="field w-full tnum"
              />
            </Field>
            <Field label={t.end}>
              <input
                type="number"
                step="0.05"
                min={draft.trimStartSec + 0.05}
                max={draft.durationSec}
                value={Number(endSec.toFixed(2))}
                onChange={(e) =>
                  patchDraft({
                    trimEndSec: Math.min(draft.durationSec, Math.max(draft.trimStartSec + 0.05, Number(e.target.value))),
                  })
                }
                className="field w-full tnum"
              />
            </Field>
            <Field label={t.fadeIn} value={`${draft.fadeInSec.toFixed(2)}s`}>
              <StudioSlider
                min={0}
                max={3}
                step={0.05}
                value={draft.fadeInSec}
                onChange={(fadeInSec) => patchDraft({ fadeInSec })}
                className="w-full"
              />
            </Field>
            <Field label={t.fadeOut} value={`${draft.fadeOutSec.toFixed(2)}s`}>
              <StudioSlider
                min={0}
                max={3}
                step={0.05}
                value={draft.fadeOutSec}
                onChange={(fadeOutSec) => patchDraft({ fadeOutSec })}
                className="w-full"
              />
            </Field>
          </div>
        </div>

        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.gain} value={`${signed(draft.gainDb)} dB`}>
            <div className="flex items-center gap-3">
              <StudioSlider
                min={-24}
                max={18}
                step={0.5}
                value={draft.gainDb}
                onChange={(gainDb) => patchDraft({ gainDb })}
                onDoubleClick={() => patchDraft({ gainDb: 0 })}
                className="flex-1"
              />
              <button type="button" onClick={() => void normalizeClip(draft.id)} className="btn btn-outline h-7 shrink-0">
                {t.normalize}
              </button>
            </div>
            {draft.peakDb > -90 && (
              <div className="flex items-center justify-between gap-2 pt-0.5">
                <span className="text-[11px] text-muted tnum">
                  {t.clipPeakRms(draft.peakDb.toFixed(1), draft.rmsDb.toFixed(1))}
                </span>
                {(draft.rmsDb > -9 || draft.peakDb >= -0.2) && draft.gainDb > -0.5 && (
                  <span className="text-[11px] text-warning">{t.clipTooLoudHint}</span>
                )}
              </div>
            )}
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.speed} value={`${draft.speed.toFixed(2)}×`}>
              <StudioSlider
                min={0.5}
                max={2.0}
                step={0.05}
                value={draft.speed}
                onChange={(speed) => patchDraft({ speed })}
                onDoubleClick={() => patchDraft({ speed: 1 })}
                className="w-full"
              />
            </Field>
            <Field label={t.pitch} value={`${signed(draft.pitchSemitones, 0)} st`}>
              <StudioSlider
                min={-12}
                max={12}
                step={1}
                value={draft.pitchSemitones}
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
                    data-active={draft.playMode === mode}
                    onClick={() => patchDraft({ playMode: mode })}
                    className="seg-item flex-1"
                  >
                    {t.playModes[mode]}
                  </button>
                ))}
              </div>
              <button
                type="button"
                data-active={draft.loop}
                onClick={() => patchDraft({ loop: !draft.loop })}
                title={t.loop}
                className="icon-btn w-[30px] h-[30px] border border-subtle"
              >
                <Repeat className="w-3.5 h-3.5" />
              </button>
            </div>
          </Field>

          <div className="flex items-start justify-between gap-3">
            <span className="text-[12px] text-secondary pt-1.5">{t.hotkey}</span>
            <div className="flex flex-col items-end gap-1">
              <HotkeyInput
                value={draft.hotkey}
                onChange={(hotkey) => patchDraft({ hotkey })}
                conflictLabel={hotkeyConflict}
                width={200}
              />
              {!hotkeyConflict && randomizeSharedHotkeys && sharedClips.length > 0 && (
                <p className="text-[11.5px] text-accent">{t.hotkeySharedPool(sharedClips.length + 1)}</p>
              )}
            </div>
          </div>
        </div>
      </div>

      <div className="h-14 px-4 border-t border-subtle flex items-center justify-between gap-2 shrink-0">
        <button
          type="button"
          onClick={handleDelete}
          title={t.delete}
          className="icon-btn hover:!text-danger"
        >
          <Trash2 className="w-4 h-4" />
        </button>

        <div className="flex items-center gap-2">
          {activeVoice ? (
            <button type="button" onClick={() => void stopClip(draft.id)} className="btn btn-outline">
              <Square className="w-3 h-3 fill-current" />
              <span>{t.stop}</span>
            </button>
          ) : (
            <>
              <button type="button" onClick={() => void playClip(draft.id, true)} className="btn btn-outline">
                <Headphones className="w-3.5 h-3.5" />
                <span>{t.preview}</span>
              </button>
              <button type="button" onClick={() => void playClip(draft.id, false)} className="btn btn-primary">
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
