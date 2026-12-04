import { useEffect, useRef, useState } from 'react'
import { Activity, Check, Copy, Download, FolderArchive } from 'lucide-react'
import { api, errorMessage } from '../api/bridge'
import { useT } from '../i18n/translations'
import { callSafe } from '../lib/bridgeCall'
import { useVoxDeckStore } from '../store/useVoxDeckStore'
import type { LoopbackTestResult, VirtualMicPair } from '../types/voxdeck'
import { StatusNote } from './ui'

/** The pair the app routes to: the selected one, else the first usable one. */
export function useActivePair(): VirtualMicPair | undefined {
  const devices = useVoxDeckStore((s) => s.devices)
  const targetId = useVoxDeckStore((s) => s.settings.targetVirtualMicId)
  return (
    devices.virtualPairs.find((p) => p.captureDevice.id === targetId) ??
    devices.virtualPairs.find((p) => p.renderDevice !== null)
  )
}

export function VirtualMicPicker() {
  const devices = useVoxDeckStore((s) => s.devices)
  const language = useVoxDeckStore((s) => s.settings.language)
  const updateSettings = useVoxDeckStore((s) => s.updateSettings)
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
              <span className="block text-[12.5px] text-primary truncate">{pair.captureDevice.friendlyName}</span>
              {pair.family && <span className="block text-[11px] text-muted truncate">{pair.family}</span>}
            </span>
            <span className="flex items-center gap-1.5 text-[11.5px] text-muted shrink-0">
              <span className={`w-1.5 h-1.5 rounded-full ${pair.isHealthy ? 'bg-success' : 'bg-warning'}`} />
              {pair.isHealthy ? t.healthy : t.needsAttention}
            </span>
          </button>
        )
      })}
    </div>
  )
}

export function DriverInstaller() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const driverProgress = useVoxDeckStore((s) => s.driverProgress)
  const t = useT(language)
  const failed = driverProgress?.completed && !driverProgress.success

  return (
    <div className="space-y-3">
      <div className="flex items-center gap-2">
        <button type="button" onClick={() => void callSafe(api.installDriverOnline())} className="btn btn-primary">
          <Download className="w-3.5 h-3.5" />
          <span>{t.installOnline}</span>
        </button>
        <button type="button" onClick={() => void callSafe(api.installDriverFromZip())} className="btn btn-outline">
          <FolderArchive className="w-3.5 h-3.5" />
          <span>{t.installFromZip}</span>
        </button>
      </div>

      {driverProgress && (
        <div className="space-y-1.5">
          <div className="flex items-center justify-between text-[12px]">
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
    </div>
  )
}

export function RouteTest() {
  const settings = useVoxDeckStore((s) => s.settings)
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

  return (
    <div className="flex items-center gap-3 min-h-9">
      <button type="button" disabled={testing || !active} onClick={() => void run()} className="btn btn-outline shrink-0">
        <Activity className="w-3.5 h-3.5" />
        <span>{testing ? t.testing : t.testRoute}</span>
      </button>
      {result && <StatusNote tone={result.passed ? 'ok' : 'error'}>{result.message}</StatusNote>}
    </div>
  )
}

/** "Set your voice app's input to X" with a copy button. */
export function InputDeviceHint() {
  const language = useVoxDeckStore((s) => s.settings.language)
  const showToast = useVoxDeckStore((s) => s.showToast)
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
      <span className="text-[12px] text-secondary truncate">
        {t.setInputDevice} <span className="text-primary font-medium">{active.captureDevice.friendlyName}</span>
      </span>
      <button type="button" onClick={() => void copy()} className="btn btn-ghost h-7 !px-2 shrink-0">
        {copied ? <Check className="w-3.5 h-3.5" /> : <Copy className="w-3.5 h-3.5" />}
        <span>{copied ? t.copied : t.copy}</span>
      </button>
    </div>
  )
}
