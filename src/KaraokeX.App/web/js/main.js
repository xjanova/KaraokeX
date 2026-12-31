import { connect, ask, tell, on, emit, report } from './host.js'
import * as clock from './clock.js'
import { S, main, screenId, onAir, h, fill, icon, ui, scene, sings, withBand, low, setUi, avatars, face, toast, leave } from './core.js'
import * as stage from './stage.js'
import * as bar from './bar.js'
import * as sheet from './sheet.js'
import * as songs from './songs.js'
import * as result from './result.js'
import * as fx from './fx.js'
import * as backdrop from './backdrop.js'
import * as visual from './visual.js'
import { loadFont } from './lyrics.js'
import { qr } from './gifts.js'
import './sound.js'
import * as settings from './settings.js'
import * as library from './library.js'
import * as about from './about.js'
import { newsBox, news as showNews } from './xman.js'
import * as video from './video.js'
import * as mic from './mic.js'
import * as cams from './cams.js'
import { changed as camerasChanged } from './cam/feed.js'
import * as wall from './wall.js'
import * as cheer from './cheer.js'
import './honours.js'
import './live.js'
import * as setup from './setup.js'
import './tour.js'

const root = document.getElementById('app')
addEventListener('error', e => report('error', e.error ?? e.message))
addEventListener('unhandledrejection', e => report('promise', e.reason))
addEventListener('contextmenu', e => { if (!e.target.closest('input')) e.preventDefault() })


// ---------------------------------------------------------------- the band is only loaded when somebody wants to see it
let band = null, bandAsked = false
async function useBand() {
  const canvas = document.getElementById('band')
  if (!withBand()) { canvas.classList.remove('on'); band?.stop(); return }
  if (!bandAsked) {
    bandAsked = true
    try { const m = await import('./band/band.js'); band = await m.create(canvas); window.kxBand = band } catch (e) { report('band', e); toast('การ์ดจอนี้แสดงวงดนตรี 3 มิติไม่ได้ ใช้ธีมอื่นได้ตามปกติ', 'error'); return }
    if (S.song) band.load(S.song)
    if (!withBand()) return // the user may have changed the target while WebGL warmed up
  }
  if (!band) return
  band.look(ui('theme'))
  canvas.classList.add('on')
}

// ---------------------------------------------------------------- views
const audience = h('div.audience', { hidden: true }), news = main ? null : newsBox(false)
function audienceView() {
  if (audience.hidden) return
  const now = S.state.phase !== 'idle' && S.state.now
  fill(audience, h('div.logo', h('b', 'Karaoke'), h('i', 'X')), now && h('div.nowline.panel', icon('mic'), h('span.muted', 'กำลังร้อง'), h('b.clip', now.title), now.singer && h('span.clip', now.singer)), h('div.audcols',
    h('section.panel.crest', h('h2', 'เพลงต่อไป'), S.queue.length ? S.queue.slice(0, 5).map((q, i) => h('div.item.card', h('span.n.num', i + 1), face(q.person, q.singer, q.avatar), h('div.names', h('div.t.clip', q.title), h('div.a.clip', [q.singer, q.artist].filter(Boolean).join(' · '))))) : h('p.muted', 'รอเพลงแรกของคืนนี้')),
    S.ranking.length ? h('section.panel.crest', h('h2', 'อันดับวันนี้'), S.ranking.map(p => h('div.rank.card', h('span.medalno', { class: 'm' + p.rank }, p.rank), face(p.person, p.singer, p.avatar), h('div.grow', h('div.clip', p.singer || 'ไม่ระบุชื่อ'), h('small.clip.muted', p.title)), h('b.num', p.total)))) : null,
    S.phone.on && S.phone.url ? h('section.panel.crest.scan', h('h2', 'ส่งของขวัญ · จองเพลง'), qr(S.phone.url), h('p', 'สแกนด้วยมือถือ')) : null, news))
  news.draw()
}

let phase = ''
function view() {
  const p = S.state.phase, idle = p === 'idle', done = p === 'result' || p === 'listening', list = !main && (scene() === 'queue' || idle && sings())
  songs.home.hidden = !idle || !main
  if (audience.hidden === list) { audience.hidden = !list; audienceView() }
  stage.root.hidden = !(stage.bare() || sings() && !idle && !done)
  result.show(done && sings() ? S.result : null)
  result.state()
  document.body.dataset.scene = scene()
  if (p !== phase) {
    const from = phase
    phase = p
    document.body.dataset.phase = p
    if (main) songs.dock(!idle)
    if (idle && sheet.name() === 'songs') sheet.close()
    if (idle) { stage.load(null); band?.load(null) }
    if (idle && main && from) songs.find()
    audienceView()
    if (p === 'loading') stage.root.dataset.began = '0'
    wake()
    stage.size()
  }
  stage.state()
  bar.state()
  songs.queue()
  band?.state?.()
  cams.draw()
  wall.draw()
}

// ---------------------------------------------------------------- the bar goes away while somebody sings
let awake = 0
function wake() { awake = performance.now(); document.body.classList.remove('idlemouse'); bar.root.classList.remove('away') }
function doze(now) {
  if (S.state.phase !== 'singing' || !S.state.playing || sheet.name() || document.getElementById('layer').firstChild || bar.root.matches(':hover') || now - awake < 4000) return
  bar.root.classList.add('away')
  document.body.classList.add('idlemouse')
}
for (const e of ['pointermove', 'pointerdown', 'keydown', 'wheel']) addEventListener(e, m => { if (e !== 'pointermove' || Math.abs(m.movementX) + Math.abs(m.movementY) > 0) wake() }, { passive: true })

// ---------------------------------------------------------------- messages
on('state', m => { S.state = m; view() })
on('clock', m => clock.heard(m))
on('seek', m => { clock.jump(m.t); stage.jumped(m.t); band?.jumped(m.t) })
on('song', m => { S.song = m; clock.jump(0); stage.load(m); band?.load(m); bar.state() })
on('result', m => { S.result = m; S.ranking = m.top; if (phase === 'result') view() })
on('queue', m => { S.queue = m.queue; bar.queue(); songs.queue(); audienceView(); wall.draw() })
on('library', () => songs.library())
on('pads', m => { S.pads = m.pads })
on('phone', () => { audienceView(); wall.draw() })
on('singers', () => songs.singers())
on('ui', m => { S.ui = m.ui; applied(m.ui) })
on('ui-changed', set => applied(set))
on('screens', () => applied())
on('air', () => { if (main) bar.state() })
on('cams', () => { camerasChanged(); cams.draw() })
cams.onchanged(() => { document.documentElement.toggleAttribute('data-low', low()); stage.parts(); band?.resize() })
on('sheet', m => { bar.opened(m.name); wake(); stage.size() })
on('resized', () => stage.size())
on('voice', m => band?.voice(m))
on('gift', m => { S.state.coins = m.coins; band?.gift(m) })

let last = ''
function applied() {
  const now = JSON.stringify([S.ui, S.own])
  if (now === last) return
  last = now
  const theme = ui('theme'), d = document.documentElement
  if (d.dataset.theme !== theme || !theme) d.dataset.theme = theme
  d.toggleAttribute('data-low', low())
  d.style.setProperty('--scale', ui('scale'))
  d.style.setProperty('--dim', ui('dim'))
  backdrop.setTheme(theme)
  stage.lane.theme()
  songs.theme()
  loadFont().then(() => stage.size())
  stage.strip.theme()
  stage.parts()
  bar.shown()
  useBand()
  if (phase) view()
  resize()
}

function resize() {
  fx.resize()
  backdrop.resize()
  sheet.place()
  cams.resize()
  stage.size()
  band?.resize()
}
addEventListener('resize', resize)

// ---------------------------------------------------------------- keys
const typing = e => e.target.closest?.('input:not([type=range]),select,[role=dialog]')
addEventListener('keydown', e => {
  if (e.key === 'Escape') { const d = document.querySelector('#layer>.shade:last-child'); if (d) d.close(); else if (sheet.name()) sheet.close(); else if (S.state.full && phase === 'singing') tell('fullscreen', { on: false }); return }
  if (!main) return
  if (e.key === 'F1') { e.preventDefault(); emit('tour.open'); return }
  if (e.key === 'F11') { e.preventDefault(); tell('fullscreen'); return }
  if (typing(e) || e.ctrlKey || e.altKey || e.metaKey) return
  const s = S.state, song = s.phase === 'singing' || s.phase === 'listening'
  const k = e.code
  const act = {
    Space: () => song ? tell('pause') : phase !== 'loading' && S.queue.length && tell('start'), KeyN: () => phase !== 'idle' && leave('next'), Enter: stage.lyrics.skip, NumpadEnter: stage.lyrics.skip, Slash: openSongs, KeyG: () => sheet.toggle('gifts'), KeyR: () => sheet.toggle('honours'), KeyM: () => tell('mic', { on: !s.mic.on }), KeyS: () => sheet.toggle('sound'), KeyL: () => sheet.toggle('live'), KeyC: () => setUi({ chords: !ui('chords') }), KeyT: () => setUi({ tab: !ui('tab') }),
    Equal: () => tell('key', { d: 1 }), NumpadAdd: () => tell('key', { d: 1 }), Minus: () => tell('key', { d: -1 }), NumpadSubtract: () => tell('key', { d: -1 }), BracketLeft: () => tell('tempo', { d: -0.05 }), BracketRight: () => tell('tempo', { d: 0.05 }),
    ArrowLeft: () => song && tell('seek', { t: clock.position() - 5000 }), ArrowRight: () => song && tell('seek', { t: clock.position() + 5000 }), ArrowUp: () => tell('volume', { music: Math.min(1.2, s.music + 0.05) }), ArrowDown: () => tell('volume', { music: Math.max(0, s.music - 0.05) }),
  }[k]
  if (act) { if (/Space|Enter/.test(k) && e.target.closest?.('button')) return; e.preventDefault(); if (!e.repeat || k.startsWith('Arrow')) act(); return }
  const pad = /^(Digit|Numpad)([1-8])$/.exec(k)
  if (pad && !e.repeat && S.pads[pad[2] - 1]) { tell('pad', { id: S.pads[pad[2] - 1].id }); return }
  if (phase === 'idle' && e.key.length === 1 && /\p{L}/u.test(e.key)) songs.focus() // start typing to search
})
function openSongs() { if (phase === 'idle') songs.focus(); else { sheet.open('songs'); setTimeout(songs.focus, 50) } }

// ---------------------------------------------------------------- one loop for everything that moves
let before = 0, tick = 0, skip = 1, hz = 60, moved = 0
const gaps = []
function loop(now) {
  requestAnimationFrame(loop)
  gaps.push(now - before)
  before = now
  if (gaps.length === 40) { const g = gaps.splice(0).sort((a, b) => a - b)[12]; if (g > 2) hz = 1000 / g }
  const lively = S.state.playing || fx.busy() || now - awake < 3500
  skip = Math.max(1, Math.round(hz / (lively && !onAir ? 50 : onAir ? 30 : 25)))
  if (++tick % skip) return
  const dt = Math.min(0.05, (now - moved) / 1000)
  moved = now
  const t = clock.position(now) + 12 // what is drawn now is seen a moment later
  try {
    const film = video.showing() || cams.covers() // it covers the pictures behind it
    if (!film) backdrop.frame(t, dt)
    if (!stage.root.hidden) stage.frame(t, dt)
    const panel = visual.frame(now, t, film)
    if (band && withBand() && !film) band.frame(t, dt, panel)
    fx.frame(dt)
    result.frame(dt)
    if (main) bar.frame(t, dt)
  } catch (e) { report('frame', e) }
  doze(now)
}

async function start() {
  await connect()
  const m = await ask('init')
  Object.assign(S, { version: m.version, build: m.build, license: m.license, xman: m.xman, update: m.update, large: m.large, library: m.library, state: m.state, song: m.song, result: m.result, queue: m.queue, options: m.options, singers: m.singers, pads: m.pads, ranking: m.ranking, gifts: m.gifts, presets: m.presets, programs: m.programs, drums: m.drums, families: m.families, devices: m.devices, phone: onAir ? {} : m.phone, ui: m.ui, screens: m.screens, own: m.screens.find(s => s.id === screenId)?.ui ?? {}, cams: m.cams, air: m.air, givers: m.givers, favourites: new Set(m.favourites), people: new Map(m.people.map(p => [p.id, p])), ranks: m.ranks, gold: m.gold })
  await Promise.all(Array.from({ length: 8 }, (_, i) => new Promise(done => { const im = new Image(); im.onload = () => { avatars.add(i + 1); done() }; im.onerror = done; im.src = `img/avatars/${i + 1}.png` })))
  sheet.define('songs', 'เพลงและคิว', 'right', () => ({ body: songs.drawer, shown: () => songs.find() }), { width: '40rem' })
  root.replaceChildren(stage.root, result.root, songs.home, ...(main ? [sheet.root, bar.root] : [wall.sign, wall.root, audience, wall.foot]), cheer.root)
  emit('coins', { coins: m.coins })
  library.watch(root)
  applied()
  await loadFont()
  if (S.song) { stage.load(S.song); band?.load(S.song) }
  songs.library()
  songs.singers()
  bar.queue()
  phase = ''
  view()
  showNews()
  if (main) { songs.find(); if (m.welcome) setup.open(); about.remind(); mic.check() }
  resize()
  if (onAir) { document.documentElement.toggleAttribute('data-air', true); (await import('./air.js')).ready() }
  window.kx = { S, clock, stage, sheet, settings, tell, ask, fx }
}
on('reconnected', () => location.reload())
start().catch(e => { report('start', e); document.getElementById('app').textContent = 'เปิดหน้าจอไม่สำเร็จ ลองปิดแล้วเปิดโปรแกรมใหม่' })
requestAnimationFrame(loop)
