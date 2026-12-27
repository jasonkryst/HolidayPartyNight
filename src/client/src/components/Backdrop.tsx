import { useEffect, useRef } from 'react'
import { useEdition, type EditionLook } from '../lib/edition'

type Kind = EditionLook['backdrop']
type Bit = { x: number; y: number; r: number; vy: number; drift: number; phase: number; color: string; balloon: boolean }

/**
 * The backdrop library: each edition's file names one ("backdrop" in its look).
 * A kind says how many pieces, how they move and how one is drawn.
 */
interface Style {
  /** Share of the base piece count. */
  amount: number
  colors: string[]
  /** Fall speed: base + random up to spread (pixels per frame). */
  speed: [number, number]
  /** Piece radius: base + random up to spread. */
  size: [number, number]
  /** Chance a piece is a slow balloon rising instead. */
  balloons?: number
  draw: (g: CanvasRenderingContext2D, b: Bit, t: number) => void
}

const dot = (g: CanvasRenderingContext2D, b: Bit) => { g.beginPath(); g.arc(b.x, b.y, b.r, 0, 6.283); g.fill() }

const STYLES: Record<Exclude<Kind, 'none'>, Style> = {
  snow: { amount: 1, colors: ['rgba(234,246,255,0.8)'], speed: [0.3, 0.9], size: [1, 2.6], draw: dot },
  confetti: {
    amount: 0.55, colors: ['#ff6b6b', '#ffd166', '#06d6a0', '#4cc9f0', '#c77dff'], speed: [0.3, 0.6], size: [1, 2.6], balloons: 0.12,
    // A little spinning paper rectangle.
    draw: (g, b, t) => {
      const a = t / 500 + b.phase
      g.save(); g.translate(b.x, b.y); g.rotate(a)
      g.fillRect(-b.r * 1.4, -b.r * 0.6 * Math.abs(Math.cos(a)), b.r * 2.8, b.r * 1.2 * Math.abs(Math.cos(a)) + 0.6)
      g.restore()
    },
  },
  leaves: {
    amount: 0.35, colors: ['#d9622b', '#e8a33d', '#b5452a', '#8f6b2e'], speed: [0.35, 0.5], size: [4, 4],
    // A tumbling leaf: a pointed oval that turns as it falls.
    draw: (g, b, t) => {
      const a = t / 900 + b.phase
      g.save(); g.translate(b.x, b.y); g.rotate(a); g.scale(1, 0.35 + 0.65 * Math.abs(Math.sin(a)))
      g.beginPath(); g.moveTo(-b.r * 1.4, 0); g.quadraticCurveTo(0, -b.r, b.r * 1.4, 0); g.quadraticCurveTo(0, b.r, -b.r * 1.4, 0); g.fill()
      g.restore()
    },
  },
  petals: {
    amount: 0.45, colors: ['rgba(255,190,210,0.85)', 'rgba(255,225,235,0.85)', 'rgba(250,240,200,0.8)'], speed: [0.25, 0.45], size: [2.5, 2.5],
    draw: (g, b, t) => {
      const a = t / 1200 + b.phase
      g.save(); g.translate(b.x, b.y); g.rotate(a)
      g.beginPath(); g.ellipse(0, 0, b.r * 1.3, b.r * 0.7, 0, 0, 6.283); g.fill()
      g.restore()
    },
  },
  stars: {
    amount: 0.6, colors: ['rgba(255,240,180,0.9)', 'rgba(255,255,255,0.85)'], speed: [0.08, 0.15], size: [0.8, 1.8],
    // Slow, twinkling points.
    draw: (g, b, t) => {
      g.globalAlpha = 0.35 + 0.65 * Math.abs(Math.sin(t / 700 + b.phase))
      dot(g, b)
      g.globalAlpha = 1
    },
  },
}

const balloon = (g: CanvasRenderingContext2D, b: Bit) => {
  g.globalAlpha = 0.45
  g.beginPath(); g.ellipse(b.x, b.y, b.r * 0.8, b.r, 0, 0, 6.283); g.fill()
  g.strokeStyle = 'rgba(255,255,255,0.35)'; g.lineWidth = 1
  g.beginPath(); g.moveTo(b.x, b.y + b.r); g.quadraticCurveTo(b.x + 6, b.y + b.r * 1.8, b.x, b.y + b.r * 2.6); g.stroke()
  g.globalAlpha = 1
}

/**
 * The gentle animated backdrop for the edition: snow, confetti with a few rising balloons,
 * leaves, petals, stars or nothing. Off for reduced-motion users; fewer pieces on phones.
 */
export function Backdrop({ density = 1 }: { density?: number }) {
  const ref = useRef<HTMLCanvasElement>(null)
  const kind: Kind = useEdition()?.look?.backdrop ?? 'snow'
  useEffect(() => {
    const style = kind === 'none' ? null : STYLES[kind] ?? STYLES.snow
    if (!style || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return
    const canvas = ref.current!
    const g = canvas.getContext('2d')!
    let w = 0, h = 0, raf = 0
    let bits: Bit[] = []
    const make = (y: number): Bit => {
      const isBalloon = !!style.balloons && Math.random() < style.balloons
      return {
        x: Math.random() * w, y, r: isBalloon ? 14 + Math.random() * 10 : style.size[0] + Math.random() * style.size[1],
        vy: isBalloon ? -(0.25 + Math.random() * 0.35) : style.speed[0] + Math.random() * style.speed[1],
        drift: 0.3 + Math.random() * 0.8, phase: Math.random() * 6.28,
        color: style.colors[Math.floor(Math.random() * style.colors.length)], balloon: isBalloon,
      }
    }
    const resize = () => {
      const dpr = Math.min(window.devicePixelRatio || 1, 2)
      w = canvas.clientWidth; h = canvas.clientHeight
      canvas.width = w * dpr; canvas.height = h * dpr
      g.setTransform(dpr, 0, 0, dpr, 0, 0)
      const count = Math.round(Math.min(160, (w * h) / 14000) * density * style.amount)
      bits = Array.from({ length: count }, () => make(Math.random() * h))
    }
    const frame = (t: number) => {
      g.clearRect(0, 0, w, h)
      for (const b of bits) {
        b.y += b.vy
        b.x += Math.sin(t / 1600 + b.phase) * b.drift * 0.4
        if (b.y > h + 30 || b.y < -60) { Object.assign(b, make(b.vy > 0 ? -10 : h + 40)) }
        g.fillStyle = b.color
        if (b.balloon) balloon(g, b)
        else style.draw(g, b, t)
      }
      raf = requestAnimationFrame(frame)
    }
    resize()
    window.addEventListener('resize', resize)
    raf = requestAnimationFrame(frame)
    return () => { cancelAnimationFrame(raf); window.removeEventListener('resize', resize) }
  }, [density, kind])
  return <canvas ref={ref} className="snow" aria-hidden="true" style={{ width: '100%', height: '100%' }} />
}
