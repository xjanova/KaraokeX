// The place the band plays in: stage, screen, lamps and the people in front. In the other themes the band brings
// a small stage in the colours of the picture behind it.
import { T, V, Builder, box, rod, ball, paint, hash, lerp } from './build.js'

const PALETTE = [['#ff7a2b', '#ffd25a', '#c21f4a'], ['#22b8ff', '#8f6bff', '#0f3f9c'], ['#ff4fa3', '#ffb347', '#6a1fb0'], ['#2fe0a0', '#ffe066', '#0d6b74']].map(p => p.map(c => new T.Color(c)))
const HALF = Math.PI / 2
const DECK = {
  neon: { floor: ['#1b1746', '#211b52', '#17133c'], side: '#120f2e', edge: '#25d8ff', lamp: ['#ff45dd', '#25d8ff'], glow: 1.6, rough: 0.22 },
  fair: { floor: ['#a5623a', '#96552f', '#b06c42'], side: '#9a1420', edge: '#e9b949', lamp: ['#ffd98a'], glow: 0, rough: 0.4 },
  sea: { floor: ['#e8c894', '#dfbc84', '#f0d3a4'], side: '#fdfdfb', edge: '#ff6a5e', lamp: ['#ffd36b', '#7ee0c0'], glow: 0.35, rough: 0.6 },
}

const screenShader = {
  vertexShader: 'varying vec2 p; void main(){ p = position.xy; gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }',
  fragmentShader: `varying vec2 p; uniform float time, hit, live; uniform vec3 a, b, c;
  void main(){
    vec2 q = p - vec2(0.0, 0.1); float r = length(q), w = atan(q.y, q.x);
    float rays = smoothstep(-0.25, 0.25, sin(w * 16.0 + time * 0.35));
    float petal = abs(sin(w * 6.0 - time * 0.12)), edge = 0.75 + 0.42 * pow(petal, 0.6) + hit * 0.1;
    float flower = smoothstep(edge + 0.02, edge - 0.02, r), inner = smoothstep(0.5 + 0.18 * abs(sin(w * 8.0 + time * 0.2)) + 0.02, 0.48 + 0.18 * abs(sin(w * 8.0 + time * 0.2)), r);
    float rings = smoothstep(0.86, 1.0, sin(r * 9.0 - time * 1.6)) * smoothstep(0.9, 1.6, r);
    vec3 col = mix(c * 0.32, mix(c, a, 0.45) * 0.62, rays) * (1.15 - r * 0.17);
    col += b * rings * (0.18 + hit * 0.5);
    col = mix(col, mix(a, b, clamp(r - 0.2, 0.0, 1.0)) * (0.55 + hit * 0.35), flower);
    col = mix(col, b * (0.75 + hit * 0.5), inner * 0.85);
    vec2 g = abs(fract(p * 15.0) - 0.5); col *= 0.72 + 0.28 * smoothstep(0.5, 0.36, max(g.x, g.y));
    gl_FragColor = vec4(col * (0.35 + live * 0.65), 1.0);
    #include <tonemapping_fragment>
    #include <colorspace_fragment>
  }`,
}
const beamShader = {
  vertexShader: 'varying float d; varying float f; void main(){ vec4 v = modelViewMatrix * vec4(position, 1.0); d = uv.y; f = abs(dot(normalize(normalMatrix * normal), normalize(-v.xyz))); gl_Position = projectionMatrix * v; }',
  fragmentShader: 'varying float d; varying float f; uniform vec3 tint; uniform float power; void main(){ gl_FragColor = vec4(tint * pow(d, 1.7) * pow(f, 1.6) * power, 1.0); }',
}

export class Hall {
  constructor(scene) {
    this.scene = scene
    this.group = new T.Group()
    this.decks = {}
    scene.add(this.group)
    this.build()
    this.mix = PALETTE[0].map(c => c.clone())
  }
  build() {
    const b = new Builder(), wood = (x, y, z) => ['#4a2a1a', '#3f2416', '#553220'][Math.abs(Math.floor(x * 3.1)) % 3], gold = { color: '#d9a441', metal: 0.8, rough: 0.35 }
    for (let i = 0; i < 26; i++) b.add(box(0.498, 0.1, 6.2, 0.006, 1), { at: [(i - 12.5) * 0.5, -0.05, -0.75], color: wood(i * 0.37 + 0.1), rough: 0.34 })
    // risers: the drummer highest
    const riser = (x, z, w, d, h) => { b.add(box(w, h, d, 0.02), { at: [x, h / 2, z], color: '#2a1a24', rough: 0.5 }); b.add(box(w + 0.02, 0.035, 0.03, 0.01), { at: [x, h - 0.02, z + d / 2], ...gold }); b.add(box(w - 0.1, 0.03, 0.012, 0.005), { at: [x, h * 0.45, z + d / 2 + 0.005], color: '#ffb347', glow: 1.4 }) }
    riser(0, -2, 2.2, 1.9, 0.55); riser(-2.95, -1.95, 3.6, 1.5, 0.3); riser(2.95, -1.95, 3.6, 1.5, 0.3)
    // front edge with lamps
    b.add(box(13, 0.9, 0.12, 0.02), { at: [0, -0.5, 2.36], color: '#5c0f1c', rough: 0.7 }).add(box(13, 0.06, 0.16, 0.02), { at: [0, -0.03, 2.38], ...gold })
    for (let i = 0; i < 34; i++) b.add(ball(0.035, 0.035, 0.035, 8), { at: [(i - 16.5) * 0.38, -0.2, 2.44], color: '#ffd98a', glow: 1.8 })
    // curtain in folds, and the frame of the screen
    const cloth = new T.PlaneGeometry(4.4, 5.6, 90, 1), p = cloth.attributes.position
    for (let i = 0; i < p.count; i++) p.setZ(i, Math.sin(p.getX(i) * 13) * 0.09 + Math.sin(p.getX(i) * 31) * 0.02)
    cloth.computeVertexNormals()
    for (const s of [1, -1]) b.add(cloth, { at: [s * 5.1, 2.5, -3.1], color: '#8a1424', rough: 0.85 })
    const top = new T.PlaneGeometry(15, 0.75, 220, 6), q = top.attributes.position
    for (let i = 0; i < q.count; i++) { const x = q.getX(i), k = 0.5 - q.getY(i) / 0.75; q.setXYZ(i, x, q.getY(i) - k * Math.abs(Math.sin(x * 1.45)) * 0.42, Math.sin(x * 17) * 0.05 * k) }
    top.computeVertexNormals()
    b.add(top, { at: [0, 4.75, -2.2], color: '#a01b2c', rough: 0.8 })
    for (const s of [1, -1]) b.add(box(0.09, 3.6, 0.12, 0.02), { at: [s * 2.95, 2.3, -3.02], ...gold })
    for (const y of [0.5, 4.1]) b.add(box(5.98, 0.09, 0.12, 0.02), { at: [0, y, -3.02], ...gold })
    // truss with lamps
    for (const [y, z] of [[4.25, -1.2], [4.45, -1.2], [4.35, -1.02]]) b.add(rod(0.022, 0.022, 12), { at: [0, y, z], rot: [0, 0, HALF], color: '#8d8f98', metal: 0.8, rough: 0.35 })
    for (let i = 0; i < 8; i++) b.add(rod(0.09, 0.12, 0.24, 16), { at: [(i - 3.5) * 1.35, 4.1, -1.1], color: '#191820', rough: 0.5 })
    // speakers
    for (const s of [1, -1]) for (let i = 0; i < 2; i++) {
      b.add(box(0.75, 0.9, 0.55, 0.03), { at: [s * 5.35, 0.45 + i * 0.92, 0.5], rot: [0, -s * 0.25, 0], color: '#141218', rough: 0.6 })
      b.add(new T.TorusGeometry(0.24, 0.022, 8, 32), { at: [s * 5.28, 0.45 + i * 0.92, 0.79], rot: [0, -s * 0.25, 0], ...gold }).add(new T.ConeGeometry(0.22, 0.1, 28, 1), { at: [s * 5.28, 0.45 + i * 0.92, 0.75], rot: [HALF, 0, s * 0.25], color: '#2c2a33', rough: 0.7 })
    }
    this.still = new T.Mesh(b.build(false), paint({ side: T.DoubleSide }))
    this.still.receiveShadow = true
    this.group.add(this.still)
    this.uni = { time: { value: 0 }, hit: { value: 0 }, live: { value: 1 }, a: { value: new T.Color() }, b: { value: new T.Color() }, c: { value: new T.Color() } }
    this.flower = new T.ShaderMaterial({ ...screenShader, uniforms: this.uni })
    const screen = this.screen = new T.Mesh(new T.PlaneGeometry(5.85, 3.55), this.flower)
    screen.position.set(0, 2.3, -3.05)
    this.scene.add(screen)
    const cone = new T.CylinderGeometry(0.07, 0.85, 5.4, 28, 1, true).translate(0, -2.7, 0)
    this.beams = Array.from({ length: 8 }, (_, i) => {
      const m = new T.Mesh(cone, new T.ShaderMaterial({ ...beamShader, uniforms: { tint: { value: new T.Color() }, power: { value: 0 } }, transparent: true, blending: T.AdditiveBlending, depthWrite: false, side: T.DoubleSide }))
      m.position.set((i - 3.5) * 1.35, 4, -1.1)
      this.group.add(m)
      return m
    })
    // the audience: heads and light sticks
    const person = new Builder().add(ball(0.13, 0.16, 0.13, 10), { color: '#0c0912' }).add(ball(0.26, 0.17, 0.15, 10), { at: [0, -0.3, 0], color: '#0c0912' })
    this.people = new T.InstancedMesh(person.build(false), new T.MeshBasicMaterial({ vertexColors: true }), 84)
    this.sticks = new T.InstancedMesh(new T.CapsuleGeometry(0.02, 0.26, 3, 8).translate(0, 0.2, 0), new T.MeshBasicMaterial({ toneMapped: false }), 40)
    const tints = ['#ffcf5a', '#ff7a5a', '#6fe3ff', '#ff8fd0'].map(c => new T.Color(c))
    for (let i = 0; i < 40; i++) this.sticks.setColorAt(i, tints[i % 4])
    this.people.frustumCulled = this.sticks.frustumCulled = false
    this.group.add(this.people, this.sticks)
  }
  // The same panel also fits the smaller stage in the other themes.
  display(panel) {
    const screen = this.screen
    screen.visible = this.group.visible || !!panel
    // WebGL allocates immutable texture storage. A quality switch changes its size.
    if (screen.material !== this.flower && (!panel || this.panelWidth !== panel.canvas.width)) {
      screen.material.map.dispose()
      screen.material.dispose()
      screen.material = this.flower
    }
    if (!panel) return
    if (screen.material === this.flower) {
      this.panelWidth = panel.canvas.width
      const map = new T.CanvasTexture(panel.canvas)
      map.colorSpace = T.SRGBColorSpace
      map.generateMipmaps = false
      map.minFilter = T.LinearFilter
      screen.material = new T.MeshBasicMaterial({ map, toneMapped: false })
    } else if (this.version !== panel.version) {
      screen.material.map.needsUpdate = true
    }
    this.version = panel.version
  }
  look(theme) {
    const full = theme === 'band'
    this.group.visible = full
    this.screen.visible = full || this.screen.material !== this.flower
    if (!full && !this.decks[theme]) this.scene.add(this.decks[theme] = this.deck(DECK[theme] ?? DECK.neon))
    for (const k in this.decks) this.decks[k].visible = !full && k === theme
  }
  deck({ floor, side, edge, lamp, glow, rough }) {
    const b = new Builder(), trim = { color: edge, metal: glow ? 0 : 0.6, rough: 0.35, glow }
    for (let i = 0; i < 20; i++) b.add(box(0.488, 0.08, 4.7, 0.006), { at: [(i - 9.5) * 0.49, -0.04, -0.55], color: floor[i % floor.length], rough })
    b.add(box(9.8, 0.5, 4.6, 0.02), { at: [0, -0.32, -0.56], color: side, rough: 0.6 }).add(box(9.84, 0.05, 0.07, 0.015), { at: [0, -0.03, 1.79], ...trim }).add(box(9.84, 0.04, 0.05, 0.015), { at: [0, -0.52, 1.77], ...trim })
    for (let i = 0; i < 24; i++) b.add(ball(0.035, 0.035, 0.035, 8), { at: [(i - 11.5) * 0.41, -0.27, 1.76], color: lamp[i % lamp.length], glow: 1.6 })
    for (const [x, z, w, d, h] of [[0, -2, 2.2, 1.7, 0.55], [-2.95, -1.95, 3.6, 1.5, 0.3], [2.95, -1.95, 3.6, 1.5, 0.3]]) b.add(box(w, h, d, 0.02), { at: [x, h / 2, z], color: side, rough: 0.5 }).add(box(w + 0.02, 0.035, 0.03, 0.01), { at: [x, h - 0.02, z + d / 2], ...trim })
    const m = new T.Mesh(b.build(false), this.still.material)
    m.receiveShadow = true
    return m
  }
  frame(c, dt, options) {
    if (!this.group.visible) return
    const u = this.uni, want = PALETTE[Math.floor(Math.max(0, c.bar) / 8) % PALETTE.length], live = c.live ? 1 : 0, lights = options.lights
    this.mix.forEach((m, i) => m.lerp(want[i], 1 - Math.exp(-dt * 1.2)))
    u.a.value.copy(this.mix[0]); u.b.value.copy(this.mix[1]); u.c.value.copy(this.mix[2])
    u.time.value += dt * (c.live ? 1 : 0.4)
    u.hit.value = lights ? Math.max(c.hit, c.cheer) : 0
    u.live.value = lerp(u.live.value, 0.5 + live * 0.5, 1 - Math.exp(-dt * 3))
    this.beams.forEach((m, i) => {
      m.visible = lights
      const s = i - 3.5, turn = c.clock * (c.live ? 0.55 : 0.2)
      m.rotation.set(-0.35 + Math.sin(turn + i * 0.7) * 0.2, 0, Math.sin(turn * 1.3 + i * 0.9) * 0.4 - s * 0.06)
      m.material.uniforms.tint.value.copy(this.mix[i % 2])
      m.material.uniforms.power.value = (0.1 + live * 0.12) + live * c.hit * ((c.n + i) % 2 ? 0.08 : 0.26) + c.cheer * 0.25
    })
    this.people.visible = this.sticks.visible = options.crowd
    if (!options.crowd) return
    const m = this.m ??= new T.Matrix4(), q = this.q ??= new T.Quaternion(), e = this.e ??= new T.Euler(), p = V(), one = V(1, 1, 1), dip = Math.abs(Math.sin(Math.PI * c.phase))
    for (let i = 0; i < 84; i++) {
      const row = Math.floor(i / 21), x = (i % 21 - 10) * 0.56 + hash(i) * 0.3 + (row % 2) * 0.25, y = -0.92 + hash(i + 90) * 0.14 - row * 0.16 + dip * 0.05 * hash(i + 40) * (0.3 + live), z = 3.3 + row * 0.75
      p.set(x, y, z)
      this.people.setMatrixAt(i, m.compose(p, q.identity(), one))
      if (i % 2 || i / 2 >= 40) continue
      const w = Math.sin(Math.PI * c.phase + x * 0.35) * (0.15 + live * 0.35)
      this.sticks.setMatrixAt(i / 2, m.compose(p.set(x + 0.24 + w * 0.1, y + 0.12 + live * 0.12, z), q.setFromEuler(e.set(0, 0, -w)), one))
    }
    this.people.instanceMatrix.needsUpdate = this.sticks.instanceMatrix.needsUpdate = true
  }
}
