// C interface of the microphone chain. The comments are in src/lib.rs.
#pragma once

#include <cstdint>

struct MonoeqMic;
struct MonoeqReference;

const uint32_t MONOEQ_NOISE_LIGHT = 1;
const uint32_t MONOEQ_NOISE_FULL = 2;
const uint32_t MONOEQ_ECHO = 4;
const uint32_t MONOEQ_LEVEL = 8;
const uint32_t MONOEQ_LIMIT = 16;

extern "C" {
MonoeqMic* monoeq_mic_new(uint32_t rate, uint32_t inputChannels, uint32_t outputChannels);
void monoeq_mic_free(MonoeqMic* mic);
void monoeq_mic_configure(MonoeqMic* mic, uint32_t settings);
void monoeq_mic_front(MonoeqMic* mic, float* sound, uint32_t frames);
void monoeq_mic_back(MonoeqMic* mic, float* sound, uint32_t frames);
void monoeq_mic_statistics(const MonoeqMic* mic, uint64_t* blocksLateReferenceSeconds);
MonoeqReference* monoeq_reference_new();
void monoeq_reference_free(MonoeqReference* reference);
void monoeq_reference_write(
	MonoeqReference* reference, const float* sound, uint32_t frames, uint32_t channels, uint32_t rate);
}
