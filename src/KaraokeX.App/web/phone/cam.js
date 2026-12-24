// A phone as a camera for the karaoke screens. The page lives in two places: on the PC itself (https with the PC's own
// certificate) and on the XMAN Studio site (data-api and data-room on <html>). Both take the same letter, "this is what
// I say, give me what came after number n", and answer with messages from the karaoke program. Only these few words go
// through them; the picture goes straight to the screens in the same house.
const place = document.documentElement.dataset, api = place.api || 'link', room = place.room || ''
const app = document.getElementById('app')

const I = {
  camera: '<rect x="2.500" y="6" width="13" height="12" rx="2.500"/><path d="M15.500 10.500 21.500 7v10l-6-3.500z"/>',
  flip: '<path d="M4 9a8 8 0 0 1 14.500-2M20 4v4h-4M20 15a8 8 0 0 1-14.500 2M4 20v-4h4"/>',
  light: '<path d="M8 3h8v4l-2 3v11h-4V10L8 7zM8 7h8"/>',
  stop: '<rect class="f" x="6" y="6" width="12" height="12" rx="2"/>',
}
const icon = name => { const t = document.createElement('template'); t.innerHTML = `<svg viewBox="0 0 24 24" aria-hidden="true">${I[name]}</svg>`; return t.content.firstChild }
function h(tag, props, ...kids) {
  const [name, ...cls] = tag.split('.'), e = document.createElement(name)
  e.className = cls.join(' ')
  for (const k in props) if (props[k] != null) k.startsWith('on') ? e.addEventListener(k.slice(2), props[k]) : k in e ? e[k] = props[k] : e.setAttribute(k, props[k])
  e.append(...kids.flat().filter(x => x != null && x !== false))
  return e
}
const sleep = ms => new Promise(r => setTimeout(r, ms))
const kept = { get: k => { try { return localStorage.getItem(k) } catch { return null } }, set: (k, v) => { try { localStorage.setItem(k, v) } catch { /* private window */ } } }

// who this phone is: a secret between it and the program, so that nobody else can speak for it
const fresh = () => [...crypto.getRandomValues(new Uint8Array(16))].map(b => b.toString(16).padStart(2, '0')).join('')
const me = kept.get('kx-cam') ?? fresh()
kept.set('kx-cam', me)

// scanning twice opens this page twice on one phone; the page that opened the camera last goes on
const twin = self.BroadcastChannel && new BroadcastChannel('kx-cam')
if (twin) twin.onmessage = () => { if (stream && !over) end('กล้องนี้ย้ายไปแท็บที่เปิดล่าสุดแล้ว ปิดแท็บนี้ได้เลย') }

let stream = null, facing = kept.get('kx-cam-side') === 'environment' ? 'environment' : 'user', name = kept.get('kx-cam-name') ?? ''
// air: on stage. known: the program has answered. far: phone and screen know each other, but no picture gets through
let air = false, known = false, far = false, over = '', lost = 0, view = null
const peers = new Map()
/** The picture arrives at one of the screens. */
const joined = () => [...peers.values()].some(p => p.connectionState === 'connected')

// ---------------------------------------------------------------- the camera

const reasons = {
  NotAllowedError: 'เบราว์เซอร์ยังไม่ได้รับอนุญาตให้ใช้กล้อง กดอนุญาต แล้วลองใหม่ ถ้าไม่มีหน้าต่างถาม ให้เปิดสิทธิ์กล้องของเบราว์เซอร์ในการตั้งค่ามือถือ',
  NotFoundError: 'ไม่พบกล้องในเครื่องนี้', NotReadableError: 'กล้องถูกแอปอื่นใช้อยู่ ปิดแอปนั้นก่อน แล้วลองใหม่',
}
async function openCamera() {
  if (!navigator.mediaDevices?.getUserMedia) throw new Error('แอปที่เปิดหน้านี้อยู่ใช้กล้องไม่ได้ เปิดลิงก์นี้ด้วย Chrome หรือ Safari แทนนะคะ')
  stream?.getTracks().forEach(t => t.stop()) // most phones have only one camera open at a time
  try { stream = await navigator.mediaDevices.getUserMedia({ audio: false, video: { facingMode: { ideal: facing }, width: { ideal: 1280 }, height: { ideal: 720 }, frameRate: { ideal: 30 } } }) }
  catch (e) { throw new Error(reasons[e.name] ?? 'เปิดกล้องไม่ได้ ลองใหม่อีกครั้งนะคะ') }
  const track = stream.getVideoTracks()[0]
  track.contentHint = 'motion'
  track.onended = () => { if (!document.hidden && !over) again() }
  // what the phone really opened: some have no camera on the wanted side
  facing = track.getSettings().facingMode || facing
  for (const pc of peers.values()) pc.getSenders()[0]?.replaceTrack(track).catch(() => {})
}
/** The other camera, or the same one after a call. Without one the phone says goodbye, or its last picture would stand on stage. */
async function again() { try { await openCamera(); live(); size() } catch (e) { leave(); end(e.message) } }

let lock = null
async function stayAwake() { try { lock = await navigator.wakeLock?.request('screen') } catch { /* low battery */ } }
document.addEventListener('visibilitychange', () => {
  if (document.hidden || !stream || over) return
  stayAwake()
  if (missed()) asking?.abort() // a request that slept with the phone is dead
  wake?.()
  const t = stream.getVideoTracks()[0]
  if (t.readyState === 'ended' || t.muted) again()
})

// ---------------------------------------------------------------- one connection for each screen that shows this phone

function drop(peer) {
  const pc = peers.get(peer)
  peers.delete(peer)
  if (pc) {
    if (pc.tried && Date.now() - pc.tried > 4000) far = true
    pc.onconnectionstatechange = null
    pc.close()
  }
  paint()
}
const gathered = pc => new Promise(done => {
  const look = () => { if (pc.iceGatheringState === 'complete') done() }
  pc.addEventListener('icegatheringstatechange', look)
  setTimeout(done, 1500)
  look()
})
async function send(peer) {
  drop(peer)
  if (peers.size >= 6 || !stream) return
  const pc = new RTCPeerConnection()
  peers.set(peer, pc)
  pc.addTrack(stream.getVideoTracks()[0], stream)
  pc.onconnectionstatechange = () => {
    if (pc.connectionState === 'connected') { pc.tried = 0; far = false }
    if (pc.connectionState === 'failed') { say({ t: 'gone', peer }); drop(peer) }
    paint()
  }
  await pc.setLocalDescription(await pc.createOffer())
  await gathered(pc)
  if (peers.get(peer) === pc) say({ t: 'offer', peer, sdp: pc.localDescription.sdp })
}
async function answered(peer, sdp) {
  const pc = peers.get(peer)
  if (!pc || pc.signalingState !== 'have-local-offer') return
  await pc.setRemoteDescription({ type: 'answer', sdp })
  // in one house the two find each other within a second
  if (pc.connectionState !== 'connected') pc.tried = Date.now()
  setTimeout(() => { if (pc.tried && peers.get(peer) === pc) { far = true; paint() } }, 5000)
  const sender = pc.getSenders()[0], p = sender.getParameters()
  if (p.encodings?.[0]) { p.encodings[0].maxBitrate = 5_000_000; p.degradationPreference = 'balanced'; await sender.setParameters(p).catch(() => {}) }
}

// ---------------------------------------------------------------- talking with the program

const out = []
// asking: the request on its way. waiting: it carries nothing of ours, so it may be cut short when there is something to say
let after = 0, count = 0, asking = null, waiting = false, wake = null, talking = false, heardAt = 0, told = ''
// what was heard here before, also by an earlier visit: an old goodbye must not end a new one
const here = location.pathname, past = (kept.get('kx-cam-heard') ?? '').split(' ')
let seen = past[0] === here ? +past[1] || 0 : 0

/** Numbered, so that a sentence that arrives twice is heard once. */
function letter(m) { count = Math.max(count + 1, Date.now()); return JSON.stringify({ ...m, n: count }) }
function say(m) {
  const text = letter(m)
  if (text.length > 16_000) { console.error('too long:', m.t); return } // nobody takes it, and it would hold up the rest
  out.push(text)
  if (waiting) asking.abort()
  wake?.()
}
/** The last word: it leaves even when the page is closed at the same moment. */
const leave = () => navigator.sendBeacon?.(api, new Blob([JSON.stringify({ room, me, after, send: [letter({ t: 'bye' })] })], { type: 'application/json' }))
/** The pause the site wants between two letters. It ends early when there is something to say. */
const rest = ms => new Promise(r => { const t = setTimeout(r, ms); wake = () => { clearTimeout(t); r() } })

/** Away for so long, asleep perhaps, that the program has given us up. */
const missed = () => heardAt > 0 && Date.now() - heardAt > 22_000

async function talk() {
  if (talking) return
  talking = true
  while (!over) {
    if (missed()) { heardAt = out.length = 0; hello(true) } // begin again; what was still to say is out of date
    const now = out.splice(0, 20), ask = asking = new AbortController()
    let slow = false
    const late = setTimeout(() => { slow = true; ask.abort() }, 25_000) // the program answers within 15 seconds
    try {
      waiting = !now.length
      const r = await fetch(api, { method: 'POST', headers: { 'Content-Type': 'application/json', Accept: 'application/json' }, body: JSON.stringify({ room, me, after, send: now }), signal: ask.signal })
      waiting = false
      if (!r.ok) {
        const e = await r.json().catch(() => ({}))
        // the site says in words that a room is gone; without them it is only being renewed
        if (r.status === 404 && (!room || e.error_code)) { end('QR นี้หมดอายุแล้ว สแกนใหม่จากจอคาราโอเกะนะคะ'); break }
        if (r.status === 400 && e.error) { end(e.error); break }
        if (r.status === 413 || r.status === 422) now.length = 0 // it would be refused every time
        throw new Error(String(r.status))
      }
      const { data } = await r.json()
      heardAt = Date.now()
      if (lost) { lost = 0; paint() }
      for (const m of data.messages) if (!over) await hear(m.data)
      after = data.after
      if (data.interval && !out.length && !over) await rest(data.interval)
    } catch (e) {
      waiting = false
      out.unshift(...now)
      if (e.name === 'AbortError' && !slow) continue // there is something to say, or the phone has slept
      lost++
      paint()
      await sleep(Math.min(5000, 700 * lost))
    } finally { clearTimeout(late) }
  }
  talking = false
}

async function hear(text) {
  try {
    const m = JSON.parse(text)
    if (m.n) {
      if (m.n <= seen) return
      seen = m.n
      kept.set('kx-cam-heard', `${here} ${seen}`)
    }
    known = true
    await heard(m)
  } catch (e) { console.error(e) }
}
async function heard(m) {
  if (m.t === 'who') hello(true)
  else if (m.t === 'want') send(m.peer).catch(e => console.error(e)) // several screens at once need not wait for each other
  else if (m.t === 'answer') await answered(m.peer, m.sdp)
  else if (m.t === 'drop') drop(m.peer)
  else if (m.t === 'air') { air = !!m.on; paint() }
  else if (m.t === 'full') end('ตอนนี้มีกล้องต่ออยู่เต็มแล้ว ให้เจ้าของเครื่องเอากล้องที่ไม่ใช้ออกก่อน')
  else if (m.t === 'end') end('เจ้าของเครื่องปิดกล้องนี้แล้ว ขอบคุณค่ะ')
}
/** back: nobody pressed anything, the phone only speaks up again. still: its picture went on all the time, so nothing has to begin anew. */
function hello(back) { told = ''; say({ t: 'hello', name, back, still: back && joined() || undefined }); size() }
function size() {
  const s = stream?.getVideoTracks()[0]?.getSettings(), now = s?.width ? `${s.width} ${s.height}` : ''
  if (now && now !== told) { told = now; say({ t: 'size', w: s.width, h: s.height }) }
}
addEventListener('pagehide', () => { if (stream && !over) leave() })
addEventListener('pageshow', e => { if (e.persisted && stream && !over) { hello(true); talk() } })

// ---------------------------------------------------------------- what the phone shows

function start(problem) {
  view = null
  const field = h('input', { type: 'text', maxLength: 24, placeholder: 'เช่น กล้องหน้าเวที', value: name, autocomplete: 'off' })
  const go = h('button.go', { type: 'button', onclick: async () => {
    go.disabled = true
    name = field.value.trim()
    kept.set('kx-cam-name', name)
    try { await openCamera() } catch (e) { start(e.message); return }
    over = ''
    lost = heardAt = 0
    out.length = 0
    twin?.postMessage(1)
    live()
    hello()
    talk()
  } }, problem ? 'ลองใหม่' : 'เปิดกล้อง')
  app.replaceChildren(h('main.start', {}, h('div.sign', {}, icon('camera')), h('h1', {}, 'ใช้มือถือเครื่องนี้เป็นกล้องของ KaraokeX'),
    problem ? h('p.bad', { role: 'alert' }, problem) : h('p.soft', {}, 'ภาพส่งตรงไปขึ้นจอคาราโอเกะในบ้านนี้เท่านั้น ไม่อัดเก็บ และไม่ส่งเสียงจากมือถือ'),
    // the page of the site opens from anywhere, but the picture needs the same network
    !!room && h('p.soft', {}, 'ต่อ Wi‑Fi เดียวกับเครื่องคาราโอเกะก่อนนะคะ'),
    h('label', {}, 'ชื่อกล้อง (ไม่ใส่ก็ได้)', field), go))
}

function live() {
  const track = stream.getVideoTracks()[0], can = track.getCapabilities?.() ?? {}
  const video = h('video', { autoplay: true, muted: true, playsInline: true })
  video.setAttribute('playsinline', '')
  video.srcObject = stream
  video.onresize = size
  const pill = h('div.pill', { role: 'status' }, h('i', {}), h('span', {}))
  const torch = h('button', { type: 'button', hidden: !can.torch, 'aria-pressed': 'false', onclick: async () => { const on = torch.getAttribute('aria-pressed') !== 'true'; try { await track.applyConstraints({ advanced: [{ torch: on }] }); torch.setAttribute('aria-pressed', String(on)) } catch { torch.hidden = true } } }, h('span', {}, icon('light')), 'ไฟ')
  const flip = h('button', { type: 'button', onclick: async () => { flip.disabled = true; facing = facing === 'user' ? 'environment' : 'user'; kept.set('kx-cam-side', facing); await again() } }, h('span', {}, icon('flip')), 'สลับกล้อง')
  const stop = h('button.stop', { type: 'button', onclick: () => { leave(); end('') } }, h('span', {}, icon('stop')), 'เลิกส่ง')
  const tip = h('div.tip', {}, 'วางมือถือแนวนอน ภาพจะเต็มจอพอดี')
  view = h('div.live', {}, video, pill, tip, h('div.keys', {}, torch, stop, flip))
  view.pill = pill
  view.classList.toggle('front', facing === 'user')
  app.replaceChildren(view)
  video.play().catch(() => {})
  stayAwake()
  paint()
}

function paint() {
  if (!view) return
  // without the internet the site is out of reach, but a picture that is on stage goes on
  const on = joined()
  const [cls, text] = air && on ? ['air', 'กำลังขึ้นจอ'] : lost > 1 ? ['off', 'หลุดจากเครื่องคาราโอเกะ กำลังต่อใหม่…']
    : far && !on ? ['off', 'ภาพยังไปไม่ถึงจอ ใช้ Wi‑Fi เดียวกับเครื่องคาราโอเกะ และกดอนุญาตถ้ามือถือถาม']
    : air ? ['ok', 'ต่อแล้ว ภาพจะขึ้นเมื่อจอเปิดรับกล้อง'] : known ? ['ok', 'ต่อแล้ว รอเจ้าของเครื่องกดขึ้นจอ'] : ['', 'กำลังต่อกับเครื่องคาราโอเกะ…']
  view.pill.className = 'pill ' + cls
  view.pill.lastChild.textContent = text
  view.classList.toggle('air', cls === 'air')
}

function end(text) {
  over = text || 'done'
  for (const p of [...peers.keys()]) drop(p)
  stream?.getTracks().forEach(t => t.stop())
  stream = null
  lock?.release?.().catch(() => {})
  air = known = far = false
  asking?.abort()
  wake?.()
  start(text)
}
start('')
