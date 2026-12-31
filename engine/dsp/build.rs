fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    let root = "../../bench/third_party/rnnoise-xiph";
    let files = ["denoise", "rnn", "pitch", "kiss_fft", "celt_lpc", "nnet", "nnet_default", "parse_lpcnet_weights", "rnnoise_tables", "rnnoise_data_little"];
    cc::Build::new()
        .files(files.map(|f| format!("{root}/src/{f}.c")))
        .include(format!("{root}/src"))
        .include(format!("{root}/include"))
        .define("RNNOISE_BUILD", None)
        .define("DISABLE_DEBUG_FLOAT", None)
        .define("_USE_MATH_DEFINES", None)
        // MSVC has SSE2 on every 64-bit CPU but does not announce it. No AVX2, because a CPU without it would crash the
        // audio engine.
        .define("__SSE2__", None)
        .static_crt(true)
        .opt_level(2)
        .warnings(false)
        .compile("rnnoise");
}
