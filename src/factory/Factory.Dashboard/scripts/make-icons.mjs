// Writes public/icon-192.png and public/icon-512.png (spec 25, the installable app): the brand blue, rounded, with a white
// factory (a sawtooth roof, a tall chimney at the right, three windows). Run once: node scripts/make-icons.mjs
import { deflateSync } from 'node:zlib'
import { writeFileSync } from 'node:fs'

const CRC = new Uint32Array(256).map((_, n) => { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; return c >>> 0 })
const crc = (buf) => { let c = 0xffffffff; for (const b of buf) c = CRC[(c ^ b) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0 }
const chunk = (type, data) => {
  const out = Buffer.alloc(12 + data.length)
  out.writeUInt32BE(data.length, 0)
  out.write(type, 4, 'ascii')
  data.copy(out, 8)
  out.writeUInt32BE(crc(out.subarray(4, 8 + data.length)), 8 + data.length)
  return out
}

// The factory, in a 64-unit grid: a building with a sawtooth roof and a tall chimney at the right, and three windows.
const factory = [[12, 52], [12, 30], [22, 22], [22, 30], [32, 22], [32, 30], [42, 22], [42, 30], [46, 30], [46, 12], [53, 12], [53, 52]]
const windows = [17, 26, 35].map((x) => ({ x0: x, x1: x + 5, y0: 39, y1: 44 }))

const inPolygon = (x, y, pts) => {
  let inside = false
  for (let i = 0, j = pts.length - 1; i < pts.length; j = i++) {
    const [xi, yi] = pts[i], [xj, yj] = pts[j]
    if (yi > y !== yj > y && x < ((xj - xi) * (y - yi)) / (yj - yi) + xi) inside = !inside
  }
  return inside
}
const white = (u, v) => inPolygon(u, v, factory) && !windows.some((w) => u >= w.x0 && u < w.x1 && v >= w.y0 && v < w.y1)

function icon(size) {
  const blue = [0x1f, 0x5f, 0xc4]
  const r = 12 // corner radius, in grid units
  const inRounded = (u, v) => {
    const cu = Math.min(Math.max(u, r), 64 - r), cv = Math.min(Math.max(v, r), 64 - r)
    return (u - cu) ** 2 + (v - cv) ** 2 <= r * r
  }
  const n = 4 // n x n samples per pixel: smooth edges
  const raw = Buffer.alloc(size * (size * 4 + 1))
  for (let y = 0; y < size; y++) {
    raw[y * (size * 4 + 1)] = 0
    for (let x = 0; x < size; x++) {
      let shape = 0, glyph = 0
      for (let sy = 0; sy < n; sy++) for (let sx = 0; sx < n; sx++) {
        const u = ((x + (sx + 0.5) / n) / size) * 64, v = ((y + (sy + 0.5) / n) / size) * 64
        if (inRounded(u, v)) shape++
        if (white(u, v)) glyph++
      }
      const t = glyph / (n * n)
      const o = y * (size * 4 + 1) + 1 + x * 4
      for (let c = 0; c < 3; c++) raw[o + c] = Math.round(blue[c] + (255 - blue[c]) * t)
      raw[o + 3] = Math.round((255 * shape) / (n * n))
    }
  }
  const ihdr = Buffer.alloc(13)
  ihdr.writeUInt32BE(size, 0); ihdr.writeUInt32BE(size, 4)
  ihdr[8] = 8; ihdr[9] = 6; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0
  return Buffer.concat([Buffer.from([0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a]), chunk('IHDR', ihdr), chunk('IDAT', deflateSync(raw)), chunk('IEND', Buffer.alloc(0))])
}

for (const size of [192, 512]) writeFileSync(new URL(`../public/icon-${size}.png`, import.meta.url), icon(size))
