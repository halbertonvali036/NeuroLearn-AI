import { useEffect, useRef } from 'react'

const frameInterval = 1000 / 30
const starCount = 92
const turn = Math.PI * 2
const wavelength = 288
// Reduced ~55% from the original 0.72/96 to read as a calm, premium drift rather than a fast-moving animation.
const trailSpeed = 0.32
const pulseSpacing = 236
const pulseSpeed = 43
const pulseLength = 78
const trailColors = ['#7928E8', '#A855F7', '#C084FC']
const glowStrokes = [
  { weight: 24, opacity: 0.1 },
  { weight: 11, opacity: 0.19 },
  { weight: 4, opacity: 0.32 },
  { weight: 1.45, opacity: 0.92 },
]

function createStars() {
  let seed = 27133
  const next = () => {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0
    return seed / 4294967296
  }
  return Array.from({ length: starCount }, (_, index) => ({
    x: next(), y: next(), phase: next() * turn,
    radius: index % 14 === 0 ? 1.35 : 0.36 + next() * 0.55,
    brightness: 0.32 + next() * 0.52,
    speed: 0.42 + next() * 1.17,
  }))
}

const stars = createStars()

function traceTrail(context: CanvasRenderingContext2D, xAt: (y: number) => number, start: number, end: number) {
  context.beginPath()
  context.moveTo(xAt(start), start)
  for (let y = start + 5; y < end; y += 5) context.lineTo(xAt(y), y)
  context.lineTo(xAt(end), end)
}

function drawTrails(context: CanvasRenderingContext2D, width: number, height: number, time: number) {
  const center = width / 2
  const amplitude = Math.min(width * 0.235, 72)
  context.lineCap = 'round'
  context.lineJoin = 'round'
  trailColors.forEach((color, index) => {
    const offset = index * turn / trailColors.length
    const phase = offset - time * trailSpeed
    const xAt = (y: number) => center + amplitude * Math.sin(y * turn / wavelength + phase)
    const brightness = 0.79 + Math.sin(time * 1.55 + offset) * 0.21
    traceTrail(context, xAt, 0, height)
    context.strokeStyle = color
    for (const { weight, opacity } of glowStrokes) {
      context.lineWidth = weight
      context.globalAlpha = opacity * brightness
      context.stroke()
    }

    // Extend the repeating pulses beyond both edges so they enter and leave seamlessly.
    const leadingPulse = (time * pulseSpeed + index * pulseSpacing / trailColors.length) % pulseSpacing
    for (let y = leadingPulse - pulseSpacing; y < height + pulseLength; y += pulseSpacing) {
      const start = y - pulseLength
      const end = y + 14
      if (end < 0 || start > height) continue
      const gradient = context.createLinearGradient(0, start, 0, end)
      gradient.addColorStop(0, `${color}00`)
      gradient.addColorStop(0.53, `${color}90`)
      gradient.addColorStop(0.84, '#f5f0ff')
      gradient.addColorStop(1, `${color}00`)
      traceTrail(context, xAt, start, end)
      context.strokeStyle = gradient
      context.globalAlpha = 0.35 * brightness
      context.lineWidth = 8
      context.stroke()
      context.globalAlpha = 0.94 * brightness
      context.lineWidth = 2
      context.stroke()

      const x = xAt(y)
      context.fillStyle = color
      context.globalAlpha = 0.29 * brightness
      context.beginPath()
      context.arc(x, y, 4.2, 0, turn)
      context.fill()
      context.fillStyle = '#ffffff'
      context.globalAlpha = 0.98 * brightness
      context.beginPath()
      context.arc(x, y, 1.55, 0, turn)
      context.fill()
    }
  })
}

function drawSky(context: CanvasRenderingContext2D, width: number, height: number, time: number) {
  context.clearRect(0, 0, width, height)
  context.fillStyle = '#ffffff'
  for (const star of stars) {
    const x = star.x * width + Math.sin(time * 0.026 + star.phase) * 7
    const y = star.y * height + Math.cos(time * 0.019 + star.phase) * 9
    const depth = star.radius > 1 ? 0.39 : 0.22
    const pulse = 1 - depth + Math.sin(time * star.speed + star.phase) * depth
    if (star.radius > 1) {
      context.globalAlpha = star.brightness * pulse * 0.09
      context.beginPath()
      context.arc(x, y, star.radius * 3.05, 0, turn)
      context.fill()
      context.globalAlpha = star.brightness * pulse * 0.18
      context.beginPath()
      context.arc(x, y, star.radius * 1.85, 0, turn)
      context.fill()
    }
    context.globalAlpha = star.brightness * pulse
    context.beginPath()
    context.arc(x, y, star.radius, 0, turn)
    context.fill()
  }

  drawTrails(context, width, height, time)

  const cycle = Math.floor(time / 23)
  const shootingTime = time % 23 - 7.5
  if (shootingTime >= 0 && shootingTime < 0.85) {
    const progress = shootingTime / 0.85
    const x = width * (cycle % 2 ? 0.42 : 0.74) - progress * 110
    const y = height * (cycle % 2 ? 0.28 : 0.54) + progress * 55
    const tail = context.createLinearGradient(x + 46, y - 23, x, y)
    tail.addColorStop(0, '#ffffff00')
    tail.addColorStop(1, '#ffffff')
    context.globalAlpha = Math.sin(progress * Math.PI) * 0.74
    context.strokeStyle = tail
    context.lineWidth = 1.05
    context.beginPath()
    context.moveTo(x + 46, y - 23)
    context.lineTo(x, y)
    context.stroke()
  }
  context.globalAlpha = 1
}

export function GalaxySky({ reducedMotion }: { reducedMotion: boolean }) {
  const canvasRef = useRef<HTMLCanvasElement>(null)
  const elapsed = useRef(0)

  useEffect(() => {
    const canvas = canvasRef.current
    const context = canvas?.getContext('2d')
    if (!canvas || !context) return
    const motionQuery = window.matchMedia('(prefers-reduced-motion: reduce)')
    let width = 0
    let height = 0
    let frame = 0
    let previous = 0

    const canAnimate = () => width > 0 && height > 0 && !document.hidden && !reducedMotion && !motionQuery.matches
    const render = () => drawSky(context, width, height, elapsed.current / 1000)

    function tick(timestamp: number) {
      frame = 0
      if (!canAnimate()) return
      if (!previous) previous = timestamp
      const delta = timestamp - previous
      if (delta >= frameInterval - 0.5) {
        elapsed.current += Math.min(delta, 100)
        previous = timestamp
        render()
      }
      frame = window.requestAnimationFrame(tick)
    }

    function syncAnimation() {
      window.cancelAnimationFrame(frame)
      frame = 0
      previous = 0
      if (canAnimate()) frame = window.requestAnimationFrame(tick)
    }

    const resize = () => {
      const nextWidth = canvas.clientWidth
      const nextHeight = canvas.clientHeight
      if (width === nextWidth && height === nextHeight) return
      const wasVisible = width > 0 && height > 0
      width = nextWidth
      height = nextHeight
      const isVisible = width > 0 && height > 0
      if (isVisible) {
        const scale = Math.min(window.devicePixelRatio || 1, 1.75)
        canvas.width = Math.round(width * scale)
        canvas.height = Math.round(height * scale)
        context.setTransform(canvas.width / width, 0, 0, canvas.height / height, 0, 0)
        render()
      }
      if (wasVisible !== isVisible) syncAnimation()
    }

    const observer = new ResizeObserver(resize)
    observer.observe(canvas)
    resize()
    motionQuery.addEventListener('change', syncAnimation)
    document.addEventListener('visibilitychange', syncAnimation)
    return () => {
      window.cancelAnimationFrame(frame)
      observer.disconnect()
      motionQuery.removeEventListener('change', syncAnimation)
      document.removeEventListener('visibilitychange', syncAnimation)
    }
  }, [reducedMotion])

  return <div className="galaxy-sky" aria-hidden="true"><canvas className="galaxy-canvas" ref={canvasRef} /></div>
}
