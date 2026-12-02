//! The AOT tier: methods compiled ahead of time to a second WebAssembly
//! module, offered to the interpreter through RustCLR's [`NativeTier`] seam.
//!
//! `Rustzor.Build aot` translates the methods it can into `app.aot.wasm`, and
//! writes a manifest naming each one by assembly and `MethodDef` token.
//! Everything it declines, it says so, and the interpreter runs it exactly as
//! before. That is the same contract the desktop JIT keeps: declining is the
//! normal answer.
//!
//! # One memory
//!
//! The AOT module imports this module's linear memory, so an argument is passed
//! by where it is: compiled code reads and writes the elements of an array, the
//! fields of an object and the statics of a type in place. Nothing is copied,
//! and a method that looks at one element of a large array costs one look.
//!
//! What makes that sound is that nothing moves while compiled code runs. It
//! cannot call the interpreter, so no collection starts, no type loads and no
//! managed code resizes anything; objects here never move in any case. And
//! every array access is checked against the length that came with the address.
//!
//! # References
//!
//! A reference in compiled code is an `i64`: the address of the payload in the
//! low half, and in the high half the length (arrays, strings) or the handle's
//! index (objects). Null is 0. Reading a reference out of a field calls
//! [`rz_aot_ref`], which looks through the handle; writing one back needs the
//! handle again, which is what [`Session::handles`] remembers.
//!
//! # Layout
//!
//! Compiled code has the layout of [`Value`] baked in. Rust does not promise
//! one, so [`layout`] measures it, the build writes the answer next to the
//! runtime, and the manifest says which layout its module was compiled for. If
//! they differ nothing is installed, and the app runs interpreted.

use std::cell::{Cell, RefCell};
use std::collections::HashMap;
use std::hash::{BuildHasherDefault, Hasher};

use rustclr_bcl::{numerics, support};
use rustclr_core::gc::Handle;
use rustclr_core::gc::safepoint::Mutators;
use rustclr_core::gc::shared::SharedHeap;
use rustclr_core::types::{AssemblyId, CctorState, FieldId, Primitive, TypeId};
use rustclr_core::{
    ArrayStorage, ClrArray, ClrExceptionKind, ClrObject, ClrString, ExecResult, ExecutionError, Interpreter, Loader,
    MethodId, NativeTier, StructRef, StructValue, Value,
};

/// The fault cell, the arguments and the structs passed by value.
const ARG_CELLS: usize = 2048;
/// The stack compiled code keeps its structs and address-taken locals on.
const STACK_BYTES: usize = 512 * 1024;
const MAX_ARGS: usize = 64;

// Kinds of field, element and reference, as the compiler numbers them.
const K_BOOL: i32 = 1;
const K_CHAR: i32 = 2;
const K_I1: i32 = 3;
const K_U1: i32 = 4;
const K_I2: i32 = 5;
const K_U2: i32 = 6;
const K_I4: i32 = 7;
const K_U4: i32 = 8;
const K_I8: i32 = 9;
const K_U8: i32 = 10;
const K_R4: i32 = 11;
const K_R8: i32 = 12;
const K_STRING: i32 = 50;
const K_CLASS: i32 = 51;
/// Plus an element kind: an array in unboxed storage.
const K_ARRAY: i32 = 100;
/// Plus the underlying kind: an array of an enum, which is `Value` storage.
const K_ENUMS: i32 = 200;
/// An array of references.
const K_REFS: i32 = 300;
/// Plus its number in the manifest: a struct.
const K_STRUCT: i32 = 1000;
/// Plus its number in the manifest: an array of a struct.
const K_STRUCTS: i32 = 2000;

thread_local! {
    static METHODS: Cell<usize> = const { Cell::new(0) };
    static CALLS: Cell<u64> = const { Cell::new(0) };
    static SESSION: RefCell<Session> = RefCell::new(Session::default());
}

/// Methods installed and calls made, for `rz_stats`.
pub fn counters() -> (usize, u64) {
    (METHODS.with(Cell::get), CALLS.with(Cell::get))
}

/// A hasher for keys that are addresses.
#[derive(Default)]
struct AddressHasher(u64);

impl Hasher for AddressHasher {
    fn finish(&self) -> u64 {
        self.0
    }
    fn write(&mut self, bytes: &[u8]) {
        for b in bytes {
            self.0 = self.0.rotate_left(8) ^ *b as u64;
        }
    }
    fn write_i64(&mut self, v: i64) {
        self.0 = (v as u64).wrapping_mul(0x9E37_79B9_7F4A_7C15).rotate_left(26);
    }
}

type Addresses = HashMap<i64, Handle, BuildHasherDefault<AddressHasher>>;

/// What the functions compiled code calls need.
#[derive(Default)]
struct Session {
    /// Set for the length of a call.
    heap: Option<SharedHeap>,
    /// The handle behind each reference handed out in this call.
    handles: Addresses,
    structs: Vec<StructShape>,
    /// Element and array types of the primitives, from [`K_BOOL`] up.
    elements: Vec<(Primitive, TypeId, TypeId)>,
    /// The message of the last refused `Math.Clamp`.
    message: String,
    args: Vec<u64>,
    stack: Vec<u64>,
    /// Where each static is, for the module to read.
    statics: Vec<u32>,
    data: Vec<u64>,
    /// Where in the function table the module's entry points start.
    table: usize,
}

#[derive(Debug, Clone, Copy)]
enum Part {
    I32,
    I64,
    F64,
    Struct(usize),
}

#[derive(Debug, Clone)]
struct StructShape {
    ty: TypeId,
    array: TypeId,
    parts: Vec<Part>,
}

/// How a parameter or the result crosses the boundary.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
enum Kind {
    Void,
    I32,
    I64,
    F32,
    F64,
    /// A reference, by the kinds above.
    Ref(i32),
    Struct(usize),
}

impl Kind {
    fn parse(text: &str) -> Option<Self> {
        Some(match text {
            "v" => Kind::Void,
            "i" => Kind::I32,
            "l" => Kind::I64,
            "f" => Kind::F32,
            "d" => Kind::F64,
            _ => {
                let number = text.get(1..)?.parse::<i32>().ok()?;
                match text.as_bytes()[0] {
                    b'r' => Kind::Ref(number),
                    b's' => Kind::Struct(number as usize),
                    _ => return None,
                }
            }
        })
    }
}

#[derive(Debug, Clone)]
struct Entry {
    index: usize,
    params: Vec<Kind>,
    ret: Kind,
    /// Types whose static constructor compiled code relies on having run.
    /// `true`: it may run early (`beforefieldinit`), so the tier asks for it.
    inits: Vec<(TypeId, bool)>,
    ready: bool,
}

struct WasmTier {
    entries: Vec<Entry>,
    /// By method id, one more than the entry's index. Looked at for every call
    /// the interpreter makes, so it is an array.
    by_method: Vec<u32>,
    statics: Vec<FieldId>,
    /// Where static storage was when its addresses were last written down.
    statics_at: usize,
    messages: HashMap<i32, (ClrExceptionKind, String)>,
}

// ── layout ──────────────────────────────────────────────────────────────────

/// The layout of [`Value`] and of what it points at, as the compiler needs it:
/// `size tag tag(i32) tag(i64) tag(f64) tag(object) tag(struct) payload(i32)
/// payload(64-bit) payload(object) payload(struct) fields-pointer shared`.
pub fn layout() -> Option<String> {
    const SIZE: usize = size_of::<Value>();
    fn bytes(v: &Value) -> [u8; SIZE] {
        // Padding may be anything; it is only ever compared with itself.
        unsafe { std::ptr::read_volatile(v as *const Value as *const [u8; SIZE]) }
    }
    fn at(v: &Value, what: &[u8]) -> Option<usize> {
        let b = bytes(v);
        (0..=SIZE - what.len()).find(|&i| &b[i..i + what.len()] == what)
    }
    let shape = StructRef::new(StructValue { type_id: TypeId(0x5A5A_5A5A), fields: vec![Value::I32(1)] });
    let inner = &*shape as *const StructValue as usize;
    let fields = shape.fields.as_ptr() as usize;
    let boxed = Value::Struct(shape);
    let samples = |n: i64| {
        [
            Value::I32(n as i32),
            Value::I64(n),
            Value::F(f64::from_bits(n as u64)),
            Value::Obj(Handle::from_bits(n as u64)),
        ]
    };
    let (a, b) = (samples(0x1111_2222_3333_4444), samples(0x6666_7777_0A0B_0C0D));
    let others = [Value::Null, Value::NativeInt(3)];
    // The byte that tells the variants apart, whatever they hold.
    let tag = (0..SIZE).find(|&i| {
        if a.iter().zip(&b).any(|(x, y)| bytes(x)[i] != bytes(y)[i]) {
            return false;
        }
        let seen: Vec<u8> = a.iter().chain([&boxed]).chain(&others).map(|v| bytes(v)[i]).collect();
        (1..seen.len()).all(|n| !seen[..n].contains(&seen[n]))
    })?;
    let tags: Vec<String> = a.iter().chain([&boxed]).map(|v| bytes(v)[tag].to_string()).collect();
    let p32 = at(&Value::I32(0x1357_9BDF), &0x1357_9BDFi32.to_le_bytes())?;
    let p64 = at(&Value::I64(0x1357_9BDF_2468_ACE1), &0x1357_9BDF_2468_ACE1i64.to_le_bytes())?;
    if at(&Value::F(1.1), &1.1f64.to_le_bytes())? != p64 {
        return None;
    }
    let object = 0x1234_5678_0000_0009u64;
    let object = at(&Value::Obj(Handle::from_bits(object)), &object.to_le_bytes())?;
    // Where the pointer in the slot lands (a shared struct has its count in
    // front), and where the field vector's own pointer is from there.
    let b = bytes(&boxed);
    let word = size_of::<usize>();
    let (pointer, target) = (0..=SIZE - word)
        .map(|i| (i, usize::from_le_bytes(b[i..i + word].try_into().unwrap())))
        .find(|(_, p)| *p <= inner && inner - *p <= 16)?;
    let words = unsafe { std::slice::from_raw_parts(inner as *const usize, size_of::<StructValue>() / word) };
    let data = words.iter().position(|w| *w == fields)? * word + (inner - target);
    Some(format!(
        "{SIZE} {tag} {} {p32} {p64} {object} {pointer} {data} {}",
        tags.join(" "),
        (inner != target) as u8
    ))
}

// ── installing ──────────────────────────────────────────────────────────────

/// What JavaScript needs to connect the module: how many entry points it has,
/// and where its data, table of statics and stack are.
#[derive(Default)]
pub struct Areas {
    pub methods: usize,
    pub data: usize,
    pub statics: usize,
    pub stack: usize,
    pub stack_end: usize,
}

/// Reads the manifest and installs the tier.
///
/// A manifest for another layout, or naming a field that is not where it was,
/// installs nothing: an app may be served with a stale AOT module, and the
/// price of that should be speed, never correctness.
pub fn install(interp: &mut Interpreter, manifest: &str) -> Result<Areas, String> {
    let mut tier = WasmTier {
        entries: Vec::new(),
        by_method: Vec::new(),
        statics: Vec::new(),
        statics_at: 0,
        messages: HashMap::new(),
    };
    let mut session = Session::default();
    let mut usable = false;
    let mut data = 0usize;
    let mut methods = 0usize;

    fn find(loader: &Loader, assembly: &str, token: &str) -> Option<(u32, AssemblyId)> {
        let token = u32::from_str_radix(token.trim_start_matches("0x"), 16).ok()?;
        Some((token & 0x00FF_FFFF, loader.find_assembly(assembly)?))
    }
    fn field_of(loader: &Loader, assembly: &str, token: &str) -> Option<FieldId> {
        let (row, id) = find(loader, assembly, token)?;
        loader.assembly(id).field_by_row.get(&row).copied()
    }
    fn type_of(loader: &Loader, assembly: &str, token: &str) -> Option<TypeId> {
        let (row, id) = find(loader, assembly, token)?;
        loader.assembly(id).type_by_row.get(&row).copied()
    }

    let loader = &mut interp.loader;
    for (n, line) in manifest.lines().enumerate() {
        let line = line.trim();
        if line.is_empty() || line.starts_with('#') {
            continue;
        }
        let f: Vec<&str> = line.split('|').collect();
        let bad = || format!("AOT manifest line {}: {line}", n + 1);
        let get = |i: usize| f.get(i).copied().ok_or_else(bad);
        match f[0] {
            "layout" => {
                usable = layout().as_deref() == Some(get(1)?);
                if !usable {
                    break;
                }
            }
            "data" => data = get(1)?.parse().map_err(|_| bad())?,
            "static" => match field_of(loader, get(1)?, get(2)?) {
                // A `[ThreadStatic]` field has no one address.
                Some(id) if loader.static_slot(id).is_some() => tier.statics.push(id),
                _ => return Ok(Areas::default()),
            },
            // The slot compiled code expects a field in.
            "slot" => {
                let slot: usize = get(3)?.parse().map_err(|_| bad())?;
                let found = field_of(loader, get(1)?, get(2)?).and_then(|id| loader.instance_field_slot(id));
                if found != Some(slot) {
                    return Ok(Areas::default());
                }
            }
            "struct" => {
                let Some(ty) = type_of(loader, get(1)?, get(2)?) else { return Ok(Areas::default()) };
                let parts: Option<Vec<Part>> = get(3)?
                    .split(',')
                    .filter(|p| !p.is_empty())
                    .map(|p| {
                        Some(match Kind::parse(p)? {
                            Kind::I32 => Part::I32,
                            Kind::I64 => Part::I64,
                            Kind::F32 | Kind::F64 => Part::F64,
                            Kind::Struct(i) => Part::Struct(i),
                            _ => return None,
                        })
                    })
                    .collect();
                let array = loader.array_type_of(ty);
                session.structs.push(StructShape { ty, array, parts: parts.ok_or_else(bad)? });
            }
            "throw" => {
                let code: i32 = get(1)?.parse().map_err(|_| bad())?;
                let kind = match get(2)? {
                    "ArgumentException" => ClrExceptionKind::Argument,
                    "InvalidOperationException" => ClrExceptionKind::InvalidOperation,
                    "NotSupportedException" => ClrExceptionKind::NotSupported,
                    _ => return Err(bad()),
                };
                let units: Option<Vec<u16>> =
                    get(3)?.split_whitespace().map(|u| u16::from_str_radix(u, 16).ok()).collect();
                tier.messages.insert(code, (kind, String::from_utf16_lossy(&units.ok_or_else(bad)?)));
            }
            "method" => {
                let index: usize = get(3)?.parse().map_err(|_| bad())?;
                methods = methods.max(index + 1);
                let params: Option<Vec<Kind>> =
                    get(4)?.split(',').filter(|p| !p.is_empty()).map(Kind::parse).collect();
                let (Some(params), Some(ret)) = (params, Kind::parse(get(5)?)) else { return Err(bad()) };
                let Some((row, id)) = find(loader, get(1)?, get(2)?) else { continue };
                let Some(method) = loader.assembly(id).method_by_row.get(&row).copied() else { continue };
                let mut inits = Vec::new();
                let mut known = params.len() <= MAX_ARGS;
                for init in get(6)?.split(',').filter(|p| !p.is_empty()) {
                    let (token, early) = match init.strip_suffix('!') {
                        Some(token) => (token, false),
                        None => (init, true),
                    };
                    match type_of(loader, get(1)?, token) {
                        Some(ty) => inits.push((ty, early)),
                        None => known = false,
                    }
                }
                if !known {
                    continue;
                }
                let at = method.index();
                if tier.by_method.len() <= at {
                    tier.by_method.resize(at + 1, 0);
                }
                tier.entries.push(Entry { index, params, ret, ready: inits.is_empty(), inits });
                tier.by_method[at] = tier.entries.len() as u32;
            }
            _ => return Err(bad()),
        }
    }
    if !usable {
        return Ok(Areas::default());
    }

    for primitive in [
        Primitive::Boolean,
        Primitive::Char,
        Primitive::SByte,
        Primitive::Byte,
        Primitive::Int16,
        Primitive::UInt16,
        Primitive::Int32,
        Primitive::UInt32,
        Primitive::Int64,
        Primitive::UInt64,
        Primitive::Single,
        Primitive::Double,
    ] {
        let element = loader.primitive_type(primitive);
        session.elements.push((primitive, element, loader.array_type_of(element)));
    }
    session.args = vec![0; ARG_CELLS];
    session.stack = vec![0; STACK_BYTES / 8];
    session.statics = vec![0; tier.statics.len().max(1)];
    session.data = vec![0; data.div_ceil(8).max(1)];
    let stack = session.stack.as_ptr() as usize;
    let areas = Areas {
        methods,
        data: session.data.as_ptr() as usize,
        statics: session.statics.as_ptr() as usize,
        stack,
        stack_end: stack + STACK_BYTES,
    };
    METHODS.with(|m| m.set(tier.entries.len()));
    SESSION.with(|s| *s.borrow_mut() = session);
    interp.native_tier = Some(Box::new(tier));
    Ok(areas)
}

/// Where in the function table JavaScript put the module's entry points.
pub fn set_table(base: usize) {
    SESSION.with(|s| s.borrow_mut().table = base);
}

// ── references and structs ──────────────────────────────────────────────────

/// Where an array's elements are, if it is stored the way `kind` says.
fn elements(storage: &mut ArrayStorage, kind: i32) -> Option<(usize, usize)> {
    macro_rules! at {
        ($v:expr) => {
            Some(($v.as_mut_ptr() as usize, $v.len()))
        };
    }
    match (kind, storage) {
        (k, ArrayStorage::Bool(v)) if k == K_ARRAY + K_BOOL => at!(v),
        (k, ArrayStorage::Char(v)) if k == K_ARRAY + K_CHAR => at!(v),
        (k, ArrayStorage::I8(v)) if k == K_ARRAY + K_I1 => at!(v),
        (k, ArrayStorage::U8(v)) if k == K_ARRAY + K_U1 => at!(v),
        (k, ArrayStorage::I16(v)) if k == K_ARRAY + K_I2 => at!(v),
        (k, ArrayStorage::U16(v)) if k == K_ARRAY + K_U2 => at!(v),
        (k, ArrayStorage::I32(v)) if k == K_ARRAY + K_I4 => at!(v),
        (k, ArrayStorage::U32(v)) if k == K_ARRAY + K_U4 => at!(v),
        (k, ArrayStorage::I64(v)) if k == K_ARRAY + K_I8 => at!(v),
        (k, ArrayStorage::U64(v)) if k == K_ARRAY + K_U8 => at!(v),
        (k, ArrayStorage::F32(v)) if k == K_ARRAY + K_R4 => at!(v),
        (k, ArrayStorage::F64(v)) if k == K_ARRAY + K_R8 => at!(v),
        (K_REFS, ArrayStorage::Refs(v)) => at!(v),
        (k, ArrayStorage::Values(v)) if k > K_ENUMS && k != K_REFS => at!(v),
        _ => None,
    }
}

fn pack(address: usize, high: usize) -> i64 {
    ((high as u64) << 32 | address as u64 & 0xFFFF_FFFF) as i64
}

/// The reference compiled code uses for a handle, or `None` if what is there is
/// not stored the way it was compiled for.
fn reference(session: &mut Session, heap: &SharedHeap, handle: Handle, kind: i32) -> Option<i64> {
    if handle.is_null() {
        return Some(0);
    }
    let packed = match kind {
        K_STRING => heap.with::<ClrString, _>(handle, |s| pack(s.units.as_ptr() as usize, s.units.len()))?,
        K_CLASS => heap.with_mut::<ClrObject, _>(handle, |o| {
            pack(o.fields.as_mut_ptr() as usize, (handle.to_bits() >> 32) as usize)
        })?,
        _ => {
            let (at, len) = heap
                .with_mut::<ClrArray, _>(handle, |a| {
                    if a.dimensions.len() == 1 { elements(&mut a.storage, kind) } else { None }
                })
                .flatten()?;
            pack(at, len)
        }
    };
    session.handles.insert(packed, handle);
    Some(packed)
}

/// The handle behind a reference on its way out of compiled code.
fn handle_of(session: &mut Session, heap: &SharedHeap, packed: i64, kind: i32) -> Option<Handle> {
    if packed == 0 {
        return Some(Handle::NULL);
    }
    if let Some(handle) = session.handles.get(&packed) {
        return Some(*handle);
    }
    if kind != K_STRING {
        return None;
    }
    // A literal: its units are in the module's data.
    let units = unsafe { units(packed) }.to_vec();
    let handle = heap.alloc(ClrString { units });
    session.handles.insert(packed, handle);
    Some(handle)
}

/// The characters of a string reference that is not null.
unsafe fn units<'a>(packed: i64) -> &'a [u16] {
    let (at, len) = (packed as u32 as usize, (packed as u64 >> 32) as usize);
    if len == 0 { &[] } else { unsafe { std::slice::from_raw_parts(at as *const u16, len) } }
}

/// How many 8-byte cells a struct takes.
fn cells(shapes: &[StructShape], index: usize) -> usize {
    shapes[index].parts.iter().map(|p| if let Part::Struct(i) = p { cells(shapes, *i) } else { 1 }).sum()
}

/// Writes a struct's fields as cells. `None` if the value is not that struct.
fn flatten(shapes: &[StructShape], index: usize, value: &Value, out: &mut [u64]) -> Option<usize> {
    let shape = shapes.get(index)?;
    let fields = match value {
        Value::Struct(s) if s.type_id == shape.ty && s.fields.len() == shape.parts.len() => &s.fields,
        // A slot nothing has written yet reads as `default`.
        Value::I32(0) | Value::Null => {
            let cells = cells(shapes, index);
            out.get_mut(..cells)?.fill(0);
            return Some(cells);
        }
        _ => return None,
    };
    let mut at = 0;
    for (part, field) in shape.parts.iter().zip(fields) {
        if let Part::Struct(inner) = part {
            at += flatten(shapes, *inner, field, out.get_mut(at..)?)?;
            continue;
        }
        *out.get_mut(at)? = match (part, field) {
            (Part::I32, Value::I32(v)) => *v as u32 as u64,
            (Part::I64, Value::I64(v) | Value::NativeInt(v)) => *v as u64,
            (Part::I64, Value::I32(v)) => *v as i64 as u64,
            (Part::F64, Value::F(v)) => v.to_bits(),
            (_, Value::Null | Value::I32(0)) => 0,
            _ => return None,
        };
        at += 1;
    }
    Some(at)
}

/// Builds a struct from its cells.
fn build(shapes: &[StructShape], index: usize, at: &mut &[u64]) -> Value {
    let shape = &shapes[index];
    let mut fields = Vec::with_capacity(shape.parts.len());
    for part in &shape.parts {
        if let Part::Struct(inner) = part {
            fields.push(build(shapes, *inner, at));
            continue;
        }
        let cell = at[0];
        *at = &at[1..];
        fields.push(match part {
            Part::I32 => Value::I32(cell as i32),
            Part::I64 => Value::I64(cell as i64),
            _ => Value::F(f64::from_bits(cell)),
        });
    }
    Value::Struct(StructRef::new(StructValue { type_id: shape.ty, fields }))
}

// ── calling ─────────────────────────────────────────────────────────────────

impl WasmTier {
    fn entry(&self, method: MethodId) -> Option<usize> {
        match self.by_method.get(method.index()) {
            Some(&n) if n != 0 => Some(n as usize - 1),
            _ => None,
        }
    }

    fn fault(&self, code: i32) -> ExecutionError {
        let (kind, message) = match code {
            1 => (ClrExceptionKind::IndexOutOfRange, "Index was outside the bounds of the array."),
            2 => (ClrExceptionKind::DivideByZero, "Attempted to divide by zero."),
            3 => (ClrExceptionKind::Overflow, "Arithmetic operation resulted in an overflow."),
            4 => (ClrExceptionKind::NullReference, "Object reference not set to an instance of an object."),
            5 => (ClrExceptionKind::StackOverflow, "managed call depth exceeded in compiled code"),
            6 => {
                let message = SESSION.with(|s| std::mem::take(&mut s.borrow_mut().message));
                return ExecutionError::exception(ClrExceptionKind::Argument, message);
            }
            _ => match self.messages.get(&code) {
                Some((kind, message)) => return ExecutionError::exception(kind.clone(), message.clone()),
                None => (ClrExceptionKind::InvalidOperation, "AOT code met a value it was not compiled for."),
            },
        };
        ExecutionError::exception(kind, message)
    }

    /// Writes down where each static is, if storage has moved since.
    fn place_statics(&mut self, loader: &Loader, session: &mut Session) {
        let Some(first) = self.statics.first() else { return };
        let at = loader.static_slot(*first).map_or(0, |p| p as usize);
        if at == self.statics_at {
            return;
        }
        for (address, field) in session.statics.iter_mut().zip(&self.statics) {
            *address = loader.static_slot(*field).map_or(0, |p| p as usize as u32);
        }
        self.statics_at = at;
    }

    /// Writes the arguments down and says which function to call with them.
    fn prepare(&mut self, at: usize, loader: &Loader, heap: &SharedHeap, args: &[Value]) -> Option<(usize, usize)> {
        SESSION.with(|cell| {
            let session = &mut *cell.borrow_mut();
            if args.len() != self.entries[at].params.len() {
                return None;
            }
            self.place_statics(loader, session);
            if session.handles.capacity() > 4096 {
                session.handles = Addresses::default();
            } else if !session.handles.is_empty() {
                session.handles.clear();
            }

            // Cell 0 is the fault; then one per argument; then the structs
            // passed by value. A struct result is written over the arguments.
            let mut free = 1 + MAX_ARGS;
            let base = session.args.as_ptr() as usize;
            let entry = &self.entries[at];
            for (i, (kind, value)) in entry.params.iter().zip(args).enumerate() {
                session.args[1 + i] = match (*kind, value) {
                    (Kind::I32, Value::I32(v)) => *v as u32 as u64,
                    (Kind::I64, Value::I64(v) | Value::NativeInt(v)) => *v as u64,
                    (Kind::I64, Value::I32(v)) => *v as i64 as u64,
                    (Kind::F32, Value::F(v)) => (*v as f32 as f64).to_bits(),
                    (Kind::F64, Value::F(v)) => v.to_bits(),
                    (Kind::Ref(_), Value::Null) => 0,
                    // Stored another way than assumed: declined, not guessed at.
                    (Kind::Ref(kind), Value::Obj(h)) => reference(session, heap, *h, kind)? as u64,
                    (Kind::Struct(index), value) => {
                        let here = free;
                        free += flatten(&session.structs, index, value, session.args.get_mut(here..)?)?;
                        (base + here * 8) as u64
                    }
                    _ => return None,
                };
            }
            session.heap = Some(heap.clone());
            Some((session.table + entry.index, base))
        })
    }

    fn finish(&self, at: usize, heap: &SharedHeap, base: usize, result: i64) -> ExecResult<Option<Value>> {
        let code = unsafe { std::ptr::read_volatile(base as *const i32) };
        SESSION.with(|cell| cell.borrow_mut().heap = None);
        if code != 0 {
            return Err(self.fault(code));
        }
        Ok(match self.entries[at].ret {
            Kind::Void => None,
            Kind::I32 => Some(Value::I32(result as i32)),
            Kind::I64 => Some(Value::I64(result)),
            Kind::F32 | Kind::F64 => Some(Value::F(f64::from_bits(result as u64))),
            Kind::Struct(index) => SESSION.with(|cell| {
                let shapes = &cell.borrow().structs;
                let used = cells(shapes, index);
                let mut written = unsafe { std::slice::from_raw_parts((base + 8) as *const u64, used) };
                Some(build(shapes, index, &mut written))
            }),
            Kind::Ref(kind) => {
                match SESSION.with(|cell| handle_of(&mut cell.borrow_mut(), heap, result, kind)) {
                    Some(h) if h.is_null() => Some(Value::Null),
                    Some(h) => Some(Value::Obj(h)),
                    None => return Err(self.fault(7)),
                }
            }
        })
    }
}

impl NativeTier for WasmTier {
    fn name(&self) -> &'static str {
        "rustzor-aot-wasm"
    }

    fn needs_init(&mut self, loader: &Loader, method: MethodId) -> Option<TypeId> {
        let entry = &self.entries[self.entry(method)?];
        if entry.ready {
            return None;
        }
        entry
            .inits
            .iter()
            .find(|(ty, early)| *early && loader.registry.ty(*ty).cctor_state == CctorState::NotRun)
            .map(|(ty, _)| *ty)
    }

    fn try_execute(
        &mut self,
        loader: &Loader,
        heap: &SharedHeap,
        method: MethodId,
        args: &[Value],
        _mutators: &Mutators,
        _interpreter_roots: &mut dyn FnMut() -> Vec<Handle>,
    ) -> Option<ExecResult<Option<Value>>> {
        let at = self.entry(method)?;
        if !self.entries[at].ready {
            let mut done = true;
            for (ty, _) in &self.entries[at].inits {
                match loader.registry.ty(*ty).cctor_state {
                    CctorState::Done => {}
                    // This call is from inside it, and sees what is there so far.
                    CctorState::Running => done = false,
                    // Interpreted, it runs, or fails, where it should.
                    CctorState::NotRun | CctorState::Failed => return None,
                }
            }
            self.entries[at].ready = done;
        }
        let (target, base) = self.prepare(at, loader, heap, args)?;
        CALLS.with(|c| c.set(c.get() + 1));
        // No borrow of the session is held here: compiled code calls `rz_aot_*`.
        let result = call(target, base + 8);
        Some(self.finish(at, heap, base, result))
    }

    fn stats(&self) -> (usize, usize) {
        (self.entries.len(), 0)
    }
}

/// Calls the function at `target` in the function table.
#[cfg(target_arch = "wasm32")]
fn call(target: usize, args: usize) -> i64 {
    // On wasm32 a function pointer is an index into the table JavaScript put
    // the module's entry points in, and the call checks the signature.
    let f: extern "C" fn(usize) -> i64 = unsafe { std::mem::transmute(target) };
    f(args)
}

#[cfg(not(target_arch = "wasm32"))]
fn call(_target: usize, _args: usize) -> i64 {
    unreachable!("no AOT module outside a browser")
}

// ── what compiled code calls ────────────────────────────────────────────────

fn in_session<R>(f: impl FnOnce(&mut Session, &SharedHeap) -> R) -> R {
    SESSION.with(|cell| {
        let session = &mut *cell.borrow_mut();
        let heap = session.heap.clone().expect("called by compiled code, during a call");
        f(session, &heap)
    })
}

/// The reference in a `Value` slot. -1: stored in a way the code is not for.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_ref(slot: *const Value, kind: i32) -> i64 {
    match unsafe { &*slot } {
        Value::Obj(h) => rz_aot_handle(h.to_bits() as i64, kind),
        Value::Null => 0,
        _ => -1,
    }
}

/// The reference for a handle, as arrays of references hold them.
#[unsafe(no_mangle)]
pub extern "C" fn rz_aot_handle(bits: i64, kind: i32) -> i64 {
    in_session(|s, heap| reference(s, heap, Handle::from_bits(bits as u64), kind).unwrap_or(-1))
}

/// Writes a reference to a `Value` slot.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_set_ref(slot: *mut Value, packed: i64, kind: i32) {
    let handle = in_session(|s, heap| handle_of(s, heap, packed, kind)).unwrap_or(Handle::NULL);
    unsafe { *slot = if handle.is_null() { Value::Null } else { Value::Obj(handle) } };
}

/// Makes a slot hold what its type says: one nothing has written holds `Null`
/// or a zero, and natives are free with integer widths.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_fix(slot: *mut Value, kind: i32) {
    let slot = unsafe { &mut *slot };
    *slot = match kind {
        K_I8 | K_U8 => Value::I64(slot.as_i64().unwrap_or(0)),
        K_R4 | K_R8 => Value::F(slot.as_f64().unwrap_or(0.0)),
        k if k >= K_STRUCT => SESSION.with(|s| {
            let shapes = &s.borrow().structs;
            let index = (k - K_STRUCT) as usize;
            let zeros = vec![0; cells(shapes, index)];
            build(shapes, index, &mut &zeros[..])
        }),
        _ => Value::I32(slot.as_i32().unwrap_or(0)),
    };
}

/// Makes the struct in a slot its own, before a field of it is written.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_own(slot: *mut Value) {
    if let Value::Struct(s) = unsafe { &mut *slot } {
        StructRef::make_mut(s);
    }
}

/// Copies the struct in a slot to cells. 0: it was another struct.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_struct_get(slot: *const Value, index: i32, to: *mut u64) -> i32 {
    SESSION.with(|s| {
        let shapes = &s.borrow().structs;
        let out = unsafe { std::slice::from_raw_parts_mut(to, cells(shapes, index as usize)) };
        flatten(shapes, index as usize, unsafe { &*slot }, out).is_some() as i32
    })
}

/// Writes a struct from its cells to a slot.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_struct_set(slot: *mut Value, index: i32, from: *const u64) {
    SESSION.with(|s| {
        let shapes = &s.borrow().structs;
        let mut cells = unsafe { std::slice::from_raw_parts(from, cells(shapes, index as usize)) };
        let slot = unsafe { &mut *slot };
        // Compiled code may hold the address of a field of the struct that is
        // there: write into it, and only build one where there is none.
        if !write_into(shapes, index as usize, slot, &mut cells) {
            *slot = build(shapes, index as usize, &mut cells);
        }
    });
}

/// Writes cells into the struct a slot holds. `false`, with nothing written,
/// if it holds something else.
fn write_into(shapes: &[StructShape], index: usize, slot: &mut Value, at: &mut &[u64]) -> bool {
    let shape = &shapes[index];
    let Value::Struct(s) = slot else { return false };
    if s.type_id != shape.ty || s.fields.len() != shape.parts.len() {
        return false;
    }
    let fields = &mut StructRef::make_mut(s).fields;
    for (part, field) in shape.parts.iter().zip(fields.iter_mut()) {
        if let Part::Struct(inner) = part {
            if !write_into(shapes, *inner, field, at) {
                *field = build(shapes, *inner, at);
            }
            continue;
        }
        let cell = at[0];
        *at = &at[1..];
        *field = match part {
            Part::I32 => Value::I32(cell as i32),
            Part::I64 => Value::I64(cell as i64),
            _ => Value::F(f64::from_bits(cell)),
        };
    }
    true
}

/// Writes a reference to an element of an array of references.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_set_element(element: *mut Handle, packed: i64, kind: i32) {
    let handle = in_session(|s, heap| handle_of(s, heap, packed, kind)).unwrap_or(Handle::NULL);
    unsafe { *element = handle };
}

/// `new T[length]`. -1 for a negative length.
#[unsafe(no_mangle)]
pub extern "C" fn rz_aot_new_array(kind: i32, length: i32) -> i64 {
    if length < 0 {
        return -1;
    }
    in_session(|s, heap| {
        let (primitive, element_type, array_type) = if kind >= K_STRUCTS {
            let shape = &s.structs[(kind - K_STRUCTS) as usize];
            (None, shape.ty, shape.array)
        } else {
            let (primitive, element, array) = s.elements[(kind - K_ARRAY - K_BOOL) as usize];
            (Some(primitive), element, array)
        };
        let storage = ArrayStorage::zeroed(primitive, false, length as usize);
        let handle = heap.alloc(ClrArray { array_type, element_type, storage, dimensions: vec![length as u32] });
        reference(s, heap, handle, kind).unwrap_or(-1)
    })
}

/// The elementary functions, the interpreter's own: [`numerics::elementary`].
#[unsafe(no_mangle)]
pub extern "C" fn rz_aot_math(op: i32, x: f64, y: f64) -> f64 {
    numerics::elementary(op as u32, x, y).unwrap_or(f64::NAN)
}

/// `a == b` on strings.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn rz_aot_str_eq(a: i64, b: i64) -> i32 {
    if a == 0 || b == 0 {
        return (a == b) as i32;
    }
    unsafe { (units(a) == units(b)) as i32 }
}

/// Notes the message of a `Math.Clamp` whose `min` is above its `max`. `width`
/// is 32 for a `float`, 0 for an integer, and 64 for a `double`.
#[unsafe(no_mangle)]
pub extern "C" fn rz_aot_bad_clamp(lo: f64, hi: f64, width: i32) {
    let text = |v: f64| match width {
        0 => (v as i64).to_string(),
        32 => support::format_single(v as f32),
        _ => support::format_double(v),
    };
    let message = numerics::bad_clamp_message(&text(lo), &text(hi));
    SESSION.with(|s| s.borrow_mut().message = message);
}
