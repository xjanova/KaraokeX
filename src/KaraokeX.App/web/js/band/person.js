// A musician: one mesh, 19 bones. Hands and feet are told where to be; elbows and knees follow by themselves.
// Everybody faces +z, so the left hand is on the +x side. Side: +1 left, -1 right.
import { T, V, Builder, Puppet, ball, rod, ring, turned, pipe, box, smooth, clamp } from './build.js'

const HIPS = 0, CHEST = 1, HEAD = 2, LIDS = 3, MOUTH = 4, ARM = { 1: 5, '-1': 9 }, LEG = { 1: 13, '-1': 16 }
const SH = 0.175, HIP = 0.085, UPPER = 0.265, FORE = 0.25, THIGH = 0.35, SHIN = 0.35
const JOINTS = [[0, 0.8, 0], [0, 0.95, 0], [0, 1.33, 0], [0, 1.515, 0.13], [0, 1.432, 0.142]]
for (const s of [1, -1]) JOINTS.push([s * SH, 1.21, 0], [s * SH, 1.21 - UPPER, 0], [s * SH, 1.21 - UPPER - FORE, 0], [s * SH, 1.21 - UPPER - FORE - 0.07, 0])
for (const s of [1, -1]) JOINTS.push([s * HIP, 0.78, 0], [s * HIP, 0.78 - THIGH, 0], [s * HIP, 0.08, 0])

/** Where the mouth is, seen from the chest joint. */
export const LIPS = [0, 1.432 - 0.95, 0.165]

function body({ skin = '#e8b48c', hair = '#1d1512', style = 'short', coat = '#8c1f2d', shirt = '#fff4e0', trousers = '#22202c', shoes = '#15131a', trim = '#e9b949', shine = 0, glasses = false, hat = '' }) {
  const b = new Builder(), cloth = { rough: shine ? 0.32 : 0.78, metal: shine * 0.55 }
  const spine = (x, y) => [HIPS, CHEST, smooth(0.84, 1.02, y)]
  // coat, shirt front, collar, belt
  const front = (x, y, z) => z > 0.045 && Math.abs(x) < 0.012 + (y - 0.86) * 0.17 ? shirt : coat
  b.add(turned([[0.0001, 0.76], [0.1, 0.76], [0.138, 0.79], [0.14, 0.86], [0.136, 0.93], [0.15, 1.03], [0.172, 1.13], [0.168, 1.2], [0.12, 1.255], [0.055, 1.285], [0.0001, 1.29]], 40), { scale: [1, 1, 0.72], color: front, bone: spine, ...cloth })
  for (const s of [1, -1]) b.add(pipe([[s * 0.014, 0.87, 0.105], [s * 0.034, 1, 0.113], [s * 0.062, 1.12, 0.122], [s * 0.066, 1.22, 0.09], [s * 0.045, 1.28, 0.02]], [0.007, 0.013, 0.018, 0.016, 0.01], 8), { color: trim, rough: 0.4, metal: 0.4, bone: spine })
  b.add(ring(0.101, 0.012, 30, 6), { at: [0, 0.8, 0], rot: [Math.PI / 2, 0, 0], scale: [1.32, 0.95, 1.4], color: '#18141a', bone: HIPS })
  b.add(box(0.05, 0.034, 0.014, 0.005), { at: [0, 0.8, 0.105], color: trim, metal: 0.8, rough: 0.3, bone: HIPS })
  b.add(rod(0.05, 0.047, 0.11), { at: [0, 1.32, 0], color: skin, bone: (x, y) => [CHEST, HEAD, smooth(1.28, 1.36, y)] })

  // head
  b.add(ball(0.152, 0.168, 0.15, 28), { at: [0, 1.505, 0], color: skin, rough: 0.6, bone: HEAD, bend: (x, y, z) => { const k = y < 0 ? 1 - 0.16 * (y / 0.168) ** 2 : 1; return [x * k, y, z * (y < 0 ? 1 - 0.05 * (y / 0.168) ** 2 : 1)] } })
  for (const s of [1, -1]) {
    b.add(ball(0.022, 0.034, 0.02, 10), { at: [s * 0.152, 1.49, -0.005], color: skin, bone: HEAD })
    if (!glasses) {
      b.add(ball(0.021, 0.029, 0.012, 14), { at: [s * 0.054, 1.515, 0.139], rot: [0, s * 0.3, 0], color: '#1a1014', rough: 0.15, bone: LIDS })
      b.add(ball(0.0065, 0.0075, 0.004, 8), { at: [s * 0.054 + 0.008, 1.526, 0.151], color: '#fff', glow: 0.5, bone: LIDS })
    }
    b.add(pipe([[s * 0.03, 1.562, 0.138], [s * 0.055, 1.572, 0.135], [s * 0.083, 1.562, 0.122]], [0.004, 0.0065, 0.003], 6, 3), { color: hair, bone: HEAD })
    b.add(ball(0.024, 0.014, 0.006, 10), { at: [s * 0.086, 1.468, 0.118], rot: [0, s * 0.65, 0], color: '#e98d78', rough: 0.9, bone: HEAD })
  }
  if (glasses) {
    for (const s of [1, -1]) b.add(box(0.082, 0.052, 0.016, 0.016), { at: [s * 0.052, 1.518, 0.143], rot: [0, s * 0.26, 0], color: '#0c0b10', rough: 0.08, metal: 0.3, bone: HEAD })
    b.add(rod(0.004, 0.004, 0.3), { at: [0, 1.53, 0.12], rot: [0, 0, Math.PI / 2], color: trim, metal: 0.8, rough: 0.3, bone: HEAD })
  }
  b.add(ball(0.017, 0.015, 0.018, 10), { at: [0, 1.476, 0.152], color: skin, bone: HEAD })
  b.add(ring(0.032, 0.0045, 14, 6, Math.PI), { at: [0, 1.447, 0.139], rot: [-0.2, 0, Math.PI], scale: [1, 0.55, 1], color: '#8a2f33', bone: HEAD })
  b.add(ball(0.026, 0.024, 0.008, 14), { at: [0, 1.432, 0.142], color: '#5a1420', rough: 0.4, bone: MOUTH })

  // hair
  const h = { color: hair, rough: 0.42, bone: HEAD }
  b.add(ball(0.166, 0.158, 0.16, 26), { at: [0, 1.553, -0.03], ...h })
  if (style === 'short' || style === 'curl') for (const [x, y, z, r] of [[-0.09, 1.632, 0.066, 0.05], [-0.03, 1.65, 0.088, 0.054], [0.04, 1.655, 0.084, 0.052], [0.095, 1.626, 0.06, 0.046]]) b.add(ball(r, r * 0.72, r, 12), { at: [x, y, z], rot: [0.5, 0, 0], ...h })
  if (style === 'curl') for (let i = 0; i < 22; i++) { const a = i * 2.4, y = 1.5 + (i / 22) * 0.2, r = 0.165 * Math.sqrt(Math.max(0.05, 1 - ((y - 1.55) / 0.17) ** 2)); if (Math.sin(a) * r < 0.06) b.add(ball(0.05, 0.05, 0.05, 10), { at: [Math.cos(a) * r, y, Math.sin(a) * r - 0.03], ...h }) }
  if (style === 'long' || style === 'tail' || style === 'bun') {
    b.add(ball(0.09, 0.05, 0.05, 14), { at: [0.055, 1.625, 0.085], rot: [0.5, 0, -0.35], ...h }).add(ball(0.08, 0.045, 0.05, 14), { at: [-0.07, 1.62, 0.08], rot: [0.5, 0, 0.45], ...h })
    if (style === 'long') {
      b.add(pipe([[0, 1.58, -0.1], [0, 1.45, -0.135], [0, 1.28, -0.14], [0, 1.1, -0.13]], [0.12, 0.13, 0.105, 0.03], 14), { ...h, bend: (x, y, z) => [x * 1.15, y, -0.12 + (z + 0.12) * 0.6], bone: (x, y) => [CHEST, HEAD, smooth(1.12, 1.42, y)] })
      for (const s of [1, -1]) b.add(pipe([[s * 0.142, 1.58, 0.02], [s * 0.158, 1.46, 0.01], [s * 0.15, 1.32, 0.02]], [0.032, 0.03, 0.008], 8), h)
    }
    if (style === 'tail') b.add(pipe([[0, 1.62, -0.16], [0, 1.6, -0.23], [0, 1.45, -0.25], [0, 1.3, -0.21]], [0.035, 0.05, 0.045, 0.008], 10), h).add(ring(0.034, 0.011), { at: [0, 1.618, -0.185], color: trim, bone: HEAD })
    if (style === 'bun') b.add(ball(0.075), { at: [0, 1.72, -0.09], ...h }).add(ring(0.055, 0.012), { at: [0, 1.675, -0.075], rot: [Math.PI / 2 - 0.3, 0, 0], color: trim, bone: HEAD })
    for (const s of [1, -1]) b.add(ball(0.014), { at: [s * 0.158, 1.445, 0.005], color: trim, metal: 0.85, rough: 0.2, bone: HEAD })
  }
  if (hat) {
    b.add(turned([[0.0001, 1.6], [0.235, 1.605], [0.245, 1.617], [0.17, 1.63], [0.158, 1.7], [0.14, 1.755], [0.08, 1.765], [0.0001, 1.75]], 30), { color: hat, rough: 0.8, bone: HEAD, bend: (x, y, z) => [x, y + (y < 1.62 ? x * x * 0.9 : 0), z] })
    b.add(ring(0.163, 0.013, 30, 6), { at: [0, 1.643, 0], rot: [Math.PI / 2, 0, 0], color: trim, bone: HEAD })
  }

  for (const s of [1, -1]) {
    const a = ARM[s], e = 1.21 - UPPER, w = e - FORE, x = s * SH, l = LEG[s]
    b.add(ball(0.068, 0.066, 0.062, 14), { at: [x * 0.98, 1.2, 0], color: coat, bone: (px, y) => [a, CHEST, clamp((SH - Math.abs(px)) * 9)], ...cloth })
    b.add(pipe([[x, 1.2, 0], [x, 1.08, 0], [x, e, 0], [x, e - 0.12, 0], [x, w + 0.02, 0]], [0.062, 0.057, 0.049, 0.046, 0.044], 12), { color: coat, bone: (_, y) => [a + 1, a, smooth(e - 0.05, e + 0.05, y)], ...cloth })
    b.add(ring(0.035, 0.014, 16, 6), { at: [x, w + 0.02, 0], rot: [Math.PI / 2, 0, 0], color: shirt, bone: a + 1 })
    // the hand hangs down, the palm looks to the front
    const hand = { color: skin, rough: 0.6 }
    b.add(rod(0.026, 0.028, 0.06), { at: [x, w - 0.005, 0], ...hand, bone: [a + 1][0] })
    b.add(ball(0.04, 0.048, 0.024, 14), { at: [x, w - 0.042, 0], ...hand, bone: a + 2 })
    for (let i = 0; i < 4; i++) { const q = x + (i - 1.5) * -s * 0.0185, k = [0.9, 1.05, 1, 0.8][i]; b.add(pipe([[q, w - 0.06, 0], [q, w - 0.092 * k - 0.004, 0.005], [q, w - 0.122 * k, 0.018]], [0.0125, 0.0118, 0.0095], 7, 3), { ...hand, bone: a + 3 }) }
    b.add(pipe([[x + s * 0.03, w - 0.03, 0.004], [x + s * 0.054, w - 0.055, 0.014], [x + s * 0.056, w - 0.083, 0.026]], [0.014, 0.0135, 0.0105], 7, 3), { ...hand, bone: a + 2 })
    // leg and shoe
    b.add(pipe([[s * HIP, 0.8, 0], [s * HIP, 0.7, 0], [s * HIP, 0.43, 0], [s * HIP, 0.25, 0], [s * HIP, 0.085, 0]], [0.082, 0.086, 0.064, 0.058, 0.062], 12), { color: trousers, rough: 0.8, bone: (_, y) => y > 0.6 ? [l, HIPS, smooth(0.72, 0.82, y) * 0.5] : [l + 1, l, smooth(0.38, 0.48, y)] })
    b.add(box(0.098, 0.075, 0.235, 0.036, 3), { at: [s * HIP, 0.043, 0.05], color: shoes, rough: 0.25, bone: l + 2 })
    b.add(box(0.094, 0.016, 0.222, 0.007), { at: [s * HIP, 0.008, 0.05], color: '#4a424c', bone: l + 2 })
  }
  return b.build(true)
}

const X = V(), Y = V(), Z = V(), D = V(), O = V(), E = V(), W = V(), e = new T.Euler(), R = new T.Matrix4()
/** y points away from dir, z as close as possible to front. */
function aim(m, at, dir, front) {
  Y.copy(dir).multiplyScalar(-1).normalize()
  Z.copy(front).addScaledVector(Y, -front.dot(Y))
  if (Z.lengthSq() < 1e-8) Z.set(0.01, 0.3, 1).addScaledVector(Y, -Y.z)
  Z.normalize()
  X.crossVectors(Y, Z)
  return m.makeBasis(X, Y, Z).setPosition(at)
}
export { aim }

export class Person {
  constructor(look, material) {
    this.puppet = new Puppet(body(look), JOINTS, material)
    this.mesh = this.puppet.mesh
    this.m = this.puppet.m
    this.chest = this.m[CHEST]
    this.head = this.m[HEAD]
    this.wrist = { 1: V(), '-1': V() }
    this.blink = 2 + Math.random() * 3
  }
  /** hip: where the hips are; turn, twist, face: [x, y, z] rotations of hips, chest and head. */
  body(hip, turn = [0, 0, 0], twist = [0, 0, 0], face = [0, 0, 0]) {
    const m = this.m
    m[HIPS].makeRotationFromEuler(e.set(...turn)).setPosition(...hip)
    m[CHEST].copy(m[HIPS]).multiply(R.makeRotationFromEuler(e.set(...twist)).setPosition(0, 0.15, 0))
    m[HEAD].copy(m[CHEST]).multiply(R.makeRotationFromEuler(e.set(...face)).setPosition(0, 0.38, 0))
  }
  /** Eyes and mouth; mouth 0 to 1. */
  face(clock, mouth = 0) {
    const m = this.m
    if (clock > this.blink + 0.14) this.blink = clock + 1.6 + Math.random() * 3.6
    const lid = clock > this.blink ? 0.12 : 1
    m[LIDS].copy(m[HEAD]).multiply(R.makeScale(1, lid, 1).setPosition(0, 0.185, 0.13))
    const o = clamp(mouth)
    m[MOUTH].copy(m[HEAD]).multiply(R.makeScale(0.55 + o * 0.35, Math.max(0.02, o), o > 0.05 ? 1 : 0.05).setPosition(0, 0.102 - o * 0.008, 0.142))
  }
  bend(bone, from, to, a, b, pole, sign) {
    D.subVectors(to, from)
    const d = clamp(D.length(), Math.abs(a - b) + 0.02, (a + b) * 0.998)
    D.normalize()
    W.copy(from).addScaledVector(D, d)
    const x = (a * a - b * b + d * d) / (2 * d), h = Math.sqrt(Math.max(0, a * a - x * x))
    O.copy(pole).addScaledVector(D, -pole.dot(D)).normalize()
    E.copy(from).addScaledVector(D, x).addScaledVector(O, h)
    const front = O.multiplyScalar(sign).clone(), up = E.clone().sub(from), low = W.clone().sub(E)
    aim(this.m[bone], from, up, front)
    aim(this.m[bone + 1], E, low, front)
    return W
  }
  /** at: the wrist; fingers: where they point; palm: where it looks; curl: 0 flat to 1 fist. */
  arm(s, at, fingers, palm, curl = 0.3, pole = POLE[s]) {
    const a = ARM[s], from = V(s * SH, 0.26, 0).applyMatrix4(this.chest)
    const w = this.bend(a, from, at, UPPER, FORE, pole, -1)
    this.wrist[s].copy(w)
    aim(this.m[a + 2], this.wrist[s], fingers, palm)
    this.m[a + 3].copy(this.m[a + 2]).multiply(R.makeRotationX(-curl * 1.5).setPosition(0, -0.07, 0))
  }
  leg(s, x, z, lift = 0, turn = 0, toe = 0) {
    const l = LEG[s], from = V(s * HIP, -0.02, 0).applyMatrix4(this.m[HIPS])
    const w = this.bend(l, from, V(x, 0.08 + lift, z), THIGH, SHIN, V(Math.sin(turn) + s * 0.12, 0, Math.cos(turn)), 1)
    this.m[l + 2].makeRotationFromEuler(e.set(-toe, turn, 0, 'YXZ')).setPosition(w)
  }
  dispose() { this.puppet.dispose() }
}
const POLE = { 1: V(0.75, -0.55, -0.5), '-1': V(-0.75, -0.55, -0.5) }

const SKIN = ['#e8b48c', '#d99f74', '#c98a5e', '#f0c4a0', '#b97a50']
const LOOKS = [
  { style: 'short', coat: '#8c1f2d' }, { style: 'long', coat: '#1f4f7a', trim: '#f0c659', hair: '#2a1710' }, { style: 'curl', coat: '#2c6b4f', hair: '#17100e' }, { style: 'short', coat: '#5b2a78', hat: '#2a2130', glasses: true },
  { style: 'bun', coat: '#b2481f', hair: '#20130f' }, { style: 'short', coat: '#23456b', hair: '#4a2a18' }, { style: 'tail', coat: '#8a2459', hair: '#331a10' }, { style: 'short', coat: '#3b3a45', hat: '#d9c39a', trim: '#d8502f' }, { style: 'curl', coat: '#a06a16', glasses: true }, { style: 'long', coat: '#17686e', hair: '#150e0d' },
]
const COATS = ['#b8892b', '#3f7d3a', '#a83a5c', '#2f5fa8', '#7a4a2a', '#5e6b7a', '#c25a3a', '#46307a', '#1f7a8c', '#8f2f2f']
/** The first ten are fixed; the ones after them borrow a head and get another coat and skin, so nobody has a twin. */
export const lookOf = i => i < LOOKS.length ? { skin: SKIN[(i * 3 + 1) % SKIN.length], ...LOOKS[i] } : { skin: SKIN[(i * 2) % SKIN.length], ...LOOKS[(i * 3 + 2) % LOOKS.length], coat: COATS[i % COATS.length] }
export const STAR = { style: 'short', coat: '#f2b632', shirt: '#2a1020', trousers: '#f4ead8', shoes: '#f4ead8', trim: '#fff3c4', shine: 1, skin: '#eebd94', hair: '#1a100d' }
