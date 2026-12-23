// Shapes and puppets. A musician or an instrument is one mesh with a small skeleton inside, so a whole band
// costs a few draw calls. Colour, gloss, metal and glow sit in the vertices; one material paints everything.
import * as T from '../../vendor/three.module.js'
export { T }

export const V = (x = 0, y = 0, z = 0) => new T.Vector3(x, y, z)
export const clamp = (v, a = 0, b = 1) => v < a ? a : v > b ? b : v
export const lerp = (a, b, k) => a + (b - a) * k
export const smooth = (a, b, v) => { const k = clamp((v - a) / (b - a)); return k * k * (3 - 2 * k) }
export const hash = n => { const s = Math.sin(n * 127.1 + 11.7) * 43758.5453; return s - Math.floor(s) }

// ---------------------------------------------------------------- shapes
/** One normal per place, also across the seams of a shape. */
export function relax(g) {
  const p = g.attributes.position.array, ix = g.index.array, sums = new Map(), keys = []
  for (let i = 0; i < p.length; i += 3) keys.push(`${Math.round(p[i] * 2e4)},${Math.round(p[i + 1] * 2e4)},${Math.round(p[i + 2] * 2e4)}`)
  for (const k of keys) if (!sums.has(k)) sums.set(k, [0, 0, 0])
  for (let i = 0; i < ix.length; i += 3) {
    const a = ix[i] * 3, b = ix[i + 1] * 3, c = ix[i + 2] * 3
    const ux = p[b] - p[a], uy = p[b + 1] - p[a + 1], uz = p[b + 2] - p[a + 2], vx = p[c] - p[a], vy = p[c + 1] - p[a + 1], vz = p[c + 2] - p[a + 2]
    const x = uy * vz - uz * vy, y = uz * vx - ux * vz, z = ux * vy - uy * vx
    for (let j = 0; j < 3; j++) { const s = sums.get(keys[ix[i + j]]); s[0] += x; s[1] += y; s[2] += z }
  }
  const n = new Float32Array(p.length)
  keys.forEach((k, i) => { const s = sums.get(k), l = Math.hypot(...s) || 1; n[i * 3] = s[0] / l; n[i * 3 + 1] = s[1] / l; n[i * 3 + 2] = s[2] / l })
  g.setAttribute('normal', new T.BufferAttribute(n, 3))
  return g
}
function made(pos, idx) {
  const g = new T.BufferGeometry()
  g.setAttribute('position', new T.Float32BufferAttribute(pos, 3))
  g.setIndex(idx)
  return relax(g)
}

export const ball = (rx, ry = rx, rz = rx, n = 16) => new T.SphereGeometry(1, n, Math.max(6, Math.round(n * 0.7))).scale(rx, ry, rz)
export const rod = (r0, r1, length, n = 12) => new T.CylinderGeometry(r1, r0, length, n)
export const ring = (r, tube, n = 28, m = 8, arc = Math.PI * 2) => new T.TorusGeometry(r, tube, m, n, arc)
/** Turned on a lathe: [radius, height] from bottom to top. */
export const turned = (points, n = 24) => new T.LatheGeometry(points.map(([x, y]) => new T.Vector2(x, y)), n)
/** A drum: a turned body with a little round edge. */
export const drum = (r, height, n = 28, e = 0.008) => turned([[0.0001, -height / 2], [r - e, -height / 2], [r, -height / 2 + e], [r, height / 2 - e], [r - e, height / 2], [0.0001, height / 2]], n)

export function box(w, h, d, r = 0.01, n = 1) {
  const seg = n * 2 + 1, g = new T.BoxGeometry(1, 1, 1, seg, seg, seg), p = g.attributes.position, nn = g.attributes.normal, half = 0.5 / seg
  r = Math.min(r, w / 2, h / 2, d / 2)
  const a = V(), s = [w / 2 - r, h / 2 - r, d / 2 - r]
  for (let i = 0; i < p.count; i++) {
    const x = p.getX(i), y = p.getY(i), z = p.getZ(i)
    a.set(x - Math.sign(x) * half, y - Math.sign(y) * half, z - Math.sign(z) * half).normalize()
    p.setXYZ(i, s[0] * Math.sign(x) + a.x * r, s[1] * Math.sign(y) + a.y * r, s[2] * Math.sign(z) + a.z * r)
    nn.setXYZ(i, a.x, a.y, a.z)
  }
  return g
}

/** A round tube through points; radius is one number or one per point. */
export function pipe(points, radius, n = 10, per = 5) {
  const curve = new T.CatmullRomCurve3(points.map(p => V(...p)), false, 'centripetal'), steps = (points.length - 1) * per, at = []
  for (let i = 0; i <= steps; i++) at.push(curve.getPoint(i / steps))
  const r = typeof radius === 'number' ? () => radius : i => { const x = i / per, k = Math.min(radius.length - 2, Math.floor(x)); return lerp(radius[k], radius[k + 1], x - k) }
  const pos = [], idx = [], t = V(), a = V(0.31, 0.2, 0.93), b = V()
  for (let i = 0; i <= steps; i++) {
    t.subVectors(at[Math.min(steps, i + 1)], at[Math.max(0, i - 1)]).normalize()
    a.addScaledVector(t, -a.dot(t)).normalize()
    b.crossVectors(t, a)
    for (let j = 0; j <= n; j++) {
      const w = j / n * Math.PI * 2, c = Math.cos(w) * r(i), s = Math.sin(w) * r(i)
      pos.push(at[i].x + a.x * c + b.x * s, at[i].y + a.y * c + b.y * s, at[i].z + a.z * c + b.z * s)
      if (i && j) { const q = i * (n + 1) + j; idx.push(q - n - 2, q - n - 1, q - 1, q - n - 1, q, q - 1) }
    }
  }
  for (const [e, o] of [[0, 1], [steps, 0]]) {
    const c = pos.length / 3, first = e * (n + 1)
    pos.push(at[e].x, at[e].y, at[e].z)
    for (let j = 0; j < n; j++) o ? idx.push(c, first + j + 1, first + j) : idx.push(c, first + j, first + j + 1)
  }
  return made(pos, idx)
}

/** A flat outline given thickness, lying in the x-y plane with its front at +z. */
export function plate(points, depth, bevel = 0.006, curve = true, holes = []) {
  const s = new T.Shape(), pts = points.map(([x, y]) => new T.Vector2(x, y))
  if (curve) { s.moveTo(pts[0].x, pts[0].y); s.splineThru([...pts.slice(1), pts[0]]) } else s.setFromPoints(pts)
  for (const [x, y, r] of holes) { const h = new T.Path(); h.absarc(x, y, r, 0, Math.PI * 2, true); s.holes.push(h) }
  const g = new T.ExtrudeGeometry(s, { depth: depth - bevel * 2, bevelEnabled: bevel > 0, bevelSize: bevel, bevelThickness: bevel, bevelSegments: 2, curveSegments: curve ? 5 : 1, steps: 1 }).translate(0, 0, -depth / 2 + bevel)
  const n = g.attributes.position.count
  g.setIndex(Array.from({ length: n }, (_, i) => i))
  return g
}

// ---------------------------------------------------------------- putting shapes together
const M = new T.Matrix4(), N = new T.Matrix3(), E = new T.Euler(), Q = new T.Quaternion(), S = V(), P = V(), A = V(), known = new Map()
const rgb = c => { let v = known.get(c); if (!v) { const k = new T.Color(c); known.set(c, v = [k.r, k.g, k.b]) } return v }

export class Builder {
  p = []; n = []; c = []; s = []; b = []; w = []; i = []
  /** color: text or (x,y,z) => text. bone: number or (x,y,z) => [first, second, share of the second]. bend: moves every point first. */
  add(g, { at = [0, 0, 0], rot = [0, 0, 0], scale = 1, m, color = '#fff', rough = 0.55, metal = 0, glow = 0, bone = 0, bend } = {}) {
    if (bend) {
      g = g.clone()
      const a = g.attributes.position
      for (let i = 0; i < a.count; i++) a.setXYZ(i, ...bend(a.getX(i), a.getY(i), a.getZ(i)))
      relax(g)
    }
    if (m) M.copy(m); else M.compose(P.set(...at), Q.setFromEuler(E.set(...rot)), typeof scale === 'number' ? S.setScalar(scale) : S.set(...scale))
    N.getNormalMatrix(M)
    const base = this.p.length / 3, pos = g.attributes.position, nor = g.attributes.normal, flip = M.determinant() < 0, ix = g.index.array
    for (let i = 0; i < pos.count; i++) {
      P.fromBufferAttribute(pos, i).applyMatrix4(M)
      A.fromBufferAttribute(nor, i).applyMatrix3(N).normalize()
      this.p.push(P.x, P.y, P.z)
      this.n.push(A.x, A.y, A.z)
      this.c.push(...rgb(typeof color === 'function' ? color(P.x, P.y, P.z) : color))
      this.s.push(rough, metal, glow)
      const k = typeof bone === 'function' ? bone(P.x, P.y, P.z) : null
      if (k) { this.b.push(k[0], k[1], 0, 0); this.w.push(1 - k[2], k[2], 0, 0) } else { this.b.push(bone, 0, 0, 0); this.w.push(1, 0, 0, 0) }
    }
    for (let i = 0; i < ix.length; i += 3) flip ? this.i.push(base + ix[i], base + ix[i + 2], base + ix[i + 1]) : this.i.push(base + ix[i], base + ix[i + 1], base + ix[i + 2])
    return this
  }
  build(skinned) {
    const g = new T.BufferGeometry(), a = (name, v, n) => g.setAttribute(name, new T.Float32BufferAttribute(v, n))
    a('position', this.p, 3); a('normal', this.n, 3); a('color', this.c, 3); a('surf', this.s, 3)
    if (skinned) { g.setAttribute('skinIndex', new T.Uint16BufferAttribute(this.b, 4)); a('skinWeight', this.w, 4) }
    g.setIndex(this.i)
    return g
  }
}

export const flash = { value: new T.Color(1, 0.75, 0.3) }
/** The one material. Bones can light up their part: the unused corner of a bone's matrix carries the strength. */
export function paint(more) {
  const m = new T.MeshStandardMaterial({ vertexColors: true, ...more })
  m.onBeforeCompile = s => {
    s.uniforms.flash = flash
    s.vertexShader = s.vertexShader.replace('#include <common>', '#include <common>\nattribute vec3 surf;\nvarying vec4 vSurf;')
      .replace('#include <skinning_vertex>', '#include <skinning_vertex>\nvSurf = vec4(surf, 0.0);\n#ifdef USE_SKINNING\nvSurf.w = boneMatX[0][3];\n#endif')
    s.fragmentShader = s.fragmentShader.replace('#include <common>', '#include <common>\nvarying vec4 vSurf;\nuniform vec3 flash;')
      .replace('#include <roughnessmap_fragment>', 'float roughnessFactor = vSurf.x;').replace('#include <metalnessmap_fragment>', 'float metalnessFactor = vSurf.y;')
      .replace('#include <emissivemap_fragment>', 'totalEmissiveRadiance += diffuseColor.rgb * vSurf.z + flash * vSurf.w;')
  }
  return m
}

/** joints: where each bone turns, in the coordinates the shape was built in. */
export class Puppet {
  constructor(geometry, joints, material, reach = 1.7) {
    this.m = joints.map(j => new T.Matrix4().setPosition(...j))
    this.mesh = new T.SkinnedMesh(geometry, material)
    this.mesh.bindMode = T.DetachedBindMode
    this.mesh.bind(new T.Skeleton(this.m.map(matrixWorld => ({ matrixWorld })), joints.map(([x, y, z]) => new T.Matrix4().makeTranslation(-x, -y, -z))), new T.Matrix4())
    this.mesh.boundingSphere = new T.Sphere(V(0, 0.9, 0.2), reach)
    this.mesh.castShadow = this.mesh.receiveShadow = true
  }
  /** Lights a part up, 0 to 1. */
  glow(bone, v) { this.m[bone].elements[3] = v }
  dispose() { this.mesh.geometry.dispose(); this.mesh.skeleton.dispose(); this.mesh.removeFromParent() }
}
