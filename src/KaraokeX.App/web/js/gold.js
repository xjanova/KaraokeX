// Gold coins are real money, so buying, giving and paying out happen on the site of XMAN Studio, with everybody's own account.
// Here the host opens the room for it, shows the codes and sees who can receive.
import { S, h, fill, icon, button, toggle, face, count, on, tell, toast, dialog, confirm, main } from './core.js'
import * as video from './video.js'
import { asHost } from './coins.js'
import { qr } from './gifts.js'

const coin = () => h('img.goldcoin', { src: 'img/coins/gold.webp', alt: '' })

/** The code for the person's own phone: the account that confirms it gets the gold from now on. */
async function link(c) {
  const code = await asHost('gold.link', { person: c.id })
  if (!code) return
  const d = dialog(`ผูกบัญชีรับเหรียญทองของ ${c.name}`, h('div.scanbox', qr(code.url, 'สแกนเพื่อผูกบัญชี'), h('p', `ให้ ${c.name} สแกนด้วยมือถือของตัวเอง แล้วเข้าสู่ระบบ XMAN Studio`), h('p.muted', `เหรียญทองที่คนส่งให้ชื่อนี้จะเข้าบัญชีที่กดยืนยัน ใช้ได้ครั้งเดียว ภายใน ${Math.round(code.seconds / 60)} นาที`)), { onclose: () => { off(); clearTimeout(end) } })
  const off = on('linked', m => { if (m.person === c.id) d.close() }), end = setTimeout(() => d.close(), code.seconds * 1000)
  d.classList.add('scan')
}
async function unlink(c) {
  if (await confirm(`เลิกผูกบัญชีของ ${c.name} ไหม`, `บัญชี ${c.account} จะไม่ได้รับเหรียญทองที่ส่งให้ชื่อนี้อีก ส่วนที่ได้ไปแล้วยังอยู่ในบัญชีนั้น`, 'เลิกผูก')) asHost('gold.unlink', { person: c.id })
}
const account = c => c.account ? `เข้าบัญชี XMAN ${c.account}` : 'ยังไม่ผูกบัญชี จึงยังรับไม่ได้'
const buttons = c => [c.account && button('เลิกผูก', null, () => unlink(c), 'small ghost'), button(c.account ? 'เปลี่ยนบัญชี' : 'ผูกบัญชี', 'phone', () => link(c), 'small')]

/** For the page of one person; nothing while no gold is given here. */
export const line = c => S.gold.url ? h('div.card.purse', coin(), h('div.grow', h('b', 'เหรียญทอง'), h('small.muted', account(c))), buttons(c)) : null

const box = h('div.goldpage'), sw = toggle(false, async v => { sw.disabled = true; if (!await asHost('gold.on', { on: v })) sw.set(S.gold.on); sw.disabled = false }, 'รับของขวัญเหรียญทอง')
let drawn = ''
export function draw() {
  const g = S.gold, list = g.url ? [...S.people.values()].sort((a, b) => !!b.account - !!a.account) : []
  sw.set(g.on)
  const now = JSON.stringify([g, list])
  if (now === drawn) return
  drawn = now
  fill(box, h('div.card.purse', coin(), h('div.grow', h('b', 'รับของขวัญเหรียญทอง'), h('small.muted', 'แขกเติมเงินจริงและส่งของขวัญที่เว็บ XMAN Studio ด้วยบัญชีของตัวเอง คนที่ได้รับแลกกลับเป็นเงินได้ที่เว็บเดียวกัน')), sw),
    g.on && (g.problem || !g.url) && h('div.card.same', icon('info'), h('p.grow', g.problem || 'กำลังเปิดห้องที่เว็บ…')),
    g.url && [h('div.card.goldscan', qr(g.url, 'สแกนเพื่อส่งของขวัญด้วยเหรียญทอง'), h('div.grow', h('h3', 'สแกนเพื่อส่งเหรียญทอง'), h('p', 'ใช้เน็ตมือถือของตัวเองก็ได้ ไม่ต้องต่อ Wi‑Fi บ้านนี้'), g.perBaht > 0 && h('p.muted.num', `${count(g.perBaht)} เหรียญทอง = 1 บาท`))),
      h('h3', 'เหรียญทองเข้าบัญชีไหน'), h('p.muted', 'แต่ละคนผูกบัญชี XMAN ของตัวเองครั้งเดียว ใครยังไม่ผูก ให้กดแล้วสแกนด้วยมือถือของเจ้าตัว'),
      list.length ? h('div.people', list.map(c => h('div.item.card', face(c.id, c.name, c.avatar), h('div.names', h('div.t.clip', c.name), h('div.a.clip', account(c))), buttons(c)))) : h('p.muted', 'ยังไม่มีใครในรายชื่อ')],
    h('p.muted', 'ระหว่างที่เปิด ชื่อคนในปาร์ตี้กับชื่อเพลงที่กำลังร้องจะส่งไปที่เว็บ เพื่อให้แขกเลือกคนรับได้ ปิดเมื่อไรก็หยุดส่งทันที'),
    h('p.muted', 'โปรแกรมนี้ไม่เก็บเหรียญทองและจ่ายแทนใครไม่ได้ เหรียญทองกับเหรียญเงินแลกกันไม่ได้'), g.note && h('p.muted', g.note),
    h('div.wraprow', button('เปิดหน้าเหรียญทองที่เว็บ', 'screen', () => tell('gold.page'), 'small')))
}
export function page() { drawn = ''; draw(); return box }

on('linked', m => { const p = S.people.get(m.person); if (main && p && !video.showing()) toast(`ผูกบัญชี ${m.account} ให้รับเหรียญทองของ ${p.name} แล้ว`) })
