import { useEffect, useRef, useState } from 'react'
import { X } from 'lucide-react'
import { api, bridge, errorMessage } from '../api/bridge'
import { tFor, useT } from '../i18n/translations'
import { isMouseHotkey } from '../lib/hotkeyConflicts'
import { useSideMicStore } from '../store/useSideMicStore'

interface HotkeyInputProps {
  value: string
  onChange: (nextHotkey: string) => void
  conflictLabel?: string | null
  width?: number
  /** Fill the container instead of using a fixed width, for narrow panels like menus. */
  block?: boolean
}

let activeRecorderCancel: (() => void) | null = null

export function HotkeyInput({ value, onChange, conflictLabel, width = 180, block = false }: HotkeyInputProps) {
  const language = useSideMicStore((s) => s.settings.language)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(language)
  const [recording, setRecording] = useState(false)
  const wrapRef = useRef<HTMLDivElement | null>(null)

  // Callers pass an inline arrow, so keeping it out of the effect deps stops the subscription
  // (and the host cancel below) from re-running on every parent render.
  const onChangeRef = useRef(onChange)
  onChangeRef.current = onChange

  useEffect(() => {
    if (!recording) return

    const cancelThis = () => setRecording(false)
    if (activeRecorderCancel && activeRecorderCancel !== cancelThis) {
      activeRecorderCancel()
    }
    activeRecorderCancel = cancelThis

    const unsub = bridge.on<{ hotkey: string }>('hotkeyRecorded', (payload) => {
      setRecording(false)
      if (payload?.hotkey && payload.hotkey !== 'Esc') {
        onChangeRef.current(payload.hotkey)
        if (isMouseHotkey(payload.hotkey)) {
          const state = useSideMicStore.getState()
          state.showToast(tFor(state.settings.language).hotkeyMouseWarningToast)
        }
      }
    })

    const onMouseDownOutside = (e: MouseEvent) => {
      if (wrapRef.current?.contains(e.target as Node)) return
      setRecording(false)
    }

    const onKeyDownFallback = (e: KeyboardEvent) => {
      if (bridge.isNativeHost) {
        if (e.key === 'Escape') {
          e.preventDefault()
          e.stopPropagation()
        }
        return
      }
      e.preventDefault()
      e.stopPropagation()
      if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return
      if (e.key === 'Escape') {
        setRecording(false)
        return
      }
      const parts: string[] = []
      if (e.ctrlKey) parts.push('Ctrl')
      if (e.altKey) parts.push('Alt')
      if (e.shiftKey) parts.push('Shift')
      parts.push(e.key.length === 1 ? e.key.toUpperCase() : e.key)
      setRecording(false)
      onChangeRef.current(parts.join('+'))
    }

    window.addEventListener('mousedown', onMouseDownOutside, true)
    window.addEventListener('keydown', onKeyDownFallback, true)
    return () => {
      if (activeRecorderCancel === cancelThis) activeRecorderCancel = null
      unsub()
      window.removeEventListener('mousedown', onMouseDownOutside, true)
      window.removeEventListener('keydown', onKeyDownFallback, true)
      // Unmounting mid-recording would otherwise leave the host capturing keys globally.
      if (bridge.isNativeHost) {
        api.cancelHotkeyRecord().catch(() => {})
      }
    }
  }, [recording])

  const toggleRecording = async () => {
    if (recording) {
      setRecording(false)
      if (!bridge.isNativeHost) return
      try {
        await api.cancelHotkeyRecord()
      } catch (e) {
        showToast(errorMessage(e))
      }
      return
    }

    setRecording(true)
    if (!bridge.isNativeHost) return
    try {
      await api.startHotkeyRecord()
    } catch (e) {
      setRecording(false)
      showToast(errorMessage(e))
    }
  }

  const showClear = Boolean(value && !recording)
  const isMouse = isMouseHotkey(value)

  return (
    <div ref={wrapRef} className={`flex flex-col gap-1 ${block ? 'w-full items-stretch' : 'items-end'}`}>
      {/* The clear button sits inside the field, so the field's right edge lines up with other controls. */}
      <div className={`relative flex items-center ${block ? 'w-full' : ''}`}>
        <button
          type="button"
          onClick={() => void toggleRecording()}
          title={t.hotkeyRecord}
          style={block ? undefined : { width: width + 32 }}
          className={`field flex items-center justify-between gap-2 cursor-pointer min-w-0 ${block ? 'flex-1' : ''} ${showClear ? '!pr-8' : ''} ${
            recording ? '!border-[var(--accent)] !shadow-[0_0_0_3px_var(--accent-soft)]' : ''
          }`}
        >
          {recording ? (
            <span className="text-accent animate-vox-pulse truncate">{t.hotkeyRecording}</span>
          ) : value ? (
            <span className="keycap truncate max-w-full">{value}</span>
          ) : (
            <span className="text-muted truncate">{t.hotkeyNone}</span>
          )}
        </button>
        <button
          type="button"
          onClick={() => onChange('')}
          title={t.clear}
          disabled={!showClear}
          tabIndex={showClear ? 0 : -1}
          aria-hidden={!showClear}
          className={`icon-btn w-6 h-6 absolute right-1 top-1 ${showClear ? '' : 'hidden'}`}
        >
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
      {conflictLabel && <p className="text-(length:--fs-12) text-warning">{t.hotkeyConflict(conflictLabel)}</p>}
      {isMouse && (
        <p
          title={t.hotkeyMouseWarning}
          className={`text-(length:--fs-12) text-warning ${block ? '' : 'text-right max-w-[220px]'}`}
        >
          {t.hotkeyMouseWarning}
        </p>
      )}
    </div>
  )
}
