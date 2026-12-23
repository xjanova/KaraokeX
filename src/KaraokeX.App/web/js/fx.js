// Everything that flies: gifts, fireworks, confetti. One canvas over the stage and one behind the words,
// for big things that take their time. Both idle when nothing moves.
import { clamp, giftPicture } from './core.js'

const canvas = document.getElementById('fx'), front = canvas.getContext('2d')
const backCanvas = document.getElementById('fxback'), behind = backCanvas.getContext('2d')
let g = front, W = 0, H = 0, clean = true, backClean = true
const things = [], LIMIT = 900
const R = (a, b) => a + Math.random() * (b - a), pick = a => a[Math.floor(Math.random() * a.length)]
const TAU = Math.PI * 2

export function resize() { W = canvas.width = backCanvas.width = innerWidth; H = canvas.height = backCanvas.height = innerHeight }
const add = (life, draw, more) => { if (things.length < LIMIT) things.push({ t: 0, life, draw, ...more }) }
export const busy = () => things.length > 0

export function frame(dt) {
  const back = things.some(p => p.back)
  if (back || !backClean) { behind.clearRect(0, 0, W, H); backClean = !back }
  if (!things.length) { if (!clean) { front.clearRect(0, 0, W, H); clean = true } return }
  clean = false
  front.clearRect(0, 0, W, H)
  for (let i = things.length - 1; i >= 0; i--) {
    const p = things[i]
    p.t += dt
    if (p.t < 0) continue
    if (p.t >= p.life) { p.end?.(); things.splice(i, 1); continue }
    g = p.back ? behind : front
    g.save()
    p.draw(p, p.t / p.life, dt)
    g.restore()
  }
  g = front
}

// ---------------------------------------------------------------- small pieces

const glows = new Map()
function glow(colour) {
  if (!glows.has(colour)) {
    const c = document.createElement('canvas')
    c.width = c.height = 64
    const x = c.getContext('2d'), k = x.createRadialGradient(32, 32, 0, 32, 32, 32)
    k.addColorStop(0, '#fff')
    k.addColorStop(0.25, colour)
    k.addColorStop(1, 'transparent')
    x.fillStyle = k
    x.fillRect(0, 0, 64, 64)
    glows.set(colour, c)
  }
  return glows.get(colour)
}

function spark(x, y, colour, speed = 260, size = 10, life = R(0.6, 1.2), pull = 260) {
  const a = R(0, TAU), v = speed * Math.sqrt(Math.random()), im = glow(colour)
  let vx = Math.cos(a) * v, vy = Math.sin(a) * v
  add(life, (p, k, dt) => {
    vy += pull * dt
    vx *= 1 - 1.6 * dt
    vy *= 1 - 1.6 * dt
    x += vx * dt
    y += vy * dt
    const s = size * (1 - k * 0.6)
    g.globalCompositeOperation = 'lighter'
    g.globalAlpha = 1 - k * k
    g.drawImage(im, x - s, y - s, s * 2, s * 2)
  })
}

export function confetti(n = 120, x0 = 0, x1 = 1) {
  const colours = ['#ff4d6d', '#ffd23f', '#3bceac', '#4d96ff', '#ff8fab', '#c77dff', '#fff']
  for (let i = 0; i < n; i++) {
    let x = R(x0, x1) * W, y = R(-0.35, -0.02) * H, spin = R(0, TAU)
    const c = pick(colours), w = R(8, 15), h = w * R(0.4, 0.8), vy = R(0.16, 0.34) * H, sway = R(20, 70), f = R(1, 2.6), ph = R(0, TAU), rot = R(-4, 4), ribbon = Math.random() < 0.15
    add(R(4, 6.5), (p, k, dt) => {
      y += vy * dt
      spin += rot * dt
      g.globalAlpha = k > 0.85 ? (1 - k) / 0.15 : 1
      g.translate(x + Math.sin(p.t * f + ph) * sway, y)
      g.rotate(spin)
      g.scale(1, Math.cos(p.t * f * 2.4 + ph))
      g.fillStyle = c
      if (ribbon) g.fillRect(-w * 1.6, -h * 0.25, w * 3.2, h * 0.5); else g.fillRect(-w / 2, -h / 2, w, h)
    })
  }
}

export function firework(x = R(0.15, 0.85) * W, y = R(0.12, 0.42) * H, power = 1, delay = 0) {
  const c = pick(['#ff5d8f', '#ffd23f', '#5ce1ff', '#9dff6b', '#ffa94d', '#d09bff']), c2 = pick(['#fff', '#ffd23f', '#ff9df0'])
  const x0 = x + R(-80, 80), y0 = H + 10, up = R(0.55, 0.8), im = glow(c)
  add(up, (p, k) => {
    const e = 1 - (1 - k) ** 2, px = x0 + (x - x0) * e, py = y0 + (y - y0) * e
    g.globalCompositeOperation = 'lighter'
    for (let i = 0; i < 5; i++) { g.globalAlpha = 0.6 - i * 0.11; g.drawImage(im, px - 6 + (x0 - x) * i * 0.012, py - 6 + i * 13, 12, 12) }
  }, {
    t: -delay,
    end: () => {
      const n = Math.round(56 * power)
      add(0.35, (p, k) => { g.globalCompositeOperation = 'lighter'; g.globalAlpha = 0.6 * (1 - k); const s = 260 * power * (0.4 + k); g.drawImage(im, x - s, y - s, s * 2, s * 2) })
      for (let i = 0; i < n; i++) {
        const a = i / n * TAU + R(-0.05, 0.05), ring = i % 3 === 0, v = (ring ? 0.17 : R(0.07, 0.15)) * H * 2.2 * power, dot = glow(ring ? c2 : c)
        let vx = Math.cos(a) * v, vy = Math.sin(a) * v, px = x, py = y
        add(R(1.1, 1.9), (p, k, dt) => {
          vx *= 1 - 2.1 * dt
          vy = vy * (1 - 2.1 * dt) + 105 * dt
          const ox = px, oy = py
          px += vx * dt
          py += vy * dt
          g.globalCompositeOperation = 'lighter'
          g.globalAlpha = (1 - k) * (k > 0.6 && Math.random() < 0.35 ? 0.3 : 1)
          const s = 8 * (1 - k * 0.5)
          g.drawImage(dot, px - s, py - s, s * 2, s * 2)
          g.globalAlpha *= 0.35
          g.drawImage(dot, ox - (px - ox) * 2 - s, oy - (py - oy) * 2 - s, s * 2, s * 2)
        })
      }
    },
  })
}

export function burst(x, y, colour = '#ffd23f', n = 24, speed = 260) { for (let i = 0; i < n; i++) spark(x, y, colour, speed) }

function sparkleAround(x, y, r, colour, dt, rate) { if (Math.random() < rate * dt) { const a = R(0, TAU); spark(x + Math.cos(a) * r, y + Math.sin(a) * r, colour, 40, R(5, 12), R(0.5, 1), 20) } }

/** While somebody sings, a slow big picture passes behind the words. Elsewhere panels would hide it. */
const passing = () => document.body.dataset.phase === 'singing'

const easeOut = k => 1 - (1 - k) ** 3
const elastic = k => k >= 1 ? 1 : 1 - 2 ** (-9 * k) * Math.cos(k * 11)

function shadowed(im, x, y, s, rot = 0, flip = 1, alpha = 1) {
  g.globalAlpha = alpha
  g.translate(x, y)
  g.rotate(rot)
  g.scale(flip, 1)
  g.shadowColor = '#000a'
  g.shadowBlur = s * 0.08
  g.shadowOffsetY = s * 0.03
  g.drawImage(im, -s / 2, -s / 2, s, s)
}

// ---------------------------------------------------------------- gifts

const show = {
  heart(im, n) {
    const many = clamp(8 + n * 2, 10, 60)
    for (let i = 0; i < many; i++) {
      const x = R(0.08, 0.92) * W, s = R(0.045, 0.11) * H * (i === 0 ? 1.9 : 1), sway = R(20, 60), f = R(1.4, 2.6), ph = R(0, TAU)
      add(R(2.6, 4), (p, k) => shadowed(im, x + Math.sin(p.t * f + ph) * sway, H * 1.08 - (H * 1.15) * k, s * (0.7 + 0.3 * elastic(clamp(k * 4, 0, 1))) * (1 + Math.sin(p.t * 7 + ph) * 0.05), Math.sin(p.t * f + ph) * 0.2, 1, k > 0.8 ? (1 - k) / 0.2 : 1), { t: -R(0, 0.9 + many * 0.02) })
    }
  },
  rose(im, n) {
    centre(im, 0.3, 2.8, '#ff6b81')
    const petals = clamp(36 + n * 6, 40, 160)
    for (let i = 0; i < petals; i++) {
      let x = R(-0.1, 1) * W, y = R(-0.4, -0.02) * H
      const s = R(9, 20), c = pick(['#e0243f', '#c9102c', '#ff5c77', '#ff8fa3']), vy = R(0.12, 0.24) * H, f = R(1, 2), ph = R(0, TAU)
      add(R(4, 6), (p, k, dt) => {
        x += (30 + Math.sin(p.t * f + ph) * 90) * dt
        y += vy * dt
        g.globalAlpha = k > 0.85 ? (1 - k) / 0.15 : 0.95
        g.translate(x, y)
        g.rotate(p.t * f + ph)
        g.scale(1, 0.45 + 0.4 * Math.cos(p.t * f * 1.7 + ph))
        g.fillStyle = c
        g.beginPath()
        g.moveTo(0, -s)
        g.bezierCurveTo(s, -s * 0.8, s * 0.8, s * 0.6, 0, s * 0.8)
        g.bezierCurveTo(-s * 0.8, s * 0.6, -s, -s * 0.8, 0, -s)
        g.fill()
      })
    }
  },
  garland(im, n) {
    const s = H * clamp(0.38 + n * 0.006, 0.38, 0.52), x = W * 0.8, y0 = -s, y1 = H * 0.55
    add(4.4, (p, k, dt) => {
      const drop = elastic(clamp(p.t / 1.1, 0, 1)), out = k > 0.88 ? (k - 0.88) / 0.12 : 0
      const y = y0 + (y1 - y0) * drop - out * H * 0.8
      sparkleAround(x, y, s * 0.55, '#ffe9a3', dt, 30)
      shadowed(im, x, y, s, Math.sin(p.t * 2.4) * 0.12 * Math.exp(-p.t * 0.35))
      ring(x, y + s * 0.12, s * 0.72, p.t, 1 - out)
    })
  },
  crown(im, n) {
    const s = H * 0.3, x = W * 0.86, y1 = H * 0.5 // beside the words, not over the melody
    add(4, (p, k, dt) => {
      const d = clamp(p.t / 0.75, 0, 1), y = -s + (y1 + s) * (d < 0.7 ? (d / 0.7) ** 2 : 1 - Math.sin((d - 0.7) / 0.3 * Math.PI) * 0.09), out = k > 0.86 ? (k - 0.86) / 0.14 : 0
      rays(x, y, s * 1.25, p.t, 0.5 * (1 - out) * clamp(p.t - 0.5, 0, 1))
      sparkleAround(x, y, s * 0.5, '#fff0b0', dt, 40)
      g.save()
      shadowed(im, x, y, s * (1 + out * 0.4), 0, 1, 1 - out)
      g.restore()
    })
    for (let i = 0; i < 40; i++) add(0.01, () => {}, { t: -0.55, end: () => spark(x, y1 + s * 0.3, '#ffd23f', 520, 12) })
  },
  firework(im, n) { const k = clamp(5 + n, 6, 18); for (let i = 0; i < k; i++) firework(undefined, undefined, R(0.8, 1.35), i * 0.28) },
  rocket(im, n) {
    const many = clamp(n, 1, 5)
    for (let i = 0; i < many; i++) {
      const s = H * R(0.2, 0.28), y0 = H * R(0.75, 1), y1 = -s, x0 = -s, x1 = W * R(0.85, 1.1), a = Math.atan2(y1 - y0, x1 - x0) + Math.PI / 4
      add(2.6, (p, k) => {
        const e = k * k * (1.6 - 0.6 * k), x = x0 + (x1 - x0) * e, y = y0 + (y1 - y0) * e ** 1.15
        for (let j = 0; j < 2; j++) smoke(x - s * 0.36, y + s * 0.36, s)
        shadowed(im, x + R(-2, 2), y + R(-2, 2), s, a)
      }, { t: -i * 0.4 })
    }
  },
  elephant(im, n) {
    const s = H * 0.42, dir = Math.random() < 0.5 ? 1 : -1
    add(8, (p, k) => {
      const step = p.t * 5.2, x = dir > 0 ? -s + (W + s * 2) * k : W + s - (W + s * 2) * k
      shadowed(im, x, H * 0.72 - Math.abs(Math.sin(step)) * s * 0.03, s, Math.sin(step) * 0.035, dir) // the picture looks to the right
      if (Math.random() < 0.16) spark(x + dir * s * 0.45, H * 0.6, pick(['#ff8fab', '#ffd23f', '#9be7ff']), 320, 11)
    }, { back: passing() })
  },
  boat(im, n) {
    const s = H * 0.5
    add(8.5, (p, k) => {
      const x = -s * 0.6 + (W + s * 1.2) * k, y = H * 0.68 + Math.sin(p.t * 1.8) * s * 0.02
      const a = clamp(Math.min(k, 1 - k) * 8, 0, 1)
      water(p.t, a, H * 0.79)
      g.save()
      shadowed(im, x, y, s, Math.sin(p.t * 1.8 + 0.8) * 0.03)
      g.restore()
      water(p.t + 2, a * 0.8, H * 0.835)
      if (Math.random() < 0.5) spark(x - s * 0.42, H * 0.82, '#bfeaff', 160, 9)
    }, { back: passing() })
    for (let i = 0; i < 8; i++) firework(undefined, undefined, R(0.9, 1.4), 1 + i * 0.7)
  },
}

function centre(im, size, life, colour) {
  const s = H * size, x = W * 0.82, y = H * 0.52
  add(life, (p, k, dt) => { const out = k > 0.85 ? (k - 0.85) / 0.15 : 0; sparkleAround(x, y, s * 0.55, colour, dt, 26); shadowed(im, x, y - out * 60, s * elastic(clamp(p.t / 0.8, 0, 1)), Math.sin(p.t * 3) * 0.08, 1, 1 - out) })
}
function ring(x, y, r, t, alpha) {
  g.globalCompositeOperation = 'lighter'
  const im = glow('#ffd23f')
  for (let i = 0; i < 26; i++) { const a = t * 2.4 + i * 0.1, s = 11 * (1 - i / 28); g.globalAlpha = alpha * (1 - i / 26) * 0.9; g.drawImage(im, x + Math.cos(a) * r - s, y + Math.sin(a) * r * 0.32 - s, s * 2, s * 2) }
}
function rays(x, y, r, t, alpha) {
  if (alpha <= 0) return
  g.save()
  g.globalCompositeOperation = 'lighter'
  g.globalAlpha = alpha
  g.translate(x, y)
  g.rotate(t * 0.35)
  const k = g.createRadialGradient(0, 0, 0, 0, 0, r)
  k.addColorStop(0, '#ffe08a')
  k.addColorStop(1, 'transparent')
  g.fillStyle = k
  for (let i = 0; i < 12; i++) { g.beginPath(); g.moveTo(0, 0); g.arc(0, 0, r, i / 12 * TAU, i / 12 * TAU + 0.2); g.fill() }
  g.restore()
}
function smoke(x, y, s) {
  const vx = R(-60, 0), vy = R(10, 90), r = s * R(0.08, 0.16), hot = glow('#ff9a3d')
  add(R(0.5, 1), (p, k, dt) => {
    x += vx * dt
    y += vy * dt
    if (k < 0.35) { g.globalCompositeOperation = 'lighter'; g.globalAlpha = 1 - k / 0.35; g.drawImage(hot, x - r, y - r, r * 2, r * 2); return }
    g.globalAlpha = 0.3 * (1 - k)
    g.fillStyle = '#fff'
    g.beginPath()
    g.arc(x, y, r * (0.6 + k), 0, TAU)
    g.fill()
  })
}
function water(t, alpha, y) {
  g.save()
  g.globalAlpha = alpha * 0.55
  const k = g.createLinearGradient(0, y - 10, 0, y + H * 0.12)
  k.addColorStop(0, '#6fd3ff')
  k.addColorStop(1, '#1668b000')
  g.fillStyle = k
  g.beginPath()
  g.moveTo(0, y)
  for (let x = 0; x <= W; x += 24) g.lineTo(x, y + Math.sin(x * 0.012 + t * 2.2) * 8 + Math.sin(x * 0.03 - t * 1.6) * 4)
  g.lineTo(W, y + H * 0.12)
  g.lineTo(0, y + H * 0.12)
  g.fill()
  g.restore()
}

let waiting = 0
export async function gift(id, n) {
  if (waiting > 6 || things.length > 700) return // a flood of gifts still counts, only its pictures are skipped
  waiting++
  const im = await giftPicture(id)
  waiting--
  ;(show[id] ?? show.heart)(im, n)
}
