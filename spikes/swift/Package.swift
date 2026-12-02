// swift-tools-version:5.9
// Throwaway bindings spike (plan step 1). Run: ./run.sh
import PackageDescription

let package = Package(
    name: "Spike",
    platforms: [.macOS(.v13)],
    targets: [
        .systemLibrary(name: "ledger_coreFFI", path: "Sources/ledger_coreFFI"),
        .executableTarget(
            name: "Spike",
            dependencies: ["ledger_coreFFI"],
            linkerSettings: [.unsafeFlags(["-L../../target/release", "-lledger_core"])]
        ),
    ]
)
