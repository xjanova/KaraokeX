// The live band: picks the musicians for a song, puts them on the stage, and draws them.
import { T, V, Builder, box, paint, clamp, lerp, smooth } from './build.js'
import { S, ui } from '../core.js'
import { lineup, before } from './parts.js'
import { Player } from './players.js'
import { Hall } from './hall.js'

const SPOT = { D: [0, -1.85, 0.55], a: [-1.5, 0.3, 0], b: [1.5, 0.3, 0], c: [-2.85, -0.25, 0], d: [2.85, -0.25, 0], e: [-2.0, -1.9, 0.3], f: [2.05, -1.9, 0.3], g: [-3.5, -1.8, 0.3], h: [3.5, -1.8, 0.3], i: [-4.15, 0.0, 0], j: [4.15, 0.0, 0] }
const LIKES = { drums: 'D', bass: 'bdafhj', guitar: 'acbeig', acoustic: 'cadbig', keys: 'eghfic', violin: 'gheifd', trumpet: 'fhdgej', trombone: 'hfdgje', sax: 'dfbhje', clarinet: 'hfdgec', flute: 'gehfci', accordion: 'dbcaji', perc: 'hjgifd', mallet: 'jihgcd', choir: 'fhgedj' }
const ORDER = ['drums', 'keys', 'perc', 'guitar', 'bass', 'accordion', 'sax', 'acoustic', 'trumpet', 'trombone', 'mallet', 'choir', 'violin', 'flute', 'clarinet']
const TURN = { keys: 0.75, perc: 0.25, mallet: 0.35, violin: 0.35, accordion: 0.2, trumpet: 0.35, trombone: 0.35, sax: 0.35 }
const LEAD = { guitar: 1.15, acoustic: 0.9, keys: 0.75, violin: 0.75, trumpet: 1.2, trombone: 1, sax: 1.5, clarinet: 1.3, flute: 1.3, accordion: 1.3, mallet: 1.1 }

export async function create(canvas) { const b = new Band(canvas); await b.warm(); return b }

class Band {
  constructor(canvas) {
    const r = this.renderer = new T.WebGLRenderer({ canvas, alpha: true, antialias: true, powerPreference: 'high-performance' })
    r.toneMapping = T.ACESFilmicToneMapping
    r.toneMappingExposure = 1.12
    r.shadowMap.enabled = true
    r.shadowMap.type = T.PCFShadowMap
    r.setClearColor(0x0b0910, 0)
    this.scene = new T.Scene()
    this.camera = new T.PerspectiveCamera(30, 16 / 9, 0.5, 40)
    this.material = paint()
    this.pool = new Map()
    this.players = []
    this.shots = []
    this.voiceAt = -1e9
    this.voicePower = 0
    this.cheerAt = -1e9
    this.time = 0
    this.eye = V(0, 2.1, 11)
    this.aim = V(0, 0.95, 0)
    this.scale = 1
    this.slow = 0
    this.lights()
    this.hall = new Hall(this.scene)
    this.singer = new Player('singer', 0, this.material)
    this.scene.add(this.singer.group)
    this.look(ui('theme'))
    this.load(null)
    this.resize()
  }
  lights() {
    const s = this.scene, sun = this.sun = new T.DirectionalLight('#ffeed6', 2.5)
    s.add(this.sky = new T.HemisphereLight('#ffe9d2', '#8f6a72', 0.95))
    const fill = new T.DirectionalLight('#ffe2c8', 0.75) // from the front and below, so that faces under a hat stay friendly
    fill.position.set(2, 0.6, 9)
    s.add(fill)
    sun.position.set(-3.2, 7.5, 7)
    sun.target.position.set(0, 0.4, -0.6)
    sun.castShadow = true
    Object.assign(sun.shadow.camera, { left: -5.8, right: 5.8, top: 3.6, bottom: -3.4, near: 2, far: 18 })
    sun.shadow.normalBias = 0.02
    sun.shadow.bias = -0.0006
    s.add(sun, sun.target)
    this.rim = ['#ff9d4a', '#7fb4ff'].map((c, i) => { const l = new T.DirectionalLight(c, 1.6); l.position.set(i ? 5 : -5, 4, -5); s.add(l); return l })
    // something for metal to mirror: a few bright panels in a dark room
    const room = new T.Scene(), b = new Builder()
    b.add(box(12, 8, 12, 0.1), { color: '#3a2c38', glow: 0.5 })
    const env = new T.Mesh(b.build(false), paint({ side: T.BackSide })), panels = new Builder()
    for (const [x, y, z, w, h, c, g] of [[-4, 3, 3, 2.4, 1.2, '#fff2d8', 9], [4, 3, 2, 2.4, 1.2, '#ffd9a0', 7], [0, 3.6, -3, 5, 0.7, '#ffb060', 6], [0, 0.5, 5.5, 6, 0.6, '#ffe8c8', 3], [-5.5, 0, -2, 0.3, 3, '#6aa8ff', 4]]) panels.add(box(w, h, 0.2, 0.02), { at: [x, y, z], color: c, glow: g })
    room.add(env, new T.Mesh(panels.build(false), paint()))
    const gen = new T.PMREMGenerator(this.renderer)
    s.environment = gen.fromScene(room, 0.03).texture
    s.environmentIntensity = 0.55
    gen.dispose()
    room.traverse(o => { o.geometry?.dispose(); o.material?.dispose() })
  }
  async warm() { await this.renderer.compileAsync(this.scene, this.camera); this.draw() }

  // ---------------------------------------------------------------- the song
  load(song) {
    this.song = song
    this.key = S.state.key ?? 0
    const { players } = lineup(song, this.key, ui('quality') === 'low' ? 6 : 9)
    const used = new Map(), free = new Set(Object.keys(SPOT))
    this.players = players.map(p => {
      const n = used.get(p.kind) ?? 0, id = p.kind + n
      used.set(p.kind, n + 1)
      let pl = this.pool.get(id)
      if (!pl) this.pool.set(id, pl = new Player(p.kind, ORDER.indexOf(p.kind) + n * 5 + 1, this.material))
      pl.id = p.id
      pl.set(p.notes)
      return pl
    })
    for (const pl of this.pool.values()) if (!this.players.includes(pl)) pl.group.removeFromParent()
    for (const pl of [...this.players].sort((a, b) => ORDER.indexOf(a.kind) - ORDER.indexOf(b.kind))) {
      const spot = [...LIKES[pl.kind], ...'abefcdghij'].find(s => free.has(s))
      free.delete(spot)
      const [x, z, y] = SPOT[spot]
      pl.group.position.set(x, y, z)
      pl.group.rotation.y = pl.kind === 'drums' ? 0 : -Math.sign(x) * Math.max(TURN[pl.kind] ?? 0.12, Math.abs(x) * 0.1)
      this.scene.add(pl.group)
    }
    this.singer.group.position.set(0, 0, 1.15)
    const sung = song?.lines.filter(l => !l.n && l.t.length) ?? []
    this.lines = sung.map(l => ({ t: l.t[0], end: l.t[l.t.length - 1] }))
    this.tune = []
    for (let i = 0; song && i < song.melody.length; i += 3) this.tune.push({ t: song.melody[i], d: song.melody[i + 1] })
    this.plan()
  }
  /** Close-ups for the parts without singing: whoever leads the music then. */
  plan() {
    this.shots = []
    if (!this.song) return
    const gaps = []
    let from = 0
    for (const l of [...this.lines, { t: this.song.duration, end: 0 }]) { if (l.t - from > 6500) gaps.push([from + 700, l.t - 1300]); from = Math.max(from, l.end) }
    for (const [a, b] of gaps) {
      const parts = Math.max(1, Math.round((b - a) / 6500))
      let last = null
      for (let i = 0; i < parts; i++) {
        const t = lerp(a, b, i / parts), end = lerp(a, b, (i + 1) / parts)
        let best = null, top = 6
        for (const p of this.players) {
          const w = p.kind === 'drums' ? 0.12 : LEAD[p.kind] ?? 0, ev = p.kind === 'drums' ? p.of.snare ?? [] : p.ev
          const score = Math.min(40, before(ev, end) - before(ev, t)) * w * (p === last ? 0.45 : 1)
          if (score > top) { top = score; best = p }
        }
        if (best) this.shots.push({ t, end, who: last = best })
      }
    }
  }
  state() {
    if (this.song && this.key !== S.state.key) {
      this.key = S.state.key
      const { players } = lineup(this.song, this.key, ui('quality') === 'low' ? 6 : 9)
      for (const p of players) if (p.kind !== 'drums' && p.kind !== 'perc') this.players.find(x => x.id === p.id)?.set(p.notes)
    }
    if (S.state.phase === 'result' && this.phase !== 'result') this.cheerAt = this.time
    this.phase = S.state.phase
  }
  jumped() { for (const p of [...this.players, this.singer]) p.soft = {} }
  voice(m) { if (m.p?.length && m.p[m.p.length - 1] >= 0) { this.voiceAt = this.time; this.voicePower = clamp((m.db + 50) / 40, 0.3, 1) } }
  gift() { this.cheerAt = this.time }

  // ---------------------------------------------------------------- the picture
  look(theme) {
    this.theme = theme
    const full = theme === 'band', q = ui('quality'), many = q === 'low' ? 6 : 9
    this.hall.look(theme)
    const shade = q === 'low' ? 0 : q === 'high' ? 2048 : 1536
    this.sun.castShadow = shade > 0
    if (shade && this.sun.shadow.mapSize.x !== shade) { this.sun.shadow.mapSize.set(shade, shade); this.sun.shadow.map?.dispose(); this.sun.shadow.map = null }
    this.sky.intensity = theme === 'sea' ? 1.7 : full ? 0.8 : 1.05
    for (const [i, l] of this.rim.entries()) l.color.set(theme === 'neon' ? (i ? '#28d8ff' : '#ff4fd8') : i ? '#7fb4ff' : '#ff9d4a')
    if (this.many !== undefined && this.many !== many) this.load(this.song)
    this.many = many
    if (this.framed !== full) { this.framed = full; this.fit() }
    if (this.quality !== q) { this.quality = q; this.scale = 1; this.resize() }
  }
  resize() {
    const w = Math.max(2, innerWidth), h = Math.max(2, innerHeight), q = ui('quality')
    this.renderer.setPixelRatio(Math.min(devicePixelRatio, q === 'high' ? 2 : q === 'low' ? 1 : 1.5) * this.scale * (q === 'low' ? 0.85 : 1))
    this.renderer.setSize(w, h, false)
    this.camera.aspect = w / h
    this.fit()
  }
  fit() {
    const c = this.camera, full = this.theme === 'band', tall = c.aspect < 0.8, wide = tall ? 4.4 : full ? 4.5 : 5.15
    c.fov = 2 * Math.atan(Math.max(Math.tan(Math.PI / 12), wide / (11.6 * c.aspect))) * 180 / Math.PI
    const w = innerWidth, h = innerHeight
    c.setViewOffset(w, h, 0, h * (tall ? 0.06 : full ? 0.035 : 0), w, h)
  }
  /** Without pictures for a while the clock may have jumped; a slow graphics card gets fewer pixels. */
  govern(dt) {
    if (ui('quality') === 'high' || !S.state.playing || document.hidden) { this.slow = 0; return }
    this.slow = dt > 0.031 ? this.slow + dt : Math.max(0, this.slow - dt * 1.5)
    if (this.slow > 2.5 && this.scale > 0.55) { this.scale *= 0.82; this.slow = 0; this.resize() }
  }
  stop() { this.hall.display(null); for (const p of this.players) p.soft = {} }

  context(t, dt) {
    const song = this.song, live = !!song && S.state.playing, b = song?.beats, c = this.c ??= { bar: 0, n: 0 }
    Object.assign(c, { t: song ? t : -1e6, dt, clock: this.time, live, hit: 0, phase: this.time * 0.9 })
    if (b?.length) {
      let lo = 0, hi = b.length
      while (lo < hi) { const m = (lo + hi) >> 1; if (Math.abs(b[m]) <= t) lo = m + 1; else hi = m }
      const i = Math.max(0, lo - 1), from = Math.abs(b[i]), to = Math.abs(b[i + 1] ?? from + 500), since = t - from
      c.phase = i + clamp(since / Math.max(1, to - from))
      c.hit = live && since >= 0 ? Math.exp(-since / 170) : 0
      c.n = i
      c.bar = i / 4
    }
    const line = this.lines[before(this.lines, t + 500)], note = this.tune[before(this.tune, t)], on = note && t < note.t + note.d
    const heard = this.time - this.voiceAt < 0.16 ? 0.35 + this.voicePower * 0.55 : 0
    c.singing = live && !!line && t < line.end + 900
    c.voice = live ? Math.max(heard, on ? 0.3 + 0.45 * Math.exp(-(t - note.t) / 260) : 0) : heard
    c.long = on && note.d > 900 && t > note.t + 250 ? 1 : 0
    const since = this.time - this.cheerAt
    c.cheer = since < 2.6 ? Math.min(1, since * 4) * (1 - smooth(1.9, 2.6, since)) : 0
    c.bow = this.phase === 'result' ? smooth(2.8, 3.4, since) * (1 - smooth(4.6, 5.4, since)) : 0
    return c
  }
  shoot(c) {
    const full = this.theme === 'band', move = ui('camera') && full, eye = V(0, 2.15, 11.4), aim = V(0, 0.95, -0.2)
    let rate = 1.5
    if (move) {
      const a = c.clock * 0.13
      eye.x = Math.sin(a) * 1.5
      eye.y += Math.sin(a * 0.7) * 0.3
      const s = c.live && this.shots[before(this.shots, c.t)]
      if (s && c.t < s.end) {
        const g = s.who.group.position, side = Math.sin(a * 2 + g.x)
        eye.set(g.x * 0.72 + side * 0.9, g.y + 1.75, g.z + 5.6 + (this.camera.aspect < 1 ? 2.2 : 0))
        aim.set(g.x, g.y + 1.32, g.z)
      } else if (c.singing) eye.z -= 0.35 + Math.sin(a * 1.7) * 0.35
    } else rate = 4
    const k = 1 - Math.exp(-rate * c.dt)
    this.eye.lerp(eye, k)
    this.aim.lerp(aim, k)
    this.camera.position.copy(this.eye)
    this.camera.lookAt(this.aim)
  }
  frame(t, dt, panel) {
    this.time += dt
    this.govern(dt)
    const c = this.context(t, dt)
    this.hall.display(panel)
    this.hall.frame(c, dt, { lights: ui('lights'), crowd: ui('crowd') })
    const beat = ui('lights') ? c.hit : 0
    for (const l of this.rim) l.intensity = 1.5 + beat * 1.3 + c.cheer * 2
    this.shoot(c)
    for (const p of this.players) p.update(c)
    this.singer.update(c)
    this.draw()
  }
  draw() { this.renderer.render(this.scene, this.camera) }
}
