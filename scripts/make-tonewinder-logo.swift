// Cuts Tonewinder's logo out of its white background and writes a copy for each app:
//
//   Resources/Tonewinder.png                            the Mac app (build-app.sh copies it into the bundle)
//   windows/src/PickupLab.App/Assets/Tonewinder.png     the Windows app
//
// Run from the repo root on a Mac: swift scripts/make-tonewinder-logo.swift
// The results are committed. Rerun only if Tonewinder sends a new Resources/Tonewinder-original.png; the badge
// is found by its edges, and is expected to be a pill shape (fully rounded ends) on white.
import AppKit

let source = "Resources/Tonewinder-original.png"
guard let data = FileManager.default.contents(atPath: source), let rep = NSBitmapImageRep(data: data),
      let image = rep.cgImage else { fatalError("Can't read \(source)") }

func isInk(_ x: Int, _ y: Int) -> Bool {
    guard let c = rep.colorAt(x: x, y: y)?.usingColorSpace(.sRGB) else { return false }
    return c.alphaComponent > 0.5 && c.redComponent < 0.5
}
let midX = rep.pixelsWide / 2, midY = rep.pixelsHigh / 2
let left = (0..<rep.pixelsWide).first { isInk($0, midY) }!, right = (0..<rep.pixelsWide).last { isInk($0, midY) }!
let top = (0..<rep.pixelsHigh).first { isInk(midX, $0) }!, bottom = (0..<rep.pixelsHigh).last { isInk(midX, $0) }!
// One pixel in from the edge, so none of the white shows through its soft outline.
let box = CGRect(x: left + 1, y: top + 1, width: right - left - 1, height: bottom - top - 1)

let width = 800, height = Int((800 * box.height / box.width).rounded())
let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0,
                    space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
ctx.interpolationQuality = .high
let out = CGRect(x: 0, y: 0, width: width, height: height)
ctx.addPath(CGPath(roundedRect: out, cornerWidth: out.height / 2, cornerHeight: out.height / 2, transform: nil))
ctx.clip()
ctx.draw(image.cropping(to: box)!, in: out)
let png = NSBitmapImageRep(cgImage: ctx.makeImage()!).representation(using: .png, properties: [:])!
for path in ["Resources/Tonewinder.png", "windows/src/PickupLab.App/Assets/Tonewinder.png"] {
    try! png.write(to: URL(fileURLWithPath: path))
    print("Wrote \(path) (\(width) x \(height))")
}
