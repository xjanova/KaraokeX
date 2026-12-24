// One camera on the screen, the way its look says: as it is, melting into the stage, or with another background.
import { h, ask } from '../core.js'
import { report, userFile } from '../host.js'
import { open } from './feed.js'

const worked = look => ['cut', 'blur', 'picture', 'green'].includes(look.bg)
/** The camera's box lets the stage show through. */
export const open_ = look => ['cut', 'green', 'fade'].includes(look.bg)

export class Shot {
  /** width and height of the camera's picture, once it is known */
  width = 0
  height = 0
  stats = null
  /** limit: the longest side of a picture that is worked on; rate: pictures in a second at most; plain: never worked on. */
  constructor(cam, { limit = 1280, rate = 60, plain = false, changed = () => {} } = {}) {
    this.id = cam.id
    this.limit = limit
    this.rate = rate
    this.plain = plain
    this.changed = changed
    this.video = h('video', { muted: true, autoplay: true, playsInline: true, disablePictureInPicture: true })
    this.video.addEventListener('resize', () => this.sized(this.video.videoWidth, this.video.videoHeight))
    this.root = h('div.shot.waiting', this.video)
    this.look = cam.look
    this.dress()
    this.close_ = open(cam, s => this.stream(s))
  }

  sized(w, hh) { if (!w || w === this.width && hh === this.height) return; this.width = w; this.height = hh; this.root.classList.toggle('tall', w < hh); this.changed() }

  stream(s) {
    this.source = s
    this.root.classList.toggle('waiting', !s)
    this.video.srcObject = s
    if (s) this.video.play().catch(() => {})
    this.work()
  }

  update(cam, limit = this.limit) {
    const before = this.look
    this.look = cam.look
    this.limit = limit
    this.dress()
    if (worked(before) !== worked(cam.look)) this.work()
    else if (this.worker) { this.worker.postMessage({ look: this.colours(), limit }); if (before.picture !== cam.look.picture || before.bg !== cam.look.bg) this.picture() }
  }

  /** What style sheets can do by themselves. */
  dress() {
    const l = this.look, s = this.root.style
    s.setProperty('--turn', l.mirror ? -1 : 1)
    s.setProperty('--zoom', l.zoom ?? 1)
    s.setProperty('--tone', (l.light ?? 1) === 1 ? 'none' : `brightness(${l.light})`)
    s.setProperty('--melt', 6 + (l.soft ?? 0.35) * 34 + '%')
    this.root.classList.toggle('fade', l.bg === 'fade' && !this.plain)
    this.root.classList.toggle('open', open_(l) && !this.plain && !this.unable)
  }
  colours() { return { ...this.look, rimColour: this.look.rimColour || getComputedStyle(document.documentElement).getPropertyValue('--main-flat').trim() } }

  // ---------------------------------------------------------------- the worker

  work() {
    if (!worked(this.look) || !this.source || this.plain) { this.rest(); return }
    const track = this.source.getVideoTracks()[0]?.clone()
    if (!track || !window.MediaStreamTrackProcessor) return
    // whoever hides the room does not want to see it on the big screen for a second first
    if (!this.unable && !this.worker) this.root.classList.add('soon')
    this.track?.stop()
    this.track = track
    const stream = new MediaStreamTrackProcessor({ track, maxBufferSize: 1 }).readable
    if (this.worker) { this.worker.postMessage({ stream }, [stream]); return }
    this.canvas = h('canvas')
    const canvas = this.canvas.transferControlToOffscreen(), w = this.worker = new Worker(new URL('worker.js', import.meta.url), { type: 'module' })
    w.onmessage = e => {
      if (w !== this.worker) return
      const m = e.data
      if (m.drawn) { if (!this.canvas.isConnected) this.root.append(this.canvas); this.root.classList.add('worked'); this.root.classList.remove('soon'); this.unable = false; this.dress() }
      if (m.width) this.sized(m.width, m.height)
      if (m.fps) this.stats = m
      if (m.failed) this.broken(m.failed)
    }
    w.onerror = e => { if (w === this.worker) this.broken(e.message) }
    w.postMessage({ canvas, stream, look: this.colours(), limit: this.limit, rate: this.rate }, [canvas, stream])
    this.picture()
  }
  async picture() {
    const name = this.look.bg === 'picture' && this.look.picture, w = this.worker
    if (!name) { w.postMessage({ picture: null }); return }
    try {
      const im = new Image()
      im.crossOrigin = 'anonymous'
      im.src = name.startsWith('img/') ? name : userFile(name)
      await im.decode()
      const k = Math.min(1, 1920 / Math.max(im.naturalWidth, im.naturalHeight))
      const b = await createImageBitmap(im, { resizeWidth: Math.round(im.naturalWidth * k), resizeHeight: Math.round(im.naturalHeight * k) })
      if (w === this.worker) w.postMessage({ picture: b }, [b])
    } catch (e) { report('camera picture', e) }
  }
  rest() {
    this.worker?.terminate()
    this.worker = null
    this.track?.stop()
    this.track = null
    this.canvas?.remove()
    this.canvas = null
    this.stats = null
    this.root.classList.remove('worked', 'soon')
  }
  /** It tries again a moment later; when it never works, the picture is shown as it is, and the user is told. */
  broken(text) {
    report('camera background', text)
    this.rest()
    this.tries = (this.tries ?? 0) + 1
    this.root.classList.add('soon')
    if (this.tries < 3) { setTimeout(() => { if (!this.gone && !this.worker) this.work() }, 1500 * this.tries); return }
    this.unable = true
    this.root.classList.remove('soon')
    this.dress()
    ask('cam.fault', { cam: this.id, text: 'เครื่องนี้ตัดฉากหลังไม่ได้ จึงแสดงภาพปกติ' }).catch(() => {})
  }

  close() { this.gone = true; this.close_(); this.rest(); this.video.srcObject = null; this.root.remove() }
}
