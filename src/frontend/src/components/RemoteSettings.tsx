import { useEffect, useRef, useState } from 'react'
import QRCode from 'qrcode'
import { Check, Copy, KeyRound, Pencil, Smartphone, Trash2, X } from 'lucide-react'
import { api } from '../api/bridge'
import { useT } from '../i18n/translations'
import { useSideMicStore } from '../store/useSideMicStore'
import type { RemoteDeviceView } from '../types/sidemic'
import { Row, Section, Toggle } from './ui'

type T = ReturnType<typeof useT>

/** Settings › Phone remote: switch, QR code of the first LAN address, the other addresses, key rotation. */
export function RemoteSettings() {
  const settings = useSideMicStore((s) => s.settings)
  const remote = useSideMicStore((s) => s.remoteInfo)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const regenerate = useSideMicStore((s) => s.regenerateRemoteToken)
  const showToast = useSideMicStore((s) => s.showToast)
  const t = useT(settings.language)
  const [qrSvg, setQrSvg] = useState<string>('')
  const [selectedUrlIndex, setSelectedUrlIndex] = useState(0)
  const [portText, setPortText] = useState(String(settings.remotePort))
  const devices = useSideMicStore((s) => s.remoteDevices)
  const loadDevices = useSideMicStore((s) => s.loadRemoteDevices)

  useEffect(() => {
    void loadDevices()
  }, [loadDevices])

  const safeIndex = selectedUrlIndex < remote.urls.length ? selectedUrlIndex : 0
  const primaryUrl = remote.urls[safeIndex] ?? remote.urls[0]

  useEffect(() => {
    if (!primaryUrl) {
      setQrSvg('')
      return
    }
    let cancelled = false
    // Dark modules on white whatever the theme: phone cameras read that most reliably.
    QRCode.toString(primaryUrl, { type: 'svg', margin: 2, errorCorrectionLevel: 'M', color: { dark: '#111214', light: '#ffffff' } })
      .then((svg) => !cancelled && setQrSvg(svg))
      .catch(() => !cancelled && setQrSvg(''))
    return () => {
      cancelled = true
    }
  }, [primaryUrl])

  useEffect(() => setPortText(String(settings.remotePort)), [settings.remotePort])

  const commitPort = () => {
    const n = Number.parseInt(portText, 10)
    if (Number.isInteger(n) && n >= 1024 && n <= 65535 && n !== settings.remotePort) {
      void updateSettings({ remotePort: n }, true)
    } else {
      setPortText(String(settings.remotePort))
    }
  }

  const copy = async (url: string) => {
    try {
      await navigator.clipboard.writeText(url)
      showToast(t.remoteCopied)
    } catch {
      // Clipboard can be unavailable; the address is selectable anyway.
    }
  }

  // The title says at a glance whether it is on and who is connected.
  const status = !settings.remoteEnabled
    ? { tone: 'off', text: t.remoteOff }
    : remote.error
      ? { tone: 'error', text: t.remoteError }
      : !remote.running
        ? { tone: 'off', text: t.remoteStarting }
        : {
            tone: devices.online > 0 ? 'on' : 'idle',
            text: [t.remoteOn, t.remoteOnline(devices.online), devices.pending.length ? t.remoteWaiting(devices.pending.length) : '']
              .filter(Boolean)
              .join(' · '),
          }
  const dot = { on: 'bg-[var(--success)]', idle: 'bg-[var(--accent)]', error: 'bg-[var(--danger)]', off: 'bg-[var(--border-strong)]' }[
    status.tone
  ]

  return (
    <>
      <Section
        title={t.remote}
        action={
          <span className="flex items-center gap-1.5 text-(length:--fs-12) text-muted tnum">
            <span className={`w-2 h-2 rounded-full ${dot}`} />
            {status.text}
          </span>
        }
      >
        <Row label={t.remoteEnable}>
          <Toggle checked={settings.remoteEnabled} onChange={(remoteEnabled) => void updateSettings({ remoteEnabled }, true)} />
        </Row>

        {settings.remoteEnabled && (
          <>
            {remote.error ? (
              <p className="text-(length:--fs-12) text-danger py-1">{remote.error}</p>
            ) : !remote.running ? (
              <p className="text-(length:--fs-12) text-muted py-1">{t.remoteStarting}</p>
            ) : remote.urls.length === 0 ? (
              <p className="text-(length:--fs-12) text-warning py-1">{t.remoteNoNetwork}</p>
            ) : (
              <div className="flex gap-4 py-2">
                <div
                  className="w-[132px] h-[132px] shrink-0 rounded-lg overflow-hidden bg-white [&>svg]:w-full [&>svg]:h-full"
                  // Generated locally from our own address; contains no outside markup.
                  dangerouslySetInnerHTML={{ __html: qrSvg }}
                  aria-label={t.remoteScan}
                />
                <div className="min-w-0 flex-1 flex flex-col gap-2">
                  <p className="text-(length:--fs-12-5) text-primary">{t.remoteScan}</p>
                  <p className="text-(length:--fs-11-5) text-muted leading-relaxed">{t.remoteHint}</p>
                  <button type="button" onClick={() => void copy(primaryUrl)} className="btn btn-outline h-7 self-start">
                    <Copy className="w-3.5 h-3.5" />
                    <span>{t.remoteCopy}</span>
                  </button>
                  {remote.urls.length > 1 && (
                    <div className="text-(length:--fs-11-5) text-muted space-y-0.5">
                      <div>{t.remoteOtherAddresses}</div>
                      {remote.urls.map((u, idx) => (
                        <button
                          key={u}
                          type="button"
                          onClick={() => setSelectedUrlIndex(idx)}
                          title={t.remoteScan}
                          className={`block max-w-full truncate text-left tnum cursor-pointer ${
                            idx === safeIndex ? 'text-accent font-medium' : 'hover:text-primary'
                          }`}
                        >
                          {u.replace(/\?k=.*/, '')}
                        </button>
                      ))}
                    </div>
                  )}
                </div>
              </div>
            )}

            <Row label={t.remotePort}>
              <input
                value={portText}
                onChange={(e) => setPortText(e.target.value.replace(/\D/g, '').slice(0, 5))}
                onBlur={commitPort}
                onKeyDown={(e) => e.key === 'Enter' && commitPort()}
                inputMode="numeric"
                className="field w-[88px] h-8 tnum"
              />
            </Row>
            <Row label={t.remoteAccessKey} help={t.remoteRegenerateHelp}>
              <button type="button" onClick={() => void regenerate()} className="btn btn-outline">
                <KeyRound className="w-3.5 h-3.5" />
                <span>{t.remoteRegenerate}</span>
              </button>
            </Row>
          </>
        )}
      </Section>
      {settings.remoteEnabled && <DevicesSection t={t} />}
    </>
  )
}

/** Phones that asked to control SideMic: allow, block, rename, forget; and a switch to turn new ones away. */
function DevicesSection({ t }: { t: T }) {
  const state = useSideMicStore((s) => s.remoteDevices)
  const run = useSideMicStore((s) => s.remoteDeviceAction)
  const language = useSideMicStore((s) => s.settings.language)

  return (
    <Section title={t.remoteDevices}>
      <Row label={t.remoteBlockNew} help={t.remoteBlockNewHelp}>
        <Toggle checked={state.blockNew} onChange={(v) => void run(() => api.remoteSetBlockNew(v))} />
      </Row>

      {state.pending.map((p) => (
        <div key={p.id} className="my-1 px-3 py-2 rounded-lg border border-[var(--accent)] bg-[var(--bg-hover)] flex items-center gap-3">
          <Smartphone className="w-4 h-4 text-accent shrink-0" />
          <div className="min-w-0 flex-1">
            <div className="text-(length:--fs-13) text-primary truncate">{p.name}</div>
            <div className="text-(length:--fs-12) text-muted tnum">{t.remoteAsks(p.ip)}</div>
          </div>
          <button type="button" onClick={() => void run(() => api.remoteDeviceDeny(p.id))} className="btn btn-outline h-7">
            {t.remoteDeny}
          </button>
          <button type="button" onClick={() => void run(() => api.remoteDeviceAllow(p.id))} className="btn btn-primary h-7">
            {t.remoteAllow}
          </button>
        </div>
      ))}

      {state.devices.length === 0 && state.pending.length === 0 ? (
        <p className="text-(length:--fs-12) text-muted py-1">{t.remoteNoDevices}</p>
      ) : (
        state.devices.map((d) => <DeviceRow key={d.id} device={d} t={t} language={language} />)
      )}
    </Section>
  )
}

function DeviceRow({ device, t, language }: { device: RemoteDeviceView; t: T; language: string }) {
  const run = useSideMicStore((s) => s.remoteDeviceAction)
  const [editing, setEditing] = useState(false)
  const [name, setName] = useState(device.name)
  const [confirming, setConfirming] = useState(false)
  const confirmTimer = useRef<number | undefined>(undefined)

  useEffect(() => setName(device.name), [device.name])
  useEffect(() => () => window.clearTimeout(confirmTimer.current), [])

  const rename = () => {
    setEditing(false)
    const trimmed = name.trim()
    if (trimmed && trimmed !== device.name) void run(() => api.remoteDeviceRename(device.id, trimmed))
    else setName(device.name)
  }

  const dot = device.blocked ? 'bg-[var(--danger)]' : device.online ? 'bg-[var(--success)]' : 'bg-[var(--border-strong)]'
  const status = device.blocked
    ? t.remoteBlocked
    : device.online
      ? `${t.remoteOnlineNow} · ${device.lastIp}`
      : [t.remoteOffline, device.lastSeenUtc ? timeAgo(device.lastSeenUtc, language) : ''].filter(Boolean).join(' · ')

  return (
    <div className="flex items-center gap-3 min-h-11">
      <span className={`w-2 h-2 rounded-full shrink-0 ${dot}`} />
      <div className="min-w-0 flex-1">
        {editing ? (
          <input
            autoFocus
            value={name}
            maxLength={40}
            onChange={(e) => setName(e.target.value)}
            onBlur={rename}
            onKeyDown={(e) => {
              if (e.key === 'Enter' && !e.nativeEvent.isComposing) rename()
              if (e.key === 'Escape') {
                e.preventDefault()
                e.stopPropagation()
                setName(device.name)
                setEditing(false)
              }
            }}
            className="field h-7 w-full max-w-[240px] select-text"
          />
        ) : (
          <div className={`text-(length:--fs-13) truncate ${device.blocked ? 'text-muted line-through' : 'text-primary'}`}>{device.name}</div>
        )}
        <div className="text-(length:--fs-12) text-muted truncate tnum">{status}</div>
      </div>
      <button type="button" onClick={() => setEditing(true)} title={t.ttsRename} className="icon-btn">
        <Pencil className="w-3.5 h-3.5" />
      </button>
      <button
        type="button"
        onClick={() => void run(() => api.remoteDeviceSetBlocked(device.id, !device.blocked))}
        className="btn btn-outline h-7 min-w-[88px] justify-center shrink-0"
      >
        {device.blocked ? <Check className="w-3.5 h-3.5" /> : <X className="w-3.5 h-3.5" />}
        <span>{device.blocked ? t.remoteUnblock : t.remoteBlock}</span>
      </button>
      <button
        type="button"
        onClick={() => {
          if (!confirming) {
            setConfirming(true)
            window.clearTimeout(confirmTimer.current)
            confirmTimer.current = window.setTimeout(() => setConfirming(false), 3000)
            return
          }
          window.clearTimeout(confirmTimer.current)
          setConfirming(false)
          void run(() => api.remoteDeviceForget(device.id))
        }}
        title={confirming ? t.remoteForgetConfirm : t.remoteForget}
        className={confirming ? 'btn btn-danger h-7' : 'icon-btn'}
      >
        <Trash2 className="w-3.5 h-3.5" />
        {confirming && <span>{t.remoteForgetConfirm}</span>}
      </button>
    </div>
  )
}

function timeAgo(iso: string, language: string) {
  const minutes = Math.round((Date.now() - new Date(iso).getTime()) / 60000)
  const rtf = new Intl.RelativeTimeFormat(language, { numeric: 'auto' })
  if (minutes < 60) return rtf.format(-Math.max(1, minutes), 'minute')
  if (minutes < 60 * 24) return rtf.format(-Math.round(minutes / 60), 'hour')
  return rtf.format(-Math.round(minutes / 1440), 'day')
}
