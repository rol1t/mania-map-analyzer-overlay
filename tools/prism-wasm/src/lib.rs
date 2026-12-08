use std::cell::{Cell, RefCell};

// Each Web Worker owns one instance. JS fills INPUT before the synchronous
// call and copies OUTPUT before the next call can reuse either buffer.
thread_local! {
    static INPUT: RefCell<Vec<u8>> = const { RefCell::new(Vec::new()) };
    static OUTPUT: Cell<[f64; 7]> = const { Cell::new([f64::NAN; 7]) };
}

#[no_mangle]
pub extern "C" fn chart_buffer(length: usize) -> *mut u8 {
    INPUT.with_borrow_mut(|input| {
        input.resize(length, 0);
        input.as_mut_ptr()
    })
}

#[no_mangle]
pub extern "C" fn rate_chart(rate: f64, od_override: f64) -> *const f64 {
    INPUT.with_borrow(|input| {
        std::str::from_utf8(input).ok().and_then(|text| rate_seven_keys(text, rate, od_override))
    }).map_or(std::ptr::null(), |values| OUTPUT.with(|out| {
        out.set(values);
        out.as_ptr().cast::<f64>()
    }))
}

fn rate_seven_keys(text: &str, rate: f64, od_override: f64) -> Option<[f64; 7]> {
    let map = chart_parser::parse_mania_beatmap(text);
    if map.key_count != 7 || map.notes.is_empty() || !rate.is_finite() || rate <= 0.0 {
        return None;
    }
    let notes = prism::chart_notes(&map);
    let od = od_override.is_finite().then_some(od_override);
    let options = prism::PrismOptions { rate: Some(rate), od, ..Default::default() };
    let rating = prism::analyze_prism(&notes, map.key_count, map.od, &options)?;
    let mut values: Vec<_> = rating.values.into_iter().map(|(key, value)| (key.to_owned(), value)).collect();
    let ln_map = ln_skill::LnMap { notes: &notes, key_count: map.key_count, od: map.od };
    let ln_options = ln_skill::LnSkillOptions { rate: Some(rate), od, ..Default::default() };
    if let Some(ln) = ln_skill::prism_ln_skill(&ln_map, &ln_options).filter(|ln| ln.rated) {
        values = ln_skill::ln_skill_display_values(&ln, &values);
    }
    Some(["Overall", "Jumpstream", "Handstream", "Chordjack", "Technical", "Speed", "LN"]
        .map(|axis| values.iter().find(|(name, _)| name == axis).map_or(f64::NAN, |(_, value)| *value)))
}
