import { useEffect, useRef, useState } from 'react'
import { BookmarkPlus, Loader2, SendHorizontal, X } from 'lucide-react'
import { api } from '../api/bridge'
import { callSafe } from '../lib/bridgeCall'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { Select } from './ui'
import { splitVoices, useTtsVoices, voiceDisplayName, voiceSource } from './tts'

/**
 * Type a line, the other side hears it: a strip above the mixer dock. The TTS hotkey brings the window
 * up with the box focused; sending from there hands focus back to the game.
 */
export function TtsBar() {
  const open = useVoxDeckStore((s) => s.settings.ttsBarOpen)
  const language = useVoxDeckStore((s) => s.settings.language)
  const voiceId = useVoxDeckStore((s) => s.settings.ttsVoiceId)
  const recent = useVoxDeckStore((s) => s.settings.ttsRecent)
  const roles = useVoxDeckStore((s) => s.settings.ttsRoles)
  const activeRoleId = useVoxDeckStore((s) => s.settings.ttsActiveRoleId)
  const focusTick = useVoxDeckStore((s) => s.ttsFocusTick)
  const categories = useVoxDeckStore((s) => s.categories)
  const selectedFilter = useVoxDeckStore((s) => s.selectedFilter)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const t = useT(language)
  const { voices, effectiveId } = useTtsVoices(voiceId)
  const currentVoice = voices.find((v) => v.id === effectiveId)
  const quickVoices = splitVoices(voices, effectiveId).featured

  const [text, setText] = useState('')
  const [busy, setBusy] = useState<'speak' | 'save' | null>(null)
  const [slow, setSlow] = useState(false)
  const input = useRef<HTMLInputElement>(null)
  const fromHotkey = useRef(false)

  useEffect(() => {
    if (focusTick === 0) return
    fromHotkey.current = true
    // The bar may only now be opening; wait for it to render.
    requestAnimationFrame(() => {
      input.current?.focus()
      input.current?.select()
    })
  }, [focusTick])

  if (!open) return null

  const speak = async (line: string) => {
    const value = line.trim()
    if (!value || busy) return
    setBusy('speak')
    const returnFocus = fromHotkey.current
    fromHotkey.current = false
    // A neural model that isn't loaded yet takes a few seconds; say so instead of looking stuck.
    const slowTimer = window.setTimeout(() => setSlow(true), 1500)
    const ok = await callSafe(api.ttsSpeak(value, { returnFocus }))
    window.clearTimeout(slowTimer)
    setSlow(false)
    setBusy(null)
    if (ok && line === text) setText('')
  }

  const save = async () => {
    const value = text.trim()
    if (!value || busy) return
    setBusy('save')
    const categoryId = categories.some((c) => c.id === selectedFilter) ? selectedFilter : 'default'
    const clip = await callSafe(api.ttsSaveAsClip(value, categoryId))
    setBusy(null)
    if (clip) showToast(t.ttsSaved(clip.name))
  }

  return (
    <div className="shrink-0 border-t border-subtle bg-surface px-3 py-2 flex flex-col gap-1.5">
      <div className="flex items-center gap-2">
        {roles.length > 0 ? (
          // With characters saved, the picker switches between them; single voices are picked in Settings.
          <Select
            size="sm"
            value={roles.some((r) => r.id === activeRoleId) ? `role:${activeRoleId}` : 'current'}
            onChange={(v) => {
              const role = roles.find((r) => `role:${r.id}` === v)
              if (role) {
                void updateSettings(
                  { ttsVoiceId: role.voiceId, ttsRate: role.rate, ttsPitch: role.pitch, ttsVolume: role.volume, ttsActiveRoleId: role.id },
                  true
                )
              }
            }}
            title={t.ttsRoles}
            className="w-[140px] shrink-0"
          >
            {roles.map((r) => (
              <option key={r.id} value={`role:${r.id}`}>
                {r.name}
              </option>
            ))}
            {!roles.some((r) => r.id === activeRoleId) && currentVoice && (
              <option value="current">{t.ttsCurrentVoice(voiceDisplayName(currentVoice, t))}</option>
            )}
          </Select>
        ) : (
          quickVoices.length > 1 && (
            <Select
              size="sm"
              value={effectiveId}
              onChange={(ttsVoiceId) => void updateSettings({ ttsVoiceId, ttsActiveRoleId: '' }, true)}
              title={t.ttsVoice}
              className="w-[140px] shrink-0"
            >
              {quickVoices.map((v) => (
                <option key={v.id} value={v.id}>
                  {v.engine === 'windows' || (v.engine === 'custom' && v.name === v.model)
                    ? voiceDisplayName(v, t)
                    : `${voiceSource(v)} ${voiceDisplayName(v, t)}`}
                </option>
              ))}
            </Select>
          )
        )}
        <input
          ref={input}
          value={text}
          maxLength={500}
          onChange={(e) => setText(e.target.value)}
          onKeyDown={(e) => {
            if (e.key === 'Enter' && !e.nativeEvent.isComposing) {
              e.preventDefault()
              void speak(text)
            } else if (e.key === 'Escape') {
              e.currentTarget.blur()
              if (fromHotkey.current) {
                fromHotkey.current = false
                void callSafe(api.ttsReturnFocus())
              }
            }
          }}
          placeholder={t.ttsPlaceholder}
          className="field flex-1 min-w-0 h-8 select-text"
        />
        <button
          type="button"
          onClick={() => void speak(text)}
          disabled={!text.trim() || busy !== null}
          className="btn btn-primary h-8"
        >
          {busy === 'speak' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <SendHorizontal className="w-3.5 h-3.5" />}
          <span>{t.ttsSend}</span>
        </button>
        <button
          type="button"
          onClick={() => void save()}
          disabled={!text.trim() || busy !== null}
          title={t.ttsSaveAsClip}
          className="icon-btn disabled:opacity-40"
        >
          {busy === 'save' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <BookmarkPlus className="w-3.5 h-3.5" />}
        </button>
        <button type="button" onClick={() => void updateSettings({ ttsBarOpen: false }, true)} title={t.ttsClose} className="icon-btn">
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
      {slow && <div className="text-[12px] text-muted">{t.ttsFirstLineSlow}</div>}
      {recent.length > 0 && (
        <div className="flex gap-1.5 overflow-x-auto [scrollbar-width:none]">
          {recent.map((line) => (
            <span key={line} className="group shrink-0 flex items-center h-6 rounded-md border border-subtle text-[12px] text-secondary">
              <button
                type="button"
                onClick={() => void speak(line)}
                title={line}
                className="max-w-[220px] truncate pl-2 pr-1.5 h-full cursor-pointer hover:text-primary"
              >
                {line}
              </button>
              <button
                type="button"
                onClick={() => void callSafe(api.ttsForget(line))}
                title={t.ttsForget}
                className="pr-1.5 h-full text-muted opacity-0 group-hover:opacity-100 hover:text-primary cursor-pointer"
              >
                <X className="w-3 h-3" />
              </button>
            </span>
          ))}
        </div>
      )}
    </div>
  )
}
