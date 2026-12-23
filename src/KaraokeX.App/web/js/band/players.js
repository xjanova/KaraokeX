// How each instrument is played. Everything follows from the time in the song, so jumping, pausing and slow
// playing need no special care: hands are where the notes want them.
import { T, V, Puppet, clamp, lerp, smooth, hash } from './build.js'
import { Person, aim, LIPS, lookOf, STAR } from './person.js'
import * as gear from './gear.js'
import { before, together, phrases, twoHands } from './parts.js'
import { fingers, TUNING, BASS } from '../guitar.js'

const M = new T.Matrix4(), e3 = new T.Euler(), TAU = Math.PI * 2
const at = (m, x, y, z) => V(x, y, z).applyMatrix4(m), dir = (m, x, y, z) => V(x, y, z).transformDirection(m)
const place = (m, x, y, z, a = 0, b = 0, c = 0) => m.multiply(M.makeRotationFromEuler(e3.set(a, b, c)).setPosition(x, y, z))
const ring = (since, v = 1, fade = 130) => since < 0 || since > fade * 6 ? 0 : Math.exp(-since / fade) * v

export class Player {
  constructor(kind, index, material) {
    this.kind = kind
    this.index = index
    this.does = KINDS[kind]
    this.group = new T.Group()
    this.person = new Person(kind === 'singer' ? STAR : { ...lookOf(index), ...(this.does.look ?? {}) }, material)
    const g = this.does.gear(index)
    this.gear = new Puppet(g.geometry, g.joints, material)
    this.group.add(this.person.mesh, this.gear.mesh)
    this.soft = {}
    this.offset = hash(index + 3)
    this.set([])
  }
  set(notes) {
    this.ev = together(notes)
    this.ph = phrases(this.ev)
    this.soft = {}
    this.does.plan?.(this, notes)
  }
  /** Follows a value smoothly. */
  ease(name, to, rate, dt) { const h = this.soft[name] ?? to; return this.soft[name] = lerp(h, to, 1 - Math.exp(-rate * dt)) }
  /** 1 while a phrase lasts, rising before it and falling after it. */
  ready(t, lead = 700, tail = 900) {
    const i = before(this.ph, t + lead), p = this.ph[i]
    return p ? Math.min(smooth(p.t - lead, p.t - 120, t), 1 - smooth(p.end + tail - 300, p.end + tail + 300, t)) : 0
  }
  /** The event sounding or last heard, the next one, and how fresh it is. */
  now(t, a = this.ev) { const i = before(a, t), e = a[i], n = a[i + 1]; return { i, e, n, on: !!e && t < e.t + e.d + 40, hit: e ? ring(t - e.t, 0.35 + e.v / 200) : 0 } }

  /** Standing and moving with the beat. */
  stand(c, { groove = 1, z = 0, face = 0, down = 0, lean = 0, apart = 0.125 } = {}) {
    const p = this.person, f = c.phase + (c.live ? 0 : this.offset), g = groove * (c.live ? 1 : 0.35)
    const dip = 0.5 - 0.5 * Math.cos(TAU * f), way = Math.sin(Math.PI * f), look = Math.sin(c.clock * 0.31 + this.offset * 9) * 0.22
    p.body([way * 0.016 * g, 0.782 - dip * 0.017 * g - down, z], [lean * 0.4, way * 0.05 * g, 0], [lean + dip * 0.03 * g, -way * 0.05 * g, way * 0.025 * g], [face + dip * 0.07 * g - lean * 0.6 + 0.02, look * (1 - Math.abs(face)), -way * 0.05 * g])
    p.leg(1, apart, z + 0.05, 0, 0.3)
    p.leg(-1, -apart, z - 0.02, 0, -0.3, dip * 0.28 * g)
  }
  update(c) {
    this.does.play(this, c)
    this.person.face(c.clock, this.mouth ?? 0)
  }
  dispose() { this.person.dispose(); this.gear.dispose(); this.group.removeFromParent() }
}

// ---------------------------------------------------------------- striking: drums, congas, ranad
/** Where the tip of a hand's stick is. Lands exactly on the note. */
function swing(events, t, spot, rest) {
  const i = before(events, t), e = events[i], n = events[i + 1], R = V(...rest)
  const go = (A, B, u, high) => { const k = smooth(0.08, 0.92, u), h = Math.sin(Math.PI * clamp(u) ** 1.35) * high; return { p: A.lerp(B, k).add(V(0, h, 0)), lift: h } }
  const high = (gap, v) => Math.min(0.2, 0.035 + gap * 0.0004) * (0.55 + v / 200)
  if (e && n && n.t - e.t <= 950) return go(V(...spot(e)), V(...spot(n)), (t - e.t) / (n.t - e.t), high(n.t - e.t, n.v))
  if (n && t > n.t - 450) return go(R, V(...spot(n)), (t - n.t + 450) / 450, high(450, n.v))
  if (e && t < e.t + 450) return go(V(...spot(e)), R, (t - e.t) / 450, 0.08)
  return { p: R, lift: 0 }
}
function stickArm(pl, s, bone, hit) {
  const p = pl.person, sh = at(p.chest, s * 0.2, 0.05, 0), d = hit.p.clone().sub(sh)
  d.y = 0
  d.normalize()
  d.x -= s * 0.22
  d.y = -0.3 + hit.lift * 3.2
  d.normalize()
  aim(pl.gear.m[bone], hit.p, d, V(0, 1, 0.2))
  p.arm(s, hit.p.clone().addScaledVector(d, -0.345).add(V(0, 0.012, 0)), d, V(-s * 0.35, -1, 0), 0.95)
}
function byName(notes, key = 'on') { const o = {}; for (const n of notes) (o[n[key]] ??= []).push(n); return o }
const latest = (a, t) => { const e = a?.[before(a, t)]; return e ? { since: t - e.t, v: e.v / 127, e } : { since: 1e9, v: 0 } }

const colours = ['#c8262f', '#1f6fb5', '#e08a1e', '#1f8a5b', '#7b3fb0', '#f3ead8']
const strung = kind => ({
  gear: i => gear.guitar(kind, colours[(i * 2 + (kind === 'bass' ? 1 : 0)) % colours.length]),
  plan(pl, notes) {
    const at = gear.NECK[kind], own = notes.length ? fingers(notes, kind === 'bass' ? BASS : TUNING) : []
    pl.ev = together(own).map((g, i) => {
      const held = g.all.filter(n => n.fret > 0), fret = held.length ? held.reduce((a, n) => a + n.fret, 0) / held.length : Math.max(1, g.all[0].at)
      return { ...g, x: at.bridge + (at.nut - at.bridge) * 2 ** (-(Math.min(15, fret) - 0.4) / 12), s: g.all.reduce((a, n) => a + n.string, 0) / g.all.length, way: i % 2 ? 1 : -1, wide: g.all.length > 2 ? 0.052 : 0.014 }
    })
    pl.ph = phrases(pl.ev)
  },
  play(pl, c) {
    const { e, n, hit } = pl.now(c.t), up = pl.ready(c.t), p = pl.person, bass = kind === 'bass'
    pl.stand(c, { lean: 0.03, face: 0.1 * up, groove: bass ? 1.15 : 1 })
    const G = place(pl.gear.m[0].copy(p.chest), -0.06, bass ? -0.03 : 0.01, 0.165, -0.12, -0.12, bass ? 0.34 : 0.3)
    pl.gear.m[1].copy(G)
    pl.gear.glow(1, hit)
    // left hand: slides to the next fret just before the note
    const a = e ?? n, k = e && n ? smooth(n.t - Math.min(170, (n.t - e.t) * 0.7), n.t - 8, c.t) : 0
    const x = a ? pl.ease('x', lerp(a.x, (n ?? a).x, k), 40, c.dt) : 0.36, press = 0.5 + 0.35 * Math.max(hit, up * 0.5) - Math.sin(Math.PI * k) * 0.25
    p.arm(1, at(G, x + 0.012, -0.075, -0.004), dir(G, -0.12, 1, 0.42), dir(G, 0, 0.35, -1), press, V(0.6, -0.8, 0.1))
    // right hand: every note is a stroke across the strings, down and up in turn
    const w = e ? e.way * e.wide * (2 * smooth(e.t - 25, e.t + 75, c.t) - 1) : 0, line = e ? (2.5 - e.s) * 0.006 : 0
    const ahead = n && (!e || n.t - c.t < 25) ? n.way * n.wide * (2 * smooth(n.t - 25, n.t + 75, c.t) - 1) : w
    const y = pl.ease('y', ahead + line, 45, c.dt) * (0.3 + 0.7 * up), px = kind === 'acoustic' ? 0.03 : 0.02
    const F = dir(G, 0.86, -0.5, -0.1)
    p.arm(-1, at(G, px, y, 0.06).addScaledVector(F, -0.115), F, dir(G, 0.1, 0, -1), 0.55, V(-1, -0.15, 0.1))
  },
})

const wind = (make, o) => ({
  gear: make,
  play(pl, c) {
    const { e, on, hit } = pl.now(c.t), up = pl.ready(c.t), p = pl.person, m = pl.gear.m, loud = on ? 0.6 + hit * 0.4 : 0
    const sway = pl.ease('sway', on ? Math.sin(c.phase * Math.PI / 2) : 0, 5, c.dt), blow = pl.ease('blow', loud, 12, c.dt)
    pl.stand(c, { lean: -0.05 * up * blow, face: up > 0.5 ? -0.02 : 0.05, groove: 1 - 0.4 * up })
    const [rx, ry, rz, ra] = o.rest, [ua, ub = 0] = o.up
    const G = place(m[0].copy(p.chest), lerp(rx, LIPS[0], up), lerp(ry, LIPS[1], up), lerp(rz, LIPS[2] + (o.out ?? 0), up), lerp(ra, ua - blow * (o.lift ?? 0.12), up), ub * up + sway * 0.12, sway * 0.05)
    for (let i = 1; i < m.length; i++) m[i].copy(G)
    pl.gear.glow(1, hit * 0.8)
    o.hands(pl, c, G, e, on, hit)
    pl.mouth = 0
  },
})
/** Valves and keys go down in a pattern that belongs to the pitch. */
function press(pl, first, count, e, on, by) { for (let i = 0; i < count; i++) if (e && on && (e.top * 5 + 3) >> i & 1) pl.gear.m[first + i].multiply(M.makeTranslation(...by)) }

const KINDS = {
  guitar: strung('guitar'), acoustic: strung('acoustic'), bass: strung('bass'),

  keys: {
    gear: i => gear.keyboard(['#b51f2b', '#20242e', '#1d4f7d'][i % 3]),
    plan(pl, notes) {
      const place = k => { while (k < gear.KEY0) k += 12; while (k >= gear.KEY0 + gear.KEYS) k -= 12; return k - gear.KEY0 }
      pl.on = notes.map(n => ({ t: n.t, d: n.d, v: n.v, key: place(n.k) }))
      pl.long = Math.min(12000, pl.on.reduce((a, n) => Math.max(a, n.d), 0))
      const L = [], R = []
      for (const g of together(pl.on.map(n => ({ ...n, k: n.key })))) {
        const a = g.all.sort((x, y) => x.k - y.k)
        let cut = a[a.length >> 1].k < 21 ? a.length : 0
        if (a[a.length - 1].k - a[0].k > 13) { let wide = 0; for (let i = 1; i < a.length; i++) if (a[i].k - a[i - 1].k > wide) { wide = a[i].k - a[i - 1].k; cut = i } }
        for (const [set, to] of [[a.slice(0, cut), L], [a.slice(cut), R]]) if (set.length) to.push({ t: g.t, d: g.d, v: g.v, x: (gear.keyX[set[0].k] + gear.keyX[set[set.length - 1].k]) / 2 })
      }
      pl.hands = { 1: L, '-1': R }
    },
    play(pl, c) {
      const up = pl.ready(c.t), p = pl.person, m = pl.gear.m
      pl.stand(c, { lean: 0.09 + 0.05 * up, face: 0.18 * up, groove: 0.9 })
      const down = pl.down ??= new Float32Array(gear.KEYS)
      down.fill(0)
      for (let i = before(pl.on, c.t); i >= 0 && c.t - pl.on[i].t < pl.long; i--) { const n = pl.on[i]; if (c.t < n.t + n.d) down[n.key] = Math.max(down[n.key], 0.35 + ring(c.t - n.t, 0.65, 220)) }
      for (let i = 0; i < gear.KEYS; i++) { m[i + 1].makeRotationX(down[i] ? -0.07 : 0).setPosition(gear.keyX[i], 0.955, 0.42); pl.gear.glow(i + 1, down[i]) }
      const x = {}, low = {}
      for (const s of [1, -1]) {
        const { e, n, on } = pl.now(c.t, pl.hands[s]), a = e ?? n, k = e && n ? smooth(n.t - Math.min(230, (n.t - e.t) * 0.75), n.t - 10, c.t) : 0
        x[s] = pl.ease('x' + s, a ? lerp(a.x, (n ?? a).x, k) : s * 0.15, 30, c.dt)
        const tap = n ? smooth(n.t - 90, n.t - 40, c.t) * (1 - smooth(n.t - 40, n.t, c.t)) : 0
        low[s] = (on ? -0.01 : 0.006) + tap * 0.022 + Math.sin(Math.PI * k) * 0.018
      }
      if (x[1] - x[-1] < 0.13) { const mid = (x[1] + x[-1]) / 2; x[1] = mid + 0.065; x[-1] = mid - 0.065 }
      for (const s of [1, -1]) p.arm(s, V(x[s] + s * 0.012, 1.022 + low[s], 0.225), V(-s * 0.1, -0.22, 1), V(0, -1, -0.22), 0.3 - low[s] * 6, V(s * 0.9, -0.6, -0.4))
    },
  },

  drums: {
    gear: i => gear.kit('#a3171f'), look: { coat: '#23222c', hat: '', glasses: true, style: 'curl' },
    plan(pl, notes) {
      pl.of = byName(notes)
      const spot = pl.spot = e => gear.KITAT[e.on === 'pedal' ? 'hat' : e.on]
      pl.hands = twoHands(notes.filter(n => n.on !== 'kick' && n.on !== 'pedal'), spot)
      pl.hatOpen = notes.filter(n => n.on === 'hat' || n.on === 'open' || n.on === 'pedal')
    },
    play(pl, c) {
      const p = pl.person, m = pl.gear.m, t = c.t, dip = 0.5 - 0.5 * Math.cos(TAU * c.phase), g = c.live ? 1 : 0.3
      const L = swing(pl.hands[1], t, pl.spot, [0.2, 0.72, -0.16]), R = swing(pl.hands['-1'], t, pl.spot, [-0.02, 0.74, -0.16])
      p.body([0, 0.49 - dip * 0.006 * g, -0.58], [0, 0, 0], [0.1 + dip * 0.05 * g, (L.p.x + R.p.x) * -0.25, 0], [dip * 0.12 * g - 0.05, (L.p.x + R.p.x) * 0.5, Math.sin(Math.PI * c.phase) * 0.06 * g])
      stickArm(pl, 1, gear.STICK[1], L)
      stickArm(pl, -1, gear.STICK['-1'], R)
      const kicks = pl.of.kick ?? [], kick = latest(kicks, t), next = kicks[before(kicks, t) + 1]
      const wind = next ? smooth(next.t - 170, next.t - 60, t) * (1 - smooth(next.t - 60, next.t, t)) : 0
      p.leg(-1, -0.1, -0.2, wind * 0.05, -0.1, 0.12 + wind * 0.3)
      const hat = latest(pl.hatOpen, t), open = hat.e?.on === 'open' ? 1 : 0, gap = pl.ease('hat', open, 30, c.dt)
      p.leg(1, 0.38, -0.2, 0.015 * gap, 0.35, 0.1 + gap * 0.22)
      for (const n in gear.KIT) {
        const b = gear.KIT[n], h = n === 'hat' ? hat : latest(pl.of[n], t), [x, y, z] = gear.KITAT[n], cymbal = b === 3 || b > 6
        const a = cymbal ? ring(h.since, h.v, b === 3 ? 90 : 420) : 0, s = 1 + (cymbal ? 0 : ring(h.since, h.v, 60) * 0.022)
        m[b].makeRotationFromEuler(e3.set(Math.sin(h.since * 0.021) * a * (b === 3 ? 0.05 : 0.24), 0, Math.cos(h.since * 0.017) * a * (b === 3 ? 0.04 : 0.17))).scale(V(s, s, s)).setPosition(x, y + (b === 3 ? gap * 0.022 - 0.012 : 0), z)
        pl.gear.glow(b, ring(h.since, h.v * (cymbal ? 0.5 : 0.22), 110))
      }
      m[13].makeRotationX(lerp(0.42 - wind * 0.35, 0, ring(kick.since, 1, 80))).setPosition(-0.1, 0.05, -0.2)
      pl.mouth = latest(pl.of.crash, t).since < 350 ? 0.7 : 0
    },
  },

  perc: {
    gear: () => gear.percussion('#d8452a'),
    plan(pl, notes) { pl.of = byName(notes); pl.spot = e => gear.PERCAT[e.on]; pl.hands = twoHands(notes, pl.spot) },
    play(pl, c) {
      const p = pl.person, m = pl.gear.m
      pl.stand(c, { lean: 0.1, face: 0.12, groove: 1.2 })
      for (const s of [1, -1]) {
        const a = pl.hands[s], h = swing(a, c.t, pl.spot, [s * 0.16, 0.98, 0.28]), i = before(a, c.t), soon = a[i + 1]?.t - c.t < 500 ? a[i + 1] : a[i]
        const shake = s < 0 && soon?.on === 'shaker' && Math.abs(soon.t - c.t) < 900, d = h.p.clone().sub(at(p.chest, s * 0.2, 0.1, 0))
        d.y = 0
        d.normalize().y = shake ? 0.5 : -0.25 + h.lift * 3
        d.normalize()
        p.arm(s, h.p.clone().addScaledVector(d, -0.135).add(V(0, 0.022, 0)), d, V(-s * 0.2, -1, 0), shake ? 1 : 0.12)
        if (s < 0) { if (shake) m[9].copy(p.m[11]); else m[9].makeScale(0.0001, 0.0001, 0.0001) }
      }
      for (const n in gear.PERC) {
        if (n === 'shaker') continue
        const h = latest(pl.of[n], c.t), b = gear.PERC[n], hang = b > 4 ? ring(h.since, h.v, 300) * 0.3 * Math.sin(h.since * 0.03) : 0
        m[b].makeRotationZ(hang).setPosition(...gear.PERCAT[n])
        pl.gear.glow(b, ring(h.since, h.v * 0.3, 110))
      }
    },
  },

  mallet: {
    gear: () => gear.ranad(),
    plan(pl, notes) {
      const own = notes.map(n => { let k = n.k; while (k < gear.BAR0) k += 12; while (k >= gear.BAR0 + gear.BARS) k -= 12; return { t: n.t, d: n.d, v: n.v, k: k - gear.BAR0, on: k } })
      pl.spot = e => { const [x, y, z] = gear.barAt(e.k); return [x, y + 0.026, z - 0.02] }
      pl.hands = twoHands(own, pl.spot)
      pl.bars = byName(own, 'k')
    },
    play(pl, c) {
      pl.stand(c, { lean: 0.13, face: 0.15, groove: 0.7 })
      const L = swing(pl.hands[1], c.t, pl.spot, [0.14, 0.98, 0.33]), R = swing(pl.hands['-1'], c.t, pl.spot, [-0.14, 0.98, 0.33])
      stickArm(pl, 1, gear.BARS + 1, L)
      stickArm(pl, -1, gear.BARS + 2, R)
      for (let i = 0; i < gear.BARS; i++) { const h = latest(pl.bars[i], c.t), [x, y, z] = gear.barAt(i), r = ring(h.since, h.v, 170); pl.gear.m[i + 1].makeTranslation(x, y - r * 0.006, z); pl.gear.glow(i + 1, r * 0.9) }
    },
  },

  violin: {
    gear: () => gear.violin(),
    play(pl, c) {
      const { i, e, n, on, hit } = pl.now(c.t), up = pl.ready(c.t), p = pl.person
      pl.stand(c, { groove: 0.7, face: 0.05 })
      p.head.multiply(M.makeRotationFromEuler(e3.set(0.05 * up, 0.25 * up, -0.16 * up)))
      const N = V(lerp(0.5, 0.62, up), lerp(-0.6, -0.02, up), 0.78).normalize(), U = V(-0.22, 1, lerp(0.7, 0.05, up))
      U.addScaledVector(N, -U.dot(N)).normalize()
      const G = pl.gear.m[0].makeBasis(V().crossVectors(N, U), N, U).setPosition(lerp(0.12, 0.13, up), lerp(0.2, 0.365, up), lerp(0.2, 0.19, up)).premultiply(p.chest)
      const k = e && n ? smooth(n.t - Math.min(140, (n.t - e.t) * 0.7), n.t, c.t) : 0, y = q => 0.275 - ((q?.top ?? 60) % 7) * 0.017
      const shake = on && c.t - e.t > 260 ? Math.sin(c.clock * 36) * 0.0035 : 0
      const h = pl.ease('neck', lerp(y(e ?? n), y(n ?? e), k), 30, c.dt) + shake
      p.arm(1, at(G, -0.045, h, -0.062), dir(G, 0.42, 0, 1), dir(G, 1, 0, -0.3), 0.55, V(0.3, -1, 0.2))
      // the bow turns with every note
      const end = e ? Math.min(n?.t ?? 1e9, e.t + e.d + 60) : 1, u = e ? clamp((c.t - e.t) / Math.max(60, end - e.t)) : 0.5, far = e ? Math.min(1, 0.3 + (end - e.t) / 700) : 0
      const s = pl.ease('bow', 0.25 + (i % 2 ? 1 : -1) * 0.14 * far * (2 * u - 1), 24, c.dt), off = (1 - up) * 0.06
      const X = dir(G, 1, 0, 0), H = at(G, 0, 0.03, 0.036 + off).addScaledVector(X, s)
      aim(pl.gear.m[1], H, X.clone().negate(), dir(G, 0, 0, 1))
      const F = dir(G, -0.55, 0.15, -0.75)
      p.arm(-1, H.clone().addScaledVector(F, -0.095), F, dir(G, -0.75, 0, 0.35).negate().add(V(0.6, -0.8, 0)), 0.65, V(-0.9, -0.35, 0))
      pl.gear.glow(1, on ? hit * 0.5 : 0)
    },
  },

  trumpet: wind(() => gear.trumpet(), { rest: [-0.05, 0.12, 0.17, 0.75], up: [0.02], lift: 0.14, hands(pl, c, G, e, on) {
    press(pl, 2, 3, e, on, [0, -0.014, 0])
    pl.person.arm(-1, at(G, -0.045, -0.02, 0.105), dir(G, 0.25, 0.32, 1), dir(G, 1, -0.45, 0), 0.6)
    pl.person.arm(1, at(G, 0.045, -0.055, 0.105), dir(G, -0.1, 0.05, 1), dir(G, -1, 0, 0), 0.8)
  } }),
  trombone: wind(() => gear.trombone(), { rest: [-0.03, 0.12, 0.17, 0.7], up: [0.08], lift: 0.12, hands(pl, c, G, e) {
    const s = pl.ease('slide', e ? ((e.top * 5) % 7) / 6 * 0.15 : 0, 16, c.dt)
    pl.gear.m[1].multiply(M.makeTranslation(0, 0, s))
    pl.person.arm(-1, at(G, -0.045, -0.035, 0.08 + s), dir(G, 0.25, 0, 1), dir(G, 1, 0, 0), 0.7)
    pl.person.arm(1, at(G, 0.045, -0.05, 0.0), dir(G, -0.1, 0.3, 1), dir(G, -1, 0, 0), 0.8)
  } }),
  sax: wind(() => gear.sax(), { rest: [0, 0.36, 0.13, 0.1], up: [0.05], lift: 0.3, hands(pl, c, G, e, on) {
    press(pl, 2, 4, e, on, [0, 0, -0.004])
    const f = on ? 0.62 : 0.5
    pl.person.arm(1, at(G, 0.06, -0.165, 0.075), dir(G, -0.35, 0.25, 1), dir(G, -1, 0, -0.3), f)
    pl.person.arm(-1, at(G, -0.065, -0.335, 0.085), dir(G, 0.35, 0.15, 1), dir(G, 1, 0, -0.3), f, V(-0.8, -0.3, -0.5))
  } }),
  clarinet: wind(() => gear.clarinet(), { rest: [0, 0.3, 0.15, 1.15], up: [0.85], lift: 0.22, hands(pl, c, G, e, on) {
    press(pl, 2, 4, e, on, [0, -0.004, 0])
    pl.person.arm(1, at(G, 0.06, -0.055, 0.15), dir(G, -0.55, 0.8, 0.45), dir(G, -0.8, -0.6, 0), 0.6)
    pl.person.arm(-1, at(G, -0.06, -0.055, 0.29), dir(G, 0.55, 0.8, 0.45), dir(G, 0.8, -0.6, 0), 0.6)
  } }),
  flute: wind(() => gear.flute(), { rest: [0.1, 0.14, 0.2, 0], up: [0.05], lift: 0.1, hands(pl, c, G, e, on) {
    press(pl, 2, 4, e, on, [0, -0.003, 0])
    pl.person.arm(1, at(G, -0.14, -0.045, 0.085), dir(G, -0.35, 0.65, -0.55), dir(G, 0, -0.6, -1), 0.55, V(0.4, -0.7, 0.5))
    pl.person.arm(-1, at(G, -0.36, -0.075, -0.03), dir(G, 0.15, 0.6, 0.75), dir(G, 0, -0.7, 0.6), 0.5)
  } }),

  accordion: {
    gear: i => gear.accordion(colours[i % 4]),
    play(pl, c) {
      const { e, n, on, hit } = pl.now(c.t), up = pl.ready(c.t), p = pl.person, m = pl.gear.m
      pl.stand(c, { groove: 1, face: 0.06 })
      const wide = pl.ease('wide', 0.015 + up * (0.02 + 0.13 * (0.5 - 0.5 * Math.cos(c.phase * Math.PI / 2))), 9, c.dt)
      const G = place(m[0].copy(p.chest), -wide * 0.35, 0.05, 0.2, 0.04, 0, 0.03)
      place(m[1].copy(G), wide, 0, 0, 0, 0, -wide * 0.7)
      const key = q => ((q?.top ?? 67) * 7 / 12 | 0) % 14
      for (let i = 0; i < 14; i++) { const down = on && e.all.some(q => key({ top: q.k }) === i); place(m[2 + i].copy(G), -0.158, 0.148 - i * 0.0228, down ? 0.075 : 0.08); pl.gear.glow(2 + i, down ? 0.3 + hit * 0.7 : 0) }
      const y = pl.ease('y', e || n ? 0.148 - key(e ?? n) * 0.0228 : 0, 22, c.dt)
      p.arm(-1, at(G, -0.265, y * 0.75 - 0.02, 0.108), dir(G, 1, 0.12, 0), dir(G, 0, 0, -1), on ? 0.42 : 0.3, V(-0.8, -0.7, -0.1))
      p.arm(1, at(m[1], 0.185, 0, 0.0), dir(m[1], -0.15, 0.1, 1), dir(m[1], -1, 0, 0), 0.5, V(0.9, -0.5, -0.3))
    },
  },

  choir: {
    gear: () => gear.microphone('#c7ccd6'), look: { style: 'long', glasses: false, hat: '' },
    play(pl, c) {
      const { on, hit } = pl.now(c.t)
      pl.stand(c, { groove: 1.3, face: -0.02 })
      hold(pl, c, 0.95)
      const s = Math.sin(c.phase * Math.PI)
      pl.person.arm(1, at(pl.person.chest, 0.3 + s * 0.05, 0.03, 0.17), V(0.15, 0.4, 1), V(-0.7, 0, -0.2), 0.3 + hit * 0.2)
      pl.mouth = pl.ease('mouth', on ? 0.75 : 0, 16, c.dt)
    },
  },

  singer: {
    gear: () => gear.microphone('#f0bd4a'),
    play(pl, c) {
      const p = pl.person, up = pl.ease('up', c.singing ? 1 : 0, 5, c.dt), cheer = pl.ease('cheer', c.cheer, 6, c.dt)
      pl.stand(c, { groove: 1.25, face: -0.05 * up, lean: -0.03 * up + 0.25 * c.bow })
      hold(pl, c, 0.25 + up * 0.75)
      // the free hand tells the story: low, out to the crowd, up on long notes
      const w = Math.sin(c.phase * Math.PI / 4), out = up * (0.5 + 0.5 * Math.sin(c.phase * Math.PI / 8 + 1)), high = Math.max(cheer, pl.ease('high', c.long, 3, c.dt) * up)
      const H = V(0.33, -0.02, 0.1).lerp(V(0.44, 0.2, 0.3 + w * 0.05), out).lerp(V(0.3 + (cheer > 0.05 ? Math.sin(c.clock * 9) * 0.08 : 0), 0.68, 0.12), high)
      p.arm(1, at(p.chest, H.x, H.y, H.z), V(0.35, lerp(-0.8, 1, Math.max(high, out * 0.55)), 0.55), V(-0.3, high > 0.5 ? 0 : 0.6, 1), 0.15)
      pl.mouth = pl.ease('mouth', c.voice, 22, c.dt)
    },
  },
}
/** The microphone in the right hand, at the lips when k is 1. */
function hold(pl, c, k) {
  const p = pl.person, lips = at(p.head, 0, 0.09, 0.155), low = at(p.chest, -0.16, 0.12, 0.24), d = V(0.42, 0.62, -0.62).normalize()
  const head = low.lerp(lips.add(V(-0.02, -0.03, 0.035)), k)
  aim(pl.gear.m[0], head.clone().addScaledVector(d, -0.045), d, V(0, 0, 1))
  p.arm(-1, head.clone().addScaledVector(d, -0.135).add(V(-0.035, -0.045, 0.01)), V(0.55, 0.75, 0.1), V(0.6, -0.1, -0.8), 0.95, V(-0.7, -0.8, 0))
}
