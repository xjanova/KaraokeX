// The video on stage. A page of the XMAN Studio site plays it inside a frame; this file steers that page and tells
// the program where it is. The second screen shows the same film without sound and follows the first.
import { S, h, on, ask, main, onAir, sings } from './core.js'
import { userFile } from './host.js'

const cover = h('img', { alt: '' }), wait = h('div.spinner')
export const root = h('div.videobox', { hidden: true }, cover, wait)
let frame = null, uid = 0, origin = '', ready = false, sent = {}, place = 0, placeAt = 0, moving = false, movedAt = 0, toldAt = 0, syncAt = 0

const post = m => frame?.contentWindow?.postMessage(m, origin)
const tellNow = (cmd, m) => { if (main) ask(cmd, { uid, ...m }).catch(() => {}) }
// a player of YouTube may not be sent on to another site
export const showing = () => !onAir && S.state.now?.video > 0 && (S.state.phase === 'singing' || S.state.phase === 'loading') && sings()

function drop() { frame?.remove(); frame = null; ready = moving = false }

function open(v) {
  drop()
  uid = v.uid
  origin = new URL(v.url).origin
  sent = {}
  place = 0
  frame = h('iframe', { src: v.url, allow: 'autoplay; encrypted-media', sandbox: 'allow-scripts allow-same-origin allow-presentation', title: 'วีดีโอคาราโอเกะ', tabindex: '-1' })
  root.append(frame)
}

/** Sends only what has changed since the last time. */
function steer() {
  const v = S.state.video
  if (!ready || !v) return
  const volume = main ? v.volume : 0
  if (sent.volume !== volume) post({ kx: 'volume', v: sent.volume = volume })
  if (sent.playing !== S.state.playing) { sent.playing = S.state.playing; movedAt = performance.now(); post({ kx: S.state.playing ? 'play' : 'pause' }) }
}

export function state() {
  const v = sings() && !onAir ? S.state.video : null // a screen that shows something else does not load the film
  root.hidden = !showing()
  if (!root.hidden) { const file = S.song?.video && S.song.cover ? userFile(S.song.cover) : ''; cover.hidden = !file || ready; if (file && cover.getAttribute('src') !== file) cover.src = file }
  if (!v) { if (frame) drop() } else if (!frame || uid !== v.uid) open(v)
  wait.hidden = ready
  steer()
}

addEventListener('message', e => {
  if (!frame || e.source !== frame.contentWindow || e.origin !== origin || !e.data || typeof e.data !== 'object') return
  const m = e.data, now = performance.now()
  if (m.kx === 'ready') {
    ready = true
    sent = {}
    const at = S.state.video?.at ?? 0
    if (at > 1.5) post({ kx: 'seek', t: at }) // the screen was loaded again in the middle of the song
    tellNow('video.ready', { seconds: +m.seconds || 0, source: String(m.source ?? '') })
    state()
  } else if (m.kx === 'state') {
    const t = +m.t || 0, changed = !!m.playing !== moving
    if (Math.abs(t - place) > 0.05) { movedAt = now; frame.classList.remove('touch') }
    place = t
    placeAt = now
    moving = !!m.playing
    if (changed || now - toldAt > 200) { toldAt = now; tellNow('video.state', { t, seconds: +m.seconds || 0, playing: moving }) }
  } else if (m.kx === 'ended') tellNow('video.ended')
  else if (m.kx === 'error') tellNow('video.failed', { code: String(m.code ?? ''), text: String(m.message ?? '') })
})

on('seek', m => { if (ready) { place = m.t / 1000; placeAt = performance.now(); post({ kx: 'seek', t: place }) } })
on('clock', m => {
  const now = performance.now()
  if (main || !ready || now - syncAt < 4000) return
  const here = place + (moving ? (now - placeAt) / 1000 : 0)
  if (Math.abs(here - m.t / 1000) > 0.8) { syncAt = now; post({ kx: 'seek', t: m.t / 1000 }) }
})

// The mouse belongs to the program, so that the bar and the keys work over the film. When the film does not move
// although it should (YouTube asks something or shows an advert), the page gets the mouse: nothing of theirs is blocked.
setInterval(() => { if (ready && sent.playing && performance.now() - movedAt > 2500) frame.classList.add('touch') }, 500)
