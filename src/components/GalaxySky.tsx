import { useEffect, useRef } from 'react'

const frameInterval = 1000 / 30
const starCount = 92

function createStars() {
  let seed = 27133
  const next = () => {
    seed = (Math.imul(seed, 1664525) + 1013904223) >>> 0
    return seed / 4294967296
  }
  return Array.from({ length: starCount }, (_, index) => ({
    x: next(), y: next(), phase: next() * Math.PI * 2,
    radius: index % 14 === 0 ? 1.35 : 0.36 + next() * 0.55,
    brightness: 0.25 + next() * 0.46,
    speed: 0.25 + next() * 0.55,
  }))
}

const stars = createStars()
const streams = [
  { origin: 0.96, end: 0.31, offset: 0, color: '50, 100, 255', strength: 0.83 },
  { origin: 0.93, end: 0.26, offset: 12, color: '38, 154, 255', strength: 0.76 },
  { origin: 0.87, end: 0.18, offset: 24, color: '97, 219, 255', strength: 0.65 },
  { origin: 0.74, end: 0.11, offset: 37, color: '63, 102, 255', strength: 0.69 },
  { origin: 0.55, end: -0.02, offset: 48, color: '82, 80, 245', strength: 0.55 },
]
const glowStrokes = [
  { weight: 24, opacity: 0.06 },
  { weight: 10, opacity: 0.12 },
  { weight: 3.6, opacity: 0.28 },
  { weight: 1.15, opacity: 0.9 },
]

function streamGradient(context: CanvasRenderingContext2D, height: number, stream: typeof streams[number]) {
  const gradient = context.createLinearGradient(0, height * stream.end, 0, height * stream.origin)
  gradient.addColorStop(0, `rgba(${stream.color}, 0)`)
  gradient.addColorStop(0.24, `rgba(${stream.color}, ${stream.strength * 0.75})`)
  gradient.addColorStop(0.55, `rgba(${stream.color}, ${stream.strength * 0.38})`)
  gradient.addColorStop(0.78, `rgba(${stream.color}, ${stream.strength})`)
  gradient.addColorStop(1, `rgba(${stream.color}, 0)`)
  return gradient
}

function drawSky(context: CanvasRenderingContext2D, width: number, height: number, time: number, gradients: CanvasGradient[]) {
  context.clearRect(0, 0, width, height)
  context.fillStyle = '#f1f8ff'
  for (const star of stars) {
    const x = star.x * width + Math.sin(time * 0.026 + star.phase) * 7
    const y = star.y * height + Math.cos(time * 0.019 + star.phase) * 9
    const pulse = 0.72 + Math.sin(time * star.speed + star.phase) * 0.28
    if (star.radius > 1) {
      context.globalAlpha = star.brightness * pulse * 0.14
      context.beginPath()
      context.arc(x, y, star.radius * 2.45, 0, Math.PI * 2)
      context.fill()
    }
    context.globalAlpha = star.brightness * pulse
    context.beginPath()
    context.arc(x, y, star.radius, 0, Math.PI * 2)
    context.fill()
  }

  context.lineCap = 'round'
  streams.forEach((stream, index) => {
    const bend = Math.sin(time * 0.27 + index * 0.7) * 22
    const sway = Math.cos(time * 0.18 + index * 0.55) * 14
    const origin = height * stream.origin
    const end = height * stream.end
    const span = origin - end
    context.beginPath()
    context.moveTo(-30, origin)
    context.bezierCurveTo(width * 0.03 + sway, origin - span * 0.38, width * 0.96 + bend, origin - span * 0.12, width * 0.76 + stream.offset, origin - span * 0.57)
    context.bezierCurveTo(width * 0.55 - bend, origin - span * 0.82, width * 0.79 + sway, end + span * 0.13, width + 25, end)
    context.strokeStyle = gradients[index]
    for (const { weight, opacity } of glowStrokes) {
      context.lineWidth = weight
      context.globalAlpha = opacity
      context.stroke()
    }
  })

  const cycle = Math.floor(time / 23)
  const shootingTime = time % 23 - 7.5
  if (shootingTime >= 0 && shootingTime < 0.85) {
    const progress = shootingTime / 0.85
    const x = width * (cycle % 2 ? 0.42 : 0.74) - progress * 110
    const y = height * (cycle % 2 ? 0.28 : 0.54) + progress * 55
    const tail = context.createLinearGradient(x + 46, y - 23, x, y)
    tail.addColorStop(0, '#80c3ff00')
    tail.addColorStop(1, '#e2f6ff')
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

  useEffect(() => {
    const canvas = canvasRef.current
    const context = canvas?.getContext('2d')
    if (!canvas || !context) return
    const motionQuery = window.matchMedia('(prefers-reduced-motion: reduce)')
    let width = 0
    let height = 0
    let gradients: CanvasGradient[] = []
    let frame = 0
    let previous = 0
    let elapsed = 0

    const canAnimate = () => width > 0 && height > 0 && !document.hidden && !reducedMotion && !motionQuery.matches
    const render = () => drawSky(context, width, height, elapsed / 1000, gradients)

    function tick(timestamp: number) {
      frame = 0
      if (!canAnimate()) return
      if (!previous) previous = timestamp
      const delta = timestamp - previous
      if (delta >= frameInterval - 0.5) {
        elapsed += Math.min(delta, 100)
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
      width = nextWidth
      height = nextHeight
      if (width && height) {
        const scale = Math.min(window.devicePixelRatio || 1, 1.75)
        canvas.width = Math.round(width * scale)
        canvas.height = Math.round(height * scale)
        context.setTransform(canvas.width / width, 0, 0, canvas.height / height, 0, 0)
        gradients = streams.map((stream) => streamGradient(context, height, stream))
        render()
      }
      syncAnimation()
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
