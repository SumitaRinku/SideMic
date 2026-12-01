import { useEffect, useMemo, useRef, useState } from 'react'
import { formatSec } from './SoundPadCard'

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
  const [containerWidth, setContainerWidth] = useState(400)
  const [dragging, setDragging] = useState(false)
  const [hoverX, setHoverX] = useState<number | null>(null)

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
    ctx.fillStyle = document.documentElement.classList.contains('light') ? '#18181b' : '#f4f4f5'
    ctx.fillRect(Math.max(0, Math.min(width - 1.5, playheadX - 0.75)), 0, 1.5, height)

    // Hover seek preview cursor
    if (hoverX !== null) {
      ctx.fillStyle = 'rgba(140, 140, 150, 0.55)'
      ctx.fillRect(hoverX, 0, 1, height)
    }

    ctx.restore()
  }, [containerWidth, isActive, visibleBars, progressRatio, accentColor, hoverX])

  const seekFromClientX = (clientX: number) => {
    const el = containerRef.current
    if (!el || !isActive || !onSeek) return
    const rect = el.getBoundingClientRect()
    const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width))
    onSeek(trimStartSec + ratio * span)
  }

  const hoverTime = useMemo(() => {
    if (hoverX === null || !isActive || containerWidth <= 0) return null
    const ratio = Math.max(0, Math.min(1, hoverX / containerWidth))
    return formatSec(trimStartSec + ratio * span)
  }, [hoverX, isActive, containerWidth, trimStartSec, span])

  return (
    <div
      ref={containerRef}
      onPointerDown={(e) => {
        if (!isActive || e.button !== 0) return
        e.currentTarget.setPointerCapture(e.pointerId)
        setDragging(true)
        seekFromClientX(e.clientX)
      }}
      onPointerMove={(e) => {
        const rect = e.currentTarget.getBoundingClientRect()
        setHoverX(Math.max(0, Math.min(rect.width, e.clientX - rect.left)))
        if (dragging) seekFromClientX(e.clientX)
      }}
      onPointerUp={() => setDragging(false)}
      onPointerLeave={() => {
        setHoverX(null)
        setDragging(false)
      }}
      className={`relative w-full h-8 rounded-md bg-inset overflow-hidden ${
        isActive ? 'cursor-pointer' : 'cursor-default'
      }`}
    >
      <canvas ref={canvasRef} className="w-full h-full block" />
      {hoverTime && hoverX !== null && (
        <div
          style={{ left: Math.max(16, Math.min(containerWidth - 40, hoverX - 14)) }}
          className="pointer-events-none absolute top-0.5 px-1 rounded bg-black/80 text-[10px] tnum text-white"
        >
          {hoverTime}
        </div>
      )}
    </div>
  )
}
