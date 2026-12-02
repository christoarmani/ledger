import Foundation

print("core_version:", coreVersion())
let s = Spike()
print("balance cents:", s.balance().cents)
do { _ = try s.fail(id: 42); print("ERROR NOT THROWN") } catch SpikeError.NotFound(let id) { print("caught NotFound id:", id) }
print("memo set:", s.row(withMemo: true).memo ?? "nil", "| memo empty:", s.row(withMemo: false).memo ?? "nil")
let t = Date()
let rows = s.rows(n: 50_000)
print("rows:", rows.count, "last payee:", rows.last!.payee, String(format: "in %.1f ms", Date().timeIntervalSince(t) * 1000))

// ---- Step 10 scenario: the same steps run in the C# spike; output must match. ----
let dir = FileManager.default.temporaryDirectory.appendingPathComponent("ledger-spike-\(ProcessInfo.processInfo.processIdentifier)")
try! FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
defer { try? FileManager.default.removeItem(at: dir) }
let f = try! LedgerFile.create(path: dir.appendingPathComponent("Spike.ldg").path)
let chk = try! f.createAccount(name: "Checking", kind: .checking)
let sav = try! f.createAccount(name: "Savings", kind: .savings)
_ = try! f.addTransaction(input: TxnInput(accountId: chk, date: "2026-01-01", chkNo: "", payee: "Opening", memo: "", cleared: .none,
                                         splits: [SplitInput(categoryId: nil, transferAccountId: nil, amountCents: 100_000, memo: "")]))
_ = try! f.transferMoney(from: chk, to: sav, amountCents: 25_000, date: "2026-01-02", memo: "spike")
try! f.startReconcile(accountId: chk, statementDate: "2026-01-31", priorCents: nil, endingCents: 75_000, serviceCharge: nil, interest: nil)
try! f.markAll(accountId: chk)
print("reconcile difference:", try! f.reconcileStatus(accountId: chk).differenceCents)
try! f.finishReconcile(accountId: chk, createAdjustment: false)
_ = try! f.createSchedule(input: ScheduleInput(name: "Rent", kind: "bill", frequency: .monthly, anchorDay: 1, nextDue: "2026-02-01", active: true,
    lines: [ScheduleLine(accountId: chk, payee: "Landlord", chkNo: "", memo: "", splits: [SplitInput(categoryId: nil, transferAccountId: nil, amountCents: -50_000, memo: "")])]))
print("schedule entries:", try! f.runDueSchedules(today: "2026-02-15"))
let backup = dir.appendingPathComponent("backup.ldg").path
try! f.backupTo(path: backup)
_ = try! f.transferMoney(from: chk, to: sav, amountCents: 1, date: "2026-02-16", memo: "after backup")
try! f.restore(from: backup)
do { _ = try LedgerFile.open(path: f.path()); print("ERROR second open allowed") } catch LedgerError.AlreadyOpen { print("second open: AlreadyOpen") } catch { print("unexpected", error) }
for a in try! f.accounts() { print("balance \(a.name):", try! f.endingBalance(accountId: a.id)) }
print("unmatched transfers:", try! f.checkConsistency().unmatchedTransfers)
