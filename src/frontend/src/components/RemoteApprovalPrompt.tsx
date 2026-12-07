import { useEffect, useRef } from 'react'
import { Smartphone } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { usePresence } from '../lib/usePresence'
import { useSideMicStore } from '../store/useSideMicStore'

/**
 * A phone scanned the code and asks to control SideMic: ask here, over whatever page is open,
 * until someone answers or the phone gives up.
 */
export function RemoteApprovalPrompt() {
  const enabled = useSideMicStore((s) => s.settings.remoteEnabled)
  const pending = useSideMicStore((s) => s.remoteDevices.pending)
  const load = useSideMicStore((s) => s.loadRemoteDevices)
  const run = useSideMicStore((s) => s.remoteDeviceAction)
  const t = useT(useSideMicStore((s) => s.settings.language))
  const isOpen = enabled && pending.length > 0
  const { mounted, state } = usePresence(isOpen, 150)
  const lastPending = useRef(pending)
  if (pending.length > 0) lastPending.current = pending
  const shown = pending.length > 0 ? pending : lastPending.current

  useEffect(() => {
    if (enabled) void load()
  }, [enabled, load])

  if (!mounted || shown.length === 0) return null

  return (
    <div
      className={`fixed top-14 right-4 z-40 w-[320px] flex flex-col gap-2 ${
        state === 'exit' ? 'pointer-events-none' : ''
      }`}
      role="alert"
    >
      {shown.map((p) => (
        <div
          key={p.id}
          data-state={state}
          style={{ boxShadow: 'var(--shadow-pop)' }}
          className="vox-slide-right rounded-xl bg-elevated border border-subtle p-3.5 flex flex-col gap-2.5"
        >
          <div className="flex items-start gap-3">
            <span className="w-8 h-8 rounded-lg bg-[var(--bg-hover)] grid place-items-center shrink-0">
              <Smartphone className="w-4 h-4 text-accent" />
            </span>
            <div className="min-w-0 flex-1">
              <div className="text-(length:--fs-13) font-medium text-primary">{t.remoteRequestTitle}</div>
              <div className="text-(length:--fs-12-5) text-secondary truncate">{p.name}</div>
              <div className="text-(length:--fs-11-5) text-muted tnum">{t.remoteAsks(p.ip)}</div>
            </div>
          </div>
          <div className="flex justify-end gap-2">
            <button type="button" onClick={() => void run(() => api.remoteDeviceDeny(p.id))} className="btn btn-outline h-7">
              {t.remoteDeny}
            </button>
            <button type="button" onClick={() => void run(() => api.remoteDeviceAllow(p.id))} className="btn btn-primary h-7">
              {t.remoteAllow}
            </button>
          </div>
        </div>
      ))}
    </div>
  )
}
