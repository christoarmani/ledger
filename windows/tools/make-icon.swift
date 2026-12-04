// Builds windows/Ledger/Assets/Ledger.ico from Ledger-Glyph.svg. Runs on a Mac (macOS draws the SVG); make-icon.ps1 does the same on Windows:
//   swift windows/tools/make-icon.swift
import AppKit

let assets = URL(fileURLWithPath: #filePath).deletingLastPathComponent().appendingPathComponent("../Ledger/Assets").standardized
guard let svg = NSImage(contentsOf: assets.appendingPathComponent("Ledger-Glyph.svg")) else { fatalError("can't read the SVG") }
// The sizes Windows asks for: title bar, taskbar, Start, Explorer views.
let sizes = [16, 20, 24, 32, 40, 48, 64, 256]
let pngs: [Data] = sizes.map { px in
    let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: px, pixelsHigh: px, bitsPerSample: 8, samplesPerPixel: 4,
                               hasAlpha: true, isPlanar: false, colorSpaceName: .deviceRGB, bytesPerRow: 0, bitsPerPixel: 0)!
    NSGraphicsContext.saveGraphicsState()
    NSGraphicsContext.current = NSGraphicsContext(bitmapImageRep: rep)
    NSGraphicsContext.current?.imageInterpolation = .high
    svg.draw(in: NSRect(x: 0, y: 0, width: px, height: px))
    NSGraphicsContext.restoreGraphicsState()
    return rep.representation(using: .png, properties: [:])!
}
// ICO: a 6-byte header, a 16-byte entry per size, then the PNGs.
var ico = Data()
func le16(_ v: Int) { ico.append(contentsOf: [UInt8(v & 0xff), UInt8(v >> 8 & 0xff)]) }
func le32(_ v: Int) { le16(v & 0xffff); le16(v >> 16) }
le16(0); le16(1); le16(sizes.count)
var offset = 6 + 16 * sizes.count
for (px, png) in zip(sizes, pngs) {
    ico.append(contentsOf: [UInt8(px % 256), UInt8(px % 256), 0, 0]) // 256 is written as 0
    le16(1); le16(32); le32(png.count); le32(offset)
    offset += png.count
}
pngs.forEach { ico.append($0) }
try! ico.write(to: assets.appendingPathComponent("Ledger.ico"))
print("wrote Ledger.ico with \(sizes.count) sizes")
