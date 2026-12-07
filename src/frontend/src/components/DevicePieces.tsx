import { useEffect, useRef, useState } from 'react'
import { Activity, Check, Copy, Download, ExternalLink, FolderArchive, FolderOpen, X } from 'lucide-react'
import { api, errorMessage } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { openExternal } from '../lib/openExternal'
import { useSideMicStore } from '../store/useSideMicStore'
import type { LoopbackTestResult, VirtualMicPair } from '../types/sidemic'
import { StatusNote } from './ui'

/** The pair the app routes to: the selected one, else the first usable one. */
export function useActivePair(): VirtualMicPair | undefined {
  const devices = useSideMicStore((s) => s.devices)
  const targetId = useSideMicStore((s) => s.settings.targetVirtualMicId)
  return (
    devices.virtualPairs.find((p) => p.captureDevice.id === targetId) ??
    devices.virtualPairs.find((p) => p.renderDevice !== null)
  )
}

export function VirtualMicPicker() {
  const devices = useSideMicStore((s) => s.devices)
  const language = useSideMicStore((s) => s.settings.language)
  const updateSettings = useSideMicStore((s) => s.updateSettings)
  const active = useActivePair()
  const t = useT(language)

  return (
    <div className="rounded-lg border border-subtle overflow-hidden">
      {devices.virtualPairs.map((pair) => {
        const selected = pair.captureDevice.id === active?.captureDevice.id
        return (
          <button
            key={pair.captureDevice.id}
            type="button"
            onClick={() =>
              void updateSettings(
                {
                  targetVirtualMicId: pair.captureDevice.id,
                  targetVirtualRenderId: pair.renderDevice?.id ?? null,
                  manualRenderMode: false,
                },
                true
              )
            }
            className={`w-full h-11 px-3 flex items-center gap-3 text-left border-b border-subtle last:border-b-0 cursor-pointer transition-colors ${
              selected ? 'bg-[var(--accent-soft)]' : 'hover-surface'
            }`}
          >
            <span
              className={`w-3.5 h-3.5 rounded-full border flex items-center justify-center shrink-0 ${
                selected ? 'border-[var(--accent)]' : 'border-strong'
              }`}
            >
              {selected && <span className="w-1.5 h-1.5 rounded-full bg-[var(--accent)]" />}
            </span>
            <span className="flex-1 min-w-0">
              <span className="block text-(length:--fs-12-5) text-primary truncate">{pair.captureDevice.friendlyName}</span>
              {pair.family && <span className="block text-(length:--fs-11) text-muted truncate">{pair.family}</span>}
            </span>
            <span className="flex items-center gap-1.5 text-(length:--fs-11-5) text-muted shrink-0">
              <span className={`w-1.5 h-1.5 rounded-full ${pair.isHealthy ? 'bg-success' : 'bg-warning'}`} />
              {pair.isHealthy ? t.healthy : t.needsAttention}
            </span>
          </button>
        )
      })}
    </div>
  )
}

export const VB_CABLE_URL = 'https://www.vb-cable.com'

/**
 * Credit for VB-CABLE, which SideMic installs as its virtual microphone. VB-Audio allows shipping it with other
 * software as long as users can see it is a VB-Audio donationware product and can support it.
 */
export function VbCableCredit({ linkOnly = false }: { linkOnly?: boolean }) {
  const language = useSideMicStore((s) => s.settings.language)
  const t = useT(language)
  const link = (
    <button
      type="button"
      onClick={() => openExternal(VB_CABLE_URL)}
      className="inline-flex items-center gap-1 text-accent hover:underline cursor-pointer whitespace-nowrap"
    >
      <span>www.vb-cable.com</span>
      <ExternalLink className="w-3 h-3" />
    </button>
  )
  if (linkOnly) return <span className="text-(length:--fs-12)">{link}</span>
  return (
    <p className="text-(length:--fs-11-5) text-muted leading-relaxed">
      {t.vbCableCredit} {link}
    </p>
  )
}

export function DriverInstaller() {
  const language = useSideMicStore((s) => s.settings.language)
  const driverProgress = useSideMicStore((s) => s.driverProgress)
  const t = useT(language)
  const installing = Boolean(driverProgress && !driverProgress.completed)
  const failed = Boolean(driverProgress?.completed && !driverProgress.success)

  return (
    <div className="space-y-3">
      <div className="flex flex-wrap items-center gap-2">
        <button
          type="button"
          disabled={installing}
          onClick={() => void callSafe(api.installDriverOnline())}
          className="btn btn-primary"
        >
          <Download className="w-3.5 h-3.5" />
          <span>{t.installOnline}</span>
        </button>
        <button
          type="button"
          disabled={installing}
          onClick={() => void callSafe(api.installDriverFromZip())}
          className="btn btn-outline"
        >
          <FolderArchive className="w-3.5 h-3.5" />
          <span>{t.installFromZip}</span>
        </button>
        {failed && (
          <button type="button" onClick={() => void callSafe(api.openDriverOfficialPage())} className="btn btn-ghost">
            <ExternalLink className="w-3.5 h-3.5" />
            <span>{t.openDriverOfficialPage}</span>
          </button>
        )}
      </div>
      <VbCableCredit />

      {driverProgress && (
        <div className="space-y-1.5">
          <div className="flex items-center justify-between text-(length:--fs-12)">
            <span className={failed ? 'text-danger' : 'text-secondary'}>{driverProgress.message}</span>
            <span className="tnum text-muted">{driverProgress.percent}%</span>
          </div>
          <div className="h-1 rounded-full bg-[var(--border-subtle)] overflow-hidden">
            <div
              className={`h-full transition-all ${failed ? 'bg-danger' : 'bg-[var(--accent)]'}`}
              style={{ width: `${driverProgress.percent}%` }}
            />
          </div>
        </div>
      )}

      {driverProgress?.defaultPlaybackHijacked && (
        <div className="space-y-2 pt-1">
          <StatusNote tone="warn">{t.defaultPlaybackHijackedWarning}</StatusNote>
          <button type="button" onClick={() => void callSafe(api.openSoundSettings())} className="btn btn-outline h-7">
            <ExternalLink className="w-3.5 h-3.5" />
            <span>{t.soundSettings}</span>
          </button>
        </div>
      )}
    </div>
  )
}

export function RouteTest() {
  const settings = useSideMicStore((s) => s.settings)
  const active = useActivePair()
  const t = useT(settings.language)
  const [testing, setTesting] = useState(false)
  const [result, setResult] = useState<LoopbackTestResult | null>(null)

  const run = async () => {
    setTesting(true)
    setResult(null)
    try {
      const renderId = settings.manualRenderMode
        ? settings.targetVirtualRenderId
        : (active?.renderDevice?.id ?? settings.targetVirtualRenderId)
      setResult(await api.verifyLoopback(renderId, active?.captureDevice.id ?? settings.targetVirtualMicId))
    } catch (e) {
      setResult({ passed: false, peakDb: -120, rmsDb: -120, message: errorMessage(e) })
    } finally {
      setTesting(false)
    }
  }

  const canTest = Boolean(active || (settings.manualRenderMode && settings.targetVirtualRenderId))

  return (
    <div className="flex items-center gap-3 min-h-9">
      <button type="button" disabled={testing || !canTest} onClick={() => void run()} className="btn btn-outline shrink-0">
        <Activity className="w-3.5 h-3.5" />
        <span>{testing ? t.testing : t.testRoute}</span>
      </button>
      {result && <StatusNote tone={result.passed ? 'ok' : 'error'}>{result.message}</StatusNote>}
    </div>
  )
}

/** "Set your voice app's input to X" with a copy button. */
export function InputDeviceHint() {
  const language = useSideMicStore((s) => s.settings.language)
  const showToast = useSideMicStore((s) => s.showToast)
  const active = useActivePair()
  const t = useT(language)
  const [copied, setCopied] = useState(false)
  const resetTimer = useRef<number | undefined>(undefined)

  useEffect(() => () => window.clearTimeout(resetTimer.current), [])

  if (!active) return null

  const copy = async () => {
    try {
      await navigator.clipboard.writeText(active.captureDevice.friendlyName)
    } catch (e) {
      showToast(errorMessage(e))
      return
    }
    setCopied(true)
    window.clearTimeout(resetTimer.current)
    resetTimer.current = window.setTimeout(() => setCopied(false), 1500)
  }

  return (
    <div className="flex items-center justify-between gap-3 h-10 pl-3 pr-1.5 rounded-lg bg-inset">
      <span className="text-(length:--fs-12) text-secondary truncate">
        {t.setInputDevice} <span className="text-primary font-medium">{active.captureDevice.friendlyName}</span>
      </span>
      <button type="button" onClick={() => void copy()} className="btn btn-ghost h-7 !px-2 shrink-0">
        {copied ? <Check className="w-3.5 h-3.5" /> : <Copy className="w-3.5 h-3.5" />}
        <span>{copied ? t.copied : t.copy}</span>
      </button>
    </div>
  )
}

export function FfmpegInstaller({ compact = false }: { compact?: boolean }) {
  const ffmpegAvailable = useSideMicStore((s) => s.ffmpegAvailable)
  const ffmpegProgress = useSideMicStore((s) => s.ffmpegProgress)
  const language = useSideMicStore((s) => s.settings.language)
  const t = useT(language)

  const installing = Boolean(ffmpegProgress && !ffmpegProgress.completed)
  const failed = Boolean(ffmpegProgress?.completed && !ffmpegProgress.success && ffmpegProgress.stage === 'error')

  if (ffmpegAvailable) {
    return (
      <span className="inline-flex items-center gap-1.5 text-(length:--fs-12) text-success">
        <Check className="w-3.5 h-3.5" />
        <span>{t.ffmpegFound}</span>
      </span>
    )
  }

  if (installing && ffmpegProgress) {
    return (
      <div className={`flex items-center gap-2 ${compact ? '' : 'w-full'}`}>
        <div className={compact ? 'w-32 space-y-1' : 'flex-1 min-w-0 space-y-1'}>
          <div className="flex items-center justify-between gap-2 text-(length:--fs-11-5)">
            <span className="text-secondary truncate">{ffmpegProgress.message}</span>
            <span className="tnum text-muted shrink-0">{ffmpegProgress.percent}%</span>
          </div>
          <div className="h-1 rounded-full bg-[var(--border-subtle)] overflow-hidden">
            <div
              className="h-full bg-[var(--accent)] transition-all duration-150"
              style={{ width: `${Math.max(4, ffmpegProgress.percent)}%` }}
            />
          </div>
        </div>
        <button
          type="button"
          onClick={() => void callSafe(api.cancelFfmpegInstall())}
          title={t.cancel}
          className="icon-btn w-7 h-7 shrink-0"
        >
          <X className="w-3.5 h-3.5" />
        </button>
      </div>
    )
  }

  return (
    <div className="flex flex-col items-end gap-1">
      <div className="flex items-center gap-1.5">
        <button type="button" onClick={() => void callSafe(api.installFfmpeg())} className="btn btn-outline h-7">
          <Download className="w-3.5 h-3.5" />
          <span>{failed ? t.retry : t.ffmpegDownload}</span>
        </button>
        <button
          type="button"
          onClick={() => void callSafe(api.importLocalFfmpeg())}
          title={t.ffmpegImportLocal}
          className="icon-btn w-7 h-7 border border-subtle"
        >
          <FolderOpen className="w-3.5 h-3.5" />
        </button>
      </div>
      {failed && ffmpegProgress?.message && (
        <span className="text-(length:--fs-11-5) text-danger text-right max-w-[260px] leading-snug">{ffmpegProgress.message}</span>
      )}
    </div>
  )
}
