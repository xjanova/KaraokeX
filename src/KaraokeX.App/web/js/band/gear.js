// The instruments. Each returns { geometry, joints }; joints are the parts that move or light up.
import { Builder, V, ball, rod, ring, turned, drum, box, pipe, plate, smooth } from './build.js'

const HALF = Math.PI / 2, chrome = { color: '#dfe4ea', metal: 0.95, rough: 0.18 }, gold = { color: '#f0bd4a', metal: 0.92, rough: 0.22 }, black = { color: '#17151b', rough: 0.4 }
const done = (b, joints) => ({ geometry: b.build(true), joints })
/** A straight tube from a to b. */
function bar(b, from, to, r, o) {
  const a = V(...from), z = V(...to), d = z.clone().sub(a), l = d.length(), m = rod(r, r, l, 10)
  m.applyQuaternion(new (b.Q ??= quaternion)().setFromUnitVectors(V(0, 1, 0), d.normalize())).translate((from[0] + to[0]) / 2, (from[1] + to[1]) / 2, (from[2] + to[2]) / 2)
  return b.add(m, o)
}
import { T } from './build.js'
const quaternion = T.Quaternion

// ---------------------------------------------------------------- guitars: neck along +x, strings to +z
export const NECK = { guitar: { nut: 0.5, bridge: -0.08 }, acoustic: { nut: 0.48, bridge: -0.1 }, bass: { nut: 0.6, bridge: -0.1 } }
export function guitar(kind, colour) {
  const b = new Builder(), { nut, bridge } = NECK[kind], strings = kind === 'bass' ? 4 : 6
  if (kind === 'acoustic') {
    const o = [[-0.215, 0], [-0.19, 0.11], [-0.1, 0.145], [-0.01, 0.1], [0.07, 0.108], [0.135, 0.07], [0.15, 0], [0.135, -0.07], [0.07, -0.108], [-0.01, -0.1], [-0.1, -0.145], [-0.19, -0.11]]
    b.add(plate(o, 0.085, 0.006), { at: [0, 0, -0.012], color: (x, y, z) => z > 0.024 ? '#e3a65a' : '#7a3f1d', rough: 0.28 })
    b.add(rod(0.043, 0.043, 0.003, 28), { at: [0.045, 0, 0.032], rot: [HALF, 0, 0], color: '#22100a' }).add(ring(0.05, 0.005, 32, 6), { at: [0.045, 0, 0.032], color: '#5b2a14' })
    b.add(box(0.022, 0.11, 0.014, 0.004), { at: [bridge, 0, 0.034], color: '#3a1c10' })
  } else {
    const o = [[-0.19, 0], [-0.17, 0.11], [-0.07, 0.122], [0.02, 0.092], [0.12, 0.137], [0.165, 0.118], [0.105, 0.05], [0.1, -0.045], [0.15, -0.105], [0.1, -0.128], [0, -0.098], [-0.08, -0.135], [-0.17, -0.115]]
    const k = kind === 'bass' ? 1.08 : 1
    b.add(plate(o.map(([x, y]) => [x * k, y * k]), 0.045, 0.011), { color: colour, rough: 0.16, metal: 0.15 })
    b.add(plate([[-0.07, 0.03], [0.09, 0.085], [0.1, 0.02], [0.09, -0.07], [0.02, -0.075], [-0.06, -0.09], [-0.1, -0.06]], 0.006, 0.002), { at: [0, 0, 0.024], color: '#fbf3e2', rough: 0.3 })
    for (const x of [-0.03, 0.03, 0.085]) if (kind === 'guitar' || x !== 0.03) b.add(box(0.017, 0.07, 0.012, 0.005), { at: [x, 0, 0.029], ...black })
    b.add(box(0.03, 0.07, 0.014, 0.003), { at: [bridge, 0, 0.028], ...chrome })
    for (const [x, y] of [[-0.05, -0.075], [-0.085, -0.07], [-0.12, -0.06]]) b.add(rod(0.009, 0.009, 0.016, 12), { at: [x, y, 0.03], rot: [HALF, 0, 0], ...gold })
  }
  const z = 0.024, len = nut - 0.08
  b.add(box(len, 0.045, 0.026, 0.01), { at: [0.08 + len / 2, 0, z - 0.004], color: '#b9793f', rough: 0.35 }).add(box(len + 0.02, 0.043, 0.008, 0.002), { at: [0.07 + len / 2, 0, z + 0.01], color: '#3a2015' })
  for (let i = 1; i < 18; i++) { const x = bridge + (nut - bridge) * 2 ** (-i / 12); if (x > 0.08) b.add(box(0.0028, 0.043, 0.003, 0.001, 1), { at: [x, 0, z + 0.0148], ...chrome }); if ([3, 5, 7, 9, 12].includes(i)) b.add(rod(0.0045, 0.0045, 0.002, 8), { at: [x + 0.011, 0, z + 0.0145], rot: [HALF, 0, 0], color: '#fff' }) }
  b.add(plate([[0, -0.024], [0.015, -0.034], [0.12, -0.03], [0.14, 0], [0.13, 0.034], [0.03, 0.04], [0, 0.024]], 0.018, 0.004), { at: [nut, 0, z - 0.006], color: kind === 'acoustic' ? '#7a3f1d' : '#c98a4c', rough: 0.3 })
  for (let i = 0; i < strings; i++) { const x = nut + 0.03 + (i % (strings / 2)) * 0.034, s = i < strings / 2 ? 1 : -1; b.add(ball(0.008, 0.013, 0.006, 8), { at: [x, s * 0.05, z - 0.006], ...chrome }) }
  for (let i = 0; i < strings; i++) { const y = (i - (strings - 1) / 2) * -(0.034 / (strings - 1)); b.add(rod(0.0011, 0.0011, nut - bridge, 5), { at: [(nut + bridge) / 2, y, z + 0.0205], rot: [0, 0, HALF], color: '#fff3d0', metal: 0.7, rough: 0.2, bone: 1 }) }
  return done(b, [[0, 0, 0], [0, 0, 0]])
}

// ---------------------------------------------------------------- keyboard, 61 keys, played from -z; every key has a lamp on the front
const WHITE = [0, 2, 4, 5, 7, 9, 11]
export const KEY0 = 36, KEYS = 61
export const keyX = Array.from({ length: KEYS }, (_, i) => { const o = Math.floor(i / 12), n = i % 12, w = WHITE.indexOf(n), white = w >= 0; return (o * 7 + (white ? w : WHITE.indexOf(n - 1) + 0.5) - 17.5) * -0.0235 })
export function keyboard(colour) {
  const b = new Builder(), joints = [[0, 0, 0]]
  b.add(box(0.93, 0.075, 0.115, 0.014), { at: [0, 0.945, 0.475], color: colour, rough: 0.25, metal: 0.1 }).add(box(0.93, 0.03, 0.26, 0.01), { at: [0, 0.922, 0.4], color: colour, rough: 0.25 })
  for (const s of [1, -1]) b.add(box(0.03, 0.06, 0.26, 0.01), { at: [s * 0.45, 0.945, 0.4], color: '#7a4a26', rough: 0.4 })
  for (let i = 0; i < 6; i++) b.add(rod(0.009, 0.009, 0.014, 10), { at: [0.36 - i * 0.05, 0.988, 0.475], ...chrome })
  b.add(box(0.2, 0.006, 0.05, 0.002), { at: [-0.12, 0.985, 0.475], color: '#36d6ff', glow: 0.8 })
  for (let i = 0; i < KEYS; i++) {
    const black = !WHITE.includes(i % 12), x = keyX[i]
    joints.push([x, 0.955, 0.42])
    b.add(box(black ? 0.0135 : 0.0218, 0.02, black ? 0.082 : 0.13, 0.003, 1), { at: [x, black ? 0.965 : 0.954, black ? 0.374 : 0.35], color: black ? '#121016' : '#fffaf0', rough: 0.25, bone: i + 1 })
    b.add(box(0.0105, 0.034, 0.006, 0.002, 1), { at: [0.42 - i * 0.014, 0.947, 0.534], color: '#5a4a35', glow: 0.35, bone: i + 1 })
  }
  for (const s of [1, -1]) { bar(b, [s * 0.32, 0.9, 0.3], [-s * 0.3, 0.02, 0.5], 0.014, black); b.add(box(0.05, 0.03, 0.4, 0.01), { at: [s * 0.3, 0.015, 0.4], ...black }) }
  return done(b, joints)
}

// ---------------------------------------------------------------- drum kit; the drummer sits at z = -0.55
export const KIT = { kick: 1, snare: 2, hat: 3, high: 4, mid: 5, floor: 6, crash: 7, crash2: 8, ride: 9, splash: 10 }
export const KITAT = { kick: [0, 0.3, 0.1], snare: [0.2, 0.62, -0.2], hat: [0.46, 0.81, -0.14], open: [0.46, 0.83, -0.14], high: [0.15, 0.82, 0.08], mid: [-0.15, 0.82, 0.08], floor: [-0.42, 0.63, -0.18], crash: [0.44, 1.13, 0.16], crash2: [-0.4, 1.15, 0.18], ride: [-0.62, 0.94, 0.02], splash: [0.02, 1.13, 0.24] }
export const STICK = { 1: 11, '-1': 12 }
function stick(b, bone, wood = '#e6b877', head = 0, colour = wood) {
  b.add(rod(0.0085, 0.006, 0.36, 8), { at: [0, 0.19, 0], color: wood, bone })
  b.add(head ? ball(head, head, head, 12) : ball(0.0085, 0.013, 0.0085, 8), { color: colour, bone })
}
export function kit(colour) {
  const b = new Builder(), joints = [[0, 0, 0]], shell = { color: colour, metal: 0.35, rough: 0.2 }, skin = { color: '#fdf8ee', rough: 0.7 }
  const at = (name, r, h, tilt = 0) => {
    const [x, y, z] = KITAT[name], bone = KIT[name], o = { at: [x, y - h / 2, z], rot: [tilt, 0, 0] }
    b.add(drum(r, h, 32), { ...o, ...shell, bone }).add(drum(r * 0.97, h + 0.012, 32), { ...o, ...skin, bone })
    for (const s of [1, -1]) b.add(ring(r + 0.003, 0.007, 36, 6), { at: [x, y - h / 2 + s * h / 2 * Math.cos(tilt), z + s * h / 2 * Math.sin(tilt)], rot: [HALF + tilt, 0, 0], ...chrome, bone })
  }
  for (const n of ['kick', 'snare', 'hat', 'high', 'mid', 'floor', 'crash', 'crash2', 'ride', 'splash']) joints.push(KITAT[n])
  joints.push([0, 0, 0], [0, 0, 0], [-0.1, 0.05, -0.2])
  b.add(drum(0.28, 0.38, 40), { at: [0, 0.3, 0.12], rot: [HALF, 0, 0], ...shell, bone: 1 }).add(drum(0.262, 0.386, 40), { at: [0, 0.3, 0.12], rot: [HALF, 0, 0], color: '#fbf1dc', rough: 0.6, bone: 1 })
  for (const z of [-0.07, 0.31]) b.add(ring(0.28, 0.013, 44, 8), { at: [0, 0.3, z], ...gold, bone: 1 })
  const star = Array.from({ length: 10 }, (_, i) => { const a = i / 10 * Math.PI * 2 + HALF, r = i % 2 ? 0.055 : 0.13; return [Math.cos(a) * r, Math.sin(a) * r] })
  b.add(plate(star, 0.006, 0.0015, false), { at: [0, 0.3, 0.316], color: '#c8262f', rough: 0.4, bone: 1 })
  for (const s of [1, -1]) bar(b, [s * 0.24, 0.2, 0.22], [s * 0.33, 0.01, 0.3], 0.009, chrome)
  at('snare', 0.15, 0.12); at('high', 0.125, 0.17, -0.3); at('mid', 0.14, 0.18, -0.3); at('floor', 0.18, 0.32)
  const cymbal = (name, r, tilt = 0.12) => { const [x, y, z] = KITAT[name]; b.add(turned([[0.0001, 0.022], [0.03, 0.018], [0.045, 0.004], [r * 0.6, -0.005], [r, -0.02], [r, -0.023], [r * 0.6, -0.009], [0.045, 0], [0.0001, 0.012]], 40), { at: [x, y, z], rot: [-tilt, 0, 0], ...gold, rough: 0.28, bone: KIT[name] }) }
  cymbal('hat', 0.15, 0); cymbal('crash', 0.19); cymbal('crash2', 0.2); cymbal('ride', 0.23); cymbal('splash', 0.12)
  b.add(turned([[0.0001, 0], [0.045, 0], [0.15, 0.018], [0.15, 0.02], [0.045, 0.004]], 36), { at: [0.46, 0.772, -0.14], ...gold })
  for (const n of ['hat', 'crash', 'crash2', 'ride', 'splash']) { const [x, y, z] = KITAT[n]; bar(b, [x, 0.25, z], [x, y + 0.03, z], 0.008, chrome); for (let i = 0; i < 3; i++) { const a = i * 2.1 + 0.5; bar(b, [x, 0.27, z], [x + Math.cos(a) * 0.15, 0.01, z + Math.sin(a) * 0.15], 0.007, chrome) } }
  for (const n of ['snare', 'floor']) { const [x, , z] = KITAT[n]; for (let i = 0; i < 3; i++) { const a = i * 2.1; bar(b, [x + Math.cos(a) * 0.13, 0.42, z + Math.sin(a) * 0.13], [x + Math.cos(a) * 0.16, 0.01, z + Math.sin(a) * 0.16], 0.007, chrome) } }
  bar(b, [0, 0.55, 0.08], [0, 0.78, 0.08], 0.012, chrome)
  b.add(drum(0.17, 0.08, 28, 0.03), { at: [0, 0.43, -0.6], color: '#1b1820', rough: 0.5 })
  bar(b, [0, 0.02, -0.6], [0, 0.4, -0.6], 0.02, chrome)
  for (const x of [-0.1, 0.42]) b.add(box(0.08, 0.012, 0.24, 0.005), { at: [x, 0.03, -0.12], rot: [-0.12, 0, 0], ...chrome })
  stick(b, 11); stick(b, 12)
  bar(b, [-0.1, 0.05, -0.2], [-0.06, 0.27, -0.12], 0.006, { ...chrome, bone: 13 }).add(ball(0.03, 0.03, 0.022, 12), { at: [-0.06, 0.28, -0.11], color: '#fff', bone: 13 })
  return done(b, joints)
}

// ---------------------------------------------------------------- congas and small things
export const PERC = { conga: 1, tumba: 2, bongo: 3, bongo2: 4, bell: 5, block: 6, tambourine: 7, triangle: 8, shaker: 9 }
export const PERCAT = { conga: [0.16, 0.82, 0.34], tumba: [-0.17, 0.8, 0.37], bongo: [0.42, 0.93, 0.27], bongo2: [0.6, 0.92, 0.24], bell: [-0.42, 1.0, 0.32], block: [-0.4, 0.94, 0.48], tambourine: [-0.6, 1.05, 0.26], triangle: [0.36, 1.18, 0.44], shaker: [-0.28, 1.14, 0.3] }
export function percussion(colour) {
  const b = new Builder(), joints = [[0, 0, 0], ...Object.keys(PERC).map(n => n === 'shaker' ? [0, 0, 0] : PERCAT[n])], hide = { color: '#fbf0da', rough: 0.8 }
  for (const [n, r, col] of [['conga', 0.13, colour], ['tumba', 0.145, '#b5642a']]) {
    const [x, y, z] = PERCAT[n], bone = PERC[n]
    b.add(turned([[0.0001, 0.1], [r * 0.7, 0.1], [r * 1.02, 0.36], [r * 1.12, 0.52], [r, y - 0.01], [0.0001, y - 0.01]], 32), { at: [x, 0, z], color: col, rough: 0.25, bone })
    b.add(drum(r * 0.97, 0.014, 32), { at: [x, y - 0.006, z], ...hide, bone }).add(ring(r + 0.004, 0.009, 36, 6), { at: [x, y - 0.012, z], rot: [HALF, 0, 0], ...chrome, bone }).add(ring(r * 1.1, 0.008, 36, 6), { at: [x, 0.52, z], rot: [HALF, 0, 0], ...gold, bone })
    for (let i = 0; i < 3; i++) { const a = i * 2.1 + 0.4; bar(b, [x + Math.cos(a) * r * 0.7, 0.2, z + Math.sin(a) * r * 0.7], [x + Math.cos(a) * r * 1.3, 0.01, z + Math.sin(a) * r * 1.3], 0.009, chrome) }
  }
  for (const [n, r] of [['bongo', 0.085], ['bongo2', 0.1]]) { const [x, y, z] = PERCAT[n], bone = PERC[n]; b.add(drum(r, 0.15, 28), { at: [x, y - 0.08, z], color: colour, rough: 0.25, bone }).add(drum(r * 0.96, 0.012, 28), { at: [x, y - 0.004, z], ...hide, bone }).add(ring(r + 0.003, 0.007, 30, 6), { at: [x, y - 0.012, z], rot: [HALF, 0, 0], ...chrome, bone }) }
  bar(b, [0.51, 0.02, 0.26], [0.51, 0.84, 0.26], 0.012, chrome); bar(b, [0.4, 0.84, 0.27], [0.62, 0.84, 0.25], 0.012, chrome)
  bar(b, [-0.48, 0.02, 0.36], [-0.48, 1, 0.36], 0.012, chrome); bar(b, [-0.62, 0.97, 0.28], [-0.4, 0.93, 0.44], 0.009, chrome)
  for (const x of [0.51, -0.48]) for (let i = 0; i < 3; i++) { const a = i * 2.1 + 0.4; bar(b, [x, 0.2, 0.3], [x + Math.cos(a) * 0.17, 0.01, 0.3 + Math.sin(a) * 0.17], 0.008, chrome) }
  b.add(box(0.055, 0.042, 0.15, 0.012), { at: [-0.42, 0.98, 0.32], ...gold, bone: 5 })
  b.add(box(0.06, 0.05, 0.16, 0.014), { at: [-0.4, 0.915, 0.48], color: '#c8262f', rough: 0.3, bone: 6 })
  b.add(ring(0.1, 0.014, 34, 8), { at: [-0.6, 1.04, 0.26], rot: [HALF - 0.25, 0, 0], color: '#f2d6a2', bone: 7 })
  for (let i = 0; i < 8; i++) { const a = i / 8 * Math.PI * 2; b.add(rod(0.018, 0.018, 0.008, 12), { at: [-0.6 + Math.cos(a) * 0.1, 1.04 + Math.sin(a) * 0.025, 0.26 + Math.sin(a) * 0.097], ...gold, bone: 7 }) }
  bar(b, [0.36, 0.98, 0.44], [0.36, 1.26, 0.44], 0.004, chrome); bar(b, [0.36, 0.98, 0.44], [0.51, 0.84, 0.26], 0.006, chrome)
  b.add(ring(0.06, 0.006, 3, 6), { at: [0.36, 1.18, 0.45], rot: [0, 0, -HALF / 3], ...chrome, bone: 8 })
  b.add(ball(0.04, 0.052, 0.04, 14), { at: [0, -0.13, 0.02], color: '#e8452c', rough: 0.4, bone: 9 }).add(rod(0.011, 0.011, 0.14), { at: [0, -0.05, 0.02], color: '#8a4b20', bone: 9 })
  return done(b, joints)
}

// ---------------------------------------------------------------- ranad: a boat-shaped xylophone
export const BAR0 = 48, BARS = 37
export const barAt = i => { const x = (18 - i) * 0.027; return [x, 0.855 + x * x * 0.42, 0.37] }
export function ranad() {
  const b = new Builder(), joints = [[0, 0, 0]], hull = (x, y, z) => [x, y + x * x * 0.42, z]
  const body = pipe([[-0.55, 0.77, 0.37], [-0.28, 0.75, 0.37], [0, 0.745, 0.37], [0.28, 0.75, 0.37], [0.55, 0.77, 0.37]], [0.06, 0.085, 0.09, 0.085, 0.06], 14, 6)
  b.add(body, { color: '#9c1c26', rough: 0.22, bend: (x, y, z) => hull(x, y, z) })
  for (const s of [1, -1]) {
    b.add(pipe([[-0.55, 0.835, 0], [-0.28, 0.835, 0], [0, 0.835, 0], [0.28, 0.835, 0], [0.55, 0.835, 0]], 0.009, 8), { at: [0, 0, 0.37 + s * 0.085], ...gold, bend: hull })
    b.add(plate([[0, -0.12], [0.03, -0.09], [0.045, 0.05], [0.02, 0.12], [0, 0.17], [-0.02, 0.12], [-0.045, 0.05], [-0.03, -0.09]], 0.02, 0.005), { at: [s * 0.55, 0.92, 0.37], rot: [0, HALF, 0], ...gold })
  }
  b.add(turned([[0.0001, 0], [0.17, 0], [0.17, 0.035], [0.12, 0.06], [0.05, 0.12], [0.045, 0.5], [0.09, 0.62], [0.13, 0.67], [0.0001, 0.68]], 28), { at: [0, 0, 0.37], ...gold, rough: 0.35 })
  for (let i = 0; i < BARS; i++) { const p = barAt(i); joints.push(p); b.add(box(0.0235, 0.014, 0.22 - i * 0.0017, 0.005, 1), { at: p, rot: [0, 0, p[0] * 0.8], color: i % 12 % 5 % 2 ? '#c98238' : '#dda052', rough: 0.35, bone: i + 1 }) }
  joints.push([0, 0, 0], [0, 0, 0])
  stick(b, BARS + 1, '#e9c58d', 0.021, '#c8262f'); stick(b, BARS + 2, '#e9c58d', 0.021, '#c8262f')
  return done(b, joints)
}

// ---------------------------------------------------------------- violin: neck along +y, strings to +z. Bone 1 is the bow, from the hand to -y
export function violin() {
  const b = new Builder(), wood = { color: '#b2571f', rough: 0.18 }
  b.add(plate([[0, -0.125], [0.06, -0.115], [0.077, -0.065], [0.05, -0.01], [0.05, 0.02], [0.066, 0.07], [0.045, 0.115], [0, 0.125], [-0.045, 0.115], [-0.066, 0.07], [-0.05, 0.02], [-0.05, -0.01], [-0.077, -0.065], [-0.06, -0.115]], 0.036, 0.007), wood)
  b.add(box(0.022, 0.24, 0.016, 0.005), { at: [0, 0.2, 0.02], color: '#1a1216', rough: 0.25 }).add(box(0.02, 0.16, 0.02, 0.008), { at: [0, 0.2, 0.006], ...wood })
  b.add(ring(0.013, 0.008, 14, 8), { at: [0, 0.325, 0.01], rot: [0, HALF, 0], ...wood }).add(box(0.036, 0.004, 0.018, 0.002, 1), { at: [0, -0.02, 0.028], color: '#e8bd7c' }).add(box(0.02, 0.075, 0.008, 0.003), { at: [0, -0.075, 0.03], ...black })
  for (let i = 0; i < 4; i++) { b.add(rod(0.0009, 0.0009, 0.35, 4), { at: [(i - 1.5) * 0.0055, 0.13, 0.034], color: '#fff', metal: 0.6, rough: 0.2 }); b.add(rod(0.003, 0.004, 0.05, 6), { at: [(i % 2 ? 1 : -1) * 0.02, 0.28 + i * 0.012, 0.01], rot: [0, 0, HALF], ...black }) }
  b.add(pipe([[0, 0.03, 0.022], [0, -0.1, 0.015], [0, -0.3, 0.012], [0, -0.5, 0.02], [0, -0.52, 0.012]], 0.0042, 7), { color: '#6b2a12', rough: 0.25, bone: 1 }).add(box(0.006, 0.53, 0.0016, 0.0006, 1), { at: [0, -0.255, 0], color: '#fffdf2', bone: 1 }).add(box(0.012, 0.04, 0.018, 0.004), { at: [0, 0, 0.009], ...black, bone: 1 })
  return done(b, [[0, 0, 0], [0, 0, 0]])
}

// ---------------------------------------------------------------- winds: the mouthpiece is at 0, the horn goes to +z
const bell = (r, l, n = 32) => turned([[0.011, 0], [0.013, l * 0.35], [0.022, l * 0.65], [r * 0.6, l * 0.9], [r, l], [r * 0.97, l - 0.002], [r * 0.55, l * 0.89], [0.012, l * 0.5]], n).rotateX(HALF)
export function trumpet() {
  const b = new Builder(), tube = (p, r = 0.0075) => b.add(pipe(p, r, 9), gold)
  b.add(turned([[0.0001, 0], [0.014, 0], [0.013, 0.012], [0.006, 0.035], [0.006, 0.06]], 16), { rot: [HALF, 0, 0], ...chrome })
  tube([[0, 0, 0.05], [0, 0, 0.2], [0, 0, 0.34], [0, -0.03, 0.37], [0, -0.075, 0.34], [0, -0.08, 0.2], [0, -0.07, 0.12], [0, -0.04, 0.09], [0, -0.012, 0.13], [0, -0.01, 0.2]])
  b.add(bell(0.066, 0.28), { at: [0, -0.01, 0.2], ...gold, bone: 1 })
  for (let i = 0; i < 3; i++) b.add(rod(0.0125, 0.0125, 0.105, 14), { at: [0, -0.04, 0.185 + i * 0.028], ...gold }).add(rod(0.004, 0.004, 0.03, 8), { at: [0, 0.027, 0.185 + i * 0.028], ...chrome, bone: 2 + i }).add(rod(0.009, 0.009, 0.006, 12), { at: [0, 0.043, 0.185 + i * 0.028], color: '#fff', rough: 0.2, bone: 2 + i })
  return done(b, [[0, 0, 0], [0, 0, 0], [0, 0, 0], [0, 0, 0], [0, 0, 0]])
}
export function trombone() {
  const b = new Builder(), tube = (p, bone, r = 0.007) => b.add(pipe(p, r, 9), { ...gold, bone })
  b.add(turned([[0.0001, 0], [0.017, 0], [0.015, 0.014], [0.006, 0.04], [0.006, 0.06]], 16), { rot: [HALF, 0, 0], ...chrome })
  tube([[0, 0, 0.05], [0, 0, 0.3]], 0, 0.006); tube([[0, -0.07, 0], [0, -0.07, 0.3]], 0, 0.006)
  tube([[0, 0, 0.16], [0, 0, 0.42], [0, -0.012, 0.455], [0, -0.058, 0.455], [0, -0.07, 0.42], [0, -0.07, 0.16]], 1, 0.0095)
  b.add(rod(0.005, 0.005, 0.07), { at: [0, -0.035, 0.17], ...chrome, bone: 1 })
  tube([[0, -0.07, 0.01], [0.03, -0.06, -0.1], [0.09, -0.02, -0.16], [0.11, 0.03, -0.1], [0.11, 0.035, 0]], 0)
  b.add(bell(0.1, 0.36), { at: [0.11, 0.035, 0], ...gold, bone: 2 })
  bar(b, [0, 0, 0.09], [0.11, 0.035, 0.09], 0.005, gold)
  return done(b, [[0, 0, 0], [0, 0, 0], [0, 0, 0]])
}
export function sax() {
  const b = new Builder()
  b.add(rod(0.011, 0.007, 0.07), { at: [0, 0.002, 0.022], rot: [HALF, 0, 0], ...black })
  b.add(pipe([[0, 0.002, 0.05], [0, 0.012, 0.1], [0, -0.03, 0.14], [0, -0.14, 0.15], [0, -0.3, 0.155], [0, -0.43, 0.165], [0, -0.485, 0.2], [0, -0.48, 0.25], [0, -0.42, 0.285], [0, -0.33, 0.3], [0, -0.27, 0.325]], [0.008, 0.01, 0.013, 0.017, 0.023, 0.029, 0.032, 0.034, 0.038, 0.047, 0.075], 16, 5), { ...gold, bone: (x, y, z) => [0, 1, smooth(0.24, 0.29, z)] })
  b.add(ball(0.066, 0.02, 0.05, 20), { at: [0, -0.272, 0.324], rot: [0.5, 0, 0], color: '#5b3a08', metal: 0.5, rough: 0.5, bone: 1 })
  for (let i = 0; i < 9; i++) b.add(rod(0.0135, 0.0135, 0.007, 14), { at: [i % 2 ? 0.012 : -0.008, -0.09 - i * 0.037, 0.171 + i * 0.0014], rot: [HALF, 0, 0], color: '#fff3dc', rough: 0.2, metal: 0.2, bone: 2 + i % 4 })
  bar(b, [0.021, -0.08, 0.158], [0.027, -0.4, 0.172], 0.0035, chrome)
  return done(b, Array.from({ length: 6 }, () => [0, 0, 0]))
}
export function clarinet() {
  const b = new Builder()
  b.add(rod(0.006, 0.012, 0.05), { at: [0, 0, 0.02], rot: [HALF, 0, 0], ...black }).add(rod(0.0135, 0.0155, 0.4, 14), { at: [0, 0, 0.24], rot: [HALF, 0, 0], ...black }).add(bell(0.042, 0.09), { at: [0, 0, 0.42], ...black, bone: 1 })
  for (const z of [0.05, 0.13, 0.27, 0.43]) b.add(ring(0.0155, 0.004, 18, 6), { at: [0, 0, z], ...chrome })
  for (let i = 0; i < 8; i++) b.add(rod(0.008, 0.008, 0.006, 10), { at: [0, 0.017, 0.15 + i * 0.033], ...chrome, bone: 2 + i % 4 })
  return done(b, Array.from({ length: 6 }, () => [0, 0, 0]))
}
/** Goes to -x, the right side of the player. */
export function flute() {
  const b = new Builder()
  b.add(rod(0.0105, 0.0105, 0.6, 12), { at: [-0.21, 0, 0.012], rot: [0, 0, HALF], ...chrome }).add(ball(0.016, 0.006, 0.013, 12), { at: [0, 0.009, 0.012], ...chrome }).add(ring(0.0115, 0.0035, 16, 6), { at: [-0.5, 0, 0.012], rot: [0, HALF, 0], ...gold, bone: 1 })
  for (let i = 0; i < 10; i++) b.add(rod(0.0095, 0.0095, 0.006, 12), { at: [-0.13 - i * 0.032, 0.012, 0.012], ...gold, bone: 2 + i % 4 })
  return done(b, Array.from({ length: 6 }, () => [0, 0, 0]))
}

/** Bone 0 is the half with the keys (-x), bone 1 the half with the buttons; the bellows stretch between them. */
export function accordion(colour) {
  const b = new Builder(), end = { color: colour, rough: 0.16, metal: 0.2 }
  b.add(box(0.13, 0.36, 0.17, 0.028, 3), { at: [-0.115, 0, 0], ...end }).add(box(0.11, 0.34, 0.17, 0.028, 3), { at: [0.105, 0, 0], ...end, bone: 1 })
  for (let i = 0; i < 9; i++) { const x = -0.05 + i * 0.0125, k = (i + 0.5) / 9; b.add(box(0.011, i % 2 ? 0.33 : 0.3, i % 2 ? 0.16 : 0.14, 0.003, 1), { at: [x, 0, 0], color: i % 2 ? '#241c26' : '#e9b949', rough: 0.6, bone: () => [0, 1, k] }) }
  for (let i = 0; i < 14; i++) b.add(box(0.052, 0.0205, 0.012, 0.003, 1), { at: [-0.158, 0.148 - i * 0.0228, 0.088], color: '#fffaf0', rough: 0.2, bone: 2 + i })
  for (let i = 0; i < 13; i++) if (![2, 6, 9].includes(i)) b.add(box(0.03, 0.011, 0.012, 0.002, 1), { at: [-0.146, 0.137 - i * 0.0228, 0.095], ...black })
  for (let i = 0; i < 18; i++) b.add(ball(0.0055), { at: [0.13 + (i % 3) * 0.013, 0.12 - Math.floor(i / 3) * 0.045, 0.086], color: '#fffaf0', rough: 0.2, bone: 1 })
  b.add(plate([[0, -0.13], [0.022, -0.1], [0.022, 0.1], [0, 0.13], [-0.022, 0.1], [-0.022, -0.1]], 0.006, 0.002), { at: [-0.085, 0, 0.088], ...gold })
  return done(b, [[0, 0, 0], [0, 0, 0], ...Array.from({ length: 14 }, (_, i) => [-0.158, 0.148 - i * 0.0228, 0.08])])
}

/** Held upside down like a hand that hangs: the head of the microphone is at -y. */
export function microphone(colour = '#f0bd4a') {
  const b = new Builder()
  b.add(turned([[0.0001, -0.02], [0.021, -0.015], [0.021, 0.012], [0.013, 0.02], [0.0115, 0.15], [0.0001, 0.155]], 18), { color: colour, metal: 0.8, rough: 0.25 }).add(ball(0.031, 0.034, 0.031, 18), { at: [0, -0.04, 0], color: '#c9ced6', metal: 0.7, rough: 0.5 }).add(ring(0.031, 0.004, 22, 6), { at: [0, -0.035, 0], rot: [HALF, 0, 0], color: colour, metal: 0.8, rough: 0.2 })
  return done(b, [[0, 0, 0]])
}
