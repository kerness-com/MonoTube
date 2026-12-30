mod innertube;

#[unsafe(no_mangle)]
pub extern "C" fn monotube_abi() -> u32 {
    1
}

/// Returns a nonnegative subscription feed count only after ten recommendations.
///
/// # Safety
/// The caller supplies a readable buffer of `len` bytes for this call.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monotube_probe(data: *const u8, len: usize) -> i32 {
    if data.is_null() || len == 0 || len > 65536 {
        return -1;
    }
    std::panic::catch_unwind(|| {
        let bytes = unsafe { std::slice::from_raw_parts(data, len) };
        match std::str::from_utf8(bytes) {
            Ok(header) => innertube::probe(header).unwrap_or_else(|failure| failure as i32),
            Err(_) => -1,
        }
    })
    .unwrap_or(-4)
}
