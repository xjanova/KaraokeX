// One canvas feeds either the singing screen or the LED panel in the 3D scene.
// All motion is in song time, including after a seek, a tempo change or a pause.
import { S, ui, clamp, lerp, visualTarget, low } from './core.js'
import { beat } from './backdrop.js'

export const targets = [['off', 'ปิด'], ['screen', 'บนจอ'], ['led', 'LED หลังวง 3D']]
export const styles = [['wave', 'คลื่นนีออน'], ['bars', 'แท่งไฟ'], ['halo', 'วงแหวน'], ['peaks', 'ภูเขาเลเซอร์']]
const tau = Math.PI * 2, bins = new Float32Array(32)

// The host packs sorted [start ms, length ms, pitch, velocity] into each part.
// Look back only as far as the attack and decay of a light, even mid-song.
function levels(song, t, key) {
  bins.fill(0)
  for (const { ch, n } of song.parts) {
    let lo = 0, hi = n.length / 4
    while (lo < hi) { const m = (lo + hi) >> 1; if (n[m * 4] <= t) lo = m + 1; else hi = m }
    for (let j = (lo - 1) * 4; j >= 0 && t - n[j] < 1100; j -= 4) {
      const age = t - n[j], pitch = n[j + 2], drum = ch === 9
      const hold = drum ? 0 : Math.min(640, n[j + 1])
      const power = n[j + 3] / 127 * Math.exp(-age / 800 - Math.max(0, age - hold) / 185)
      const bin = drum ? (pitch <= 36 ? 2 : pitch <= 40 ? 13 : 23 + pitch % 8) : clamp(Math.round((pitch + key - 25) / 2), 0, 31)
      for (let i = Math.max(0, bin - 4); i <= Math.min(31, bin + 4); i++) {
        bins[i] = Math.max(bins[i], power * (1 - Math.abs(bin - i) / 5))
      }
    }
  }
  return bins
}

function gradient(g, x, y, colours) {
  const k = g.createLinearGradient(-x, -y, x, y)
  colours.forEach((c, i) => k.addColorStop(i / (colours.length - 1), c))
  return k
}

// Reuse the path for the soft light around a thin bright line. No blur passes.
function trace(g, colour, width, alpha = 1) {
  g.strokeStyle = colour
  g.globalAlpha = alpha * 0.12
  g.lineWidth = width * 4
  g.stroke()
  g.globalAlpha = alpha
  g.lineWidth = width
  g.stroke()
  g.globalAlpha = 1
}

function wave(g, w, a, time, hit) {
  const colour = gradient(g, w, 0, ['#227aff', '#21faff', '#ae82ff', '#ff3aa9', '#ffaf55'])
  for (let j = 10; j >= 0; j--) {
    g.beginPath()
    for (let i = 0; i <= 248; i++) {
      const x = i / 248, b = i >> 3, amp = lerp(a[b], a[Math.min(31, b + 1)], (i % 8) / 8)
      const height = (26 + 100 * amp + 32 * hit) * Math.sin(Math.PI * x) ** 0.5
      const y = height * (Math.sin(x * 19 - time * 3 + j * 0.29) + 0.29 * Math.sin(x * 39 + time * 4 - j * 0.18))
      g.lineTo((x * 2 - 1) * w, y)
    }
    trace(g, colour, j % 5 ? 1.6 : 4, j % 5 ? 0.38 : 0.95)
    if (!j) trace(g, '#eaffff', 1.5)
  }
}

function bars(g, w, a, time, hit) {
  const colour = gradient(g, 0, 136, ['#ff5596', '#ffce49', '#69ffbf', '#09b6ff', '#4431ff'])
  const step = w / 32
  g.fillStyle = colour
  for (let i = -32; i < 32; i++) {
    const b = Math.floor(Math.abs(i + 0.5)), x = step * (i + 0.12)
    const n = Math.round(1 + 19 * a[b] + (1 - b / 32) * (3 + 4 * hit))
    g.globalAlpha = 1
    for (let k = 0; k < n; k++) g.fillRect(x, 75 - k * 9, step * 0.76, 7)
    g.fillStyle = '#fffcce'
    g.fillRect(x, 67 - n * 9, step * 0.76, 3)
    g.fillStyle = colour
    for (let k = 0; k < Math.min(8, n); k++) {
      g.globalAlpha = (8 - k) * 0.045
      g.fillRect(x, 89 + k * 9, step * 0.76, 7)
    }
  }
  g.globalAlpha = 1
}

function halo(g, w, a, time, hit) {
  const colour = gradient(g, 105, 55, ['#46f6ff', '#53ffad', '#f5ff80', '#ff8342'])
  const r = 71 + 11 * hit
  g.beginPath()
  for (let i = 0; i < 128; i++) {
    const angle = i * tau / 128 + time * 0.16, x = Math.cos(angle), y = Math.sin(angle)
    const b = Math.floor(Math.abs(63.5 - i) / 2), end = r + 17 + 69 * a[b] + (i % 4 ? 0 : 9)
    g.moveTo(x * (r + 8), y * (r + 8))
    g.lineTo(x * end, y * end)
  }
  trace(g, colour, 2.8)
  g.beginPath()
  g.arc(0, 0, r, 0, tau)
  trace(g, '#d3ffff', 3.5)
  for (let i = 0; i < 3; i++) {
    const angle = i * tau / 3 + time * 0.44
    g.beginPath()
    g.arc(0, 0, r - 10, angle, angle + 1.66)
    trace(g, colour, 2)
  }
  for (const side of [-1, 1]) {
    g.beginPath()
    for (let i = 0; i < 32; i++) {
      const x = side * lerp(166, w, i / 31), h = 1 + a[i] * 39
      g.moveTo(x, -h); g.lineTo(x, h)
    }
    trace(g, colour, 2.3, 0.8)
  }
}

function peaks(g, w, a, time, hit) {
  const sun = 69 + hit * 8
  g.fillStyle = gradient(g, 0, 145, ['#ffdd6a', '#ff405a', '#ec2987'])
  for (let i = -sun; i < sun; i += 8) {
    const x = Math.sqrt(sun * sun - i * i)
    g.fillRect(-x, i - 63, x * 2, 6.5 - i / 50)
  }
  const colour = gradient(g, 0, 120, ['#ff528a', '#d766ff', '#776dff', '#20ddff'])
  for (let j = 0; j < 15; j++) {
    const depth = (j + time * 2 % 1) / 15
    g.beginPath()
    for (let i = 0; i <= 64; i++) {
      const x = (i - 32) / 32, b = Math.floor(Math.abs(i - 32) * 0.96)
      const y = 15 + depth * depth * 160 - Math.abs(x) ** 0.6 * (48 + 115 * a[b] + 26 * hit + 18 * Math.sin(x * 13 + depth * 8 + time))
      g.lineTo(x * w * (1 + depth * 0.45), y)
    }
    trace(g, colour, 2.4 + depth, 1 - depth ** 3)
    g.lineTo(w * 2, 200); g.lineTo(-w * 2, 200)
    g.fillStyle = '#10083988'
    g.fill()
  }
}

const painters = { wave, bars, halo, peaks }
function draw(canvas, style, a, time, hit, panel) {
  const g = canvas.getContext('2d'), s = canvas.height / 360, w = canvas.width / (2 * s)
  g.setTransform(s, 0, 0, s, canvas.width / 2, canvas.height / 2)
  if (!panel) g.clearRect(-w, -180, 2 * w, 360)
  g.fillStyle = gradient(g, 0, 180, panel ? ['#09071f', '#1c1048', '#050719'] : ['#08052600', '#080526bc', '#08052600'])
  g.fillRect(-w, -180, w * 2, 360)
  if (panel) {
    // Fixed stars so the background doesn't flicker on slow graphics cards.
    g.fillStyle = '#abcbff8a'
    for (let i = 0; i < 90; i++) {
      const size = i % 6 ? 1.5 : 2.5 + hit
      g.fillRect(Math.sin(i * 817) * w, Math.cos(i * 321) * 175, size, size)
    }
    g.strokeStyle = '#a28eff88'
    g.lineWidth = 2
    g.strokeRect(-w + 3, -177, w * 2 - 6, 354)
  }
  g.lineJoin = g.lineCap = 'round'
  painters[style](g, w, a, time, hit)
  if (panel) {
    g.fillStyle = '#08051d44'
    for (let y = -180; y < 180; y += 5) g.fillRect(-w, y, w * 2, 1)
    for (let x = -w; x < w; x += 5) g.fillRect(x, -180, 1, 360)
  }
}

export function preview(canvas, style) {
  const sample = Float32Array.from({ length: 32 }, (_, i) => 0.45 + 0.26 * Math.sin(i * 0.65) + 0.18 * Math.cos(i * 1.7))
  draw(canvas, style, sample, 2, 0.55, true)
}

const canvas = document.getElementById('visual')
const panel = { canvas, version: 0 }
let lastSong, lastStyle, lastTime, lastDraw = 0, lastKey
export function frame(now, t, covered) {
  const target = visualTarget(), song = S.song
  if (target === 'off' || covered || S.state.phase !== 'singing' || !song || song.video || (!song.beats.length && !song.parts.length)) {
    if (lastSong) { canvas.hidden = true; lastSong = null }
    return null
  }
  const led = target === 'led', cheap = ui('quality') === 'low', key = S.state.key
  const style = Object.hasOwn(painters, ui('visualStyle')) ? ui('visualStyle') : 'wave'
  const compact = !led && (low() || !ui('lane') || !song.exact)
  const height = Math.min(innerHeight * (compact ? 0.46 : 0.72), innerWidth * 0.78)
  const scale = Math.min(1, (cheap ? 720 : 1440) / Math.max(innerWidth, innerHeight))
  const w = led ? (cheap ? 396 : 660) : Math.round(innerWidth * scale)
  const h = led ? (cheap ? 240 : 400) : Math.round(height * scale)
  if (w < 2 || h < 2) return null
  const same = lastSong === song && lastStyle === style && lastKey === key && canvas.hidden === led && canvas.width === w && canvas.height === h && canvas.classList.contains('compact') === compact
  if (same && (lastTime === t || now - lastDraw < (cheap ? 49 : 32))) return led ? panel : null
  if (!same) {
    canvas.hidden = led
    canvas.classList.toggle('compact', compact)
    if (canvas.width !== w) canvas.width = w
    if (canvas.height !== h) canvas.height = h
    lastSong = song
    lastStyle = style
    lastKey = key
  }
  lastTime = t
  lastDraw = now
  draw(canvas, style, levels(song, t, key), t / 1000, beat(t, true).hit, led)
  panel.version++
  return led ? panel : null
}
