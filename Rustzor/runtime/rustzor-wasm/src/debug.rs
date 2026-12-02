//! C# debugging in the page: RustCLR's debugger hook, answered by the
//! development server.
//!
//! The hook is synchronous: the interpreter does not resume until it has been
//! told what to do. In a browser that means the page's thread waits, which is
//! what a debugger stopped at a breakpoint looks like anyway: `rustzor.js`
//! answers `debug.stopped` with a synchronous request to `rustzor serve`, which
//! holds it until the editor says continue or step.
//!
//! The runtime speaks only in methods and IL offsets. Which line of which file
//! that is, and what the locals are called, the server works out from the
//! portable PDBs it has next to the assemblies. So a breakpoint arrives as
//! `assembly token offset`, and a stop leaves as frames of
//! `assembly, token, offset, arguments, locals`; an object of the app's own
//! types is sent with its type's token, so its fields can be named too.

use std::collections::HashMap;
use std::fmt::Write;

use rustclr_core::debug::{DebugCommand, DebugControl, DebugFrame, Debugger, StopReason};
use rustclr_core::gc::shared::SharedHeap;
use rustclr_core::types::TypeId;
use rustclr_core::{ClrArray, ClrBox, ClrObject, ClrString, Interpreter, Loader, MethodId, Value};

/// How deep objects are described, and how many children each gets.
const DEPTH: usize = 3;
const CHILDREN: usize = 100;
const FRAMES: usize = 64;

pub struct PageDebugger {
    heap: SharedHeap,
    /// Method id to (assembly, MethodDef token), for the app's methods.
    methods: HashMap<MethodId, (u32, u32)>,
    /// And back, for breakpoints.
    by_token: HashMap<(u32, u32), MethodId>,
    /// Type id to (assembly, TypeDef token), for naming fields.
    types: HashMap<TypeId, (u32, u32)>,
    assemblies: Vec<String>,
    stop_on_entry: bool,
}

// One thread: WebAssembly in a page. The heap handle is an `Rc` there, which
// the trait's `Send` bound does not know is never shared.
unsafe impl Send for PageDebugger {}

impl PageDebugger {
    pub fn new(loader: &Loader, heap: SharedHeap, stop_on_entry: bool) -> Self {
        let mut d = PageDebugger {
            heap,
            methods: HashMap::new(),
            by_token: HashMap::new(),
            types: HashMap::new(),
            assemblies: Vec::new(),
            stop_on_entry,
        };
        for (n, assembly) in loader.assemblies().iter().enumerate() {
            d.assemblies.push(assembly.name.clone());
            for (row, method) in assembly.method_by_row.iter() {
                let key = (n as u32, 0x0600_0000 | row);
                d.methods.insert(*method, key);
                d.by_token.insert(key, *method);
            }
            for (row, ty) in assembly.type_by_row.iter() {
                d.types.insert(*ty, (n as u32, 0x0200_0000 | row));
            }
        }
        d
    }

    /// `assembly token offset` per line, the assembly by name.
    pub fn set_breakpoints(&self, interp_breakpoints: &mut rustclr_core::debug::Breakpoints, lines: &str) -> usize {
        interp_breakpoints.clear();
        for line in lines.lines() {
            let mut parts = line.split_whitespace();
            let (Some(assembly), Some(token), Some(offset)) = (parts.next(), parts.next(), parts.next()) else { continue };
            let Some(n) = self.assemblies.iter().position(|a| a == assembly) else { continue };
            let (Ok(token), Ok(offset)) = (u32::from_str_radix(token.trim_start_matches("0x"), 16), offset.parse::<u32>()) else {
                continue;
            };
            if let Some(method) = self.by_token.get(&(n as u32, token)) {
                interp_breakpoints.add(*method, offset);
            }
        }
        interp_breakpoints.len()
    }

    fn value(&self, out: &mut String, v: &Value, depth: usize) {
        match v {
            Value::Null => out.push_str("{\"k\":\"null\"}"),
            Value::I32(n) => {
                let _ = write!(out, "{{\"k\":\"i4\",\"v\":{n}}}");
            }
            Value::I64(n) | Value::NativeInt(n) => {
                let _ = write!(out, "{{\"k\":\"i8\",\"v\":\"{n}\"}}");
            }
            Value::F(f) => {
                out.push_str("{\"k\":\"f\",\"v\":");
                string(out, &format!("{f}"));
                out.push('}');
            }
            Value::Obj(h) if h.is_null() => out.push_str("{\"k\":\"null\"}"),
            Value::Obj(h) => {
                let h = *h;
                if let Some(units) = self.heap.with::<ClrString, _>(h, |s| s.units.clone()) {
                    out.push_str("{\"k\":\"str\",\"v\":");
                    string(out, &String::from_utf16_lossy(&units));
                    out.push('}');
                } else if let Some((ty, items)) = self.heap.with::<ClrArray, _>(h, |a| {
                    let n = a.storage.len();
                    (a.element_type, (0..n.min(CHILDREN)).filter_map(|i| a.storage.get(i)).collect::<Vec<_>>())
                }) {
                    let len = self.heap.with::<ClrArray, _>(h, |a| a.storage.len()).unwrap_or(0);
                    let _ = write!(out, "{{\"k\":\"arr\",\"n\":{len},\"id\":{}", h.to_bits() & 0xFFFF_FFFF);
                    self.type_of(out, ty);
                    self.children(out, &items, depth);
                    out.push('}');
                } else if let Some((ty, fields)) = self.heap.with::<ClrObject, _>(h, |o| (o.type_id, o.fields.clone())) {
                    let _ = write!(out, "{{\"k\":\"obj\",\"id\":{}", h.to_bits() & 0xFFFF_FFFF);
                    self.type_of(out, ty);
                    self.children(out, &fields, depth);
                    out.push('}');
                } else if let Some((ty, inner)) = self.heap.with::<ClrBox, _>(h, |b| (b.type_id, b.value.clone())) {
                    out.push_str("{\"k\":\"box\"");
                    self.type_of(out, ty);
                    out.push_str(",\"v\":");
                    self.value(out, &inner, depth);
                    out.push('}');
                } else {
                    let _ = write!(out, "{{\"k\":\"obj\",\"id\":{}}}", h.to_bits() & 0xFFFF_FFFF);
                }
            }
            Value::Struct(s) => {
                out.push_str("{\"k\":\"struct\"");
                self.type_of(out, s.type_id);
                self.children(out, &s.fields, depth);
                out.push('}');
            }
            _ => out.push_str("{\"k\":\"other\"}"),
        }
    }

    /// `,"t":[assembly,token]` for one of the app's types.
    fn type_of(&self, out: &mut String, ty: TypeId) {
        if let Some((a, t)) = self.types.get(&ty) {
            let _ = write!(out, ",\"t\":[{a},{t}]");
        }
    }

    fn children(&self, out: &mut String, items: &[Value], depth: usize) {
        if depth == 0 {
            return;
        }
        out.push_str(",\"c\":[");
        for (i, v) in items.iter().take(CHILDREN).enumerate() {
            if i > 0 {
                out.push(',');
            }
            self.value(out, v, depth - 1);
        }
        out.push(']');
    }

    fn values(&self, out: &mut String, items: &[Value]) {
        out.push('[');
        for (i, v) in items.iter().enumerate() {
            if i > 0 {
                out.push(',');
            }
            self.value(out, v, DEPTH);
        }
        out.push(']');
    }
}

fn string(out: &mut String, s: &str) {
    out.push('"');
    for c in s.chars() {
        match c {
            '"' => out.push_str("\\\""),
            '\\' => out.push_str("\\\\"),
            '\n' => out.push_str("\\n"),
            '\r' => out.push_str("\\r"),
            '\t' => out.push_str("\\t"),
            c if (c as u32) < 0x20 => {
                let _ = write!(out, "\\u{:04x}", c as u32);
            }
            c => out.push(c),
        }
    }
    out.push('"');
}

impl Debugger for PageDebugger {
    fn stopped(&mut self, reason: StopReason, frames: &[DebugFrame<'_>], control: &mut DebugControl<'_>) -> DebugCommand {
        if reason == StopReason::Entry && !self.stop_on_entry {
            return DebugCommand::Run;
        }
        let mut out = String::with_capacity(4096);
        let _ = write!(
            out,
            "{{\"reason\":\"{}\",\"assemblies\":",
            match reason {
                StopReason::Entry => "entry",
                StopReason::Breakpoint => "breakpoint",
                StopReason::Step => "step",
            }
        );
        out.push('[');
        for (i, a) in self.assemblies.iter().enumerate() {
            if i > 0 {
                out.push(',');
            }
            string(&mut out, a);
        }
        out.push_str("],\"frames\":[");
        for (i, f) in frames.iter().take(FRAMES).enumerate() {
            if i > 0 {
                out.push(',');
            }
            out.push_str("{\"name\":");
            string(&mut out, f.method_name);
            if let Some((a, t)) = self.methods.get(&f.method) {
                let _ = write!(out, ",\"asm\":{a},\"token\":{t}");
            }
            let _ = write!(out, ",\"il\":{},\"args\":", f.il_offset);
            self.values(&mut out, f.arguments);
            out.push_str(",\"locals\":");
            self.values(&mut out, f.locals);
            out.push('}');
        }
        out.push_str("]}");

        // The answer: a command, then `bps` and the breakpoints if they changed.
        let answer = crate::bridge::imports::call("debug.stopped", &out).unwrap_or_default();
        let answer = answer.trim().trim_matches('"').replace("\\n", "\n");
        let mut lines = answer.splitn(3, '\n');
        let command = lines.next().unwrap_or("run");
        if lines.next() == Some("bps") {
            self.set_breakpoints(control.breakpoints, lines.next().unwrap_or(""));
        }
        match command {
            "in" => DebugCommand::StepInto,
            "over" => DebugCommand::StepOver,
            "out" => DebugCommand::StepOut,
            "detach" => DebugCommand::Detach,
            _ => DebugCommand::Run,
        }
    }
}

/// Attaches the page debugger: before `Main`, with the first breakpoints.
pub fn attach(interp: &mut Interpreter, stop_on_entry: bool, breakpoints: &str) -> usize {
    let debugger = PageDebugger::new(&interp.loader, interp.heap.clone(), stop_on_entry);
    let set = debugger.set_breakpoints(&mut interp.breakpoints, breakpoints);
    interp.attach_debugger(Box::new(debugger));
    set
}

/// Replaces the breakpoints while the program runs.
pub fn set_breakpoints(interp: &mut Interpreter, breakpoints: &str) -> usize {
    // The debugger is the one that knows the tokens; a throwaway one reads them.
    let reader = PageDebugger::new(&interp.loader, interp.heap.clone(), false);
    reader.set_breakpoints(&mut interp.breakpoints, breakpoints)
}
