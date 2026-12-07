import { useEffect, useRef, useState } from 'react'
import { X } from 'lucide-react'
import { api, bridge, errorMessage } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'

interface HotkeyInputProps {
  value: string
  onChange: (nextHotkey: string) => void
  conflictLabel?: string | null
  width?: number
  /** Fill the container instead of using a fixed width, for narrow panels like menus. */
  block?: boolean
}

export function HotkeyInput({ value, onChange, conflictLabel, width = 180, block = false }: HotkeyInputProps) {
  const language = useSideMicStore((s) => s.settings.language)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(language)
  const [recording, setRecording] = useState(false)

  // Callers pass an inline arrow, so keeping it out of the effect deps stops the subscription
  // (and the host cancel below) from re-running on every parent render.
  const onChangeRef = useRef(onChange)
  onChangeRef.current = onChange

  useEffect(() => {
    if (!recording) return

    const unsub = bridge.on<{ hotkey: string }>('hotkeyRecorded', (payload) => {
      setRecording(false)
      if (payload?.hotkey && payload.hotkey !== 'Esc') onChangeRef.current(payload.hotkey)
    })

    const onKeyDownFallback = (e: KeyboardEvent) => {
      if (bridge.isNativeHost) return
      e.preventDefault()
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

    window.addEventListener('keydown', onKeyDownFallback)
    return () => {
      unsub()
      window.removeEventListener('keydown', onKeyDownFallback)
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

  return (
    <div className={`flex flex-col gap-1 ${block ? 'w-full items-stretch' : 'items-end'}`}>
      <div className={`flex items-center gap-1 ${block ? 'w-full' : ''}`}>
        <button
          type="button"
          onClick={() => void toggleRecording()}
          title={t.hotkeyRecord}
          style={block ? undefined : { width }}
          className={`field flex items-center justify-between gap-2 cursor-pointer min-w-0 ${block ? 'flex-1' : ''} ${
            recording ? '!border-[var(--accent)] !shadow-[0_0_0_3px_var(--accent-soft)]' : ''
          }`}
        >
          {recording ? (
            <span className="text-accent animate-vox-pulse">{t.hotkeyRecording}</span>
          ) : value ? (
            <span className="keycap">{value}</span>
          ) : (
            <span className="text-muted">{t.hotkeyNone}</span>
          )}
        </button>
        <button
          type="button"
          onClick={() => onChange('')}
          title={t.clear}
          className={`icon-btn w-7 h-7 shrink-0 ${value && !recording ? '' : block ? 'hidden' : 'invisible'}`}
        >
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
      {conflictLabel && <p className="text-(length:--fs-11-5) text-warning">{t.hotkeyConflict(conflictLabel)}</p>}
    </div>
  )
}
