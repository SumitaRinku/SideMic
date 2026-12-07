import { useEffect, useRef, useState } from 'react'
import { useSideMicStore } from '../store/useSideMicStore'

interface WaveformCanvasProps {
  peaks: number[]
  durationSec: number
  trimStartSec: number
  trimEndSec: number
  fadeInSec: number
  fadeOutSec: number
  playheadSec: number | null
  accentColor: string
  onTrimChange: (startSec: number, endSec: number) => void
  onSeek?: (sec: number) => void
}

export function WaveformCanvas({
  peaks,
  durationSec,
  trimStartSec,
  trimEndSec,
  fadeInSec,
  fadeOutSec,
  playheadSec,
  accentColor,
  onTrimChange,
  onSeek,
}: WaveformCanvasProps) {
  const containerRef = useRef<HTMLDivElement | null>(null)
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const [dragging, setDragging] = useState<'start' | 'end' | null>(null)
  const [size, setSize] = useState({ width: 420, height: 104 })
  const theme = useSideMicStore((s) => s.settings.theme)

  const effectiveEnd = trimEndSec > 0 ? Math.min(durationSec, trimEndSec) : durationSec

  useEffect(() => {
    const el = containerRef.current
    if (!el) return
    const ro = new ResizeObserver((entries) => {
      for (const entry of entries) {
        const width = Math.floor(entry.contentRect.width)
        const height = Math.floor(entry.contentRect.height)
        if (width > 0 && height > 0) setSize({ width, height })
      }
    })
    ro.observe(el)
    return () => ro.disconnect()
  }, [])

  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return

    const width = size.width
    const height = size.height
    const dpr = window.devicePixelRatio || 1
    canvas.width = Math.round(width * dpr)
    canvas.height = Math.round(height * dpr)

    const ctx = canvas.getContext('2d')
    if (!ctx) return
    ctx.save()
    ctx.scale(dpr, dpr)
    ctx.clearRect(0, 0, width, height)

    const bars = peaks.length > 0 ? peaks : new Array(120).fill(0.15)
    const dur = Math.max(0.05, durationSec)
    const startRatio = Math.max(0, Math.min(1, trimStartSec / dur))
    const endRatio = Math.max(startRatio, Math.min(1, effectiveEnd / dur))

    const startX = startRatio * width
    const endX = endRatio * width


    const isLight = theme === 'light'
    const barSlot = width / bars.length
    const barW = Math.max(1.5, barSlot * 0.65)
    const midY = height / 2

    for (let i = 0; i < bars.length; i++) {
      const x = i * barSlot + (barSlot - barW) / 2
      const ratio = (i + 0.5) / bars.length
      const inRange = ratio >= startRatio && ratio <= endRatio
      const amp = Math.max(0.05, Math.min(1, bars[i])) * (height * 0.42)

      ctx.fillStyle = inRange ? accentColor : isLight ? 'rgba(110, 110, 119, 0.34)' : 'rgba(140, 140, 150, 0.28)'
      ctx.beginPath()
      ctx.roundRect(x, midY - amp, barW, amp * 2, 1.5)
      ctx.fill()
    }

    ctx.fillStyle = isLight ? 'rgba(16, 16, 20, 0.14)' : 'rgba(0, 0, 0, 0.35)'
    if (startX > 0) ctx.fillRect(0, 0, startX, height)
    if (endX < width) ctx.fillRect(endX, 0, width - endX, height)

    if (fadeInSec > 0) {
      const fadeInW = Math.min(endX - startX, (fadeInSec / dur) * width)
      ctx.fillStyle = isLight ? 'rgba(24, 24, 27, 0.08)' : 'rgba(255, 255, 255, 0.06)'
      ctx.beginPath()
      ctx.moveTo(startX, height)
      ctx.lineTo(startX, 0)
      ctx.lineTo(startX + fadeInW, 0)
      ctx.closePath()
      ctx.fill()

      ctx.strokeStyle = isLight ? 'rgba(24, 24, 27, 0.65)' : 'rgba(236, 236, 238, 0.7)'
      ctx.lineWidth = 1.5
      ctx.beginPath()
      ctx.moveTo(startX, height)
      ctx.lineTo(startX + fadeInW, 4)
      ctx.stroke()
    }

    if (fadeOutSec > 0) {
      const fadeOutW = Math.min(endX - startX, (fadeOutSec / dur) * width)
      ctx.fillStyle = isLight ? 'rgba(24, 24, 27, 0.08)' : 'rgba(255, 255, 255, 0.06)'
      ctx.beginPath()
      ctx.moveTo(endX - fadeOutW, 0)
      ctx.lineTo(endX, 0)
      ctx.lineTo(endX, height)
      ctx.closePath()
      ctx.fill()

      ctx.strokeStyle = isLight ? 'rgba(24, 24, 27, 0.65)' : 'rgba(236, 236, 238, 0.7)'
      ctx.lineWidth = 1.5
      ctx.beginPath()
      ctx.moveTo(endX - fadeOutW, 4)
      ctx.lineTo(endX, height)
      ctx.stroke()
    }

    // Trim handles: thin neutral rule with a grip tab
    ctx.fillStyle = isLight ? '#27272a' : '#ececee'
    for (const hx of [startX, endX]) {
      const cx = Math.max(1, Math.min(width - 1, hx))
      ctx.fillRect(cx - 0.75, 0, 1.5, height)
      ctx.beginPath()
      ctx.roundRect(Math.max(0, Math.min(width - 8, cx - 4)), height / 2 - 10, 8, 20, 3)
      ctx.fill()
    }

    if (playheadSec !== null && durationSec > 0) {
      const px = Math.max(0, Math.min(width, (playheadSec / dur) * width))
      ctx.strokeStyle = isLight ? '#18181b' : '#ffffff'
      ctx.lineWidth = 2
      ctx.beginPath()
      ctx.moveTo(px, 0)
      ctx.lineTo(px, height)
      ctx.stroke()
    }

    ctx.restore()
  }, [peaks, durationSec, trimStartSec, effectiveEnd, fadeInSec, fadeOutSec, playheadSec, accentColor, size, theme])

  const clientXToSec = (clientX: number) => {
    const el = containerRef.current
    if (!el || durationSec <= 0) return 0
    const rect = el.getBoundingClientRect()
    const ratio = Math.max(0, Math.min(1, (clientX - rect.left) / rect.width))
    return Number((ratio * durationSec).toFixed(2))
  }

  const handlePointerDown = (e: React.PointerEvent<HTMLDivElement>) => {
    const el = containerRef.current
    if (!el || durationSec <= 0) return
    const rect = el.getBoundingClientRect()
    const x = e.clientX - rect.left
    const startX = (trimStartSec / durationSec) * rect.width
    const endX = (effectiveEnd / durationSec) * rect.width

    if (Math.abs(x - startX) <= 12) {
      e.currentTarget.setPointerCapture(e.pointerId)
      setDragging('start')
    } else if (Math.abs(x - endX) <= 12) {
      e.currentTarget.setPointerCapture(e.pointerId)
      setDragging('end')
    } else if (onSeek) {
      onSeek(clientXToSec(e.clientX))
    }
  }

  const handlePointerMove = (e: React.PointerEvent<HTMLDivElement>) => {
    if (!dragging) return
    const sec = clientXToSec(e.clientX)
    if (dragging === 'start') {
      const clamped = Math.min(sec, Math.max(0, effectiveEnd - 0.05))
      onTrimChange(clamped, effectiveEnd)
    } else {
      const clamped = Math.max(sec, Math.min(durationSec, trimStartSec + 0.05))
      onTrimChange(trimStartSec, clamped)
    }
  }

  return (
    <div
      ref={containerRef}
      onPointerDown={handlePointerDown}
      onPointerMove={handlePointerMove}
      onPointerUp={() => setDragging(null)}
      onPointerCancel={() => setDragging(null)}
      className="relative w-full h-[104px] rounded-lg bg-inset overflow-hidden cursor-crosshair"
    >
      <canvas ref={canvasRef} className="w-full h-full block" />
    </div>
  )
}
