// The melody as bars and the singer's voice as a line across them.
import { css, clamp, S } from './core.js'

const PAST = 2300, AHEAD = 4700

export class Lane {
  constructor(canvas) { this.c = canvas; this.g = canvas.getContext('2d'); this.notes = []; this.voice = []; this.sparks = []; this.lo = 55; this.hi = 72; this.theme() }

  theme() {
    const v = n => css(n)
    this.col = { hit: v('--lane-hit'), next: v('--lane-next'), past: v('--lane-past'), edge: v('--lane-edge'), voice: v('--lane-voice'), off: v('--lane-off'), grid: v('--lane-grid'), now: v('--lane-now') }
  }

  load(song) {
    const m = song?.melody ?? []
    this.notes = []
    for (let i = 0; i < m.length; i += 3) this.notes.push({ s: m[i], e: m[i] + m[i + 1], k: m[i + 2], hits: [] })
    this.beats = song?.beats ?? []
    this.voice = []
    this.sparks = []
    this.first = 0
    this.last = null
    if (this.notes.length) { const [lo, hi] = this.range(this.notes[0].s); this.lo = lo; this.hi = hi }
  }

  jumped(t) { this.voice = []; this.sparks = []; this.first = 0; this.last = null; for (const n of this.notes) if (n.e > t) n.hits = [] }

  resize() {
    const k = Math.min(devicePixelRatio, 1.5), w = this.c.clientWidth, h = this.c.clientHeight
    if (!w || !h) return false
    this.w = w
    this.h = h
    this.k = k
    this.c.width = Math.round(w * k)
    this.c.height = Math.round(h * k)
    return true
  }

  range(t) {
    let lo = 200, hi = 0
    for (let i = this.firstNear(t - PAST); i < this.notes.length && this.notes[i].s < t + AHEAD + 1500; i++) { const k = this.notes[i].k; if (k < lo) lo = k; if (k > hi) hi = k }
    if (hi === 0) return [this.lo, this.hi]
    const mid = (lo + hi) / 2, half = Math.max(6.5, (hi - lo) / 2 + 2.2)
    return [mid - half, mid + half]
  }

  firstNear(t) { let i = this.first; if (i > 0 && this.notes[i - 1].e > t) i = 0; while (i < this.notes.length && this.notes[i].e < t) i++; return this.first = i }

  noteAt(t) {
    let best = null, near = 1e9
    for (let i = this.firstNear(t - 1500); i < this.notes.length && this.notes[i].s < t + 1500; i++) { const n = this.notes[i], d = t < n.s ? n.s - t : t > n.e ? t - n.e : 0; if (d < near) { near = d; best = n } }
    return best && { n: best, d: near }
  }

  /** Voice frames from the program: time in ms, pitch in cents of a semitone, -1 = no tone. */
  sing(p) {
    for (let i = 0; i < p.length; i += 2) {
      const t = p[i]
      if (p[i + 1] < 0) { this.voice.push({ t, k: NaN }); this.last = null; continue }
      let k = p[i + 1] / 100 - S.state.key
      const at = this.noteAt(t)
      const aim = at ? at.n.k : (this.lo + this.hi) / 2
      k -= Math.round((k - aim) / 12) * 12 // an octave higher or lower counts as the same tone
      const ok = !!at && at.d < 60 && Math.abs(k - at.n.k) <= 1.1
      if (ok) {
        const h = at.n.hits, z = h[h.length - 1], a = clamp(t - 10, at.n.s, at.n.e), b = clamp(t, at.n.s, at.n.e)
        if (z && a - z[1] < 70) z[1] = Math.max(z[1], b); else h.push([a, b])
      }
      this.voice.push({ t, k, ok })
      this.last = { t, k, ok }
    }
    const old = (this.last?.t ?? p[p.length - 2]) - PAST - 1500
    if (this.voice.length > 900) this.voice = this.voice.filter(v => v.t > old)
  }

  draw(t, dt) {
    if (!this.w && !this.resize()) return
    const { g, w, h, k, col } = this, now = w * 0.3, px = (now / PAST)
    const [lo, hi] = this.range(t), ease = 1 - Math.exp(-dt * 3)
    this.lo += (lo - this.lo) * ease
    this.hi += (hi - this.hi) * ease
    const X = time => now + (time - t) * (time < t ? px : (w - now) / AHEAD), step = h / (this.hi - this.lo), Y = key => h - (key - this.lo) * step
    g.setTransform(k, 0, 0, k, 0, 0)
    g.clearRect(0, 0, w, h)
    g.strokeStyle = col.grid
    g.lineWidth = 1
    g.beginPath()
    for (let i = 1; i < 6; i++) { const y = Math.round(h * i / 6) + 0.5; g.moveTo(0, y); g.lineTo(w, y) }
    g.stroke()

    const th = clamp(step * 1.5, 9, h * 0.12), r = th / 2
    const bar = (a, b, y, c) => { g.fillStyle = c; g.beginPath(); g.roundRect(a, y - r, Math.max(th, b - a), th, r); g.fill() }
    const seen = []
    for (let i = this.firstNear(t - PAST - 400); i < this.notes.length; i++) { const n = this.notes[i]; if (n.s > t + AHEAD) break; seen.push(n) }
    // a thin line joins the bars, as on the approved picture
    g.strokeStyle = col.edge
    g.globalAlpha = 0.45
    g.lineWidth = 2
    g.beginPath()
    for (let i = 1; i < seen.length; i++) { const a = seen[i - 1], b = seen[i]; if (b.s - a.e > 900) continue; const x0 = X(a.e), x1 = X(b.s), y0 = Y(a.k), y1 = Y(b.k), m = (x0 + x1) / 2; g.moveTo(x0, y0); g.bezierCurveTo(m, y0, m, y1, x1, y1) }
    g.stroke()
    g.globalAlpha = 1
    for (const n of seen) {
      const a = X(n.s) + 1, b = X(n.e) - 1, y = Y(n.k)
      g.fillStyle = col.edge
      g.beginPath()
      g.roundRect(a - 2, y - r - 2, Math.max(th, b - a) + 4, th + 4, r + 2)
      g.fill()
      if (n.e <= t) bar(a, b, y, col.past)
      else if (n.s >= t) bar(a, b, y, col.next)
      else { bar(a, b, y, col.next); g.save(); g.beginPath(); g.rect(0, 0, now, h); g.clip(); bar(a, b, y, col.past); g.restore() }
      if (n.hits.length) {
        g.save()
        g.beginPath()
        g.roundRect(a, y - r, Math.max(th, b - a), th, r)
        g.clip()
        g.fillStyle = col.hit
        for (const z of n.hits) g.fillRect(X(z[0]), y - r, Math.max(2, X(z[1]) - X(z[0])), th)
        g.restore()
      }
    }

    // the voice
    const path = () => { g.beginPath(); let pen = false, before = 0; for (const v of this.voice) { if (v.t < t - PAST - 100 || v.t > t + 30) { pen = false; continue } if (Number.isNaN(v.k) || v.t - before > 70) pen = false; before = v.t; if (Number.isNaN(v.k)) continue; const x = X(v.t), y = clamp(Y(v.k), 3, h - 3); if (pen) g.lineTo(x, y); else { g.moveTo(x, y); pen = true } } g.stroke() }
    g.lineJoin = g.lineCap = 'round'
    g.strokeStyle = col.voice
    g.globalAlpha = 0.28
    g.lineWidth = 9
    path()
    g.globalAlpha = 1
    g.lineWidth = 3
    path()

    // where we are
    g.strokeStyle = col.now
    g.lineWidth = 2
    g.beginPath()
    g.moveTo(now, 0)
    g.lineTo(now, h)
    g.stroke()
    const v = this.last
    const live = v && Math.abs(t - v.t) < 260
    const y = live ? clamp(Y(v.k), 6, h - 6) : 7
    if (live && v.ok && Math.random() < 0.6) this.sparks.push({ x: now, y, vx: -40 - Math.random() * 120, vy: (Math.random() - 0.5) * 130, a: 1 })
    for (const s of this.sparks) { s.x += s.vx * dt; s.y += s.vy * dt; s.a -= dt * 2.2; if (s.a <= 0) continue; g.globalAlpha = s.a; g.fillStyle = col.hit; g.beginPath(); g.arc(s.x, s.y, 2.6, 0, 7); g.fill() }
    this.sparks = this.sparks.filter(s => s.a > 0)
    g.globalAlpha = 1
    g.fillStyle = live && v.ok ? col.hit : col.now
    g.beginPath()
    g.arc(now, y, live ? 8 : 6, 0, 7)
    g.fill()
    g.strokeStyle = '#fff'
    g.lineWidth = 2.5
    g.stroke()
    this.mark = { x: now, y, live }
  }
}
