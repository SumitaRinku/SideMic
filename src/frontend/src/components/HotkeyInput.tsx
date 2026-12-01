import { useEffect, useState } from 'react'
import { Keyboard, X } from 'lucide-react'
import { api, bridge } from '../api/bridge'

interface HotkeyInputProps {
  value: string
  onChange: (nextHotkey: string) => void
  conflictLabel?: string | null
  placeholder?: string
}

export function HotkeyInput({
  value,
  onChange,
  conflictLabel,
  placeholder = '点击录入快捷键 / 鼠标侧键',
}: HotkeyInputProps) {
  const [recording, setRecording] = useState(false)

  useEffect(() => {
    if (!recording) return

    const unsub = bridge.on<{ hotkey: string }>('hotkeyRecorded', (payload) => {
      setRecording(false)
      if (payload?.hotkey) {
        onChange(payload.hotkey === 'Esc' ? '' : payload.hotkey)
      }
    })

    const onKeyDownFallback = (e: KeyboardEvent) => {
      if (bridge.isNativeHost) return
      e.preventDefault()
      if (['Control', 'Shift', 'Alt', 'Meta'].includes(e.key)) return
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
    <div className="space-y-1.5">
      <div className="flex items-center gap-2">
        <button
          type="button"
          onClick={toggleRecording}
          className={`flex-1 flex items-center justify-between px-3 py-2 rounded-lg border text-xs font-medium transition-all cursor-pointer ${
            recording
              ? 'border-orange-500 bg-orange-500/15 text-orange-300 ring-2 ring-orange-500/30 animate-pulse'
              : 'border-strong bg-elevated text-primary hover-surface'
          }`}
        >
          <span className="flex items-center gap-2 truncate">
            <Keyboard className="w-3.5 h-3.5 text-orange-400 shrink-0" />
            {recording ? (
              <span>请按下键盘组合键或鼠标侧键 (Esc 取消)...</span>
            ) : value ? (
              <span className="font-mono px-1.5 py-0.5 rounded bg-orange-500/15 text-orange-300 border border-orange-500/30">
                {value}
              </span>
            ) : (
              <span className="text-muted">{placeholder}</span>
            )}
          </span>
          <span className="text-[11px] text-muted shrink-0 ml-2">
            {recording ? '录入中' : '录制'}
          </span>
        </button>

        {value && !recording && (
          <button
            type="button"
            onClick={() => onChange('')}
            title="清除热键"
            className="p-2 rounded-lg border border-subtle bg-elevated hover-surface text-secondary hover:text-rose-400 cursor-pointer"
          >
            <X className="w-3.5 h-3.5" />
          </button>
        )}
      </div>

      {conflictLabel && (
        <p className="text-[11px] text-amber-400">
          热键冲突：当前已被「{conflictLabel}」使用
        </p>
      )}
    </div>
  )
}
