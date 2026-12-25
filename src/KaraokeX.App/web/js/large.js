// The large edition of our own SoundFont: fetched only when somebody wants it.
import { S, h, fill, icon, button, on, ask, toast } from './core.js'

const start = async () => { try { await ask('sound.large') } catch (e) { toast(e.message, 'error') } }
const cards = new Set()

function draw(e) {
  const { state, percent, mb } = S.large, loading = state === 'loading'
  // while it loads only the numbers change, so that the button under the mouse stays
  if (loading && e.state === 'loading') { e.querySelector('.a').textContent = `กำลังโหลด ${percent}% จาก ${mb} MB`; e.querySelector('.gauge i').style.width = percent + '%'; return }
  e.state = state
  e.hidden = state === 'listed'
  fill(e, icon('note'), h('div.names', h('div.t.clip', 'XMAN Karaoke ชุดใหญ่'), h('div.a', loading ? `กำลังโหลด ${percent}% จาก ${mb} MB` : state === 'ready' ? 'โหลดไว้แล้ว กดใช้ได้เลย' : `เสียงละเอียดขึ้น โน้ตกังวานนานขึ้น · โหลดฟรี ${mb} MB`), loading && h('div.gauge', h('i', { style: { width: percent + '%' } }))),
    loading ? button('หยุดก่อน', 'close', () => ask('sound.large.stop').catch(() => {}), 'small') : button(state === 'ready' ? 'ใช้ชุดนี้' : state === 'part' ? 'โหลดต่อ' : 'โหลด', state === 'ready' ? 'check' : 'save', start, 'small main'))
}
on('large', () => { for (const e of cards) if (e.isConnected) draw(e); else cards.delete(e) })

/** Its card for a list of fonts; hidden once the font is in that list itself. */
export function card() {
  const e = h('div.font.card.large')
  draw(e)
  // a page is put on screen a moment after it was made
  setTimeout(() => cards.add(e), 0)
  return e
}
