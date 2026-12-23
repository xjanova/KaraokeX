// The guests' page: send gifts, book songs, see the queue. Plain HTTP on the home network, so nothing here
// may need a secure page (no crypto.randomUUID, no service worker).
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

function toast(text, bad) {
  const box = $('toasts'), e = h('div.toast', { class: bad ? 'toast bad' : 'toast' }, text)
  box.replaceChildren(...[...box.children].filter(t => t.textContent !== text).slice(-1), e)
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

let state = null, coins = 0, tab = 'gifts', chosen = 'heart', many = 1, over = false, sending = false
const app = $('app')
const face = h('span.face'), myName = h('b.clip'), purse = h('span.coins')
const nowBox = h('section.panel.now'), warn = h('div.warn', { hidden: true, role: 'alert' }, 'ติดต่อเครื่องคาราโอเกะไม่ได้ กำลังลองใหม่ให้เอง ตรวจว่ามือถือต่อ Wi‑Fi เดียวกันอยู่')
const giftBox = h('div.gifts'), queueBox = h('div.list'), hits = h('div.list'), hint = h('p.soft'), closed = h('p', { hidden: true }, 'ตอนนี้เจ้าของเครื่องปิดการจองเพลงจากมือถือไว้')
const query = h('input', { type: 'search', placeholder: 'ชื่อเพลง นักร้อง หรือเนื้อร้อง', 'aria-label': 'ค้นหาเพลง', maxlength: 80, autocomplete: 'off', enterkeyhint: 'search', oninput: () => typed(), onkeydown: e => { if (e.key === 'Enter') { query.blur(); search() } } })
const finder = h('div', {}, query, hint, hits)
const pages = {
  gifts: h('section.panel', { role: 'tabpanel', 'aria-label': 'ของขวัญ' }, h('h2', {}, 'เลือกของขวัญ'), giftBox),
  songs: h('section.panel', { role: 'tabpanel', 'aria-label': 'จองเพลง' }, closed, finder),
  queue: h('section.panel', { role: 'tabpanel', 'aria-label': 'คิวเพลง' }, h('h2', { id: 'queue-title' }), queueBox),
}
const tabs = Object.fromEntries([['gifts', 'ของขวัญ'], ['songs', 'จองเพลง'], ['queue', 'คิวเพลง']].map(([id, text]) => [id, h('button', { type: 'button', role: 'tab', onclick: () => go(id) }, text)]))
const amount = h('output'), send = h('button.main', { type: 'button', onclick: give })
const step = d => { many = Math.max(1, Math.min(MOST, many + d)); drawPay() }
const pay = h('div.pay-row', {}, h('div.step', {}, h('button', { type: 'button', 'aria-label': 'ลดจำนวน', onclick: () => step(-1) }, '−'), amount, h('button', { type: 'button', 'aria-label': 'เพิ่มจำนวน', onclick: () => step(1) }, '+')), send)
const dock = h('nav.dock', {}, pay, h('div.tabs', { role: 'tablist' }, Object.values(tabs)))

function go(id) {
  tab = id
  for (const k in pages) { pages[k].hidden = k !== id; tabs[k].setAttribute('aria-selected', k === id) }
  pay.hidden = id !== 'gifts'
  app.classList.toggle('pay', id === 'gifts')
  scrollTo(0, 0)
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
function drawMe() {
  drawFace(face, name, look)
  myName.textContent = name || 'ใส่ชื่อ'
}
function picture(id) {
  const box = h('span.pic', { 'aria-hidden': 'true' }), im = h('img', { alt: '', src: `/img/gifts/${id}.png` })
  im.onerror = () => box.replaceChildren(emoji[id] || '🎁')
  box.append(im)
  return box
}
let drawnGifts = ''
function drawGifts() {
  const key = state.gifts.map(g => g.id + g.price).join()
  if (key !== drawnGifts) { // keep the buttons: a redraw under a finger loses the tap
    drawnGifts = key
    giftBox.replaceChildren(...state.gifts.map(g => { const b = h('button.gift', { type: 'button', onclick: () => { if (chosen !== g.id) many = 1; chosen = g.id; drawGifts() } }, picture(g.id), h('span', {}, g.name), h('span.price', {}, `${count(g.price)} เหรียญ`)); b.gift = g; return b }))
  }
  for (const b of giftBox.children) { b.setAttribute('aria-pressed', b.gift.id === chosen); b.classList.toggle('poor', b.gift.price > coins) }
  drawPay()
}
function drawPay() {
  const g = state?.gifts.find(x => x.id === chosen)
  amount.textContent = '×' + many
  purse.textContent = state ? `${count(coins)} เหรียญ` : ''
  const enough = g && coins >= g.price * many
  send.disabled = !enough || sending
  send.textContent = sending ? 'กำลังส่ง…' : !g ? 'ส่ง' : enough ? `ส่ง${g.name} ${count(g.price * many)} เหรียญ` : 'เหรียญไม่พอ'
}
let drawnQueue = '', drawnNow = ''
function draw() {
  const s = state.show, theme = themes[s.theme] ? s.theme : 'neon'
  if (document.documentElement.dataset.theme !== theme) { document.documentElement.dataset.theme = theme; document.querySelector('meta[name=theme-color]').content = themes[theme] }
  const now = JSON.stringify([s.now, s.points, s.count])
  if (now !== drawnNow) {
    drawnNow = now
    nowBox.replaceChildren(...(s.now?.title ? [h('p.soft', {}, 'กำลังร้อง'), h('h1', {}, s.now.title), h('p.soft', {}, [s.now.singer && `ร้องโดย ${s.now.singer}`, s.now.artist].filter(Boolean).join(' · ')), s.points > 0 ? h('p.soft', {}, `ได้รับของขวัญแล้ว ${count(s.points)} แต้ม`) : null].filter(Boolean)
      : [h('h1', {}, 'ยังไม่มีใครร้อง'), h('p.soft', {}, s.count ? `มีเพลงรออยู่ในคิว ${count(s.count)} เพลง` : s.songs ? 'จองเพลงแรกของวงได้เลย' : 'รอเพลงแรกกันก่อนนะ')]))
  }
  closed.hidden = s.songs
  finder.hidden = !s.songs
  const queue = JSON.stringify([s.queue, s.count])
  if (queue !== drawnQueue) {
    drawnQueue = queue
    $('queue-title').textContent = s.count ? `คิวเพลง ${count(s.count)} เพลง` : 'ยังไม่มีเพลงในคิว'
    const others = s.count - s.queue.length
    queueBox.replaceChildren(...s.queue.map(q => h('div.row' + (q.mine ? '.mine' : ''), {}, h('span.n', {}, String(q.n)), h('div', {}, h('div.t', {}, q.title), h('div.soft.clip', {}, q.mine ? 'คุณจองไว้' : q.singer || '')), q.mine && h('button.small', { type: 'button', onclick: e => cancel(q, e.currentTarget) }, 'ยกเลิก'))),
      ...(others > 0 ? [h('p.soft', {}, `และอีก ${count(others)} เพลง`)] : []))
  }
  drawGifts()
}

// ---------------------------------------------------------------- talking to the program

let timer = 0, turn = 0
async function refresh() {
  if (over) return
  clearTimeout(timer)
  const mine = ++turn
  let wait = 4000
  try {
    const s = await post('state')
    if (mine !== turn) return
    state = s
    if (!sending) coins = s.coins
    warn.hidden = true
    draw()
  } catch (e) {
    if (mine !== turn) return
    if (e.kind !== 'busy') warn.hidden = false
    wait = 6000
  }
  clearTimeout(timer)
  if (!document.hidden && !over) timer = setTimeout(refresh, wait)
}
document.addEventListener('visibilitychange', () => { if (document.hidden) clearTimeout(timer); else refresh() })

let order = null // kept until the program has answered, so that trying again cannot pay twice
async function give() {
  if (sending || !state) return
  if (!name) return askName(give)
  const g = state.gifts.find(x => x.id === chosen)
  if (!g || coins < g.price * many) return
  const what = `${chosen}×${many}`
  if (order?.what !== what) order = { what, id: random() }
  sending = true
  drawPay()
  try {
    const r = await post('gift', { gift: chosen, count: many, order: order.id })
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
    toast(e.kind === 'offline' ? 'ไม่แน่ใจว่าส่งถึงไหม กดส่งอีกครั้งได้ เหรียญไม่ถูกหักซ้ำ' : e.message, true)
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
    hint.textContent = found.length ? '' : 'ไม่พบเพลงนี้ ลองพิมพ์ให้สั้นลงหรือค้นด้วยชื่อนักร้อง'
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
  } catch (e) { b.disabled = false; toast(e.message, true) }
  refresh()
}
function cancel(q, b) {
  const close = dialog('ยกเลิกเพลงนี้ไหม', h('p', {}, q.title), h('div.buttons', {}, h('button.small', { type: 'button', onclick: () => close() }, 'เก็บไว้'), h('button.main', {
    type: 'button', onclick: async () => {
      close()
      b.disabled = true
      try { await post('cancel', { uid: q.uid }); toast('ยกเลิกแล้ว') } catch (e) { b.disabled = false; toast(e.message, true) }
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
  const form = h('form', { onsubmit: e => {
    e.preventDefault()
    const v = field.value.trim()
    if (!v) { field.focus(); toast('ใส่ชื่อก่อนนะ', true); return }
    store.set('name', name = v)
    store.set('look', look = picked)
    drawMe()
    close()
    if (typeof then === 'function') then()
    else refresh()
  } }, field, faces, h('p.soft', {}, 'ชื่อกับรูปนี้จะขึ้นบนจอใหญ่ตอนส่งของขวัญและจองเพลง'), h('button.main', { type: 'submit' }, 'ตกลง'))
  form.style.cssText = 'display:grid;gap:.8rem'
  const close = dialog('ให้เรียกคุณว่าอะไรดี', form)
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

app.append(h('header.panel.top', {}, h('button.me', { type: 'button', 'aria-label': 'เปลี่ยนชื่อและรูป', onclick: () => askName() }, face, myName), purse), warn, nowBox, ...Object.values(pages))
document.body.append(dock)
nowBox.append(h('p.soft', {}, 'กำลังเชื่อมต่อกับเครื่องคาราโอเกะ…'))
drawMe()
drawPay()
go('gifts')
search()
refresh()
if (!name) askName()
