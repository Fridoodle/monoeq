fn main() {
    println!("cargo:rerun-if-changed=build.rs");
    #[cfg(any(feature = "rnnoise2", feature = "rnnoise2_little"))]
    {
        let src = "third_party/rnnoise-xiph/src";
        let data = if cfg!(feature = "rnnoise2_little") { "rnnoise_data_little" } else { "rnnoise_data" };
        let files = ["denoise", "rnn", "pitch", "kiss_fft", "celt_lpc", "nnet", "nnet_default", "parse_lpcnet_weights", "rnnoise_tables", data];
        cc::Build::new()
            .files(files.map(|f| format!("{src}/{f}.c")))
            .include(src)
            .include("third_party/rnnoise-xiph/include")
            .define("RNNOISE_BUILD", None)
            .define("DISABLE_DEBUG_FLOAT", None)
            .define("_USE_MATH_DEFINES", None)
            // MSVC allows FMA with AVX2 but does not announce it.
            .define("__FMA__", None)
            .flag("/arch:AVX2")
            .opt_level(2)
            .warnings(false)
            .compile("rnnoise");
    }
}
