// The guests' page: send gifts, book songs, see the queue and what one has won. Plain HTTP on the home network, so
// nothing here may need a secure page (no crypto.randomUUID, no service worker).
import { qr } from './qr.js'

const base = '/k/' + location.pathname.split('/')[2] + '/'
const emoji = { heart: '❤️', rose: '🌹', garland: '💐', crown: '👑', firework: '🎆', rocket: '🚀', elephant: '🐘', boat: '🛶' }
const themes = { neon: '#0a0818', fair: '#5c060d', sea: '#8fcdf1', band: '#0b0910' }
const MOST = 20, FACES = 8

// some in-app browsers refuse storage: then the name lasts as long as the page
const store = {
  get(k) { try { return localStorage.getItem('kx-' + k) || '' } catch { return '' } },
  set(k, v) { try { localStorage.setItem('kx-' + k, v) } catch { } },
}
const random = () => [...crypto.getRandomValues(new Uint8Array(12))].map(b => b.toString(16).padStart(2, '0')).join('')
let guest = store.get('guest')
if (guest.length < 8 || guest.length > 40) store.set('guest', guest = random())
let name = store.get('name'), look = Math.min(FACES, Math.max(0, parseInt(store.get('look')) || 0)) // 0 = first letter of the name
let renamed = store.get('renamed') === '1' // typed here, and the program has not heard it yet
let heard = parseInt(store.get('heard')) || 0
const link = new URLSearchParams(location.search)
const code = link.get('me') || ''
let to = link.get('to') || ''

/** Text is always text, never markup: names come from other guests. */
function h(tag, props, ...kids) {
  const [t, ...cls] = tag.split('.'), e = document.createElement(t)
  if (cls.length) e.className = cls.join(' ')
  for (const k in props) {
    const v = props[k]
    if (v == null || v === false) continue
    if (k.startsWith('on')) e.addEventListener(k.slice(2), v)
    else e.setAttribute(k, v === true ? '' : v)
  }
  e.append(...kids.flat().filter(x => x != null && x !== false))
  return e
}
const count = n => Number(n || 0).toLocaleString('en-US')
const $ = id => document.getElementById(id)

/** @param kind '' | 'bad' | 'won' @param pic a picture beside the text */
function toast(text, kind = '', pic) {
  const box = $('toasts'), e = h('div.toast' + (kind && '.' + kind), {}, pic, h('span', {}, text))
  box.replaceChildren(...[...box.children].filter(t => t.textContent !== e.textContent).slice(-2), e)
  setTimeout(() => e.remove(), 2400 + text.length * 45)
}

class Problem extends Error { constructor(text, kind) { super(text); this.kind = kind } }
async function post(path, body = {}) {
  const stop = new AbortController(), timer = setTimeout(() => stop.abort(), 8000)
  try {
    const r = await fetch(base + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ guest, name, avatar: look, ...body }), signal: stop.signal, cache: 'no-store' })
    if (r.ok) return await r.json()
    if (r.status === 404) { expired(); throw new Problem('QR นี้ใช้ไม่ได้แล้ว', 'expired') }
    if (r.status === 429) throw new Problem('กดเร็วไปนิด รอสักครู่แล้วลองใหม่นะ', 'busy')
    const answer = await r.json().catch(() => null)
    throw new Problem(answer?.error || 'ทำรายการนี้ไม่สำเร็จ ลองอีกครั้งนะ', 'refused')
  } catch (e) {
    if (e instanceof Problem) throw e
    throw new Problem('ติดต่อเครื่องคาราโอเกะไม่ได้ ตรวจว่ามือถือต่อ Wi‑Fi เดียวกันอยู่', 'offline')
  } finally { clearTimeout(timer) }
}

// ---------------------------------------------------------------- the page

let state = null, coins = 0, tab = 'gifts', chosen = 'heart', many = 1, over = false, sending = false, loaded = ''
const app = $('app')
const me = h('button.me', { type: 'button', onclick: () => name ? go('me') : askName() }), purse = h('button.coins', { type: 'button', 'aria-label': 'เหรียญของฉัน', onclick: () => go('me') })
const nowBox = h('section.panel.now'), warn = h('div.warn', { hidden: true, role: 'alert' }, 'ติดต่อเครื่องคาราโอเกะไม่ได้ กำลังลองใหม่ให้เอง ตรวจว่ามือถือต่อ Wi‑Fi เดียวกันอยู่')
const receiver = h('button.row.whom', { type: 'button', onclick: () => whom() })
const goldCoin = () => h('img.gold', { src: '/img/coins/gold.webp', alt: '' })
const paid = h('a.row', { target: '_blank', rel: 'noopener', hidden: true }, goldCoin(), h('div', {}, h('div.t', {}, 'ส่งเหรียญทอง'), h('div.soft', {}, 'ที่เว็บ XMAN Studio')), h('span.change', {}, 'เปิดเว็บ'))
const giftBox = h('div.gifts'), queueBox = h('div.list'), hits = h('div.list'), hint = h('p.soft'), closed = h('p', { hidden: true }, 'ตอนนี้เจ้าของเครื่องปิดการจองเพลงจากมือถือไว้')
const about = h('section.panel.about'), cups = h('section.panel', { hidden: true })
const query = h('input', { type: 'search', placeholder: 'ชื่อเพลง นักร้อง หรือเนื้อร้อง', 'aria-label': 'ค้นหาเพลง', maxlength: 80, autocomplete: 'off', enterkeyhint: 'search', oninput: () => typed(), onkeydown: e => { if (e.key === 'Enter') { query.blur(); search() } } })
const finder = h('div', {}, query, hint, hits)
const pages = {
  gifts: h('section.panel', { role: 'tabpanel', 'aria-label': 'ของขวัญ' }, receiver, paid, giftBox),
  songs: h('section.panel', { role: 'tabpanel', 'aria-label': 'จองเพลง' }, closed, finder),
  queue: h('section.panel', { role: 'tabpanel', 'aria-label': 'คิวเพลง' }, h('h2', { id: 'queue-title' }), queueBox),
  me: h('div.stack', { role: 'tabpanel', 'aria-label': 'ฉัน' }, about, cups),
}
const tabs = Object.fromEntries([['gifts', 'ของขวัญ'], ['songs', 'จองเพลง'], ['queue', 'คิวเพลง'], ['me', 'ฉัน']].map(([id, text]) => [id, h('button', { type: 'button', role: 'tab', onclick: () => go(id) }, text)]))
const amount = h('output'), send = h('button.main', { type: 'button', onclick: () => give() })
const step = d => { many = Math.max(1, Math.min(MOST, many + d)); drawPay() }
const pay = h('div.pay-row', {}, h('div.step', {}, h('button', { type: 'button', 'aria-label': 'ลดจำนวน', onclick: () => step(-1) }, '−'), amount, h('button', { type: 'button', 'aria-label': 'เพิ่มจำนวน', onclick: () => step(1) }, '+')), send)
const dock = h('nav.dock', {}, pay, h('div.tabs', { role: 'tablist' }, Object.values(tabs)))

function go(id) {
  tab = id
  for (const k in pages) { pages[k].hidden = k !== id; tabs[k].setAttribute('aria-selected', k === id) }
  pay.hidden = id !== 'gifts'
  nowBox.hidden = id === 'me'
  app.classList.toggle('pay', id === 'gifts')
  scrollTo(0, 0)
  loaded = ''
  loadCups()
}

const colours = ['#c9472a', '#c2185b', '#7b4fd8', '#2468bd', '#0b7a6e', '#3d8427', '#9c6300', '#b5483a']
function drawFace(e, who, n) {
  let sum = 0
  for (const c of who) sum = (sum * 31 + c.codePointAt(0)) >>> 0
  e.style.setProperty('--c', colours[sum % colours.length])
  const letter = [...who.replace(/^[เแโใไ]/, '')][0] || '♪'
  if (!n) { e.textContent = letter; return }
  const im = h('img', { alt: '', src: `/img/avatars/${n}.png` })
  im.onerror = () => { e.textContent = letter }
  e.replaceChildren(im)
}
/** A face; whoever has a rank has it in the frame of that rank. */
function crest(p, cls = '') {
  const f = h('span.face')
  drawFace(f, p.name || '', p.avatar)
  return h('span.crest' + cls, {}, f, p.rank > 0 && h('img.frame', { src: `/img/ranks/${p.rank}.webp`, alt: '' }), p.level > 0 && h('span.lv', {}, String(p.level)))
}
const myself = () => ({ name, avatar: look, rank: state?.me?.rank.rank, level: state?.me?.level.level })
const drawn = {}
/** Whether something has changed. What stays the same is not drawn again: a redraw under a finger loses the tap. */
function fresh(what, ...now) {
  const key = JSON.stringify(now)
  if (drawn[what] === key) return false
  drawn[what] = key
  return true
}

function drawMe() { if (fresh('me', myself())) me.replaceChildren(crest(myself()), h('b.clip', {}, name || 'ใส่ชื่อ')) }
function picture(id) {
  const box = h('span.pic', { 'aria-hidden': 'true' }), im = h('img', { alt: '', src: `/img/gifts/${id}.png` })
  im.onerror = () => box.replaceChildren(emoji[id] || '🎁')
  box.append(im)
  return box
}
const silver = () => h('img.silver', { src: '/img/coins/silver.webp', alt: '' })
function drawGifts() {
  if (fresh('gifts', state.gifts)) giftBox.replaceChildren(...state.gifts.map(g => { const b = h('button.gift', { type: 'button', onclick: () => { if (chosen !== g.id) many = 1; chosen = g.id; drawGifts() } }, picture(g.id), h('span', {}, g.name), h('span.price', {}, `${count(g.price)} เหรียญ`)); b.gift = g; return b }))
  for (const b of giftBox.children) { b.setAttribute('aria-pressed', b.gift.id === chosen); b.classList.toggle('poor', b.gift.price > coins) }
  drawPay()
}
function drawPay() {
  const g = state?.gifts.find(x => x.id === chosen)
  amount.textContent = '×' + many
  if (state && fresh('purse', coins)) purse.replaceChildren(silver(), count(coins))
  send.disabled = !g || sending
  send.textContent = sending ? 'กำลังส่ง…' : !g ? 'ส่ง' : coins >= g.price * many ? `ส่ง${g.name} ${count(g.price * many)} เหรียญ` : state.ask ? 'เหรียญไม่พอ ขอเพิ่ม' : 'เหรียญไม่พอ'
}

function draw() {
  const s = state.show, theme = themes[s.theme] ? s.theme : 'neon'
  if (document.documentElement.dataset.theme !== theme) { document.documentElement.dataset.theme = theme; document.querySelector('meta[name=theme-color]').content = themes[theme] }
  if (fresh('now', s)) {
    const n = s.now
    nowBox.replaceChildren(...(n?.title ? [n.singer && crest(star()), h('div', {}, h('p.soft', {}, 'กำลังร้อง'), h('h1', {}, n.title), h('p.soft', {}, [n.singer && `ร้องโดย ${n.singer}`, n.artist].filter(Boolean).join(' · ')), s.points > 0 && h('p.soft', {}, `ได้รับของขวัญแล้ว ${count(s.points)} แต้ม`))].filter(Boolean)
      : [h('div', {}, h('h1', {}, 'ยังไม่มีใครร้อง'), h('p.soft', {}, s.count ? `มีเพลงรออยู่ในคิว ${count(s.count)} เพลง` : s.songs ? 'จองเพลงแรกของวงได้เลย' : 'รอเพลงแรกกันก่อนนะ'))]))
  }
  closed.hidden = s.songs
  finder.hidden = !s.songs
  if (fresh('queue', s.queue, s.count)) {
    $('queue-title').textContent = s.count ? `คิวเพลง ${count(s.count)} เพลง` : 'ยังไม่มีเพลงในคิว'
    const others = s.count - s.queue.length
    queueBox.replaceChildren(...s.queue.map(q => h('div.row' + (q.mine ? '.mine' : ''), {}, h('span.n', {}, String(q.n)), h('div', {}, h('div.t', {}, q.title), h('div.soft.clip', {}, q.mine ? 'คุณจองไว้' : q.singer || '')), q.mine && h('button.small', { type: 'button', onclick: e => cancel(q, e.currentTarget) }, 'ยกเลิก'))),
      ...(others > 0 ? [h('p.soft', {}, `และอีก ${count(others)} เพลง`)] : []))
  }
  drawMe()
  drawReceiver()
  drawPaid()
  drawGifts()
  drawAbout()
  loadCups()
}

// ---------------------------------------------------------------- who gets the gift

/** Whoever is on stage, if the program knows a name. */
const star = () => { const n = state.show.now; return n?.singer ? { name: n.singer, avatar: n.avatar, rank: n.rank, level: n.level } : null }
const line = (p, title, note) => [p ? crest(p) : h('span.crest', {}, h('span.face.any', {}, '♪')), h('div', {}, h('div.t.clip', {}, title), note && h('div.soft.clip', {}, note))]
const onStage = () => {
  const n = state.show.now, p = star()
  return line(p, p ? p.name : n ? 'คนที่อยู่บนเวที' : 'ขึ้นจอใหญ่', !n ? 'ยังไม่มีใครร้อง' : n.person && n.person === state.me?.id ? 'ให้ตัวเองไม่ได้แต้มนะ' : 'กำลังร้องอยู่')
}
function drawReceiver() {
  const p = to && state.to.find(x => x.id === to)
  if (to && !p) { toast(to === state.me?.id ? 'นี่คือ QR ของคุณเอง ให้เพื่อนเป็นคนสแกนนะ' : 'ไม่พบคนที่เลือกไว้แล้ว เลือกคนรับใหม่ได้เลย', 'bad'); aim('') }
  if (fresh('to', p, state.show.now, state.me?.id)) receiver.replaceChildren(h('span.soft', {}, 'ให้'), ...(p ? line(p, p.name, p.stage && 'กำลังร้องอยู่') : onStage()), h('span.change', {}, 'เปลี่ยน'))
}
/** Gold is real money. It is bought and given on the site, logged in there, and never from this page. */
function drawPaid() {
  const g = state.gold, id = to || state.show.now?.person
  paid.hidden = !g
  if (g) paid.href = g.url + (id ? '?to=' + encodeURIComponent(id) : '')
}
/** The choice stays in the address, so that loading the page again cannot give the gift to somebody else. */
function aim(id) {
  to = id
  history.replaceState(null, '', base + (to ? '?to=' + encodeURIComponent(to) : ''))
}
function whom() {
  if (!state) return
  const pick = (id, kids) => h('button.row', { type: 'button', 'aria-pressed': String(id === to), onclick: () => { close(); aim(id); drawReceiver(); drawPaid(); refresh() } }, kids)
  const others = state.to.filter(p => !p.stage || p.id === to)
  const close = dialog('ส่งของขวัญให้ใคร', h('div.list', {}, pick('', onStage()), others.map(p => pick(p.id, line(p, p.name)))), !others.length && h('p.soft', {}, 'คนอื่นจะมีให้เลือกเมื่อสแกน QR ที่จอแล้วใส่ชื่อ'))
}

// ---------------------------------------------------------------- myself: level, rank, purse, trophies

const gauge = (have, from, next) => h('div.gauge', {}, h('i', { style: `width:${next <= from ? 100 : have > from ? Math.max(4, Math.min(100, (have - from) / (next - from) * 100)) : 0}%` }))
function drawAbout() {
  const m = state.me
  if (!fresh('about', m, coins, state.asked, state.ask, name, look, state.gold)) return
  if (!m) { about.replaceChildren(h('p', {}, 'ใส่ชื่อก่อน แล้วคุณจะมีเลเวล แรงก์ โทรฟี่ และกระเป๋าเหรียญเป็นของตัวเอง'), h('button.main', { type: 'button', onclick: () => askName() }, 'ใส่ชื่อ')); return }
  const l = m.level, r = m.rank
  about.replaceChildren(
    h('div.portrait', {}, crest(myself(), '.huge'), h('h1.clip', {}, name), h('button.small', { type: 'button', onclick: () => askName() }, 'แก้ชื่อและรูป')),
    h('div', {}, h('div.split', {}, h('b', {}, `แรงก์ ${r.rank} ${r.title}`), h('span.soft', {}, `${count(r.points)} แต้ม`)), gauge(r.points, r.from, r.next), h('p.soft', {}, r.next ? `ได้ของขวัญอีก ${count(r.next - r.points)} แต้ม ถึง “${r.coming}”` : 'แรงก์สูงสุดแล้ว')),
    h('div', {}, h('div.split', {}, h('b', {}, `เลเวล ${l.level}`), h('span.soft', {}, `${count(l.xp)} EXP`)), gauge(l.xp, l.from, l.next), h('p.soft', {}, `ร้องเพลงอีก ${count(l.next - l.xp)} EXP ถึงเลเวล ${l.level + 1}`)),
    h('div.row.purse', {}, silver(), h('div', {}, h('b', {}, count(coins)), h('div.soft', {}, 'เหรียญเงิน')), state.ask && h('button.small', { type: 'button', disabled: state.asked, onclick: wish }, state.asked ? 'ขอไว้แล้ว' : 'ขอเหรียญ')),
    ...(state.gold ? [h('div.row', {}, goldCoin(), h('div', {}, h('div.t', {}, 'เหรียญทองที่ได้รับ'), h('div.soft', {}, state.gold.account ? `เข้าบัญชี XMAN ${state.gold.account}` : 'ยังไม่ผูกบัญชี จึงยังรับไม่ได้ ขอ QR จากเจ้าของเครื่องได้')))] : []),
    h('button.main', { type: 'button', onclick: myCode }, 'QR รับของขวัญของฉัน'))
}

/** The missions: only while they are looked at, and again after something has happened. */
async function loadCups() {
  const m = state?.me
  if (tab !== 'me' || !m) return
  const key = [m.id, m.trophies, m.level.xp, m.rank.points, coins].join()
  if (key === loaded) return
  loaded = key
  try {
    const r = await post('honours')
    if (!fresh('cups', r)) return
    const open = [...cups.querySelectorAll('details')].filter(d => d.open).map(d => d.id), first = cups.hidden
    cups.replaceChildren(h('h2', {}, `โทรฟี่ ${r.won} จาก ${r.all}`), ...r.missions.map((g, i) => h('details', { id: 'm-' + g.id, open: first ? !i : open.includes('m-' + g.id) }, h('summary', {}, h('span', {}, g.name), h('span.soft', {}, `${g.list.filter(t => t.won).length}/${g.list.length}`)), h('div.list', {}, g.list.map(mission)))))
    cups.hidden = false
  } catch { loaded = '' } // the next look at the state tries again
}
const cup = t => h('img.cup', { src: `/img/trophies/${t.grade}.webp`, alt: '' })
const mission = t => h('div.row' + (t.won ? '' : '.todo'), {}, cup(t), h('div', {}, h('div.t', {}, t.name), h('div.soft', {}, t.text), t.won ? h('div.soft', {}, 'ได้เมื่อ ' + t.won.split('-').reverse().join('/')) : t.goal > 1 && h('div.split', {}, gauge(t.have, 0, t.goal), h('span.soft', {}, `${count(t.have)}/${count(t.goal)}`))))

function wish() {
  if (!state) return
  if (!name) return askName(wish)
  if (!state.ask) return toast('ร้องเพลงให้จบจะได้เหรียญเพิ่ม หรือไปขอที่เครื่องได้เลย')
  if (state.asked) return toast('ขอไว้แล้ว รอเจ้าของเครื่องกดให้นะ')
  const close = dialog('ขอเหรียญเท่าไรดี', h('div.amounts', {}, [300, 500, 1000, 2000].map(n => h('button.small', { type: 'button', onclick: async () => {
    close()
    try { await post('ask', { coins: n }); toast('ขอแล้ว รอเจ้าของเครื่องกดให้นะ') } catch (e) { toast(e.message, 'bad') }
    refresh()
  } }, silver(), count(n)))), h('p.soft', {}, 'เจ้าของเครื่องจะเห็นคำขอที่จอ แล้วเลือกเองว่าจะเติมให้เท่าไร'))
}
/** The code that others scan to give me something. */
function myCode() {
  if (!state?.me) return
  const close = dialog('QR รับของขวัญของฉัน', h('div.scan', {}, crest(myself(), '.huge'), h('h1.clip', {}, name), qr(`${location.origin}${base}?to=${state.me.id}`, `สแกนเพื่อส่งของขวัญให้ ${name}`), h('p.soft', {}, 'ให้เพื่อนสแกนด้วยมือถือที่ต่อ Wi‑Fi เดียวกัน แล้วส่งของขวัญให้คุณได้เลย')), h('button.main', { type: 'button', onclick: () => close() }, 'ปิด'))
}

/** What has happened to me since the last look. */
function tell(news) {
  if (!news.length) return
  store.set('heard', heard = news[news.length - 1].no)
  for (const { what: w } of news.slice(-3)) {
    if (w.kind === 'level') toast(`ขึ้นเลเวล ${w.level} แล้ว`, 'won', crest(myself()))
    else if (w.kind === 'trophy') toast(`ได้โทรฟี่ “${w.name}” ${w.text}`, 'won', cup(w))
    else if (w.kind === 'gift') toast(`${w.from} ส่ง${w.name}${w.count > 1 ? ` ${w.count} ชิ้น` : ''}ให้คุณ`, 'won', picture(w.gift))
    else if (w.kind === 'coins') toast(w.coins > 0 ? `เจ้าของเครื่องเติมให้ ${count(w.coins)} เหรียญ` : `เจ้าของเครื่องเอาออก ${count(-w.coins)} เหรียญ`, w.coins > 0 ? 'won' : 'bad', silver())
    else if (w.kind === 'refused') toast('รอบนี้เจ้าของเครื่องยังไม่ได้เติมเหรียญให้', 'bad')
    else if (w.kind !== 'rank') continue
    else if (document.querySelector('.shade') || document.activeElement?.tagName === 'INPUT') toast(`เลื่อนเป็นแรงก์ ${w.rank} ${w.title}`, 'won', crest(myself()))
    else {
      const close = dialog('เลื่อนแรงก์แล้ว', h('div.scan', {}, crest(myself(), '.huge'), h('h1', {}, w.title), h('p', {}, `ตอนนี้คุณอยู่แรงก์ ${w.rank} ได้กรอบใหม่ที่เท่กว่าเดิม`)), h('button.main', { type: 'button', onclick: () => close() }, 'เยี่ยมเลย'))
    }
  }
}

// ---------------------------------------------------------------- talking to the program

let timer = 0, turn = 0
async function refresh() {
  if (over) return
  clearTimeout(timer)
  const mine = ++turn
  let wait = 4000
  try {
    const s = await post('state', { renamed, heard, to })
    if (mine !== turn) return
    state = s
    if (!sending) coins = s.coins
    rename(false)
    if (s.me) adopt(s.me)
    warn.hidden = true
    draw()
    tell(s.news)
  } catch (e) {
    if (mine !== turn) return
    if (e.kind !== 'busy') warn.hidden = false
    wait = 6000
  }
  clearTimeout(timer)
  if (!document.hidden && !over) timer = setTimeout(refresh, wait)
}
document.addEventListener('visibilitychange', () => { if (document.hidden) clearTimeout(timer); else refresh() })

const rename = yes => { if (renamed !== yes) store.set('renamed', (renamed = yes) ? '1' : '') }
/** The program knows this phone under this name: the host may have changed it, or it was typed on another phone. */
function adopt(p) {
  if (p.name === name && p.avatar === look) return
  store.set('name', name = p.name)
  store.set('look', look = p.avatar)
}

let order = null // kept until the program has answered, so that trying again cannot pay twice
async function give() {
  if (sending || !state) return
  if (!name) return askName(give)
  const g = state.gifts.find(x => x.id === chosen)
  if (!g) return
  if (coins < g.price * many) return wish()
  const what = `${chosen}×${many}→${to}`
  // whoever is shown here gets it, even if the next singer has just come on stage
  if (order?.what !== what) order = { what, id: random(), to: to || state.show.now?.person || '' }
  sending = true
  drawPay()
  try {
    const r = await post('gift', { gift: chosen, count: many, order: order.id, to: order.to })
    order = null
    coins = r.coins
    turn++ // an older answer on its way still has the old number of coins
    const p = picture(g.id)
    p.classList.add('fly')
    p.addEventListener('animationend', () => p.remove())
    document.body.append(p)
    setTimeout(() => p.remove(), 1500)
    toast(`ส่ง${g.name}${many > 1 ? ` ${many} ชิ้น` : ''}ขึ้นจอแล้ว`)
    many = 1
  } catch (e) {
    if (e.kind !== 'offline') order = null
    toast(e.kind === 'offline' ? 'ไม่แน่ใจว่าส่งถึงไหม กดส่งอีกครั้งได้ เหรียญไม่ถูกหักซ้ำ' : e.message, 'bad')
  }
  sending = false
  if (over) return
  drawGifts()
  refresh()
}

let typing = 0, searching = 0
function typed() { clearTimeout(typing); typing = setTimeout(search, 350) }
async function search() {
  clearTimeout(typing)
  const q = query.value.trim(), mine = ++searching
  if (!q) { hits.replaceChildren(); hint.textContent = 'พิมพ์แค่บางส่วนของชื่อก็หาเจอ จองได้คนละ 3 เพลง'; return }
  try {
    const found = await post('search', { q })
    if (mine !== searching) return
    hint.textContent = found[0]?.near ? found[0].said ? `แสดงผลของ “${found[0].said}”` : 'ไม่พบตรงตัว เพลงที่ใกล้เคียงมีดังนี้' : found.length ? '' : 'ไม่พบเพลงนี้ ลองพิมพ์ให้สั้นลงหรือค้นด้วยชื่อนักร้อง'
    hits.replaceChildren(...found.map(s => h('div.row', {}, h('div', {}, h('div.t', {}, s.title), h('div.soft.clip', {}, s.artist || '')), h('button.small.go', { type: 'button', 'aria-label': `จองเพลง ${s.title}`, onclick: e => book(s, e.currentTarget) }, 'จอง'))))
  } catch (e) { if (mine === searching) { hint.textContent = e.message; hits.replaceChildren() } }
}
async function book(song, b) {
  if (b.disabled) return
  if (!name) return askName(() => book(song, b))
  b.disabled = true
  try {
    await post('book', { code: song.code })
    b.textContent = 'จองแล้ว'
    toast(`จองเพลง “${song.title}” แล้ว`)
    setTimeout(() => { b.textContent = 'จอง'; b.disabled = false }, 4000)
  } catch (e) { b.disabled = false; toast(e.message, 'bad') }
  refresh()
}
function cancel(q, b) {
  const close = dialog('ยกเลิกเพลงนี้ไหม', h('p', {}, q.title), h('div.buttons', {}, h('button.small', { type: 'button', onclick: () => close() }, 'เก็บไว้'), h('button.main', {
    type: 'button', onclick: async () => {
      close()
      b.disabled = true
      try { await post('cancel', { uid: q.uid }); toast('ยกเลิกแล้ว') } catch (e) { b.disabled = false; toast(e.message, 'bad') }
      refresh()
    },
  }, 'ยกเลิกเพลง')))
}

// ---------------------------------------------------------------- small windows

function dialog(title, ...body) {
  const before = document.activeElement
  const key = e => { if (e.key === 'Escape') close() }
  const close = () => { shade.remove(); removeEventListener('keydown', key); before?.focus?.({ preventScroll: true }) }
  const shade = h('div.shade', { onclick: e => { if (e.target === shade) close() } }, h('section.panel', { role: 'dialog', 'aria-modal': 'true', 'aria-label': title }, h('h2', {}, title), ...body))
  document.body.append(shade)
  addEventListener('keydown', key)
  shade.querySelector('input,button')?.focus()
  return close
}
function askName(then) {
  const field = h('input', { maxlength: 24, placeholder: 'ชื่อเล่นของคุณ', 'aria-label': 'ชื่อที่จะขึ้นจอ', autocomplete: 'nickname', enterkeyhint: 'done' })
  field.value = name
  let picked = look
  const letterFace = h('span.face')
  const faces = h('div.faces', { role: 'group', 'aria-label': 'รูปของคุณ' }, Array.from({ length: FACES + 1 }, (_, n) => {
    const f = n ? h('span.face') : letterFace
    if (n) drawFace(f, '', n)
    return h('button', { type: 'button', 'aria-label': n ? `รูปที่ ${n}` : 'ใช้ตัวอักษรของชื่อ', onclick: () => { picked = n; mark() } }, f)
  }))
  const mark = () => [...faces.children].forEach((b, n) => b.setAttribute('aria-pressed', n === picked))
  const letter = () => drawFace(letterFace, field.value.trim(), 0)
  field.addEventListener('input', letter)
  letter()
  mark()
  const form = h('form', { onsubmit: async e => {
    e.preventDefault()
    const v = field.value.trim()
    if (!v) { field.focus(); toast('ใส่ชื่อก่อนนะ', 'bad'); return }
    store.set('name', name = v)
    store.set('look', look = picked)
    rename(true)
    drawMe()
    close()
    await refresh() // first the program hears the name, then whatever needed it
    then?.()
  } }, field, faces, h('p.soft', {}, 'ชื่อกับรูปนี้จะขึ้นบนจอใหญ่ตอนส่งของขวัญและจองเพลง'), h('button.main', { type: 'submit' }, 'ตกลง'))
  form.style.cssText = 'display:grid;gap:.8rem'
  const close = dialog('ให้เรียกคุณว่าอะไรดี', form)
}
/** The host has shown a code that makes this the phone of somebody of the house. */
async function pair() {
  const done = () => { aim(to); if (!name) askName() }
  let who, asked = true
  try { who = await post('link', { code }) } catch (e) { if (over) return; toast(e.message, 'bad'); if (e.kind === 'refused') done(); return }
  const answer = async yes => {
    if (!asked) return // tapped twice
    asked = false
    close()
    if (!yes) return done()
    try {
      adopt(await post('link', { code, sure: true }))
      rename(false)
      toast(`มือถือนี้เป็นของ ${name} แล้ว`, 'won')
      go('me')
    } catch (e) { toast(e.message, 'bad') }
    if (over) return
    done()
    refresh()
  }
  const close = dialog(`คุณคือ ${who.name} ใช่ไหม`, h('div.scan', {}, crest(who, '.huge'), h('p', {}, `มือถือนี้จะใช้เลเวล แรงก์ โทรฟี่ และเหรียญของ ${who.name}`), who.joins && h('p.soft', {}, `ที่สะสมไว้ในชื่อ “${who.joins}” จะรวมเข้าไปด้วย รวมแล้วแยกกลับไม่ได้`)),
    h('div.buttons', {}, h('button.small', { type: 'button', onclick: () => answer(false) }, 'ไม่ใช่'), h('button.main', { type: 'button', onclick: () => answer(true) }, 'ใช่ ฉันเอง')))
}
function expired() {
  if (over) return
  over = true
  clearTimeout(timer)
  document.querySelectorAll('.shade').forEach(e => e.remove())
  dock.remove()
  app.classList.remove('pay')
  app.replaceChildren(h('section.panel', {}, h('h1', {}, 'QR นี้ใช้ไม่ได้แล้ว'), h('p', {}, 'เจ้าของเครื่องเปลี่ยน QR ใหม่ สแกนอันล่าสุดที่หน้าจอคาราโอเกะได้เลย')))
}

app.append(h('header.panel.top', {}, me, purse), warn, nowBox, ...Object.values(pages))
document.body.append(dock)
nowBox.append(h('p.soft', {}, 'กำลังเชื่อมต่อกับเครื่องคาราโอเกะ…'))
drawMe()
drawPay()
go('gifts')
search()
refresh()
if (code) pair()
else if (!name) askName()
