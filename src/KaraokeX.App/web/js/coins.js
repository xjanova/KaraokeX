// The purses of silver coins. Silver is play money of this PC: the host hands it out and songs bring some. It cannot be
// bought, never turns into gold and is worth nothing outside.
import { S, h, fill, icon, button, dial, toggle, face, count, on, ask, toast, dialog, confirm, main } from './core.js'
import * as video from './video.js'

/** A number of silver coins with the picture of one. */
export const silver = (n, cls = '') => h('span.silver.num', { class: cls }, h('img', { src: 'img/coins/silver.webp', alt: 'เหรียญเงิน' }), h('b', count(n)))

function secret(text) { return h('input', { type: 'password', maxlength: '40', autocomplete: 'off', placeholder: text, 'aria-label': text }) }

function unlock() {
  return new Promise(done => {
    let open = false, busy = false
    const pin = secret('รหัสเจ้าของเครื่อง')
    const go = async () => { if (busy) return; busy = true; try { S.coins = await ask('coins.unlock', { pin: pin.value }); open = true; d.close() } catch (e) { toast(e.message, 'error'); pin.select() } busy = false }
    pin.addEventListener('keydown', e => { if (e.key === 'Enter') go() })
    const d = dialog('ใส่รหัสเจ้าของเครื่อง', [h('p.muted', 'กระเป๋าเหรียญล็อกไว้ ใส่รหัสแล้วใช้ต่อได้ 5 นาที'), pin, h('div.row.end', button('ปลดล็อก', 'check', go, 'main'))], { onclose: () => done(open) })
  })
}

/** Does something only the host may do; locked purses ask for the number first. Gives null when it did not happen. */
export async function asHost(cmd, args) {
  if (S.coins.locked && !await unlock()) return null
  try { return await ask(cmd, args) ?? true } catch (e) { toast(e.message, 'error'); return null }
}

/** Asks for a number of coins; below zero when they are to be taken out, 0 when it was closed. */
function amount(title, note, first, yes, take) {
  return new Promise(done => {
    let n = 0
    const field = h('input', { type: 'number', min: '1', max: '1000000', inputmode: 'numeric', 'aria-label': 'จำนวนเหรียญ', value: String(first), autofocus: true })
    const go = sign => { n = Math.max(0, Math.min(1e6, Math.round(+field.value || 0))) * sign; if (n) d.close(); else { toast('ใส่จำนวนเหรียญก่อนนะคะ', 'error'); field.focus() } }
    field.addEventListener('keydown', e => { if (e.key === 'Enter') go(1) })
    const d = dialog(title, [note, h('div.row.coinfield', h('img', { src: 'img/coins/silver.webp', alt: '' }), field), h('div.wraprow', [100, 300, 500, 1000, 5000].map(v => button(count(v), null, () => { field.value = v; field.focus() }, 'small'))),
      h('div.row.end', take && button('หักออก', 'minus', () => go(-1), 'danger'), h('span.grow'), button(yes, 'check', () => go(1), 'main'))], { onclose: () => done(n) })
    field.select()
  })
}

/** Puts coins into the purse of a person, or of the house, or takes some out. */
export async function topUp(id) {
  if (S.coins.locked && !await unlock()) return
  const p = S.people.get(id), have = p ? p.silver : S.state.coins
  const n = await amount(p ? `เติมเหรียญให้ ${p.name}` : 'เติมกระเป๋าของบ้าน', h('p.row.wrap', h('span.muted', 'ตอนนี้มี'), silver(have)), 1000, 'เติม', have > 0)
  if (n && await asHost('coins.fill', p ? { coins: n, person: p.id } : { coins: n })) toast(n > 0 ? `เติมแล้ว ${count(n)} เหรียญ` : `หักออกแล้ว ${count(Math.min(-n, have))} เหรียญ`)
}

async function everybody() {
  if (S.coins.locked && !await unlock()) return
  const n = await amount('แจกเหรียญทุกคน', h('p.muted', 'ทุกคนที่เปิดหน้ามือถืออยู่ตอนนี้จะได้เท่ากัน'), 500, 'แจกเลย')
  if (n && await asHost('coins.fill', { coins: n, everybody: true })) toast(`แจกคนละ ${count(n)} เหรียญแล้ว`)
}

async function answer(w, coins) { if (await asHost('coins.answer', { wish: w.no, coins }) && coins) toast(`ให้ ${w.name} ${count(coins)} เหรียญแล้ว`) }
async function other(w) {
  if (S.coins.locked && !await unlock()) return
  const n = await amount(`ให้ ${w.name} เท่าไร`, h('p.muted', `ขอมา ${count(w.coins)} เหรียญ`), w.coins, 'ให้เลย')
  if (n) answer(w, n)
}

async function setPin() {
  if (S.coins.locked && !await unlock()) return
  const pin = secret('รหัสใหม่ อย่างน้อย 4 ตัว'), again = secret('ใส่อีกครั้ง')
  const go = async () => {
    if (pin.value !== again.value) { toast('รหัสสองช่องไม่เหมือนกัน', 'error'); again.select(); return }
    if (!pin.value.trim()) { toast('ใส่รหัสใหม่ก่อนนะคะ', 'error'); pin.focus(); return }
    if (await asHost('coins.pin', { pin: pin.value })) { d.close(); toast('ตั้งรหัสแล้ว') }
  }
  again.addEventListener('keydown', e => { if (e.key === 'Enter') go() })
  const d = dialog('รหัสเจ้าของเครื่อง', [h('p', 'การเติม แจก และหักเหรียญ รวมถึงการลบหรือรวมรายชื่อ จะต้องใส่รหัสนี้ก่อน'), pin, again,
    h('p.muted', 'ถ้าลืมรหัส: ปิดโปรแกรม สร้างไฟล์ชื่อ reset-pin.txt ในโฟลเดอร์นี้ แล้วเปิดโปรแกรมใหม่', h('br'), h('span.url', S.coins.folder)), h('div.row.end', button('บันทึก', 'check', go, 'main'))])
}
async function noPin() { if (await confirm('เลิกใช้รหัสไหม', 'ใครที่กดหน้าจอนี้ได้จะเติมเหรียญเองได้', 'เลิกใช้')) asHost('coins.pin', { pin: '' }) }

// ---------------------------------------------------------------- the page

const wishes = h('div.wishes'), house = h('div.card.purse'), lock = h('div.card.purse'), log = h('details.card')
let drawn = {}
const rule = (name, label, max, step, none) => { const d = dial({ label, max, step, value: 0, show: v => v ? `${count(v)} เหรียญ` : none, oninput() { }, onchange: async v => { if (!await asHost('coins.rules', { [name]: v })) d.set(S.coins[name]) } }); return d }
const rules = { perPoint: rule('perPoint', 'ร้องจบได้ ต่อ 1 คะแนน', 20, 1, 'ไม่ให้'), welcome: rule('welcome', 'คนมาใหม่ได้', 5000, 100, 'ไม่ให้'), audience: rule('audience', 'คนดูได้ ทุกครั้งที่จบเพลง', 1000, 10, 'ไม่ให้'),
  ask: toggle(true, async v => { if (!await asHost('coins.rules', { ask: v })) rules.ask.set(S.coins.ask) }, 'ให้ขอเหรียญจากมือถือได้') }
/** Draws a part only when it has changed: a push from the program must not take away what is under the pointer. */
function part(name, box, about, build) { const key = JSON.stringify(about); if (drawn[name] === key) return; drawn[name] = key; fill(box, build()) }

export function draw() {
  const c = S.coins
  part('wishes', wishes, c.wishes, () => c.wishes.length ? [h('h3', 'มีคนขอเหรียญ'), c.wishes.map(w => h('div.item.card', face(w.person, w.name, w.avatar), h('div.names', h('div.t.clip', w.name), h('div.a.num', `ขอ ${count(w.coins)} เหรียญ`)),
    button(`ให้ ${count(w.coins)}`, 'check', () => answer(w, w.coins), 'main small'), button('แก้จำนวน', null, () => other(w), 'small'), button('ไม่ให้', null, () => answer(w, 0), 'small ghost')))] : null)
  part('house', house, S.state.coins, () => [silver(S.state.coins, 'large'), h('div.grow', h('b', 'กระเป๋าของบ้าน'), h('small.muted', 'จ่ายของขวัญที่ส่งจากหน้าจอนี้ในชื่อ “ผู้ชม”')), button('เติม', 'plus', () => topUp(''), 'small'), button('แจกทุกคน', 'gift', everybody, 'small')])
  for (const k in rules) rules[k].set(c[k])
  part('lock', lock, [c.pin, c.locked, c.folder], () => c.pin ? [icon('check'), h('div.grow', h('b', c.locked ? 'กระเป๋าเหรียญล็อกอยู่' : 'ปลดล็อกอยู่'), h('small.muted', c.locked ? 'ต้องใส่รหัสก่อนเติมเหรียญ' : 'จะล็อกเองหลังไม่ได้ใช้ 5 นาที')), !c.locked && button('ล็อกเลย', null, () => asHost('coins.lock'), 'small'), button('เปลี่ยนรหัส', null, setPin, 'small'), button('เลิกใช้', null, noPin, 'small ghost')]
    : [icon('info'), h('div.grow', h('b', 'ยังไม่ได้ตั้งรหัส'), h('small.muted', 'ใครที่กดหน้าจอนี้ได้ก็เติมเหรียญเองได้')), button('ตั้งรหัส', null, setPin, 'small')])
  part('log', log, c.log, () => [h('summary', `การเติมล่าสุด ${c.log.length ? '' : '(ยังไม่มี)'}`), c.log.map(t => h('div.row.logline', h('span.muted.num', t.at.slice(8, 10) + '/' + t.at.slice(5, 7) + ' ' + t.at.slice(11)), h('span.grow.clip', t.name || 'กระเป๋าของบ้าน'), h('b.num', (t.coins > 0 ? '+' : '−') + count(Math.abs(t.coins)))))])
}
/** All there is about silver coins; stays up to date while it is on screen. */
export function page() {
  drawn = {}
  draw()
  return [wishes, house, h('h3', 'กติกาเหรียญเงิน'), rules.perPoint, rules.welcome, rules.audience, h('label.opt', h('span.grow', 'ให้ขอเหรียญจากมือถือได้', h('small.muted', 'คำขอจะขึ้นที่หน้านี้ ให้กดให้หรือไม่ให้')), rules.ask), h('h3', 'ใครเติมได้'), lock, log,
    h('p.muted', 'เหรียญเงินเป็นเหรียญเล่นกันในปาร์ตี้ อยู่ในเครื่องนี้เท่านั้น ซื้อไม่ได้ แลกเป็นเหรียญทองหรือเงินจริงไม่ได้')]
}

let told = new Set()
on('coins', m => {
  if (!main) return
  // a wish must not be missed, but nothing may lie on a film
  if (!video.showing()) for (const w of m.coins.wishes) if (!told.has(w.no)) toast(`${w.name} ขอ ${count(w.coins)} เหรียญ เปิดเมนู “แรงก์” เพื่อให้`)
  told = new Set(m.coins.wishes.map(w => w.no))
})
