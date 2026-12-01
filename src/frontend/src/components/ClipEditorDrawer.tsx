import { useEffect, useMemo, useState } from 'react'
import { Headphones, Play, Repeat, Sparkles, Square, Trash2, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { PlayMode, SoundClip } from '../types/voxdeck'
import { HotkeyInput } from './HotkeyInput'
import { WaveformCanvas } from './WaveformCanvas'

const SWATCHES = ['#6366F1', '#10B981', '#F59E0B', '#EC4899', '#06B6D4', '#8B5CF6', '#F43F5E']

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

  const activeVoice = useMemo(
    () => activeVoices.find((v) => v.clipId === draft?.id),
    [activeVoices, draft?.id]
  )

  const hotkeyConflict = useMemo(() => {
    if (!draft?.hotkey) return null
    const lower = draft.hotkey.toLowerCase()
    const other = clips.find((c) => c.id !== draft.id && c.hotkey.toLowerCase() === lower)
    if (other) return other.name
    if (settings.stopAllHotkey.toLowerCase() === lower) return '全局停止'
    if (settings.toggleMicMuteHotkey.toLowerCase() === lower) return '全局麦克风静音'
    if (settings.toggleSoundboardMuteHotkey.toLowerCase() === lower) return '全局音效静音'
    return null
  }, [draft?.hotkey, draft?.id, clips, settings])

  if (!draft) return null

  const patchDraft = (partial: Partial<SoundClip>) => {
    const next = { ...draft, ...partial }
    setDraft(next)
    void updateClip(next)
  }

  return (
    <div className="fixed inset-y-12 right-0 w-[440px] max-w-full z-40 bg-surface border-l border-strong shadow-2xl flex flex-col">
      {/* Drawer Header */}
      <div className="px-5 py-3.5 border-b border-subtle flex items-center justify-between">
        <div>
          <h2 className="text-sm font-semibold text-primary">音效编辑与波形裁剪</h2>
          <p className="text-[11px] text-muted truncate max-w-[320px]">{draft.filePath}</p>
        </div>
        <button
          type="button"
          onClick={() => setEditingClipId(null)}
          className="p-1.5 rounded-lg text-secondary hover-surface hover:text-primary cursor-pointer"
        >
          <X className="w-4 h-4" />
        </button>
      </div>

      {/* Body */}
      <div className="flex-1 overflow-y-auto p-5 space-y-5">
        {/* Name, Category, Accent Color */}
        <div className="space-y-3">
          <div>
            <label className="text-[11px] font-medium text-secondary block mb-1">显示名称</label>
            <input
              type="text"
              value={draft.name}
              onChange={(e) => patchDraft({ name: e.target.value })}
              className="w-full px-3 py-2 rounded-lg bg-elevated border border-subtle focus:border-indigo-500 text-xs text-primary outline-none"
            />
          </div>

          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="text-[11px] font-medium text-secondary block mb-1">所属分类</label>
              <select
                value={draft.categoryId}
                onChange={(e) => patchDraft({ categoryId: e.target.value })}
                className="w-full px-3 py-2 rounded-lg bg-elevated border border-subtle text-xs text-primary outline-none"
              >
                {categories.map((cat) => (
                  <option key={cat.id} value={cat.id} className="bg-slate-900">
                    {cat.name}
                  </option>
                ))}
              </select>
            </div>

            <div>
              <label className="text-[11px] font-medium text-secondary block mb-1">卡片色标</label>
              <div className="flex items-center gap-1.5 h-[34px]">
                {SWATCHES.map((hex) => (
                  <button
                    key={hex}
                    type="button"
                    onClick={() => patchDraft({ color: hex })}
                    style={{ backgroundColor: hex }}
                    className={`w-5 h-5 rounded-full transition-transform cursor-pointer ${
                      draft.color === hex ? 'ring-2 ring-white scale-110' : 'opacity-70 hover:opacity-100'
                    }`}
                  />
                ))}
              </div>
            </div>
          </div>
        </div>

        {/* Waveform + Trim Handles */}
        <div className="space-y-2">
          <div className="flex items-center justify-between text-[11px]">
            <span className="font-medium text-secondary">无损起止裁剪 (拖动左右标尺)</span>
            <span className="text-muted font-mono">
              总长 {draft.durationSec.toFixed(2)}s · 峰值 {draft.peakDb.toFixed(1)} dB
            </span>
          </div>

          <WaveformCanvas
            peaks={draft.waveformPeaks}
            durationSec={draft.durationSec}
            trimStartSec={draft.trimStartSec}
            trimEndSec={draft.trimEndSec > 0 ? draft.trimEndSec : draft.durationSec}
            fadeInSec={draft.fadeInSec}
            fadeOutSec={draft.fadeOutSec}
            playheadSec={activeVoice ? activeVoice.positionSec : null}
            accentColor={draft.color}
            onTrimChange={(start, end) => patchDraft({ trimStartSec: start, trimEndSec: end })}
            onSeek={(sec) => {
              if (activeVoice) void api.seekVoice(activeVoice.voiceId, sec)
            }}
          />

          <div className="grid grid-cols-2 gap-3 pt-1">
            <div>
              <label className="text-[11px] text-sky-400 block mb-1">起点 (秒)</label>
              <input
                type="number"
                step="0.05"
                min={0}
                max={Math.max(0, (draft.trimEndSec || draft.durationSec) - 0.05)}
                value={Number(draft.trimStartSec.toFixed(2))}
                onChange={(e) => patchDraft({ trimStartSec: Math.max(0, Number(e.target.value)) })}
                className="w-full px-2.5 py-1.5 rounded-lg bg-elevated border border-subtle text-xs font-mono text-primary outline-none"
              />
            </div>
            <div>
              <label className="text-[11px] text-rose-400 block mb-1">终点 (秒)</label>
              <input
                type="number"
                step="0.05"
                min={draft.trimStartSec + 0.05}
                max={draft.durationSec}
                value={Number((draft.trimEndSec > 0 ? draft.trimEndSec : draft.durationSec).toFixed(2))}
                onChange={(e) =>
                  patchDraft({
                    trimEndSec: Math.min(draft.durationSec, Math.max(draft.trimStartSec + 0.05, Number(e.target.value))),
                  })
                }
                className="w-full px-2.5 py-1.5 rounded-lg bg-elevated border border-subtle text-xs font-mono text-primary outline-none"
              />
            </div>
          </div>
        </div>

        {/* Fade In / Out */}
        <div className="grid grid-cols-2 gap-4 p-3 rounded-xl bg-elevated border border-subtle">
          <div>
            <div className="flex justify-between text-[11px] mb-1">
              <span className="text-emerald-400">淡入 (Fade In)</span>
              <span className="font-mono text-primary">{draft.fadeInSec.toFixed(2)}s</span>
            </div>
            <input
              type="range"
              min={0}
              max={3}
              step={0.05}
              value={draft.fadeInSec}
              onChange={(e) => patchDraft({ fadeInSec: Number(e.target.value) })}
              className="w-full studio-slider"
            />
          </div>

          <div>
            <div className="flex justify-between text-[11px] mb-1">
              <span className="text-amber-400">淡出 (Fade Out)</span>
              <span className="font-mono text-primary">{draft.fadeOutSec.toFixed(2)}s</span>
            </div>
            <input
              type="range"
              min={0}
              max={3}
              step={0.05}
              value={draft.fadeOutSec}
              onChange={(e) => patchDraft({ fadeOutSec: Number(e.target.value) })}
              className="w-full studio-slider"
            />
          </div>
        </div>

        {/* Gain + Loudness Normalization */}
        <div className="p-3 rounded-xl bg-elevated border border-subtle space-y-2.5">
          <div className="flex items-center justify-between">
            <div className="text-xs font-medium text-primary">
              增益调整: <span className="font-mono text-indigo-400">{draft.gainDb >= 0 ? '+' : ''}{draft.gainDb.toFixed(1)} dB</span>
            </div>
            <button
              type="button"
              onClick={() => void normalizeClip(draft.id)}
              className="px-2.5 py-1 rounded-lg bg-indigo-500/15 border border-indigo-500/30 hover:bg-indigo-500/25 text-indigo-300 text-[11px] font-medium flex items-center gap-1 cursor-pointer"
            >
              <Sparkles className="w-3 h-3" />
              <span>一键响度标准化</span>
            </button>
          </div>
          <input
            type="range"
            min={-24}
            max={18}
            step={0.5}
            value={draft.gainDb}
            onChange={(e) => patchDraft({ gainDb: Number(e.target.value) })}
            className="w-full studio-slider"
          />
        </div>

        {/* Speed & Pitch */}
        <div className="grid grid-cols-2 gap-4 p-3 rounded-xl bg-elevated border border-subtle">
          <div>
            <div className="flex justify-between text-[11px] mb-1">
              <span className="text-secondary">播放倍速</span>
              <span className="font-mono text-primary">{draft.speed.toFixed(2)}x</span>
            </div>
            <input
              type="range"
              min={0.5}
              max={2.0}
              step={0.05}
              value={draft.speed}
              onChange={(e) => patchDraft({ speed: Number(e.target.value) })}
              className="w-full studio-slider"
            />
          </div>

          <div>
            <div className="flex justify-between text-[11px] mb-1">
              <span className="text-secondary">变调 (半音)</span>
              <span className="font-mono text-primary">
                {draft.pitchSemitones > 0 ? `+${draft.pitchSemitones}` : draft.pitchSemitones} st
              </span>
            </div>
            <input
              type="range"
              min={-12}
              max={12}
              step={1}
              value={draft.pitchSemitones}
              onChange={(e) => patchDraft({ pitchSemitones: Number(e.target.value) })}
              className="w-full studio-slider"
            />
          </div>
        </div>

        {/* Play Mode + Loop */}
        <div className="space-y-2.5">
          <div className="flex items-center justify-between">
            <span className="text-xs font-medium text-secondary">触发模式</span>
            <button
              type="button"
              onClick={() => patchDraft({ loop: !draft.loop })}
              className={`px-2.5 py-1 rounded-lg text-[11px] font-medium border flex items-center gap-1.5 cursor-pointer ${
                draft.loop
                  ? 'bg-emerald-500/15 border-emerald-500/40 text-emerald-400'
                  : 'bg-elevated border-subtle text-secondary'
              }`}
            >
              <Repeat className="w-3 h-3" />
              <span>循环播放</span>
            </button>
          </div>

          <div className="grid grid-cols-4 gap-1.5 p-1 rounded-xl bg-elevated border border-subtle">
            {(['Overlap', 'Restart', 'Exclusive', 'Hold'] as PlayMode[]).map((mode) => (
              <button
                key={mode}
                type="button"
                onClick={() => patchDraft({ playMode: mode })}
                className={`py-1.5 rounded-lg text-xs font-medium transition-colors cursor-pointer ${
                  draft.playMode === mode
                    ? 'bg-indigo-600 text-white'
                    : 'text-secondary hover:text-primary'
                }`}
              >
                {t.playModes[mode]}
              </button>
            ))}
          </div>
        </div>

        {/* Hotkey */}
        <div>
          <label className="text-xs font-medium text-secondary block mb-1.5">全局快捷键</label>
          <HotkeyInput
            value={draft.hotkey}
            onChange={(hotkey) => patchDraft({ hotkey })}
            conflictLabel={hotkeyConflict}
          />
        </div>
      </div>

      {/* Footer Audition Bar */}
      <div className="p-4 border-t border-subtle bg-elevated flex items-center justify-between gap-2">
        <button
          type="button"
          onClick={() => void deleteClip(draft.id)}
          title="删除此音效"
          className="p-2 rounded-xl border border-subtle text-secondary hover:text-rose-400 hover:border-rose-500/40 cursor-pointer"
        >
          <Trash2 className="w-4 h-4" />
        </button>

        <div className="flex items-center gap-2">
          {activeVoice ? (
            <button
              type="button"
              onClick={() => void stopClip(draft.id)}
              className="px-4 py-2 rounded-xl bg-rose-500/20 border border-rose-500/40 text-rose-300 text-xs font-semibold flex items-center gap-1.5 cursor-pointer"
            >
              <Square className="w-3.5 h-3.5 fill-current" />
              <span>停止试听</span>
            </button>
          ) : (
            <>
              <button
                type="button"
                onClick={() => void playClip(draft.id, true)}
                className="px-3.5 py-2 rounded-xl bg-surface border border-strong hover-surface text-xs font-medium text-primary flex items-center gap-1.5 cursor-pointer"
              >
                <Headphones className="w-3.5 h-3.5 text-emerald-400" />
                <span>{t.localPreview}</span>
              </button>
              <button
                type="button"
                onClick={() => void playClip(draft.id, false)}
                className="px-4 py-2 rounded-xl bg-indigo-600 hover:bg-indigo-500 text-white text-xs font-semibold flex items-center gap-1.5 cursor-pointer"
              >
                <Play className="w-3.5 h-3.5 fill-current" />
                <span>播到麦克风</span>
              </button>
            </>
          )}
        </div>
      </div>
    </div>
  )
}
