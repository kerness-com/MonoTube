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
/// # Safety
/// Caller supplies readable inputs for the specified lengths and a writable result slot.
/// On success the returned UTF-8 buffer must be released once with monotube_free.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monotube_request(
    session: *const u8,
    len: usize,
    payload: *const u8,
    size: usize,
    result: *mut *mut std::ffi::c_char,
) -> i32 {
    if result.is_null() {
        return -1;
    }
    unsafe { result.write(std::ptr::null_mut()) };
    if session.is_null()
        || payload.is_null()
        || !(1..=65536).contains(&len)
        || !(1..=1048576).contains(&size)
    {
        return -1;
    }
    std::panic::catch_unwind(|| {
        let Ok(cookies) = std::str::from_utf8(unsafe { std::slice::from_raw_parts(session, len) })
        else {
            return -1;
        };
        let Ok(input) =
            serde_json::from_slice(unsafe { std::slice::from_raw_parts(payload, size) })
        else {
            return -1;
        };
        match innertube::request(cookies, &input) {
            Ok(response) => {
                let Ok(value) = std::ffi::CString::new(response.to_string()) else {
                    return -4;
                };
                unsafe { result.write(value.into_raw()) };
                0
            }
            Err(reason) => reason as i32,
        }
    })
    .unwrap_or(-4)
}

/// # Safety
/// Pass only a live pointer returned by monotube_request, at most once.
#[unsafe(no_mangle)]
pub unsafe extern "C" fn monotube_free(result: *mut std::ffi::c_char) {
    if !result.is_null() {
        drop(unsafe { std::ffi::CString::from_raw(result) });
    }
}
