// Finding songs and lining them up. The same parts serve the start page and the drawer beside the stage.
import { S, h, fill, icon, button, iconButton, choose, avatar, avatars, face, on, ask, tell, toast, dialog, confirm, count, time, setUi, ui, mayChange } from './core.js'
import * as xman from './xman.js'
import { welcome } from './library.js'

let filter = 'all', field = 'all', limit = 100, asked = 0, rows = [], picked = -1, browse = null, timer = 0, busy = null

const box = h('input', { type: 'search', placeholder: 'ชื่อเพลง ศิลปิน เนื้อร้อง หรือรหัส', 'aria-label': 'ค้นหาเพลง', spellcheck: 'false', autocomplete: 'off', oninput: () => { clearTimeout(timer); timer = setTimeout(() => { limit = 100; find() }, 110) } })
const fields = choose([['all', 'ค้นทุกอย่าง'], ['title', 'ชื่อเพลง'], ['artist', 'ศิลปิน'], ['lyric', 'เนื้อร้อง'], ['code', 'รหัสเพลง']], 'all', v => { field = v; find(); box.focus() }, 'ค้นจาก')
const clear = iconButton('close', 'ล้างคำค้น', () => { box.value = ''; find(); box.focus() }, 'ghost small')
export const searchBox = h('div.searchbox.panel.crest', icon('search'), box, clear, fields)
const chips = h('div.chips', [['all', 'ทั้งหมด', 'note'], ['fav', 'เพลงโปรด', 'heart'], ['recent', 'ร้องล่าสุด', 'clock'], ['top', 'ร้องบ่อย', 'fire'], ['melody', 'มีทำนองนำ', 'mic'], ['xman', 'เพลงจาก XMAN', 'star']].map(([v, text, ic]) => h('button.btn', { type: 'button', 'data-v': v, title: v === 'melody' ? 'เพลงที่ให้คะแนนตรงคีย์ได้ (ตรวจไฟล์แล้ว)' : '', onclick: () => { if (v === 'xman') { xman.home(); tell('xman.refresh') } filter = v; limit = 100; find() } }, icon(ic), text)))
const list = h('div.songlist', { role: 'list' })
export const finder = h('div.finder', chips, list)

box.addEventListener('keydown', e => {
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); pick(picked + (e.key === 'ArrowDown' ? 1 : -1)) }
  else if (e.key === 'Enter' && rows.length) { e.preventDefault(); const s = rows[Math.max(0, picked)]; e.ctrlKey ? sing(s) : book(s) }
  else if (e.key === 'Escape' && box.value) { e.stopPropagation(); box.value = ''; find() }
})
function pick(i) {
  const cards = [...list.querySelectorAll('.song')]
  cards[picked]?.classList.remove('pick')
  picked = Math.max(-1, Math.min(cards.length - 1, i))
  cards[picked]?.classList.add('pick')
  cards[picked]?.scrollIntoView({ block: 'nearest' })
}
export const focus = () => { box.focus(); box.select() }

const marked = (text, q) => { const i = q.length > 1 ? text.toLowerCase().indexOf(q.toLowerCase()) : -1; return i < 0 ? text : [text.slice(0, i), h('mark', text.slice(i, i + q.length)), text.slice(i + q.length)] }

function row(s, q = '') {
  const add = button('จองเพลง', null, () => book(s, add), 'main small')
  const like = h('button.btn.icon.ghost.like', { type: 'button', title: 'เพลงโปรด', 'aria-pressed': String(S.favourites.has(s.code)), onclick: () => { const on = !S.favourites.has(s.code); on ? S.favourites.add(s.code) : S.favourites.delete(s.code); like.setAttribute('aria-pressed', String(on)); tell('favourite', { code: s.code, on }) } }, icon('heart'))
  return h('div.song.card.can', { role: 'listitem', ondblclick: e => { if (!e.target.closest('button')) sing(s) } },
    h('span.code.num.clip', s.code),
    h('div.names', h('div.t.clip', { title: s.title }, marked(s.title, q)), h('div.a.clip', marked(s.artist || 'ไม่ทราบศิลปิน', q), s.seconds > 0 && ` · ${time(s.seconds)}`)),
    s.melody === 1 && h('span.tag', { title: 'มีทำนองนำ ให้คะแนนตรงคีย์ได้' }, '♪'),
    s.versions > 1 && h('button.tag.more', { type: 'button', title: 'เพลงนี้มีหลายดนตรีให้เลือก', onclick: () => versions(s) }, `${s.versions} แบบ`),
    h('span.key', s.key || ''), like, add, iconButton('play', 'ร้องเลย', () => sing(s), 'small'))
}

async function versions(s) {
  const all = await ask('versions', { code: s.code }).catch(e => { toast(e.message, 'error'); return null })
  if (all) dialog(s.title, h('div.songlist.plain', all.map(v => h('div.verse', row(v), v.lyric && h('div.lyric.clip.muted', v.lyric.replace(/^[.\s]+/, ''))))), { wide: true })
}

export async function book(s, from, next = false) {
  try {
    await ask('queue.add', { code: s.code, singer: S.singers.current, next })
    if (from) { const span = from.querySelector('span'); span.textContent = 'จองแล้ว'; from.classList.add('done'); setTimeout(() => { span.textContent = 'จองเพลง'; from.classList.remove('done') }, 1400) }
    else toast(`จอง “${s.title}” แล้ว`)
  } catch (e) { toast(e.message, 'error') }
}
export async function sing(s) {
  if (!await mayChange()) return
  tell('play', { code: s.code, singer: S.singers.current })
}

export async function find() {
  const turn = ++asked, q = box.value.trim()
  clear.style.visibility = box.value ? '' : 'hidden'
  for (const c of chips.children) c.classList.toggle('on', c.dataset.v === filter)
  const empty = !S.library.ready
  // without a library there are still the videos
  for (const c of chips.children) c.hidden = empty && c.dataset.v !== 'all' && c.dataset.v !== 'xman'
  if (filter === 'xman') { rows = []; picked = -1; clearTimeout(busy); list.classList.remove('wait'); fill(list, xman.view(q)); return }
  if (empty) { rows = []; fill(list, S.library.opening ? h('div.empty', h('div.spinner'), h('p', S.library.message)) : welcome()); return }
  if (!q && filter === 'all') { landing(turn); return }
  clearTimeout(busy)
  busy = setTimeout(() => list.classList.add('wait'), 250)
  let found
  try { found = await ask('search', { q, field, filter: filter === 'all' ? '' : filter, limit }) } catch (e) { found = null; if (turn === asked) fill(list, message('info', e.message)) }
  if (turn !== asked) return
  clearTimeout(busy)
  list.classList.remove('wait')
  if (!found) return
  rows = found
  picked = -1
  const more = filter === 'all' ? xman.match(q, field) : []
  if (!rows.length && !more.length) { fill(list, message('search', q ? `ไม่พบ “${q}”` : { fav: 'ยังไม่มีเพลงโปรด กดรูปหัวใจที่เพลงเพื่อเก็บไว้ที่นี่', recent: 'ยังไม่มีเพลงที่ร้อง', top: 'ยังไม่มีเพลงที่ร้อง', melody: 'กำลังตรวจไฟล์เพลงอยู่ เพลงที่มีทำนองนำจะทยอยขึ้นที่นี่' }[filter] ?? 'ไม่พบเพลง', q && field !== 'all' ? button('ค้นจากทุกอย่าง', 'search', () => { field = 'all'; fields.set('all'); find() }) : null)); return }
  fill(list, more.length ? [h('h3', 'จาก XMAN'), more.map(xman.row), rows.length > 0 && h('h3', 'ในคลังของคุณ')] : null, rows.map(s => row(s, q)), rows.length >= limit && limit < 400 ? button('แสดงเพิ่ม', 'down', () => { limit = 400; find() }, 'moreline') : null)
  list.scrollTop = 0
}
const message = (ic, text, extra) => h('div.empty', icon(ic), h('p', text), extra)


async function landing(turn) {
  rows = []
  picked = -1
  if (!browse) { list.classList.add('wait'); try { browse = await ask('browse') } catch { browse = { artists: [], random: [] } } list.classList.remove('wait') }
  const past = await ask('search', { q: '', filter: 'recent', limit: 6 }).catch(() => [])
  if (turn !== asked) return
  rows = [...past, ...browse.random]
  fill(list,
    past.length ? [h('h3', 'ร้องล่าสุด'), past.map(s => row(s))] : null,
    xman.picks().length ? [h('h3.row', h('span.grow', 'คาราโอเกะวีดีโอ ร้องฟรี'), button('ดูทั้งหมด', 'star', () => { xman.home(); filter = 'xman'; find() }, 'small')), xman.picks().map(xman.row)] : null,
    h('h3', 'ศิลปินยอดนิยม'), h('div.artists', browse.artists.slice(0, 36).map(a => h('button.btn.small', { type: 'button', onclick: () => { box.value = a.name; field = 'artist'; fields.set('artist'); find() } }, a.name, h('span.muted.num', count(a.count))))),
    h('h3.row', h('span.grow', 'ลองเพลงนี้ไหม'), button('สุ่มใหม่', 'dice', async () => { browse = null; landing(++asked) }, 'small'), button('สุ่มร้องเลย', 'play', () => { const s = browse.random[Math.floor(Math.random() * browse.random.length)]; if (s) sing(s) }, 'small main')),
    browse.random.map(s => row(s)))
}

on('library', () => { if (!S.library.opening) browse = null; if (!S.library.opening || !S.library.ready) find() })
export const libraryLine = h('span.muted.num')
export function library() { libraryLine.textContent = S.library.count ? `${count(S.library.count)} เพลง` : '' }

// ---------------------------------------------------------------- queue

const items = h('div.items', { role: 'list' }), who = h('div.who'), start = button('เริ่มร้อง', 'play', () => tell(S.state.phase === 'idle' || S.state.phase === 'result' ? 'start' : 'next'), 'main big')
const heading = h('h2'), wipe = iconButton('trash', 'ล้างคิว', async () => { if (await confirm('ล้างคิวทั้งหมดไหม', `มี ${S.queue.length} เพลงรออยู่`, 'ล้างคิว', true)) tell('queue.clear') }, 'ghost')
export const queueBox = h('section.queue.panel.crest', h('header', heading, wipe), who, items, start)
let dragging = null

export function queue() {
  if (dragging) return
  heading.textContent = S.queue.length ? `คิวเพลง ${S.queue.length}` : 'คิวเพลง'
  wipe.hidden = !S.queue.length
  const live = S.state.phase === 'singing' || S.state.phase === 'loading'
  start.querySelector('span').textContent = live ? 'ข้ามไปเพลงต่อไป' : 'เริ่มร้อง'
  start.disabled = !S.queue.length
  start.classList.toggle('ready', !live && S.queue.length > 0)
  const scroll = items.scrollTop
  fill(items, S.queue.length ? S.queue.map((q, i) => item(q, i)) : h('div.empty', icon('queue'), h('p', 'ยังไม่มีเพลงในคิว'), h('small.muted', 'ค้นหาเพลงแล้วกด “จองเพลง”')))
  items.scrollTop = scroll
}
function item(q, i) {
  const handle = h('span.handle', { title: 'ลากเพื่อสลับคิว' }, icon('drag'))
  const e = h('div.item.card', { role: 'listitem' }, h('span.n.num', i + 1), face(q.person, q.singer, q.avatar), h('div.names', h('div.t.clip', { title: q.title }, q.title), h('div.a.clip', q.phone && icon('phone'), q.video > 0 && h('span.tag', 'วีดีโอ'), [q.singer, q.artist].filter(Boolean).join(' · '))),
    i > 0 && iconButton('up', 'ร้องเป็นเพลงถัดไป', () => tell('queue.move', { uid: q.uid, to: 0 }), 'ghost small'), iconButton('play', 'ร้องเลย', () => sing2(q), 'ghost small'), iconButton('close', 'เอาออกจากคิว', () => tell('queue.remove', { uid: q.uid }), 'ghost small'), handle)
  e.uid = q.uid
  handle.addEventListener('pointerdown', ev => drag(ev, e, handle))
  return e
}
async function sing2(q) {
  if (!await mayChange()) return
  tell('play', { uid: q.uid })
}
function drag(ev, e, handle) {
  ev.preventDefault()
  handle.setPointerCapture(ev.pointerId)
  dragging = e
  e.classList.add('drag')
  let from = ev.clientY
  const move = m => {
    let d = m.clientY - from
    const up = e.previousElementSibling, down = e.nextElementSibling
    if (up && d < -up.offsetHeight / 2) { const y = e.offsetTop; up.before(e); from += e.offsetTop - y; d = m.clientY - from }
    else if (down && d > down.offsetHeight / 2) { const y = e.offsetTop; down.after(e); from += e.offsetTop - y; d = m.clientY - from }
    e.style.transform = `translateY(${d}px)`
    const r = items.getBoundingClientRect()
    if (m.clientY < r.top + 30) items.scrollTop -= 10; else if (m.clientY > r.bottom - 30) items.scrollTop += 10
  }
  const end = () => {
    handle.removeEventListener('pointermove', move)
    e.classList.remove('drag')
    e.style.transform = ''
    dragging = null
    const to = [...items.children].indexOf(e)
    if (S.queue[to]?.uid !== e.uid) tell('queue.move', { uid: e.uid, to }); else queue()
  }
  handle.addEventListener('pointermove', move)
  handle.addEventListener('pointerup', end, { once: true })
  handle.addEventListener('pointercancel', end, { once: true })
}

// ---------------------------------------------------------------- who sings

export function singers() {
  const now = S.singers.list.find(s => s.id === S.singers.current)
  fill(who, h('span.muted', 'ผู้ร้อง'), now && face(now.id, now.name, now.avatar),
    choose([['', 'ไม่ระบุชื่อ'], ...S.singers.list.map(s => [s.id, s.name])], S.singers.current, v => tell('singer.select', { singer: v }), 'ผู้ร้องที่จะจองให้'),
    now && iconButton('user', 'แก้ชื่อหรือลบ', () => edit(now), 'ghost'), iconButton('plus', 'เพิ่มชื่อผู้ร้อง', () => edit(null)))
}
/** Name and picture of somebody in the singers' list; a guest whose name is saved here joins the list. */
export function edit(s) {
  let look = s?.avatar ?? 0
  const name = h('input', { type: 'text', maxlength: '24', placeholder: 'ชื่อเล่นก็ได้', value: s?.name ?? '', 'aria-label': 'ชื่อผู้ร้อง', autofocus: true })
  const faces = h('div.faces'), draw = () => fill(faces, avatars.size ? [0, ...avatars].map(n => h('button', { type: 'button', class: n === look ? 'on' : '', 'aria-label': `รูปที่ ${n}`, onclick: () => { look = n; draw() } }, avatar(name.value, n))) : null)
  const save = async () => { try { await ask('singer.save', { singer: s?.id, name: name.value, avatar: look }); d.close() } catch (e) { toast(e.message, 'error') } }
  name.addEventListener('keydown', e => { if (e.key === 'Enter') save() })
  name.addEventListener('input', draw)
  draw()
  const d = dialog(s ? 'แก้ชื่อผู้ร้อง' : 'เพิ่มผู้ร้อง', [name, faces, h('div.row.end', S.singers.list.some(x => x.id === s?.id) && button('เอาออกจากรายชื่อ', 'trash', async () => { if (await confirm('เอาชื่อนี้ออกไหม', `“${s.name}” จะหายจากรายชื่อผู้ร้อง เลเวล แรงก์ และโทรฟี่ยังอยู่ที่หน้า “แรงก์”`, 'เอาออก', true)) { tell('singer.delete', { singer: s.id }); d.close() } }, 'danger'), h('span.grow'), button('บันทึก', 'check', save, 'main'))])
  name.focus()
}

// ---------------------------------------------------------------- start page

const swatches = h('div.swatches', { role: 'group', 'aria-label': 'ธีม' }, [['neon', 'นีออน'], ['fair', 'งานวัด'], ['sea', 'ทะเล'], ['band', 'วงดนตรีสด']].map(([v, text]) => h('button', { type: 'button', class: v, title: 'ธีม' + text, 'aria-label': 'ธีม' + text, onclick: () => setUi({ theme: v }) })))
export function theme() { for (const b of swatches.children) b.classList.toggle('on', b.classList.contains(ui('theme'))) }
xman.onchange(() => { if (filter !== 'xman' && (box.value || filter !== 'all' || !S.library.ready)) return; const top = list.scrollTop; find(); list.scrollTop = top })
const left = h('div.left'), right = h('div.right', xman.newsBox(true))
export const home = h('div.home', h('header', h('div.logo', h('b', 'Karaoke'), h('i', 'X')), h('div.grow'), libraryLine, swatches), h('div.cols', left, right))
export const drawer = h('div.songdrawer')

/** Puts the finder on the start page or into the drawer, wherever it is needed. */
export function dock(inDrawer) {
  if (inDrawer) { if (searchBox.parentNode !== drawer) drawer.append(searchBox, finder, queueBox) }
  else if (searchBox.parentNode !== left) { left.append(searchBox, finder); right.append(queueBox) }
}
