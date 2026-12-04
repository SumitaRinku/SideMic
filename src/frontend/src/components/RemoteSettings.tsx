import { useEffect, useState } from 'react'
import QRCode from 'qrcode'
import { Copy, KeyRound } from 'lucide-react'
import { useT } from '../i18n/translations'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import { Row, Section, Toggle } from './ui'

/** Settings › Phone remote: switch, QR code of the first LAN address, the other addresses, key rotation. */
export function RemoteSettings() {
  const settings = useVoxDeckStore((s) => s.settings)
  const remote = useVoxDeckStore((s) => s.remoteInfo)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
  const regenerate = useVoxDeckStore((s) => s.regenerateRemoteToken)
  const showToast = useVoxDeckStore((s) => s.showToast)
  const t = useT(settings.language)
  const [qrSvg, setQrSvg] = useState<string>('')
  const [portText, setPortText] = useState(String(settings.remotePort))

  const primaryUrl = remote.urls[0]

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

  return (
    <Section title={t.remote}>
      <Row label={t.remoteEnable} hint={settings.remoteEnabled ? undefined : t.remoteHint}>
        <Toggle checked={settings.remoteEnabled} onChange={(remoteEnabled) => void updateSettings({ remoteEnabled }, true)} />
      </Row>

      {settings.remoteEnabled && (
        <>
          {remote.error ? (
            <p className="text-[12px] text-danger py-1">{remote.error}</p>
          ) : !remote.running ? (
            <p className="text-[12px] text-muted py-1">{t.remoteStarting}</p>
          ) : remote.urls.length === 0 ? (
            <p className="text-[12px] text-warning py-1">{t.remoteNoNetwork}</p>
          ) : (
            <div className="flex gap-4 py-2">
              <div
                className="w-[132px] h-[132px] shrink-0 rounded-lg overflow-hidden bg-white [&>svg]:w-full [&>svg]:h-full"
                // Generated locally from our own address; contains no outside markup.
                dangerouslySetInnerHTML={{ __html: qrSvg }}
                aria-label={t.remoteScan}
              />
              <div className="min-w-0 flex-1 flex flex-col gap-2">
                <p className="text-[12.5px] text-primary">{t.remoteScan}</p>
                <p className="text-[11.5px] text-muted leading-relaxed">{t.remoteHint}</p>
                <button type="button" onClick={() => void copy(primaryUrl)} className="btn btn-outline h-7 self-start">
                  <Copy className="w-3.5 h-3.5" />
                  <span>{t.remoteCopy}</span>
                </button>
                {remote.urls.length > 1 && (
                  <div className="text-[11.5px] text-muted">
                    <div>{t.remoteOtherAddresses}</div>
                    {remote.urls.slice(1).map((u) => (
                      <button
                        key={u}
                        type="button"
                        onClick={() => void copy(u)}
                        title={t.remoteCopy}
                        className="block max-w-full truncate text-left tnum hover:text-primary cursor-pointer"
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
          <Row label={t.remoteRegenerate} hint={t.remoteRegenerateHint}>
            <button type="button" onClick={() => void regenerate()} className="btn btn-outline">
              <KeyRound className="w-3.5 h-3.5" />
              <span>{t.remoteRegenerate}</span>
            </button>
          </Row>
        </>
      )}
    </Section>
  )
}
