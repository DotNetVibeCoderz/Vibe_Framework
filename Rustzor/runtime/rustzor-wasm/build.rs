//! The AOT module's entry points go into this module's function table, so that
//! calling one is a direct WebAssembly call: `rustzor.js` needs the table, and
//! needs it to grow.

fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    if std::env::var("CARGO_CFG_TARGET_ARCH").as_deref() == Ok("wasm32") {
        println!("cargo:rustc-cdylib-link-arg=--export-table");
        println!("cargo:rustc-cdylib-link-arg=--growable-table");
    }
}
