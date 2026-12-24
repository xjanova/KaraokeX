// The hidden screen films itself and makes H.264 out of it. The program adds the sound and sends both to the sites.
import { report } from './core.js'
import { send } from './host.js'

const text = bytes => {
  if (bytes.toBase64) return bytes.toBase64()
  let s = ''
  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000))
  return btoa(s)
}
const wait = ms => new Promise(r => setTimeout(r, ms))
let turn = 0, encoder = null, setup = null, wantKey = true

/** Everything after a small number of pictures per second is wasted: the smallest level that fits is understood by most players. */
const codec = (w, h) => w * h > 1280 * 720 ? 'avc1.640028' : 'avc1.64001f'

function make(o, width, height, way, broken) {
  const e = new VideoEncoder({
    output(chunk, more) {
      if (e !== encoder) return
      const head = more?.decoderConfig?.description
      if (head) send('feed.head', { b: text(ArrayBuffer.isView(head) ? new Uint8Array(head.buffer, head.byteOffset, head.byteLength) : new Uint8Array(head)) })
      const b = new Uint8Array(chunk.byteLength)
      chunk.copyTo(b)
      send('feed.picture', { t: Math.round(chunk.timestamp), key: chunk.type === 'key', b: text(b) })
    },
    error: broken,
  })
  setup = { codec: codec(width, height), width, height, bitrate: o.kbps * 1000, framerate: o.rate, latencyMode: 'realtime', bitrateMode: 'constant', hardwareAcceleration: way, avc: { format: 'avc' } }
  e.configure(setup)
  return e
}

async function start(o) {
  const mine = ++turn
  try {
    const film = await navigator.mediaDevices.getDisplayMedia({ audio: false, preferCurrentTab: true, selfBrowserSurface: 'include', video: { frameRate: o.rate, width: o.width, height: o.height, cursor: 'never' } })
    const [track] = film.getVideoTracks(), reader = new MediaStreamTrackProcessor({ track, maxBufferSize: 2 }).readable.getReader()
    const ways = o.processor ? ['prefer-software'] : ['no-preference', 'prefer-software']
    let last = null, lastAt = 0, stamp = 0, keyAt = -1e12, size = '', fault = null
    const encode = (frame, t) => {
      const now = `${frame.displayWidth & ~1}x${frame.displayHeight & ~1}`
      if (fault || size !== now) {
        if (fault) { send('feed.log', { text: `${ways[0]}: ${fault.message}` }); ways.shift(); fault = null }
        if (!ways.length) throw new Error('no encoder')
        if (encoder && encoder.state !== 'closed') encoder.close()
        size = now
        send('feed.log', { text: `${now}, ${ways[0]}` })
        encoder = make(o, ...now.split('x').map(Number), ways[0], e => { fault = e })
        wantKey = true
      }
      if (encoder.encodeQueueSize > 5) return // this PC is busy: leave one out
      const keyFrame = wantKey || t - keyAt >= 1_990_000
      if (keyFrame) { keyAt = t; wantKey = false }
      encoder.encode(frame, { keyFrame })
      stamp = t
    }
    // a stage on which nothing moves gives no new pictures, but the sites want them all the time
    const still = setInterval(() => {
      const now = performance.now()
      if (mine !== turn) { clearInterval(still); return }
      if (!last || now - lastAt < 90) return
      const t = Math.round(stamp + (now - lastAt) * 1000), copy = new VideoFrame(last, { timestamp: t })
      lastAt = now
      try { encode(copy, t) } catch (e) { fail(e) } finally { copy.close() }
    }, 33)
    const fail = e => { if (mine !== turn) return; turn++; send('feed.failed', { text: String(e?.message ?? e) }) }
    try {
      while (mine === turn) {
        const { value, done } = await reader.read()
        if (done) { if (mine === turn) { await wait(500); fail(new Error('the picture ended')) } break }
        // pictures come a little early or late; the sites want them at even distances
        const step = 1e6 / o.rate, due = stamp + step, t = Math.round(Math.abs(value.timestamp - due) < step * 0.9 ? due : value.timestamp)
        if (t - stamp < step * 0.9) { value.close(); continue }
        const even = new VideoFrame(value, { timestamp: t })
        value.close()
        last?.close()
        last = even
        encode(even, t)
        lastAt = performance.now()
      }
    } catch (e) { fail(e) }
    clearInterval(still)
    last?.close()
    track.stop()
  } catch (e) { report('air', e); send('feed.failed', { text: `${e?.name}: ${e?.message}` }) }
}

window.kxAir = {
  start,
  key() { wantKey = true },
  rate(kbps) { if (encoder?.state === 'configured') { encoder.configure(setup = { ...setup, bitrate: kbps * 1000 }); wantKey = true } },
}
export const ready = () => send('feed.ready')
