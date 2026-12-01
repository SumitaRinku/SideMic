import { useEffect, useMemo, useState } from 'react'
import { Headphones, Play, Repeat, Square, Trash2, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { PlayMode, SoundClip } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { WaveformCanvas } from './WaveformCanvas'

const SWATCHES = ['#F2702A', '#4F97C8', '#D9A43A', '#D9475C', '#8B7CF6', '#3FB68B', '#8E9AAF']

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
  const settings = useVoxDeckStore((s) => s.settings)
  const activeVoices = useVoxDeckStore((s) => s.activeVoices)

  const setEditingClipId = useVoxDeckStore((s) => s.setEditingClipId)
  const updateClip = useVoxDeckStore((s) => s.updateClip)
  const normalizeClip = useVoxDeckStore((s) => s.normalizeClip)
  const deleteClip = useVoxDeckStore((s) => s.deleteClip)
  const playClip = useVoxDeckStore((s) => s.playClip)
  const stopClip = useVoxDeckStore((s) => s.stopClip)

  const clip = clips.find((c) => c.id === editingClipId) ?? null
  const [draft, setDraft] = useState<SoundClip | null>(null)
  const t = useT(settings.language)

  useEffect(() => {
    setDraft(clip ? { ...clip } : null)
    if (clip && (!clip.waveformPeaks || clip.waveformPeaks.length === 0)) {
      void api.getClipWaveform(clip.id).then((updated) => {
        setDraft(updated)
        void updateClip(updated)
      })
    }
  }, [editingClipId])

  useEffect(() => {
    if (clip && draft && clip.id === draft.id) {
      setDraft((prev) => (prev ? { ...prev, gainDb: clip.gainDb, peakDb: clip.peakDb, rmsDb: clip.rmsDb } : null))
    }
  }, [clip?.gainDb, clip?.peakDb, clip?.rmsDb])

  useEffect(() => {
    if (!editingClipId) return
    const onKey = (e: KeyboardEvent) => e.key === 'Escape' && setEditingClipId(null)
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [editingClipId, setEditingClipId])

  const activeVoice = useMemo(() => activeVoices.find((v) => v.clipId === draft?.id), [activeVoices, draft?.id])

  const hotkeyConflict = useMemo(() => {
    if (!draft?.hotkey) return null
    const lower = draft.hotkey.toLowerCase()
    const other = clips.find((c) => c.id !== draft.id && c.hotkey.toLowerCase() === lower)
    if (other) return other.name
    if (settings.stopAllHotkey.toLowerCase() === lower) return t.hkStopAll
    if (settings.toggleMicMuteHotkey.toLowerCase() === lower) return t.hkMicMute
    if (settings.toggleSoundboardMuteHotkey.toLowerCase() === lower) return t.hkSoundboardMute
    return null
  }, [draft?.hotkey, draft?.id, clips, settings, t])

  if (!draft) return null

  const patchDraft = (partial: Partial<SoundClip>) => {
    const next = { ...draft, ...partial }
    setDraft(next)
    void updateClip(next)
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
              <select
                value={draft.categoryId}
                onChange={(e) => patchDraft({ categoryId: e.target.value })}
                className="field w-full cursor-pointer"
              >
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id}>
                    {cat.name}
                  </option>
                ))}
              </select>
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
                if (activeVoice) void api.seekVoice(activeVoice.voiceId, sec)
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
              <input
                type="range"
                min={0}
                max={3}
                step={0.05}
                value={draft.fadeInSec}
                onChange={(e) => patchDraft({ fadeInSec: Number(e.target.value) })}
                className="w-full studio-slider"
              />
            </Field>
            <Field label={t.fadeOut} value={`${draft.fadeOutSec.toFixed(2)}s`}>
              <input
                type="range"
                min={0}
                max={3}
                step={0.05}
                value={draft.fadeOutSec}
                onChange={(e) => patchDraft({ fadeOutSec: Number(e.target.value) })}
                className="w-full studio-slider"
              />
            </Field>
          </div>
        </div>

        <div className="p-5 space-y-4 border-b border-subtle">
          <Field label={t.gain} value={`${signed(draft.gainDb)} dB`}>
            <div className="flex items-center gap-3">
              <input
                type="range"
                min={-24}
                max={18}
                step={0.5}
                value={draft.gainDb}
                onChange={(e) => patchDraft({ gainDb: Number(e.target.value) })}
                onDoubleClick={() => patchDraft({ gainDb: 0 })}
                className="flex-1 studio-slider"
              />
              <button type="button" onClick={() => void normalizeClip(draft.id)} className="btn btn-outline h-7 shrink-0">
                {t.normalize}
              </button>
            </div>
          </Field>

          <div className="grid grid-cols-2 gap-4">
            <Field label={t.speed} value={`${draft.speed.toFixed(2)}×`}>
              <input
                type="range"
                min={0.5}
                max={2.0}
                step={0.05}
                value={draft.speed}
                onChange={(e) => patchDraft({ speed: Number(e.target.value) })}
                onDoubleClick={() => patchDraft({ speed: 1 })}
                className="w-full studio-slider"
              />
            </Field>
            <Field label={t.pitch} value={`${signed(draft.pitchSemitones, 0)} st`}>
              <input
                type="range"
                min={-12}
                max={12}
                step={1}
                value={draft.pitchSemitones}
                onChange={(e) => patchDraft({ pitchSemitones: Number(e.target.value) })}
                onDoubleClick={() => patchDraft({ pitchSemitones: 0 })}
                className="w-full studio-slider"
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

          <div className="flex items-center justify-between gap-3">
            <span className="text-[12px] text-secondary">{t.hotkey}</span>
            <HotkeyInput
              value={draft.hotkey}
              onChange={(hotkey) => patchDraft({ hotkey })}
              conflictLabel={hotkeyConflict}
              width={200}
            />
          </div>
        </div>
      </div>

      <div className="h-14 px-4 border-t border-subtle flex items-center justify-between gap-2 shrink-0">
        <button
          type="button"
          onClick={() => void deleteClip(draft.id)}
          title={t.delete}
          className="icon-btn hover:!text-rose-400"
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
