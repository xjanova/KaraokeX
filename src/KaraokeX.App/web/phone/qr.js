// A QR code as a drawing; used by the screens of the program and by the guests' page.
import { qrcode } from '../vendor/qrcode.mjs'

export function qr(text, title = 'QR') {
  const q = qrcode(0, 'M')
  q.addData(text)
  q.make()
  const n = q.getModuleCount()
  let d = ''
  for (let r = 0; r < n; r++) for (let c = 0; c < n; c++) if (q.isDark(r, c)) d += `M${c + 3},${r + 3}h1v1h-1z`
  const ns = 'http://www.w3.org/2000/svg', svg = document.createElementNS(ns, 'svg'), back = document.createElementNS(ns, 'rect'), p = document.createElementNS(ns, 'path')
  svg.setAttribute('viewBox', `0 0 ${n + 6} ${n + 6}`)
  svg.setAttribute('class', 'qr')
  svg.setAttribute('role', 'img')
  svg.setAttribute('aria-label', title)
  back.setAttribute('width', n + 6)
  back.setAttribute('height', n + 6)
  back.setAttribute('fill', '#fff')
  p.setAttribute('d', d)
  p.setAttribute('fill', '#111')
  p.setAttribute('shape-rendering', 'crispEdges')
  svg.append(back, p)
  return svg
}
