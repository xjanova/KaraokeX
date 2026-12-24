// Where the picture of a camera comes from. A camera of this PC is opened by the page itself; a phone sends its picture
// straight to the page, and the program only carries the letters with which the two find each other.
import { S, on, ask } from '../core.js'

const feeds = new Map()
const cameraOf = id => S.cams.list.find(c => c.id === id)
const sleep = ms => new Promise(r => setTimeout(r, ms))

class Feed {
  users = new Set()
  stream = null
  stopped = false
  constructor(id) { this.id = id }
  give(stream) { this.stream = stream; for (const u of this.users) u(stream) }
}

/** The picture of a camera, shared by everybody on this page who shows it. heard(stream or null) is called at every change. */
export function open(cam, heard) {
  let f = feeds.get(cam.id)
  if (!f) feeds.set(cam.id, f = cam.phone ? new Phone(cam.id) : new Usb(cam.id))
  clearTimeout(f.end)
  f.users.add(heard)
  if (f.stream) queueMicrotask(() => { if (f.users.has(heard)) heard(f.stream) })
  return () => {
    f.users.delete(heard)
    // another view may want it in a moment: a camera takes a second to wake up
    if (!f.users.size) f.end = setTimeout(() => { feeds.delete(cam.id); f.stopped = true; f.stop() }, 1200)
  }
}

// ---------------------------------------------------------------- cameras of this PC

let plugged = () => {}
navigator.mediaDevices?.addEventListener('devicechange', () => plugged())
const change = () => new Promise(r => { const before = plugged; plugged = () => { before(); r() } })

export const problems = {
  NotAllowedError: 'Windows ไม่ให้โปรแกรมใช้กล้อง เปิดสิทธิ์กล้องให้แอปเดสก์ท็อปก่อนนะคะ', NotReadableError: 'กล้องนี้ถูกโปรแกรมอื่นใช้อยู่ ปิดโปรแกรมนั้นก่อน',
  NotFoundError: 'ไม่พบกล้องนี้ ตรวจสาย USB', OverconstrainedError: 'ไม่พบกล้องนี้ ตรวจสาย USB',
}
const sizes = { 480: [640, 480], 720: [1280, 720], 1080: [1920, 1080] }

/** The cameras of this PC with their names, which the browser tells only after one of them was opened once. */
export async function devices() {
  const look = async () => (await navigator.mediaDevices.enumerateDevices()).filter(d => d.kind === 'videoinput')
  const all = await look()
  if (all.length && all.every(d => d.label)) return all
  const s = await navigator.mediaDevices.getUserMedia({ video: true, audio: false })
  s.getTracks().forEach(t => t.stop())
  return look()
}

class Usb extends Feed {
  constructor(id) { super(id); this.run() }
  async run() {
    while (!this.stopped) {
      const cam = cameraOf(this.id)
      if (!cam) { await sleep(1000); continue }
      const [w, hh] = sizes[cam.look.size] ?? sizes[720]
      const want = device => navigator.mediaDevices.getUserMedia({ audio: false, video: { deviceId: { exact: device }, width: { ideal: w }, height: { ideal: hh }, frameRate: { ideal: 30 } } })
      let problem = ''
      try {
        let s
        try { s = await want(cam.device) }
        catch (e) {
          // the browser sometimes gives a camera a new number; its name is still the same
          if (!cam.label || !['OverconstrainedError', 'NotFoundError'].includes(e.name)) throw e
          const same = (await devices()).find(d => d.label === cam.label && d.deviceId !== cam.device)
          if (!same) throw e
          s = await want(same.deviceId)
          ask('cam.add', { device: same.deviceId, label: same.label, moved: true }).catch(() => {})
        }
        if (this.stopped) { s.getTracks().forEach(t => t.stop()); return }
        this.size = cam.look.size
        const track = s.getVideoTracks()[0], gone = new Promise(r => { track.onended = r; this.again = r })
        this.give(s)
        this.tell('')
        await gone
        s.getTracks().forEach(t => t.stop())
        this.give(null)
        continue
      } catch (e) { problem = problems[e.name] ?? 'เปิดกล้องนี้ไม่ได้ ถอดสายแล้วเสียบใหม่นะคะ' }
      this.tell(problem)
      await Promise.race([sleep(4000), change()])
    }
  }
  tell(text) { if (this.told === text) return; this.told = text; ask('cam.fault', { cam: this.id, text }).catch(() => {}) }
  /** The user wants finer or coarser pictures. */
  look(cam) { if (this.stream && this.size !== cam.look.size) this.again?.() }
  stop() { this.again?.(); this.stream?.getTracks().forEach(t => t.stop()) }
}

// ---------------------------------------------------------------- phones

const gathered = pc => new Promise(done => {
  const look = () => { if (pc.iceGatheringState === 'complete') done() }
  pc.addEventListener('icegatheringstatechange', look)
  setTimeout(done, 1500)
  look()
})
/** Asks the phone to begin with a good picture: in a home network there is no reason to start small. */
function eager(sdp) {
  const lines = sdp.split('\r\n'), wish = 'x-google-start-bitrate=3000;x-google-min-bitrate=1000;x-google-max-bitrate=6000'
  for (const [, type] of sdp.matchAll(/a=rtpmap:(\d+) (?:VP8|VP9|H264|AV1)\/90000/g)) {
    const i = lines.findIndex(l => l.startsWith(`a=fmtp:${type} `))
    if (i >= 0) lines[i] += ';' + wish; else lines.splice(lines.findIndex(l => l.startsWith(`a=rtpmap:${type} `)) + 1, 0, `a=fmtp:${type} ${wish}`)
  }
  return lines.join('\r\n')
}

class Phone extends Feed {
  /** Since when a phone that is here has been asked for its picture in vain; 0 while the picture comes. */
  since = 0
  constructor(id) { super(id); this.join() }
  leave() {
    clearTimeout(this.timer)
    if (this.peer) ask('cam.link', { cam: this.id, peer: this.peer, bye: true }).catch(() => {})
    this.peer = ''
    if (this.pc) { this.pc.onconnectionstatechange = this.pc.ontrack = null; this.pc.close(); this.pc = null }
    if (this.stream) this.give(null)
  }
  join() {
    this.leave()
    const cam = cameraOf(this.id)
    this.came = cam?.came
    if (this.stopped || !cam?.live) { this.since = 0; return } // comes back by itself, see below
    this.since ||= performance.now()
    this.peer = crypto.randomUUID()
    ask('cam.link', { cam: this.id, peer: this.peer, want: true }).catch(() => {})
    // a phone that came through the site hears this only when it asks there again, up to four seconds later
    this.timer = setTimeout(() => this.join(), cam.web ? 20_000 : 9000)
  }
  async heard(m) {
    if (m.peer !== this.peer) return
    if (m.gone) { this.join(); return }
    const pc = this.pc = new RTCPeerConnection()
    pc.ontrack = e => { clearTimeout(this.timer); this.give(new MediaStream([e.track])) }
    pc.onconnectionstatechange = () => {
      clearTimeout(this.timer)
      if (pc.connectionState === 'failed') this.join()
      else if (pc.connectionState === 'connected') this.since = 0
      else this.timer = setTimeout(() => this.join(), pc.connectionState === 'connecting' && cameraOf(this.id)?.web ? 13_000 : 6000)
    }
    await pc.setRemoteDescription({ type: 'offer', sdp: m.sdp })
    await pc.setLocalDescription(await pc.createAnswer())
    await gathered(pc)
    if (this.pc === pc) ask('cam.link', { cam: this.id, peer: this.peer, sdp: eager(pc.localDescription.sdp) }).catch(() => {})
  }
  /** The phone may have opened its page anew or said goodbye: the old connection would take ten seconds to notice. */
  look(cam) { if (cam.came !== this.came || cam.live && !this.peer) this.join(); else if (!cam.live && this.peer && this.pc?.connectionState !== 'connected') this.leave() }
  stop() { this.leave() }
}
on('cam.link', m => feeds.get(m.cam)?.heard?.(m).catch(e => { console.error(e); feeds.get(m.cam)?.join() }))
/** Milliseconds for which a phone has been here without its picture getting through: it is in another network, most likely. */
export const waiting = id => { const t = feeds.get(id)?.since; return t ? performance.now() - t : 0 }
/** Called after S.cams has changed. */
export function changed() { for (const [id, f] of feeds) { const cam = cameraOf(id); if (cam) f.look(cam) } }
