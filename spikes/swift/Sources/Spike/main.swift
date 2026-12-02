import Foundation

print("core_version:", coreVersion())
let s = Spike()
print("balance cents:", s.balance().cents)
do { _ = try s.fail(id: 42); print("ERROR NOT THROWN") } catch SpikeError.NotFound(let id) { print("caught NotFound id:", id) }
print("memo set:", s.row(withMemo: true).memo ?? "nil", "| memo empty:", s.row(withMemo: false).memo ?? "nil")
let t = Date()
let rows = s.rows(n: 50_000)
print("rows:", rows.count, "last payee:", rows.last!.payee, String(format: "in %.1f ms", Date().timeIntervalSince(t) * 1000))
