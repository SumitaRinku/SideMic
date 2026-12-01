import { useEffect, useState } from 'react'
import { X } from 'lucide-react'
import { api, bridge } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'

interface HotkeyInputProps {
  value: string
  onChange: (nextHotkey: string) => void
  conflictLabel?: string | null
  width?: number
}

export function HotkeyInput({ value, onChange, conflictLabel, width = 180 }: HotkeyInputProps) {
  const language = useVoxDeckStore((s) => s.settings.language)
  const t = useT(language)
  const [recording, setRecording] = useState(false)

  useEffect(() => {
    if (!recording) return

    const unsub = bridge.on<{ hotkey: string }>('hotkeyRecorded', (payload) => {
      setRecording(false)
      if (payload?.hotkey) onChange(payload.hotkey === 'Esc' ? '' : payload.hotkey)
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
      onChange(parts.join('+'))
    }

    window.addEventListener('keydown', onKeyDownFallback)
    return () => {
      unsub()
      window.removeEventListener('keydown', onKeyDownFallback)
    }
  }, [recording, onChange])

  const toggleRecording = async () => {
    if (recording) {
      setRecording(false)
      if (bridge.isNativeHost) await api.cancelHotkeyRecord()
    } else {
      setRecording(true)
      if (bridge.isNativeHost) await api.startHotkeyRecord()
    }
  }

  return (
    <div className="flex flex-col items-end gap-1">
      <div className="flex items-center gap-1">
        <button
          type="button"
          onClick={() => void toggleRecording()}
          title={t.hotkeyRecord}
          style={{ width }}
          className={`field flex items-center justify-between gap-2 cursor-pointer ${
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
          className={`icon-btn w-7 h-7 ${value && !recording ? '' : 'invisible'}`}
        >
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
      {conflictLabel && <p className="text-[11.5px] text-amber-400">{t.hotkeyConflict(conflictLabel)}</p>}
    </div>
  )
}
