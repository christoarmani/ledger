// swift-tools-version:5.9
// THROWAWAY prototype (Milestone 3, first task): the two-line register on a stock List.
// Run: swift run -c release RegisterPrototype [rowCount]
import PackageDescription

let package = Package(
    name: "RegisterPrototype",
    platforms: [.macOS(.v14)],
    targets: [.executableTarget(name: "RegisterPrototype")]
)
