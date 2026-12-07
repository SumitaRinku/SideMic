import { useEffect, useRef, useState } from 'react'
import { BookmarkPlus, Headphones, Loader2, SendHorizontal, SlidersHorizontal, X } from 'lucide-react'
import { api } from '../api/bridge'
import { callSafe } from '../lib/bridgeCall'
import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'
import { Collapse, Select } from './ui'
import { splitVoices, useTtsVoices, voiceDisplayName, voiceSource } from './tts'

/**
 * Type a line, the other side hears it: a strip above the mixer dock. The TTS hotkey brings the window
 * up with the box focused; sending from there hands focus back to the game.
 */
export function TtsBar() {
  const open = useSideMicStore((s) => s.settings.ttsBarOpen)
  const language = useSideMicStore((s) => s.settings.language)
  const voiceId = useSideMicStore((s) => s.settings.ttsVoiceId)
  const recent = useSideMicStore((s) => s.settings.ttsRecent)
  const roles = useSideMicStore((s) => s.settings.ttsRoles)
  const activeRoleId = useSideMicStore((s) => s.settings.ttsActiveRoleId)
  const focusTick = useSideMicStore((s) => s.ttsFocusTick)
  const categories = useSideMicStore((s) => s.categories)
  const selectedFilter = useSideMicStore((s) => s.selectedFilter)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const openSettingsAt = useSideMicStore((s) => s.openSettingsAt)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(language)
  const { voices, effectiveId } = useTtsVoices(voiceId)
  const currentVoice = voices.find((v) => v.id === effectiveId)
  const quickVoices = splitVoices(voices, effectiveId).featured

  const [text, setText] = useState('')
  const [busy, setBusy] = useState<'speak' | 'preview' | 'save' | null>(null)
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

  const speak = async (line: string, preview = false) => {
    const value = line.trim()
    if (!value || busy) return
    setBusy(preview ? 'preview' : 'speak')
    const returnFocus = !preview && fromHotkey.current
    if (!preview) fromHotkey.current = false
    // A neural model that isn't loaded yet takes a few seconds; say so instead of looking stuck.
    const slowTimer = window.setTimeout(() => setSlow(true), 1500)
    const ok = await callSafe(api.ttsSpeak(value, { preview, returnFocus }))
    window.clearTimeout(slowTimer)
    setSlow(false)
    setBusy(null)
    if (!preview && ok && line === text) setText('')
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

  const activeRole = roles.find((r) => r.id === activeRoleId)
  const pickerValue = activeRole ? `role:${activeRole.id}` : `voice:${effectiveId}`
  const hasPicker = roles.length > 0 || quickVoices.length > 1 || Boolean(currentVoice)

  return (
    <Collapse open={open} className="shrink-0">
    <div className="border-t border-subtle bg-surface px-3 py-2 flex flex-col gap-1.5">
      <div className="flex items-center gap-2">
        {hasPicker && (
          <Select
            size="sm"
            value={pickerValue}
            onChange={(v) => {
              if (v.startsWith('role:')) {
                const id = v.slice('role:'.length)
                const role = roles.find((r) => r.id === id)
                if (role) {
                  void updateSettings(
                    { ttsVoiceId: role.voiceId, ttsRate: role.rate, ttsPitch: role.pitch, ttsVolume: role.volume, ttsActiveRoleId: role.id },
                    true,
                  )
                }
              } else if (v.startsWith('voice:')) {
                const id = v.slice('voice:'.length)
                void updateSettings({ ttsVoiceId: id, ttsActiveRoleId: '' }, true)
              }
            }}
            title={roles.length > 0 ? t.ttsRoles : t.ttsVoice}
            className="w-[148px] shrink-0"
          >
            {roles.length > 0 && (
              <optgroup label={t.ttsRoles}>
                {roles.map((r) => (
                  <option key={r.id} value={`role:${r.id}`}>
                    {r.name}
                  </option>
                ))}
              </optgroup>
            )}
            <optgroup label={t.ttsVoice}>
              {quickVoices.map((v) => (
                <option key={v.id} value={`voice:${v.id}`}>
                  {v.engine === 'windows' || (v.engine === 'custom' && v.name === v.model)
                    ? voiceDisplayName(v, t)
                    : `${voiceSource(v)} ${voiceDisplayName(v, t)}`}
                </option>
              ))}
            </optgroup>
          </Select>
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
        {text.length >= 400 && (
          <span className={`text-(length:--fs-11) tnum shrink-0 ${text.length >= 490 ? 'text-warning' : 'text-muted'}`}>
            {text.length}/500
          </span>
        )}
        <button
          type="button"
          onClick={() => void speak(text, false)}
          disabled={!text.trim() || busy !== null}
          className="btn btn-primary h-8"
        >
          {busy === 'speak' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <SendHorizontal className="w-3.5 h-3.5" />}
          <span>{t.ttsSend}</span>
        </button>
        <button
          type="button"
          onClick={() => void speak(text, true)}
          disabled={!text.trim() || busy !== null}
          title={`${t.ttsPreview} · ${t.ttsPreviewHint}`}
          className="icon-btn disabled:opacity-40"
        >
          {busy === 'preview' ? <Loader2 className="w-3.5 h-3.5 animate-spin" /> : <Headphones className="w-3.5 h-3.5" />}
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
        <button
          type="button"
          onClick={() => openSettingsAt('tts')}
          title={t.ttsSettings}
          className="icon-btn"
        >
          <SlidersHorizontal className="w-3.5 h-3.5" />
        </button>
        <button type="button" onClick={() => void updateSettings({ ttsBarOpen: false }, true)} title={t.ttsClose} className="icon-btn">
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
      {slow && <div className="text-(length:--fs-12) text-muted">{t.ttsFirstLineSlow}</div>}
      {recent.length > 0 && (
        <div className="flex gap-1.5 overflow-x-auto [scrollbar-width:none]">
          {recent.map((line) => (
            <span key={line} className="group shrink-0 flex items-center h-6 rounded-md border border-subtle text-(length:--fs-12) text-secondary transition-colors hover:border-strong">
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
                className="pr-1.5 h-full text-muted opacity-0 group-hover:opacity-100 focus-visible:opacity-100 hover:text-primary cursor-pointer transition-opacity duration-150"
              >
                <X className="w-3 h-3" />
              </button>
            </span>
          ))}
        </div>
      )}
    </div>
    </Collapse>
  )
}
