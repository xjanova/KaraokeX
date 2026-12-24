// Takes the frames of one camera and gives them back with another background. Runs beside the page, so that the words
// and the band never wait for it. Who is a person and what is wall is decided by a small network from Google MediaPipe,
// on the processor; the graphics card only joins the pictures.
const vendor = new URL('../../vendor/mediapipe/', self.location)
let canvas = null, gl = null, look = {}, limit = 1280, rate = 60, turn = 0, reader = null
let P = null, frameTex = null, maskTex = null, backTex = null, backSize = null

// ---------------------------------------------------------------- finding the person

let library = null, finder = null, finderKind = '', soft = null, bytes = null, W = 0, H = 0, lastTime = 0
const small = new OffscreenCanvas(256, 144), pen = small.getContext('2d')

/** The library is packed; unpacking takes a moment, once. */
async function load() {
  const [{ ImageSegmenter }, wasm] = await Promise.all([import(new URL('vision_bundle.mjs', vendor).href),
    fetch(new URL('vision_wasm_module_internal.wasm.gz', vendor)).then(r => new Response(r.body.pipeThrough(new DecompressionStream('gzip')), { headers: { 'Content-Type': 'application/wasm' } }).blob())])
  return { ImageSegmenter, files: { wasmLoaderPath: new URL('vision_wasm_module_internal.js', vendor).href, wasmBinaryPath: URL.createObjectURL(wasm) } }
}
async function prepare(wide) {
  const kind = wide ? 'selfie_segmenter_landscape' : 'selfie_segmenter'
  if (finderKind === kind) return
  const { ImageSegmenter, files } = await (library ??= load())
  finder?.close()
  finder = await ImageSegmenter.createFromOptions(files, { baseOptions: { modelAssetPath: new URL(kind + '.tflite', vendor).href, delegate: 'CPU' }, runningMode: 'VIDEO', outputConfidenceMasks: true, outputCategoryMask: false })
  finderKind = kind
  W = small.width = 256
  H = small.height = wide ? 144 : 256
  soft = null
}
function findPerson(frame) {
  pen.drawImage(frame, 0, 0, W, H)
  lastTime = Math.max(lastTime + 1, Math.round(frame.timestamp / 1000))
  finder.segmentForVideo(small, lastTime, r => {
    const now = r.confidenceMasks[0].getAsFloat32Array(), n = now.length
    if (soft?.length !== n) { soft = new Float32Array(now); bytes = new Uint8Array(n) }
    // a still edge must not flicker, a moving arm must not drag a shadow
    for (let i = 0; i < n; i++) { const d = now[i] - soft[i]; soft[i] += d * (d > 0.3 || d < -0.3 ? 0.9 : 0.45); bytes[i] = soft[i] * 255 }
  })
  gl.activeTexture(gl.TEXTURE1)
  gl.bindTexture(gl.TEXTURE_2D, maskTex)
  gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1)
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.R8, W, H, 0, gl.RED, gl.UNSIGNED_BYTE, bytes)
  gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4)
  gl.generateMipmap(gl.TEXTURE_2D)
}

// ---------------------------------------------------------------- joining the pictures

const vertex = `#version 300 es
out vec2 at;
void main() { vec2 p = vec2(gl_VertexID & 1, gl_VertexID >> 1); at = vec2(p.x, 1. - p.y); gl_Position = vec4(p * 2. - 1., 0., 1.); }`
const fragment = `#version 300 es
precision highp float;
uniform sampler2D frame, mask, back;
uniform int mode;             // 1 cut out, 2 blurred, 3 a picture, 4 a green cloth
uniform vec2 grid, cover;     // one step in the mask; how much of the picture fits
uniform float edge, amount;   // softness of the edge; strength of the blur
uniform vec3 key;
uniform float near;
uniform vec4 rim;             // colour; 0 nothing, 1 glow, 2 a line
uniform float ratio;
in vec2 at;
out vec4 o;

// the mask is coarse; the colours of the picture say where the edge really runs
float person(vec2 p, vec3 c) {
  float wide = textureLod(mask, p, 2.).r;
  if (wide < .012) return 0.;
  if (wide > .988) return 1.;
  float s = 0., w = 0.;
  for (int y = -1; y <= 1; y++) for (int x = -1; x <= 1; x++) {
    vec2 q = p + vec2(x, y) * grid * 1.3;
    vec3 d = textureLod(frame, q, 2.).rgb - c;
    float k = exp(-dot(d, d) * 28.) * (x == 0 && y == 0 ? 1. : .72);
    s += textureLod(mask, q, 0.).r * k;
    w += k;
  }
  return smoothstep(.5 - edge, .5 + edge, s / w);
}
const vec3 light = vec3(.299, .587, .114);
vec2 tint(vec3 c) { return vec2(-.169 * c.r - .331 * c.g + .5 * c.b, .5 * c.r - .419 * c.g - .081 * c.b); }

void main() {
  vec3 c = textureLod(frame, at, 0.).rgb;
  if (mode == 4) {
    // how much of the cloth is in this point: 1 on the cloth, in light and in shadow; 0 on hair, skin, teeth and white shirts
    vec3 s = mix(c, textureLod(frame, at, 1.).rgb, .5);
    float bright = dot(key, light);
    vec2 k = tint(key), t = tint(s) * bright / max(dot(s, light), bright * .4);
    float size = max(dot(k, k), .002), cloth = (dot(t, k) - abs(t.x * k.y - t.y * k.x) * .8) / size;
    float a = 1. - smoothstep(near - .04 - edge * .5, near + .04 + edge * .5, cloth);
    // take back the light that the cloth throws on the person
    if (key.g > key.r && key.g > key.b) c.g = min(c.g, max(c.r, c.b)); else if (key.b > key.r) c.b = min(c.b, max(c.r, c.g));
    o = vec4(c * a, a);
    return;
  }
  float a = person(at, c);
  if (mode == 2) {
    vec3 b = vec3(0.);
    float w = 0.;
    for (int i = 0; i < 14; i++) {
      float r = sqrt((float(i) + .5) / 14.) * amount, t = float(i) * 2.39996;
      vec2 q = at + vec2(cos(t) / ratio, sin(t)) * r;
      float k = 1.02 - textureLod(mask, q, 1.).r; // the person must not shine into the blur
      b += textureLod(frame, q, 3.).rgb * k;
      w += k;
    }
    o = vec4(mix(b / w, c, a), 1.);
    return;
  }
  if (mode == 3) { o = vec4(mix(texture(back, (at - .5) * cover + .5).rgb, c, a), 1.); return; }
  o = vec4(c * a, a);
  if (rim.a > 1.5) {
    float line = 0.;
    for (int i = 0; i < 12; i++) { float t = float(i) * .5236; line = max(line, smoothstep(.4, .6, textureLod(mask, at + vec2(cos(t) / ratio, sin(t)) * .012, 1.).r)); }
    o += vec4(rim.rgb, 1.) * line * (1. - a);
  } else if (rim.a > .5) {
    float glow = textureLod(mask, at, 3.).r * .55 + textureLod(mask, at, 4.).r * .6;
    glow = smoothstep(.02, 1., glow) * (1. - a);
    o += vec4(rim.rgb * glow, glow * .55);
  }
}`

function texture(unit, filter) {
  const t = gl.createTexture()
  gl.activeTexture(gl.TEXTURE0 + unit)
  gl.bindTexture(gl.TEXTURE_2D, t)
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE)
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE)
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR)
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, filter)
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, 1, 1, 0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4))
  return t
}
function setup() {
  gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: true, antialias: false, depth: false, stencil: false })
  if (!gl) throw new Error('no WebGL')
  canvas.addEventListener('webglcontextlost', () => { turn++; postMessage({ failed: 'graphics lost' }) })
  P = gl.createProgram()
  for (const [kind, text] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) { const s = gl.createShader(kind); gl.shaderSource(s, text); gl.compileShader(s); if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error(gl.getShaderInfoLog(s)); gl.attachShader(P, s) }
  gl.linkProgram(P)
  if (!gl.getProgramParameter(P, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(P))
  gl.useProgram(P)
  P.at = {}
  for (const n of ['frame', 'mask', 'back', 'mode', 'grid', 'cover', 'edge', 'amount', 'key', 'near', 'rim', 'ratio']) P.at[n] = gl.getUniformLocation(P, n)
  gl.uniform1i(P.at.frame, 0)
  gl.uniform1i(P.at.mask, 1)
  gl.uniform1i(P.at.back, 2)
  frameTex = texture(0, gl.LINEAR_MIPMAP_LINEAR)
  maskTex = texture(1, gl.LINEAR_MIPMAP_LINEAR)
  backTex = texture(2, gl.LINEAR)
}

const colour = (text, standard) => { const m = /^#([0-9a-f]{6})$/i.exec(text ?? '') ?? /^#([0-9a-f]{6})$/i.exec(standard), n = parseInt(m[1], 16); return [(n >> 16) / 255, (n >> 8 & 255) / 255, (n & 255) / 255] }
const modes = { cut: 1, blur: 2, picture: 3, green: 4 }

function draw(frame) {
  const w = frame.displayWidth, h = frame.displayHeight, k = Math.min(1, limit / Math.max(w, h)), cw = Math.round(w * k), ch = Math.round(h * k)
  if (canvas.width !== cw || canvas.height !== ch) { canvas.width = cw; canvas.height = ch; postMessage({ width: w, height: h }) }
  gl.activeTexture(gl.TEXTURE0)
  gl.bindTexture(gl.TEXTURE_2D, frameTex)
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, frame)
  gl.generateMipmap(gl.TEXTURE_2D)
  if (look.bg !== 'green') findPerson(frame)
  gl.viewport(0, 0, cw, ch)
  let mode = modes[look.bg] ?? 1
  if (mode === 3 && !backSize) mode = 2 // its picture is still on the way
  gl.uniform1i(P.at.mode, mode)
  gl.uniform2f(P.at.grid, 1 / (W || 256), 1 / (H || 144))
  gl.uniform1f(P.at.edge, 0.06 + (look.soft ?? 0.35) * 0.42)
  gl.uniform1f(P.at.amount, 0.012 + (look.blur ?? 0.5) * 0.05)
  gl.uniform3fv(P.at.key, colour(look.key, '#00b140'))
  gl.uniform1f(P.at.near, 0.82 - (look.near ?? 0.35) * 0.62)
  gl.uniform4f(P.at.rim, ...colour(look.rimColour, '#ffffff'), look.rim === 'glow' ? 1 : look.rim === 'line' ? 2 : 0)
  gl.uniform1f(P.at.ratio, w / h)
  if (backSize) { const a = w / h, b = backSize[0] / backSize[1]; gl.uniform2f(P.at.cover, Math.min(1, a / b), Math.min(1, b / a)) }
  gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4)
}

function setBack(picture) {
  backSize = null
  if (!picture) return
  gl.activeTexture(gl.TEXTURE2)
  gl.bindTexture(gl.TEXTURE_2D, backTex)
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, picture)
  backSize = [picture.width, picture.height]
  picture.close()
}

// ---------------------------------------------------------------- the loop

async function run(stream) {
  const mine = ++turn
  reader?.cancel().catch(() => {})
  const r = reader = stream.getReader()
  let free = 0, n = 0, spent = 0, since = performance.now(), first = true
  while (mine === turn) {
    const { value: frame, done } = await r.read()
    if (done) break
    const began = performance.now()
    // on a slow PC fewer pictures come through, and the singing keeps its time
    if (mine !== turn || began < free) { frame.close(); continue }
    try {
      if (look.bg !== 'green') await prepare(frame.displayWidth > frame.displayHeight * 1.1)
      if (mine === turn) draw(frame)
    } catch (e) { frame.close(); if (mine === turn) { turn++; postMessage({ failed: String(e?.stack ?? e) }) } break }
    frame.close()
    const cost = performance.now() - began
    free = began + Math.max(Math.min(400, cost / 0.7), 1000 / rate - 4)
    if (first) { first = false; postMessage({ drawn: true }); since = performance.now(); continue }
    n++
    spent += cost
    if (performance.now() - since > 2000) { postMessage({ fps: Math.round(n / (performance.now() - since) * 10000) / 10, cost: Math.round(spent / n * 10) / 10 }); n = spent = 0; since = performance.now() }
  }
  r.cancel().catch(() => {})
}

onmessage = e => {
  const m = e.data
  try {
    if (m.limit) limit = m.limit
    if (m.rate) rate = m.rate
    if (m.look) look = m.look
    if (m.canvas) { canvas = m.canvas; setup() }
    if ('picture' in m) setBack(m.picture)
    if (m.stream) run(m.stream)
  } catch (x) { postMessage({ failed: String(x?.stack ?? x) }) }
}
