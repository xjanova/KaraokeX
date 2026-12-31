import { emit, on, ask, tell, report } from './host.js'
import { position } from './clock.js'

/** Everything the program told us, in one place. */
export const S = {
  role: new URLSearchParams(location.search).get('role') || 'main',
  state: { phase: 'idle', playing: false, key: 0, tempo: 1, coins: 0, mic: {} }, song: null, result: null, queue: [], library: {}, singers: { list: [], current: '' },
  favourites: new Set(), gifts: [], pads: [], ranking: [], options: {}, presets: [], programs: [], drums: {}, families: { melodic: [], drum: [] }, devices: { speakers: [], mics: [] }, phone: {},
  ui: {}, license: {}, xman: {}, update: { version: '', percent: -1 }, large: { state: 'none', percent: -1, mb: 0 },
  /** all screens, and the settings in which this one differs from the main window */
  screens: [], own: {}, cams: { list: [], pair: {} }, air: { on: false, places: [] }, givers: [], face: false,
  /** everybody with a level and a rank, by id; the ten ranks; the rules and wishes about silver coins; the room for gold */
  people: new Map(), ranks: [], coins: { wishes: [], log: [] }, gold: {},
}
export const main = S.role !== 'stage'
export const screenId = main ? 'main' : new URLSearchParams(location.search).get('screen') || 'main'
/** This is the hidden screen that is broadcast: what helps only people in this room does not belong on it. */
export const onAir = screenId === 'air'

const defaults = { theme: 'neon', bandOver: false, bandSize: 'full', lyricSize: 1, lyricFont: 'Mitr', lyricBold: true, lyricCenter: false, background: '', dim: 0, scale: 1, lane: true, hits: true, lights: true, crowd: true, quality: 'auto', camera: true, chords: false, tab: false, simpleChords: false, capo: '0', tabFrom: '',
  visual: 'off', visualStyle: 'wave',
  songcard: true, score: true, feed: true, gifts: true, foot: true, picture: '', pictureFit: 'cover', cam: 'full', camSize: 1, camX: null, camY: null, camPick: '', camFade: 1 }
/** What each scene brings along; a screen may still decide otherwise. */
const scenes = {
  singer: { lane: false, songcard: false, bandOver: false }, camera: { songcard: false, score: false, foot: false }, band: { songcard: false, score: false, foot: false },
  words: { score: false, songcard: false, lane: false, feed: false, gifts: false, foot: false, lyricSize: 1.4, dim: 0.8, lights: false }, gifts: { bandOver: false }, queue: { bandOver: false }, picture: { gifts: false }, black: { gifts: false },
}
export const sceneOf = own => own.scene ?? 'karaoke'
/** A setting as it counts on a screen: its own for this scene, its own, that of the scene, that of the main window, the standard. */
export const uiOf = (own, name) => { const s = sceneOf(own); return own[s + '.' + name] ?? own[name] ?? scenes[s]?.[name] ?? S.ui[name] ?? defaults[name] }
export const ui = name => uiOf(S.own, name)
export const scene = () => sceneOf(S.own)
/** This scene has words, or the film that brings its own. */
export const sings = () => ['karaoke', 'singer', 'words'].includes(scene())
export const visualScenes = ['karaoke', 'singer', 'band']
export const visualTarget = () => visualScenes.includes(scene()) ? ui('visual') : 'off'
/** The musicians are on stage: in a scene of their own, in their theme, or in another one. */
export const withBand = () => { const s = scene(); return s === 'band' || visualTarget() === 'led' || !['picture', 'black', 'words'].includes(s) && (ui('theme') === 'band' || !!ui('bandOver')) }
/** Somebody stands on stage, a musician or the singer from the camera: the words go below them. */
export const low = () => withBand() || S.face
export function setUi(set) { Object.assign(S.ui, set); emit('ui-changed', set); tell('ui', { set }) }

// kept here, so that everybody who listens sees the new state already
on('library', m => { S.library = m.library })
on('large', m => { S.large = m.large })
on('devices', m => { S.devices = m.devices })
on('singers', m => { S.singers = m.singers })
on('phone', m => { S.phone = onAir ? {} : m.phone })
on('screens', m => { S.screens = m.screens; S.own = S.screens.find(s => s.id === screenId)?.ui ?? {} })
on('cams', m => { S.cams = m.cams })
on('air', m => { S.air = m.air })
on('people', m => { S.people = new Map(m.people.map(p => [p.id, p])); drawFaces() })
on('person', m => { S.people.set(m.person.id, m.person); drawFaces(m.person.id) })
on('coins', m => { S.coins = m.coins })
on('gold', m => { S.gold = m.gold })
on('song', () => { S.sang = false })
on('score', m => { S.sang = m.sang })

export const clamp = (v, a, b) => Math.max(a, Math.min(b, v))
export const lerp = (a, b, k) => a + (b - a) * k
export const time = s => { s = Math.max(0, Math.round(s)); return `${Math.floor(s / 60)}:${String(s % 60).padStart(2, '0')}` }
export const count = n => Number(n || 0).toLocaleString('en-US')
export const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim()

/** Builds an element: h('div.card', { onclick }, child, 'text'). Text is always text, never markup. */
export function h(tag, props, ...kids) {
  const [name, ...cls] = tag.split('.')
  const e = document.createElement(name || 'div')
  if (cls.length) e.className = cls.join(' ')
  if (props != null && (props instanceof Node || typeof props !== 'object' || Array.isArray(props))) { kids.unshift(props); props = null }
  for (const k in props) {
    const v = props[k]
    if (v == null || v === false) continue
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v)
    else if (k === 'class') e.className += (e.className ? ' ' : '') + v
    else if (k === 'style') for (const s in v) s.startsWith('--') ? e.style.setProperty(s, v[s]) : e.style[s] = v[s]
    else if (typeof v !== 'string' && k in e) e[k] = v
    else e.setAttribute(k, v === true ? '' : v)
  }
  e.append(...kids.flat(9).filter(x => x != null && x !== false).map(x => x instanceof Node ? x : String(x)))
  return e
}
export const fill = (e, ...kids) => { e.replaceChildren(...kids.flat(9).filter(x => x != null && x !== false).map(x => x instanceof Node ? x : String(x))); return e }

const I = {
  play: '<path class="f" d="M7 4.5v15l13-7.5z"/>', pause: '<path class="f" d="M6 4h4.4v16H6zM13.6 4H18v16h-4.4z"/>', next: '<path class="f" d="M5 5v14l10-7z"/><path class="f" d="M16.5 5H19v14h-2.5z"/>', stop: '<rect class="f" x="5.5" y="5.5" width="13" height="13" rx="2"/>',
  mic: '<rect x="9" y="3" width="6" height="11" rx="3" class="f"/><path d="M5.5 11.5a6.5 6.5 0 0 0 13 0M12 18v3M8.5 21h7"/>', micoff: '<rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5.5 11.5a6.5 6.5 0 0 0 13 0M12 18v3M4 3l16 18"/>',
  gift: '<path d="M4 11h16v9H4zM3 7.5h18V11H3zM12 7.5V20M12 7.5C9 7.500 7 6 7.600 4.300 8.300 2.500 11.500 3.500 12 7.500zM12 7.500c3 0 5-1.500 4.400-3.200C15.700 2.500 12.500 3.500 12 7.500z"/>', search: '<circle cx="10.5" cy="10.5" r="6.500"/><path d="M15.500 15.500 21 21"/>',
  queue: '<path d="M4 6h11M4 12h11M4 18h7M18 9v9.500"/><circle class="f" cx="16" cy="18.500" r="2.300"/>', sliders: '<path d="M6 3v7M6 14v7M12 3v3M12 10v11M18 3v9M18 16v5M3.500 12h5M9.500 8h5M15.500 14h5"/>', sound: '<path class="f" d="M4 9.500v5h3.500L12 19V5L7.500 9.500z"/><path d="M15.500 8.500a5 5 0 0 1 0 7M18.300 5.700a9 9 0 0 1 0 12.600"/>',
  heart: '<path d="M12 20.500C5 15.500 3 12 3 8.800 3 6 5.200 4 7.700 4 9.500 4 11.200 5 12 6.700 12.800 5 14.500 4 16.300 4 18.800 4 21 6 21 8.800c0 3.200-2 6.700-9 11.700z"/>', gear: '<circle cx="12" cy="12" r="3.200"/><path d="M12 2.800v2.700M12 18.500v2.700M2.800 12h2.700M18.500 12h2.700M5.500 5.500l1.900 1.900M16.600 16.600l1.900 1.900M18.500 5.500l-1.900 1.900M7.400 16.600l-1.900 1.900"/>',
  screen: '<rect x="3" y="4" width="18" height="12" rx="2"/><path d="M8 20h8M12 16v4"/>', phone: '<rect x="7" y="2.500" width="10" height="19" rx="2.500"/><path d="M11 18.500h2"/>', close: '<path d="M5 5l14 14M19 5 5 19"/>', plus: '<path d="M12 5v14M5 12h14"/>', minus: '<path d="M5 12h14"/>',
  drag: '<g class="f"><circle cx="9" cy="6" r="1.500"/><circle cx="15" cy="6" r="1.500"/><circle cx="9" cy="12" r="1.500"/><circle cx="15" cy="12" r="1.500"/><circle cx="9" cy="18" r="1.500"/><circle cx="15" cy="18" r="1.500"/></g>', trash: '<path d="M4 6.500h16M9 6.500V4h6v2.500M6 6.500 7 20.500h10l1-14M10 10.500v6M14 10.500v6"/>',
  dice: '<rect x="4" y="4" width="16" height="16" rx="3.500"/><g class="f"><circle cx="8.500" cy="8.500" r="1.300"/><circle cx="15.500" cy="8.500" r="1.300"/><circle cx="12" cy="12" r="1.300"/><circle cx="8.500" cy="15.500" r="1.300"/><circle cx="15.500" cy="15.500" r="1.300"/></g>', clock: '<circle cx="12" cy="12" r="8.500"/><path d="M12 7v5l3.500 2"/>',
  fire: '<path d="M12 21c4 0 6.500-2.700 6.500-6.300 0-4-3-5.700-3.700-9.700-2.800 1.200-3.800 3.700-3.500 6C9.800 10.500 9.300 9.300 9.300 8 7 9.700 5.500 12 5.500 14.700 5.500 18.300 8 21 12 21z"/>', note: '<path d="M9 17.500V5l10-2v12.500"/><circle class="f" cx="6.700" cy="17.700" r="2.600"/><circle class="f" cx="16.700" cy="15.700" r="2.600"/>',
  folder: '<path d="M3 6.500h6l2 2.500h10v10.500H3z"/>', check: '<path d="M4.500 12.500 10 18 20 6.500"/>', up: '<path d="M12 19V5M6 11l6-6 6 6"/>', down: '<path d="M12 5v14M6 13l6 6 6-6"/>', save: '<path d="M12 3.500v11.500M7 10.500l5 5 5-5M4.500 20h15"/>', phones: '<path d="M4 15v-2.500a8 8 0 0 1 16 0V15"/><rect class="f" x="3" y="14" width="4.500" height="6.500" rx="1.800"/><rect class="f" x="16.500" y="14" width="4.500" height="6.500" rx="1.800"/>',
  repeat: '<path d="M4 11a7 7 0 0 1 12.500-3.500L19 10M19 4.500V10h-5.500M20 13a7 7 0 0 1-12.500 3.500L5 14M5 19.500V14h5.500"/>', palette: '<path d="M12 3a9 9 0 1 0 0 18c1.500 0 2-1 1.600-2.200-.5-1.500.4-2.800 2-2.800H18a3 3 0 0 0 3-3.200C20.700 7 17 3 12 3z"/><g class="f"><circle cx="7.500" cy="11.500" r="1.300"/><circle cx="10.500" cy="7.500" r="1.300"/><circle cx="15" cy="8" r="1.300"/></g>',
  keys: '<rect x="2.500" y="6" width="19" height="12" rx="2"/><path d="M6 10h.1M10 10h.1M14 10h.1M18 10h.1M7.500 14h9"/>', user: '<circle cx="12" cy="8" r="4"/><path d="M4.500 20.500c.8-4 3.600-6 7.500-6s6.700 2 7.500 6"/>', trophy: '<path d="M7 4h10v5a5 5 0 0 1-10 0zM7 5.500H3.500c0 3 1.500 5 3.800 5.300M17 5.500h3.500c0 3-1.500 5-3.800 5.300M12 14v3.500M8 20.500h8M9.500 20.500c0-2 1-3 2.500-3s2.500 1 2.500 3"/>',
  full: '<path d="M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5"/>', unfull: '<path d="M9 4v5H4M15 4v5h5M9 20v-5H4M15 20v-5h5"/>', echo: '<circle class="f" cx="6" cy="12" r="2.500"/><path d="M10.500 8a5.500 5.500 0 0 1 0 8M14 5.500a9 9 0 0 1 0 13M17.500 3a13 13 0 0 1 0 18"/>', drum: '<ellipse cx="12" cy="9" rx="8.500" ry="3.500"/><path d="M3.500 9v7c0 2 3.800 3.500 8.500 3.500s8.500-1.500 8.500-3.500V9M20 2.500l-7 5.500"/>',
  camera: '<rect x="2.500" y="6" width="13" height="12" rx="2.500"/><path d="M15.500 10.500 21.500 7v10l-6-3.500z"/>', live: '<circle class="f" cx="12" cy="12" r="2.800"/><path d="M7.800 16.200a6 6 0 0 1 0-8.400M16.200 7.800a6 6 0 0 1 0 8.400M4.900 19.100a10 10 0 0 1 0-14.200M19.100 4.900a10 10 0 0 1 0 14.200"/>', eye: '<path d="M2.500 12C5 7.500 8.200 5.500 12 5.500s7 2 9.500 6.500c-2.500 4.500-5.700 6.500-9.500 6.500S5 16.500 2.500 12z"/><circle cx="12" cy="12" r="3"/>',
  coin: '<circle cx="12" cy="12" r="8.500"/><path d="M14.800 9.300c-.6-1-1.600-1.400-2.800-1.400-1.600 0-2.800.8-2.800 2 0 3 5.700 1.200 5.700 4.200 0 1.300-1.300 2-2.900 2-1.400 0-2.500-.5-3-1.600M12 6v12"/>', skip: '<path class="f" d="M3.500 6v12l8-6zM12 6v12l8-6z"/>', bolt: '<path class="f" d="M13.500 2.500 5 13.500h5.500L9.500 21.500 19 10h-6z"/>', info: '<circle cx="12" cy="12" r="8.500"/><path d="M12 11v5.500M12 7.500h.1"/>',
  chord: '<path d="M5 5v15M9.700 5v15M14.300 5v15M19 5v15M5 9.500h14M5 14.500h14"/><path d="M4 4h16" stroke-width="3.500"/><g class="f"><circle cx="9.700" cy="12" r="1.900"/><circle cx="14.300" cy="7.300" r="1.900"/><circle cx="19" cy="17" r="1.900"/></g>', tab: '<path d="M2.500 6.500h19M2.500 12h4M12 12h9.500M2.500 17.500h10M18 17.500h3.500"/><path d="M8 10.500l1.500-1v5M13.800 16.500c.3-1.500 2.700-1.300 2.500.2-.1 1-2.500 1.700-2.500 2.800h2.600"/>',
  band: '<circle cx="7" cy="6" r="2.500"/><circle cx="17" cy="6" r="2.500"/><path d="M3 20c0-6 1.500-9 4-9s4 3 4 9M13 20c0-6 1.500-9 4-9s4 3 4 9"/>', back: '<path d="M15 5l-7 7 7 7"/>', star: '<path class="f" d="M12 2.500l2.900 6.300 6.900.8-5.100 4.700 1.400 6.800L12 17.700l-6.100 3.400 1.400-6.800L2.200 9.600l6.900-.8z"/>', help: '<circle cx="12" cy="12" r="8.500"/><path d="M9.300 9.500c.2-1.600 1.300-2.400 2.800-2.400 1.600 0 2.700.9 2.700 2.300 0 2-2.700 2.200-2.700 4.200M12.100 16.800h.1"/>', home: '<path d="M3.500 11.500 12 4l8.500 7.500M6 10v10h12V10"/>',
}
export function icon(name) { const t = document.createElement('template'); t.innerHTML = `<svg class="i" viewBox="0 0 24 24" aria-hidden="true">${I[name] ?? ''}</svg>`; return t.content.firstChild }

export const button = (text, ic, onclick, cls = '', more = {}) => h('button.btn', { class: cls, type: 'button', onclick, ...(text ? {} : { title: more.title }), ...more }, ic && icon(ic), text && h('span', text))
export const iconButton = (ic, title, onclick, cls = '') => h('button.btn.icon', { class: cls, type: 'button', title, 'aria-label': title, onclick }, icon(ic))

export function slider({ min = 0, max = 1, step = 0.01, value = 0, label, mid, oninput, onchange, style }) {
  const e = h('input', { type: 'range', min: String(min), max: String(max), step: String(step), 'aria-label': label, title: label, class: mid ? 'mid' : '', style })
  const paint = () => e.style.setProperty('--p', (e.value - min) / (max - min) * 100 + '%')
  e.set = v => { if (document.activeElement === e && e.matches(':active')) return; e.value = v; paint() }
  e.value = value
  paint()
  e.addEventListener('input', () => { paint(); oninput?.(+e.value) })
  if (onchange) e.addEventListener('change', () => onchange(+e.value))
  if (mid) e.addEventListener('dblclick', () => { e.value = (min + max) / 2; paint(); oninput?.(+e.value) })
  e.addEventListener('pointerup', () => e.blur()) // so that the keyboard shortcuts work again
  return e
}
/** A labelled slider with its value shown beside it. */
export function dial(o) {
  const out = h('output.num', o.show(o.value)), e = slider({ ...o, oninput: v => { out.textContent = o.show(v); o.oninput(v) } })
  const box = h('label.dial', h('span.name', o.label), e, out)
  box.set = v => { e.set(v); out.textContent = o.show(v) }
  return box
}
export function toggle(value, onchange, label) {
  const e = h('button.switch', { type: 'button', role: 'switch', 'aria-label': label, onclick: () => { e.set(!on); onchange(on) } })
  let on = false // not e.value: a button turns that into a text, and the text 'false' counts as true
  e.set = v => { on = !!v; e.setAttribute('aria-checked', on) }
  e.set(value)
  return e
}
export function segments(items, value, onchange) {
  const e = h('div.seg', { role: 'group' }, items.map(([v, text]) => h('button', { type: 'button', onclick: () => { e.set(v); onchange(v) } }, text)))
  e.set = v => { e.value = v; [...e.children].forEach((b, i) => b.classList.toggle('on', items[i][0] === v)) }
  e.set(value)
  return e
}
export function choose(items, value, onchange, label) {
  const e = h('select', { 'aria-label': label, title: label, onchange: () => onchange(e.value) }, items.map(([v, text]) => h('option', { value: String(v) }, text)))
  e.value = String(value)
  e.set = v => { e.value = String(v) }
  return e
}

const leads = /^[เแโใไ]/, colours = ['#e4572e', '#c2185b', '#7b4fd8', '#2a7de1', '#0f9d8a', '#4a9e2f', '#d98a00', '#b5483a']
/** A guest's face: a picture when there is one, otherwise the first letter of the name on a colour. */
export function avatar(name, number = 0) {
  const text = (name || '').replace(leads, '').trim() || '♪'
  let sum = 0
  for (const c of name || '') sum = (sum * 31 + c.codePointAt(0)) >>> 0
  const e = h('span.avatar', { style: { '--c': colours[sum % colours.length] } }, [...text][0])
  if (number > 0 && avatars.has(number)) fill(e, h('img', { src: `img/avatars/${number}.png`, alt: '' }))
  return e
}
export const avatars = new Set()

export const rankName = n => S.ranks[n - 1]?.name ?? ''
/** Somebody's picture in the frame of the rank, with the level below; without a person only the picture. Follows every change by itself. */
export function face(id, name, number = 0, cls = '') {
  const e = h('span.face', { class: cls })
  e.person = id || ''
  e.draw = () => {
    const p = S.people.get(e.person)
    e.classList.toggle('framed', !!p)
    e.title = p ? `${p.name} · เลเวล ${p.level} · ${rankName(p.rank)}` : ''
    fill(e, avatar(p?.name ?? name, p?.avatar ?? number), p && [h('img.frame', { src: `img/ranks/${p.rank}.webp`, alt: '' }), h('span.lv.num', p.level)])
  }
  e.draw()
  return e
}
function drawFaces(id) { for (const e of document.querySelectorAll('.face')) if (id === undefined || e.person === id) e.draw() }

export function toast(text, kind = 'info') {
  const box = document.getElementById('toasts')
  for (const t of box.children) if (t.textContent === text) t.remove()
  const e = h('div.toast', { class: kind }, text)
  box.append(e)
  while (box.children.length > 3) box.firstChild.remove()
  setTimeout(() => e.remove(), 2600 + text.length * 45)
}
on('toast', m => toast(m.text, m.kind))

/** A window in the middle. close() is called by Escape, the cross and a click beside it. */
export function dialog(title, body, { wide = false, onclose } = {}) {
  const before = document.activeElement
  const close = () => { if (!shade.isConnected) return; shade.remove(); onclose?.(); before?.focus?.({ preventScroll: true }) }
  const shade = h('div.shade', { onpointerdown: e => { if (e.target === shade) close() } },
    h('section.panel.crest.dialog', { class: wide ? 'wide' : '', role: 'dialog', 'aria-modal': 'true', 'aria-label': title }, h('header', h('h2', title), iconButton('close', 'ปิด', () => close(), 'ghost')), h('div.body', body)))
  shade.close = close
  document.getElementById('layer').append(shade)
  shade.querySelector('[autofocus],.body input,.body button')?.focus()
  return shade
}
export function confirm(title, text, yes = 'ตกลง', danger = false) {
  return new Promise(done => {
    let answer = false
    const d = dialog(title, [h('p', text), h('div.row.end', button('ยกเลิก', null, () => d.close()), button(yes, null, () => { answer = true; d.close() }, danger ? 'main' : 'main', { autofocus: true }))], { onclose: () => done(answer) })
  })
}

/** Asks before a song that is being sung is replaced. */
export async function mayChange() {
  return S.state.phase !== 'singing' && S.state.phase !== 'loading' || await confirm('เปลี่ยนเพลงเลยไหม', `กำลังร้อง “${S.state.now?.title ?? ''}” อยู่${S.state.now?.video ? '' : ' ถ้าเปลี่ยนเลยเพลงนี้จะไม่ได้คะแนน'}`, 'เปลี่ยนเพลง')
}

/** The words are over and only the band still plays. */
export const sungOut = () => S.state.phase === 'singing' && !S.state.now?.video && S.song?.last > 0 && position() > S.song.last + 1500
/** Leaves the song for the next one or the start page. Whoever has sung does not lose the score by one wrong key. */
export async function leave(cmd) {
  const uid = S.state.now?.uid
  if (S.state.phase === 'singing' && S.sang) {
    if (sungOut()) { tell('finish'); return }
    if (document.querySelector('#layer>.shade')) return
    if (!await confirm(cmd === 'stop' ? 'หยุดเพลงนี้ไหม' : 'ข้ามเพลงนี้ไหม', `กำลังร้อง “${S.state.now?.title ?? ''}” อยู่ ถ้า${cmd === 'stop' ? 'หยุด' : 'ข้าม'}ตอนนี้เพลงนี้จะไม่ได้คะแนน`, cmd === 'stop' ? 'หยุดเพลง' : 'ข้ามเพลง')) return
    if (S.state.now?.uid !== uid || S.state.phase !== 'singing') return // it ended while the question was open
  }
  tell(cmd)
}

/** Gift picture; a missing one is drawn from the emoji font, so a gift can never be invisible. */
const emoji = { heart: '❤️', rose: '🌹', garland: '💐', crown: '👑', firework: '🎆', rocket: '🚀', elephant: '🐘', boat: '🛶' }
const pictures = new Map()
export function giftPicture(id) {
  if (pictures.has(id)) return pictures.get(id)
  const p = new Promise(done => {
    const im = new Image()
    im.onload = () => done(im)
    im.onerror = () => {
      const c = h('canvas', { width: 320, height: 320 }), g = c.getContext('2d')
      g.font = '230px "Segoe UI Emoji"'
      g.textAlign = 'center'
      g.textBaseline = 'middle'
      g.fillText(emoji[id] ?? '🎁', 160, 172)
      const drawn = new Image()
      drawn.onload = () => done(drawn)
      drawn.src = c.toDataURL()
    }
    im.src = `img/gifts/${id}.png`
  })
  pictures.set(id, p)
  return p
}
export function giftImage(id, cls = '') { const e = h('img', { class: cls, alt: '' }); giftPicture(id).then(im => { e.src = im.src }); return e }

export { emit, on, ask, tell, report }
