import { useEffect, useState } from 'react'
import { ArrowDownToLine, Power } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { Modal } from './ui'

export function CloseConfirmModal() {
  const show = useVoxDeckStore((s) => s.showCloseModal)
  const setShow = useVoxDeckStore((s) => s.setShowCloseModal)
  const language = useVoxDeckStore((s) => s.settings.language)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const t = useT(language)

  const [remember, setRemember] = useState(false)

  useEffect(() => {
    if (show) setRemember(false)
  }, [show])

  if (!show) return null

  const handleMinimizeToTray = async () => {
    if (remember) {
      await updateSettings({ closeBehavior: 'MinimizeToTray', minimizeToTray: true }, true)
    }
    setShow(false)
    void callSafe(api.minimizeToTray())
  }

  const handleExitApp = async () => {
    if (remember) {
      await updateSettings({ closeBehavior: 'Exit', minimizeToTray: false }, true)
    }
    setShow(false)
    void callSafe(api.exitApp())
  }

  return (
    <Modal
      title={t.closeTitle}
      onClose={() => setShow(false)}
      width={430}
      footer={
        <>
          <span />
          <button type="button" onClick={() => setShow(false)} className="btn btn-ghost">
            {t.cancel}
          </button>
        </>
      }
    >
      <div className="p-5 space-y-4">
        <p className="text-[12.5px] text-secondary leading-relaxed">{t.closeSubtitle}</p>

        <div className="space-y-2">
          <button
            type="button"
            onClick={() => void handleMinimizeToTray()}
            className="w-full p-3 rounded-xl border border-subtle bg-inset hover:bg-[var(--bg-hover)] hover:border-[var(--accent)]/40 flex items-center gap-3 text-left cursor-pointer transition-colors"
          >
            <span className="w-9 h-9 rounded-lg bg-[var(--accent-soft)] text-accent flex items-center justify-center shrink-0">
              <ArrowDownToLine className="w-4 h-4" />
            </span>
            <span className="min-w-0 flex-1">
              <span className="block text-[13px] font-medium text-primary">{t.closeMinimizeToTray}</span>
              <span className="block text-[11.5px] text-muted mt-0.5">{t.closeMinimizeHint}</span>
            </span>
          </button>

          <button
            type="button"
            onClick={() => void handleExitApp()}
            className="w-full p-3 rounded-xl border border-subtle bg-inset hover:bg-danger-soft hover:border-danger flex items-center gap-3 text-left cursor-pointer transition-colors"
          >
            <span className="w-9 h-9 rounded-lg bg-danger-soft text-danger flex items-center justify-center shrink-0">
              <Power className="w-4 h-4" />
            </span>
            <span className="min-w-0 flex-1">
              <span className="block text-[13px] font-medium text-primary">{t.closeExitApp}</span>
              <span className="block text-[11.5px] text-muted mt-0.5">{t.closeExitHint}</span>
            </span>
          </button>
        </div>

        <label className="flex items-center gap-2 pt-1 text-[12px] text-secondary cursor-pointer select-none">
          <input
            type="checkbox"
            checked={remember}
            onChange={(e) => setRemember(e.target.checked)}
            className="accent-[var(--accent)] w-3.5 h-3.5 rounded cursor-pointer"
          />
          <span>{t.rememberChoice}</span>
        </label>
      </div>
    </Modal>
  )
}
