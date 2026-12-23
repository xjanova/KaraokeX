// Life in the background pictures: lamps, beams and water move with the beat.
import { S, ui, clamp, css } from './core.js'
import { userFile } from './host.js'

const img = document.getElementById('bgimg'), canvas = document.getElementById('bglights'), g = canvas.getContext('2d')
const PIC = { w: 1672, h: 941 }, FOCUS = 0.72
let W = 0, H = 0, map = { s: 1, x: 0, y: 0 }, theme = '', still = null
const TAU = Math.PI * 2

const bulbs = [[335, 195], [490, 195], [645, 197], [760, 197], [925, 197], [1090, 197], [1195, 197], [1340, 195], [163, 330], [1510, 330], [44, 836], [172, 836], [299, 836], [418, 836], [549, 836], [692, 836], [826, 836], [973, 836], [1116, 836], [1288, 836], [1455, 836], [1612, 836]]
const heads = [[193, 180, 0], [349, 183, 0], [505, 183, 1], [669, 183, 0], [836, 183, 1], [1003, 183, 0], [1172, 183, 1], [1323, 183, 0], [1482, 180, 0]]
const sprites = {}
function sprite(name, stops) {
  if (sprites[name]) return sprites[name]
  const c = document.createElement('canvas')
  c.width = c.height = 128
  const x = c.getContext('2d'), k = x.createRadialGradient(64, 64, 0, 64, 64, 64)
  stops.forEach(([p, col]) => k.addColorStop(p, col))
  x.fillStyle = k
  x.fillRect(0, 0, 128, 128)
  return sprites[name] = c
}
function beam(colour) {
  const name = 'beam' + colour
  if (sprites[name]) return sprites[name]
  const c = document.createElement('canvas')
  c.width = 128
  c.height = 256
  const x = c.getContext('2d'), k = x.createLinearGradient(0, 0, 0, 256)
  k.addColorStop(0, colour + 'd0')
  k.addColorStop(0.25, colour + '60')
  k.addColorStop(1, colour + '00')
  x.fillStyle = k
  x.filter = 'blur(5px)'
  x.beginPath()
  x.moveTo(60, 0)
  x.lineTo(68, 0)
  x.lineTo(118, 256)
  x.lineTo(10, 256)
  x.fill()
  return sprites[name] = c
}

export function resize() {
  // soft light needs no fine pixels
  W = canvas.width = Math.max(2, innerWidth >> 1)
  H = canvas.height = Math.max(2, innerHeight >> 1)
  const s = Math.max(W / PIC.w, H / PIC.h)
  map = { s, x: (W - PIC.w * s) / 2, y: (H - PIC.h * s) * FOCUS }
  still = null
}

export function setTheme(name) {
  theme = name
  still = null
  const own = ui('background')
  document.getElementById('bgdim').style.setProperty('--dim', ui('dim'))
  img.classList.remove('on')
  img.onload = () => { img.classList.add('on'); hasPicture = true }
  img.onerror = () => { hasPicture = false }
  hasPicture = false
  custom = !!own
  const src = own ? userFile(own) : name === 'band' ? '' : `img/bg-${name}.jpg`
  if (src) img.src = src; else img.removeAttribute('src')
}
let hasPicture = false, custom = false

/** Strength of the beat right now: 1 on the beat, falling to 0; and whether it opens a bar. */
let beatAt = 0
export function beat(t) {
  const b = S.song?.beats
  if (!b?.length || !S.state.playing) return { hit: 0, bar: false, n: 0 }
  if (Math.abs(b[beatAt] ?? 0) > t) beatAt = 0
  while (beatAt + 1 < b.length && Math.abs(b[beatAt + 1]) <= t) beatAt++
  const since = t - Math.abs(b[beatAt])
  return { hit: since < 0 ? 0 : Math.exp(-since / 170), bar: b[beatAt] < 0, n: beatAt }
}

let clock = 0
export function frame(t, dt) {
  clock += dt
  g.clearRect(0, 0, W, H)
  if (theme === 'band') return
  if (theme === 'sea' && !hasPicture && !custom) { if (!still) still = paintSea(); g.drawImage(still, 0, 0) }
  if (custom || !ui('lights')) return
  const b = beat(t)
  g.globalCompositeOperation = 'lighter'
  if (theme === 'neon') neon(b)
  else if (theme === 'fair') fair(b)
  g.globalCompositeOperation = 'source-over'
  if (theme === 'sea') sea(b)
  g.globalAlpha = 1
}

const P = (x, y) => [map.x + x * map.s, map.y + y * map.s]

function neon(b) {
  const live = S.state.playing ? 1 : 0.45
  heads.forEach(([x, y, c], i) => {
    const [px, py] = P(x, y), im = beam(c ? '#ff39e0' : '#19c9ff')
    const swing = Math.sin(clock * (S.state.playing ? 0.9 : 0.35) + i * 0.8) * 0.5 + (i - 4) * -0.05
    const on = live * (0.35 + 0.65 * ((b.n + i) % 3 === 0 ? b.hit : 0.35))
    g.save()
    g.translate(px, py)
    g.rotate(swing)
    g.globalAlpha = on * 0.75
    const l = 620 * map.s
    g.drawImage(im, -l * 0.27, 0, l * 0.54, l)
    g.restore()
    g.globalAlpha = 0.4 + on * 0.6
    const s = (26 + b.hit * 16) * map.s
    g.drawImage(sprite(c ? 'pink' : 'cyan', [[0, '#fff'], [0.25, c ? '#ff7bea' : '#7fe6ff'], [1, 'transparent']]), px - s, py - s, s * 2, s * 2)
  })
  // the crowd swings its light sticks
  if (!ui('crowd')) return
  for (let i = 0; i < 22; i++) {
    const x = (i * 83 + 31) % 1672, y = 905 - (i * 37 % 40), a = Math.sin(clock * 3.1 + i * 0.35) * 0.55, [px, py] = P(x, y - b.hit * 8), l = 34 * map.s
    g.globalAlpha = 0.85
    g.strokeStyle = ['#23e0ff', '#ff45dd', '#ffe45c'][i % 3]
    g.lineWidth = 7 * map.s
    g.lineCap = 'round'
    g.beginPath()
    g.moveTo(px, py)
    g.lineTo(px + Math.sin(a) * l, py - Math.cos(a) * l)
    g.stroke()
    g.globalAlpha = 0.25
    g.lineWidth = 19 * map.s
    g.stroke()
  }
}

function fair(b) {
  const im = sprite('bulb', [[0, '#fff6d0'], [0.2, '#ffcf6b'], [0.5, '#ff9a2e55'], [1, 'transparent']])
  bulbs.forEach(([x, y], i) => {
    const [px, py] = P(x, y), foot = y > 800
    const k = S.state.playing ? 0.35 + 0.65 * ((b.n + i) % 2 === 0 ? b.hit : 0.25) : 0.45 + 0.2 * Math.sin(clock * 2 + i)
    const s = (foot ? 46 : 58) * map.s * (0.85 + k * 0.5)
    g.globalAlpha = k * 0.85
    g.drawImage(im, px - s, py - s, s * 2, s * 2)
  })
  // the ferris wheel's chasing lamps
  const [cx, cy] = P(1231, 112), r = 86 * map.s
  for (let i = 0; i < 24; i++) { const a = i / 24 * TAU + clock * 0.12, on = (i + Math.floor(clock * 6)) % 4 === 0; g.globalAlpha = on ? 0.95 : 0.25; const s = (on ? 11 : 7) * map.s; g.drawImage(im, cx + Math.cos(a) * r - s, cy + Math.sin(a) * r - s, s * 2, s * 2) }
  // fireflies of light drift over the ground
  for (let i = 0; i < 16; i++) { const x = (i * 137 + clock * (6 + i % 5 * 3)) % 1672, y = 520 + Math.sin(clock * 0.5 + i) * 60 + i * 9, [px, py] = P(x, y), s = (6 + i % 4 * 3) * map.s; g.globalAlpha = 0.25 + 0.25 * Math.sin(clock * 1.7 + i * 2); g.drawImage(im, px - s, py - s, s * 2, s * 2) }
}

function sea(b) {
  const y0 = hasPicture ? map.y + 640 * map.s : H * 0.6
  g.fillStyle = '#fff'
  for (let i = 0; i < 70; i++) {
    const r = (i * 0.6180339) % 1, d = (i * 0.7548777) % 1, y = y0 + 4 + d * d * (H - y0), x = ((r + clock * 0.004 * (1 + d)) % 1) * W, k = Math.sin(clock * (1.4 + r * 2) + i * 1.7)
    if (k < 0.2) continue
    g.globalAlpha = (k - 0.2) * (0.35 + b.hit * 0.3)
    g.beginPath()
    g.ellipse(x, y, (5 + d * 17) * (W / 960), (0.7 + d * 1.5) * (H / 540), 0, 0, TAU)
    g.fill()
  }
}

/** A calm bay, drawn once per size; used until the picture for this theme exists. */
function paintSea() {
  const c = document.createElement('canvas')
  c.width = W
  c.height = H
  const x = c.getContext('2d'), hor = H * 0.6
  let k = x.createLinearGradient(0, 0, 0, hor)
  ;[[0, '#4aa7ee'], [0.55, '#93cff7'], [1, '#e4f5fd']].forEach(s => k.addColorStop(...s))
  x.fillStyle = k
  x.fillRect(0, 0, W, hor + 2)
  k = x.createRadialGradient(W * 0.17, H * 0.2, 0, W * 0.17, H * 0.2, H * 0.5)
  ;[[0, '#fffdf0'], [0.12, '#fff6cfcc'], [1, '#fff0']].forEach(s => k.addColorStop(...s))
  x.fillStyle = k
  x.fillRect(0, 0, W, hor)
  const cloud = (cx, cy, s) => { for (let i = 0; i < 9; i++) { const a = i / 9 * Math.PI, px = cx + Math.cos(a) * s * 1.7 * (0.5 + (i * 7 % 5) / 8), py = cy - Math.sin(a) * s * 0.42, r = s * (0.42 + (i * 3 % 4) / 9), q = x.createRadialGradient(px, py - r * 0.2, 0, px, py, r); q.addColorStop(0, '#ffffffee'); q.addColorStop(0.6, '#ffffff99'); q.addColorStop(1, '#fff0'); x.fillStyle = q; x.fillRect(px - r, py - r, r * 2, r * 2) } }
  cloud(W * 0.1, H * 0.46, H * 0.15); cloud(W * 0.58, H * 0.11, H * 0.1); cloud(W * 0.93, H * 0.45, H * 0.13); cloud(W * 0.36, H * 0.5, H * 0.07); cloud(W * 0.76, H * 0.3, H * 0.06)
  const hills = (y, amp, col, f) => { x.fillStyle = col; x.beginPath(); x.moveTo(0, hor); for (let i = 0; i <= W; i += 4) x.lineTo(i, y - Math.max(0, Math.sin(i / W * f) * Math.sin(i / W * f * 2.7 + 1)) * amp); x.lineTo(W, hor); x.fill() }
  hills(hor, H * 0.05, '#8fc3e2', 9)
  hills(hor, H * 0.03, '#6fb0d3', 14)
  k = x.createLinearGradient(0, hor, 0, H)
  ;[[0, '#2f9fd0'], [0.3, '#37b7d4'], [0.72, '#5fd6d6'], [1, '#a9ece0']].forEach(s => k.addColorStop(...s))
  x.fillStyle = k
  x.fillRect(0, hor, W, H - hor)
  for (let i = 0; i < 60; i++) { const d = (i / 60) ** 1.7, y = hor + d * (H - hor); x.strokeStyle = i % 2 ? '#ffffff24' : '#0b6fa01c'; x.lineWidth = 0.6 + d * 2.6; x.beginPath(); for (let j = 0; j <= W; j += 12) { const v = y + Math.sin(j * 0.02 / (0.3 + d) + i * 1.9) * (0.6 + d * 3); j ? x.lineTo(j, v) : x.moveTo(j, v) } x.stroke() }
  k = x.createLinearGradient(0, H * 0.93, 0, H)
  k.addColorStop(0, '#fff0')
  k.addColorStop(1, '#f7e6bf')
  x.fillStyle = k
  x.fillRect(0, H * 0.92, W, H * 0.08)
  return c
}
