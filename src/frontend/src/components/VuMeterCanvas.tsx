import { useEffect, useRef } from 'react'
import { useSideMicStore } from '../store/useSideMicStore'
import type { MeterSnapshot } from '../types/sidemic'

export const METER_FLOOR_DB = -54

export type MeterChannel = 'soundboard' | 'mic' | 'virtualOut' | 'monitor' | 'browser' | 'appAudio'

const pick: Record<MeterChannel, (m: MeterSnapshot) => [number, number]> = {
  soundboard: (m) => [m.soundboardPeak, m.soundboardRms],
  mic: (m) => [m.micPeak, m.micRms],
  virtualOut: (m) => [m.virtualOutPeak, m.virtualOutRms],
  monitor: (m) => [m.monitorPeak, m.monitorRms],
  browser: (m) => [m.browserPeak, m.browserRms],
  appAudio: (m) => [m.appAudioPeak, m.appAudioRms],
}

/** Position (0..1) of a dBFS value on the meter scale. */
export function dbToMeterX(db: number): number {
  return Math.max(0, Math.min(1, (db - METER_FLOOR_DB) / -METER_FLOOR_DB))
}

function linToDb(v: number): number {
  return v <= 1e-6 ? -120 : 20 * Math.log10(v)
}

function formatDb(db: number): string {
  if (db <= -60) return '-∞'
  return `${db >= 0 ? '+' : ''}${db.toFixed(1)}`
}

interface VuMeterCanvasProps {
  channel: MeterChannel
  width?: number
  height?: number
  /** Optional element that receives the live peak readout (written directly, no React render). */
  readoutRef?: React.RefObject<HTMLElement | null>
}

/**
 * Self-driving level meter: subscribes to the store outside React and animates with rAF using
 * proper ballistics (instant attack, ~24 dB/s release, 1 s peak hold). The parent never re-renders
 * for meter traffic, and the loop parks itself when the signal has decayed to silence.
 */
export function VuMeterCanvas({ channel, width = 184, height = 8, readoutRef }: VuMeterCanvasProps) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const theme = useSideMicStore((s) => s.settings.theme)

  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return
    const ctx = canvas.getContext('2d')
    if (!ctx) return

    const dpr = window.devicePixelRatio || 1
    canvas.width = Math.round(width * dpr)
    canvas.height = Math.round(height * dpr)

    const css = getComputedStyle(document.documentElement)
    const track = css.getPropertyValue('--meter-track').trim() || 'rgba(255,255,255,0.05)'
    const low = css.getPropertyValue('--meter-low').trim() || '#3fb68b'
    const mid = css.getPropertyValue('--meter-mid').trim() || '#e2b53e'
    const high = css.getPropertyValue('--meter-high').trim() || '#e5484d'

    const grad = ctx.createLinearGradient(0, 0, width, 0)
    grad.addColorStop(0, low)
    grad.addColorStop(dbToMeterX(-18), low)
    grad.addColorStop(dbToMeterX(-12), mid)
    grad.addColorStop(dbToMeterX(-6), mid)
    grad.addColorStop(dbToMeterX(-3), high)
    grad.addColorStop(1, high)

    let targetDb = -120
    let shownDb = -120
    let holdDb = -120
    let holdUntil = 0
    let last = performance.now()
    let raf = 0

    // LED ladder: fixed-pitch segments, each either lit or dark, like a console's bargraph.
    const pitch = 4
    const segW = 3
    const segments = Math.max(1, Math.floor((width + (pitch - segW)) / pitch))
    const holdColor = css.getPropertyValue('--text-secondary').trim() || 'rgba(236,236,238,0.75)'

    const draw = () => {
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
      ctx.clearRect(0, 0, width, height)

      const litX = dbToMeterX(shownDb) * width
      const holdX = holdDb > METER_FLOOR_DB + 1 ? dbToMeterX(holdDb) * width : -1
      let holdSeg = -1
      if (holdX >= 0) holdSeg = Math.min(segments - 1, Math.floor(holdX / pitch))

      for (let i = 0; i < segments; i++) {
        const x = i * pitch
        if (x + segW * 0.5 <= litX) {
          ctx.fillStyle = grad
        } else if (i === holdSeg) {
          ctx.fillStyle = holdDb > -3 ? high : holdDb > -12 ? mid : holdColor
        } else {
          ctx.fillStyle = track
        }
        ctx.fillRect(x, 0, segW, height)
      }

      // Compared against the live DOM rather than a cached string: React can remount the readout
      // span, which would leave a cache believing the text is still up to date.
      const readout = readoutRef?.current
      if (readout) {
        const text = formatDb(holdDb)
        if (readout.textContent !== text) readout.textContent = text
        const level = holdDb > -3 ? 'hot' : holdDb > -60 ? 'live' : 'idle'
        if (readout.dataset.level !== level) readout.dataset.level = level
      }
    }

    const tick = (now: number) => {
      const dt = Math.min(0.1, (now - last) / 1000)
      last = now

      shownDb = targetDb >= shownDb ? targetDb : Math.max(targetDb, shownDb - 24 * dt)
      if (shownDb >= holdDb || now > holdUntil) {
        if (shownDb >= holdDb) {
          holdDb = shownDb
          holdUntil = now + 1000
        } else {
          holdDb = Math.max(shownDb, holdDb - 18 * dt)
        }
      }

      draw()

      const settled = targetDb <= -90 && shownDb <= METER_FLOOR_DB && holdDb <= METER_FLOOR_DB
      raf = settled ? 0 : requestAnimationFrame(tick)
    }

    const onMeters = (m: MeterSnapshot) => {
      const [peak, rms] = pick[channel](m)
      targetDb = linToDb(Math.max(rms * 1.4, peak * 0.85))
      if (!raf) {
        last = performance.now()
        raf = requestAnimationFrame(tick)
      }
    }

    onMeters(useSideMicStore.getState().meters)
    draw()
    const unsub = useSideMicStore.subscribe((s, prev) => {
      if (s.meters !== prev.meters) onMeters(s.meters)
    })

    return () => {
      unsub()
      if (raf) cancelAnimationFrame(raf)
    }
  }, [channel, width, height, readoutRef, theme])

  return <canvas ref={canvasRef} style={{ width, height }} className="block shrink-0" />
}

/** Tick labels aligned to the real meter scale. */
export function MeterScale({ width = 184 }: { width?: number }) {
  const marks = [-48, -36, -24, -12, -6, 0]
  return (
    <div className="relative h-3 text-(length:--fs-10-5) text-muted tnum leading-none" style={{ width }}>
      {marks.map((db) => {
        const x = dbToMeterX(db) * width
        return (
          <span
            key={db}
            className="absolute top-0 -translate-x-1/2"
            style={{ left: Math.min(width - 6, Math.max(6, x)) }}
          >
            {db}
          </span>
        )
      })}
    </div>
  )
}
