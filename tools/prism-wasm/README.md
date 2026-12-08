# Building the 7K chart calculator

The app ships the compiled WebAssembly module and requires no Rust installation at runtime.
The wrapper uses the MIT-licensed Prism 0.26 chart and LN models from
[Mania Tracker](https://github.com/aleju03/mania-tracker/tree/2695cfe64c584db3891ba590188ba9a925d8353a/algorithms/prism).
The upstream copyright notice is in `LICENSES/Mania-Tracker-MIT.txt`.

To reproduce the module with Rust 1.90.0, run these commands from the overlay repository in PowerShell using a fresh build directory.

```powershell
git clone --filter=blob:none --sparse https://github.com/aleju03/mania-tracker.git artifacts/prism-src
git -C artifacts/prism-src sparse-checkout set algorithms/prism
git -C artifacts/prism-src checkout 2695cfe64c584db3891ba590188ba9a925d8353a
$workspace = "artifacts/prism-src/algorithms/prism"
Copy-Item -Recurse tools/prism-wasm "$workspace/crates/overlay-prism"
rustup target add --toolchain 1.90.0 wasm32-unknown-unknown
$env:RUSTFLAGS = "-C strip=symbols"
cargo +1.90.0 build --manifest-path "$workspace/Cargo.toml" --offline --release --target wasm32-unknown-unknown -p overlay-prism
Copy-Item "$workspace/target/wasm32-unknown-unknown/release/overlay_prism.wasm" assets/analyzer-engines/mania-map-analyser/prism-7k.wasm
```
