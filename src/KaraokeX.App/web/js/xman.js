// News and songs of XMAN Studio: the banner, the free video karaoke, and the label packs that are not on sale yet.
import { S, h, fill, icon, button, iconButton, on, ask, tell, toast, count, time, dialog, mayChange } from './core.js'
import { userFile } from './host.js'
import { register } from './about.js'

const picture = (name, cls) => name ? h('img', { class: cls, src: userFile(name), alt: '', draggable: 'false' }) : h('span.nopic', { class: cls }, icon('note'))

// ---------------------------------------------------------------- the banner
const running = () => { const now = Date.now() / 1000; return (S.xman.banners ?? []).filter(b => (!b.from || b.from <= now) && (!b.to || b.to > now)) }

/** A box that shows the news one after the other. On the audience's screen nothing can be pressed. */
export function newsBox(live) {
  const box = h('section.news.panel', { hidden: true, 'aria-label': 'ข่าวจาก XMAN Studio' })
  let at = 0, drawn = '', still = false
  box.addEventListener('pointerenter', () => { still = true })
  box.addEventListener('pointerleave', () => { still = false })
  const go = i => { at = i; draw() }
  function draw() {
    const all = running()
    box.hidden = !all.length
    if (!all.length) { drawn = ''; return }
    at %= all.length
    const b = all[at], now = JSON.stringify([b, all.length])
    if (now === drawn) return
    drawn = now
    const open = () => tell('banner.open', { banner: b.id }), can = live && b.link
    fill(box,
      b.image && (can ? h('button.newspic', { type: 'button', 'aria-label': b.title || b.button || 'เปิดดู', onclick: open }, picture(b.image)) : h('div.newspic', picture(b.image))),
      (b.title || b.body || can) && h('div.newsline', h('div.grow', b.title && h('b', { class: b.image ? 'clip' : '' }, b.title), b.body && h('div.newsbody.muted', b.body)), can && button(b.button || 'ดูเพิ่ม', null, open, 'main small')),
      all.length > 1 && h('div.dots', all.map((x, i) => live ? h('button', { type: 'button', class: i === at ? 'on' : '', 'aria-label': `ข่าวที่ ${i + 1}`, onclick: () => go(i) }) : h('i', { class: i === at ? 'on' : '' }))))
  }
  box.draw = draw
  setInterval(() => { if (box.offsetParent && !still) at++; draw() }, 9000)
  return box
}

// ---------------------------------------------------------------- songs
let slug = ''
const all = () => (S.xman.categories ?? []).filter(c => c.open).flatMap(c => c.songs)
const free = () => (S.xman.categories ?? []).filter(c => !c.pack && c.open)

/** A few free songs for the start page. */
export const picks = () => free().flatMap(c => c.songs.filter(s => s.video)).slice(0, 3)
export function match(q, field = 'all', most = 6) {
  const w = q.toLowerCase().split(/\s+/).filter(Boolean), seen = new Set()
  if (!w.length || field === 'lyric') return []
  return all().filter(s => { const text = (field === 'title' ? s.title : field === 'artist' ? s.artist : field === 'code' ? s.code : `${s.title} ${s.artist} ${s.code}`).toLowerCase(); return w.every(x => text.includes(x)) && !seen.has(s.id) && seen.add(s.id) }).slice(0, most)
}

const allowed = () => { if (S.license.registered) return true; register(); return false }
async function act(cmd, s, done, el) {
  if (!allowed()) return
  if (el) el.disabled = true
  try { await ask(cmd, { song: s.id, singer: S.singers.current }); done?.() } catch (e) { toast(e.message, 'error') }
  if (el) el.disabled = false
}
const sing = async s => { if (allowed() && await mayChange()) act('xman.sing', s) }

export function row(s) {
  const add = s.video ? button('จองเพลง', null, () => act('xman.book', s, () => toast(`จอง “${s.title}” แล้ว`), add), 'main small')
    : button(s.have ? 'โหลดอีกครั้ง' : 'โหลดเข้าคลัง', 'save', () => act('xman.get', s, null, add), s.have ? 'small' : 'main small')
  return h('div.xsong.card.can', { role: 'listitem', ondblclick: e => { if (s.video && !e.target.closest('button')) sing(s) } }, h('div.thumb', picture(s.cover)),
    h('div.names', h('div.t.clip', { title: s.title }, s.title), h('div.a.clip', [s.artist, s.seconds > 0 && time(s.seconds), s.code].filter(Boolean).join(' · '))),
    h('span.tag', s.video ? 'วีดีโอ' : 'ไฟล์เพลง'), add, s.video && iconButton('play', 'ร้องเลย', () => sing(s), 'small'))
}

const price = c => h('span.price.num', h('span', h('b', `${count(c.month)} บาท`), '/เดือน'), h('span', h('b', `${count(c.year)} บาท`), '/ปี'))
const soon = () => h('span.tag.soon', 'เร็ว ๆ นี้')
function about(c) {
  dialog(c.name, [c.cover && h('div.packpic', picture(c.cover)), h('p', price(c)), c.description && h('p', c.description), h('p', h('b', 'ยังไม่เปิดขาย '), 'หน้านี้แสดงให้ดูก่อนเท่านั้น จะเปิดเมื่อตกลงเรื่องลิขสิทธิ์กับเจ้าของเพลงแล้ว ราคาอาจเปลี่ยนได้')])
}
const card = c => h('button.pack.card.can', { type: 'button', onclick: () => { if (c.pack && !c.open) about(c); else { slug = c.slug; changed() } } }, h('div.packpic', picture(c.cover)),
  h('div.packtext', h('b', c.name), c.pack ? price(c) : h('span.muted', c.count ? `${count(c.count)} เพลง · ฟรีเมื่อมีไลเซนส์` : 'กำลังเตรียมเพลง · ฟรีเมื่อมีไลเซนส์')), c.pack && !c.open && soon())
const shelf = (title, note, list) => list.length ? [h('h3', title), note && h('p.muted', note), h('div.packs', list.map(card))] : null

let changed = () => {}
export const onchange = f => { changed = f }
export const home = () => { slug = '' }

/** The page behind the chip "เพลงจาก XMAN". */
export function view(q) {
  const cats = S.xman.categories ?? [], c = cats.find(x => x.slug === slug && x.open), note = S.xman.problem && h('p.muted', S.xman.problem)
  if (q) { const found = match(q, 'all', 200); return found.length ? found.map(row) : h('div.empty', icon('search'), h('p', `ไม่พบ “${q}” ในเพลงจาก XMAN`)) }
  if (!cats.length) return h('div.empty', S.xman.busy ? h('div.spinner') : icon('note'), h('p', S.xman.busy ? 'กำลังโหลดรายการเพลงจาก XMAN Studio' : 'ยังโหลดรายการเพลงไม่ได้ ต่ออินเทอร์เน็ตแล้วลองใหม่นะคะ'), !S.xman.busy && button('ลองใหม่', 'repeat', () => tell('xman.refresh'), 'main'))
  if (c) return [h('div.row', iconButton('back', 'กลับไปดูทุกหมวด', () => { slug = ''; changed() }), h('h3.grow', c.name), h('span.muted.num', `${count(c.songs.length)} เพลง`)), c.description && h('p.muted', c.description), note,
    c.songs.length ? c.songs.map(row) : h('div.empty', icon('note'), h('p', 'กำลังเตรียมเพลงหมวดนี้ เพลงใหม่จะขึ้นที่นี่เอง'))]
  const packs = cats.filter(x => x.pack)
  return [note, !S.license.registered && h('div.xfree.card', icon('gift'), h('div.grow', h('b', 'คาราโอเกะแบบวีดีโอของ Metal-X ร้องฟรี'), h('div.muted', 'แค่แชร์และเชื่อมบัญชี XMAN ก็ได้ไลเซนส์ฟรีตลอดชีพ')), button('รับไลเซนส์ฟรี', null, register, 'main small')),
    shelf('ร้องฟรี', '', free()), shelf('แพ็กค่ายเพลงไทย', 'ยังไม่เปิดขาย แสดงให้ดูก่อน', packs.filter(x => !x.inter)), shelf('แพ็กเพลงสากล', 'ยังไม่เปิดขาย แสดงให้ดูก่อน', packs.filter(x => x.inter))]
}

export const news = () => { for (const b of document.querySelectorAll('.news')) b.draw?.() }
on('xman', m => { S.xman = m.xman; news(); changed() })
on('license', () => changed())
