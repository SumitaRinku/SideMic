import { useEffect, useMemo, useRef, useState } from 'react'
import { formatSec } from '../lib/format'
import { useSideMicStore } from '../store/useSideMicStore'

interface NowPlayingWaveformProps {
  peaks?: number[]
  durationSec: number
  trimStartSec: number
  trimEndSec: number
  positionSec: number
  accentColor: string
  isActive: boolean
  onSeek?: (targetSec: number) => void
}

export function NowPlayingWaveform({
  peaks,
  durationSec,
  trimStartSec,
  trimEndSec,
  positionSec,
  accentColor,
  isActive,
  onSeek,
}: NowPlayingWaveformProps) {
  const containerRef = useRef<HTMLDivElement | null>(null)
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const hoverLineRef = useRef<HTMLDivElement | null>(null)
  const tooltipRef = useRef<HTMLDivElement | null>(null)
  const lastSeekAtRef = useRef(0)
  const pendingSeekRef = useRef<number | null>(null)
  const seekTimerRef = useRef<number | undefined>(undefined)
  const [containerWidth, setContainerWidth] = useState(400)
  const [dragging, setDragging] = useState(false)
  const theme = useSideMicStore((s) => s.settings.theme)

  const span = Math.max(0.05, trimEndSec - trimStartSec)
  const progressRatio = isActive
    ? Math.max(0, Math.min(1, (positionSec - trimStartSec) / span))
    : 0

  // Slice clip waveform peaks to the trimmed region [trimStartSec, trimEndSec]
  const visibleBars = useMemo(() => {
    if (!isActive || !peaks || peaks.length === 0) return []
    const dur = Math.max(0.05, durationSec)
    const startIdx = Math.max(0, Math.floor((trimStartSec / dur) * peaks.length))
    const endIdx = Math.min(peaks.length, Math.max(startIdx + 1, Math.ceil((trimEndSec / dur) * peaks.length)))
    return peaks.slice(startIdx, endIdx)
  }, [isActive, peaks, durationSec, trimStartSec, trimEndSec])

  useEffect(() => {
    const el = containerRef.current
    if (!el) return
    const ro = new ResizeObserver((entries) => {
      for (const entry of entries) {
        if (entry.contentRect.width > 0) {
          setContainerWidth(Math.floor(entry.contentRect.width))
        }
      }
    })
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return
    const width = Math.max(120, containerWidth)
    const height = 32
    const dpr = window.devicePixelRatio || 1

    if (canvas.width !== Math.round(width * dpr) || canvas.height !== Math.round(height * dpr)) {
      canvas.width = Math.round(width * dpr)
      canvas.height = Math.round(height * dpr)
    }

    const ctx = canvas.getContext('2d')
    if (!ctx) return

    ctx.save()
    ctx.scale(dpr, dpr)
    ctx.clearRect(0, 0, width, height)

    if (!isActive) {
      // Minimal calm studio baseline when idle
      ctx.strokeStyle = 'rgba(140, 140, 150, 0.22)'
      ctx.lineWidth = 1
      ctx.beginPath()
      ctx.moveTo(4, height / 2)
      ctx.lineTo(width - 4, height / 2)
      ctx.stroke()
      ctx.restore()
      return
    }

    const barCount = Math.max(48, Math.min(180, Math.floor(width / 4)))
    const slot = width / barCount
    const barW = Math.max(1.5, slot * 0.62)
    const midY = height / 2
    const playheadX = progressRatio * width

    const source = visibleBars.length > 0 ? visibleBars : new Array(barCount).fill(0.28)
    for (let i = 0; i < barCount; i++) {
      const srcIdx = Math.min(source.length - 1, Math.floor((i / barCount) * source.length))
      const amp = Math.max(0.08, Math.min(1, source[srcIdx] ?? 0.25)) * (height * 0.42)
      const x = i * slot + (slot - barW) / 2
      const played = x + barW / 2 <= playheadX

      ctx.fillStyle = played ? accentColor : 'rgba(140, 140, 150, 0.3)'
      ctx.beginPath()
      ctx.roundRect(x, midY - amp, barW, amp * 2, 1.2)
      ctx.fill()
    }

    // Playhead line
    ctx.fillStyle = theme === 'light' ? '#18181b' : '#f4f4f5'
    ctx.fillRect(Math.max(0, Math.min(width - 1.5, playheadX - 0.75)), 0, 1.5, height)

    ctx.restore()
  }, [containerWidth, isActive, visibleBars, progressRatio, accentColor, theme])

  const targetFromClientX = (clientX: number) => {
    const el = containerRef.current
    if (!el || !isActive) return null
    const rect = el.getBoundingClientRect()
    const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width))
    return trimStartSec + ratio * span
  }

  const flushPendingSeek = () => {
    window.clearTimeout(seekTimerRef.current)
    seekTimerRef.current = undefined
    const target = pendingSeekRef.current
    pendingSeekRef.current = null
    if (target !== null && onSeek) {
      lastSeekAtRef.current = performance.now()
      onSeek(target)
    }
  }

  const seekThrottled = (targetSec: number | null, immediate = false) => {
    if (targetSec === null || !onSeek) return
    if (immediate) {
      window.clearTimeout(seekTimerRef.current)
      seekTimerRef.current = undefined
      pendingSeekRef.current = null
      lastSeekAtRef.current = performance.now()
      onSeek(targetSec)
      return
    }
    const elapsed = performance.now() - lastSeekAtRef.current
    if (elapsed >= 50) {
      window.clearTimeout(seekTimerRef.current)
      seekTimerRef.current = undefined
      pendingSeekRef.current = null
      lastSeekAtRef.current = performance.now()
      onSeek(targetSec)
    } else {
      pendingSeekRef.current = targetSec
      if (seekTimerRef.current === undefined) {
        seekTimerRef.current = window.setTimeout(flushPendingSeek, 50 - elapsed)
      }
    }
  }

  useEffect(() => () => window.clearTimeout(seekTimerRef.current), [])

  // Driven straight through the DOM: routing hover through state would re-render the component
  // and redraw the whole canvas on every pointermove.
  const showHover = (clientX: number) => {
    const el = containerRef.current
    if (!el || !isActive) return
    const rect = el.getBoundingClientRect()
    const x = Math.max(0, Math.min(rect.width, clientX - rect.left))

    const line = hoverLineRef.current
    if (line) {
      line.style.transform = `translateX(${x}px)`
      line.style.opacity = '1'
    }

    const tip = tooltipRef.current
    if (tip) {
      tip.textContent = formatSec((x / rect.width) * span)
      tip.style.transform = `translateX(${Math.max(16, Math.min(rect.width - 40, x - 14))}px)`
      tip.style.opacity = '1'
    }
  }

  const hideHover = () => {
    if (hoverLineRef.current) hoverLineRef.current.style.opacity = '0'
    if (tooltipRef.current) tooltipRef.current.style.opacity = '0'
  }

  return (
    <div
      ref={containerRef}
      onPointerDown={(e) => {
        if (!isActive || e.button !== 0) return
        e.currentTarget.setPointerCapture(e.pointerId)
        setDragging(true)
        seekThrottled(targetFromClientX(e.clientX), true)
      }}
      onPointerMove={(e) => {
        showHover(e.clientX)
        if (dragging) seekThrottled(targetFromClientX(e.clientX), false)
      }}
      onPointerUp={() => {
        flushPendingSeek()
        setDragging(false)
      }}
      onPointerCancel={() => {
        flushPendingSeek()
        setDragging(false)
      }}
      onPointerLeave={() => {
        hideHover()
        if (dragging) flushPendingSeek()
        setDragging(false)
      }}
      className={`relative w-full h-8 rounded-md bg-inset overflow-hidden ${
        isActive ? 'cursor-pointer' : 'cursor-default'
      }`}
    >
      <canvas ref={canvasRef} className="w-full h-full block" />
      <div
        ref={hoverLineRef}
        className="pointer-events-none absolute inset-y-0 left-0 w-px bg-[rgba(140,140,150,0.55)] opacity-0"
      />
      <div
        ref={tooltipRef}
        className="pointer-events-none absolute top-0.5 left-0 px-1 rounded bg-black/80 text-(length:--fs-10) tnum text-white opacity-0"
      />
    </div>
  )
}
