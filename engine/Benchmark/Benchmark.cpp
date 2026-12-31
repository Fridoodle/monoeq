/*
    Offline checks for the monoeq engine. Runs without an audio device, registry changes or admin rights.
    Replaces the Benchmark tool of Equalizer APO. Licence: GPL-2.0-or-later, see ../License.txt.
*/

#include "stdafx.h"

#include <Unknwn.h>
#include <audioenginebaseapo.h>
#include <timeapi.h>

#include "dsp/monoeq_dsp.h"
#include "helpers/LogHelper.h"
#include "helpers/PrecisionTimer.h"
#include "helpers/RegistryHelper.h"
#include "FilterEngine.h"

using namespace std;

static const unsigned RATE = 48000;
static const unsigned BLOCK = 480;
static const wchar_t* DEVICE = L"Speakers Test Headset {11111111-2222-3333-4444-555555555555}";
static int failures = 0;

static void check(bool ok, const char* what)
{
	printf("%s  %s\n", ok ? "ok  " : "FAIL", what);
	if (!ok)
		failures++;
}

static void checkDb(double actual, double expected, double tolerance, const char* what)
{
	printf("%s  %s: %.2f dB, expected %.2f\n", fabs(actual - expected) <= tolerance ? "ok  " : "FAIL", what, actual,
		expected);
	if (!(fabs(actual - expected) <= tolerance))
		failures++;
}

static wstring tempFile(const wchar_t* name)
{
	wchar_t temp[MAX_PATH + 1];
	GetTempPathW(MAX_PATH + 1, temp);
	return wstring(temp) + name;
}

static wstring writeConfig(const string& text, const wchar_t* name = L"monoeq-benchmark.txt")
{
	wstring path = tempFile(name);
	ofstream(path, ios::binary | ios::trunc) << text;
	return path;
}

static void start(FilterEngine& engine, const wstring& config, bool capture = false, bool preMix = false,
	unsigned rate = RATE)
{
	engine.setPreMix(preMix);
	engine.setDeviceInfo(capture, true, L"Test Headset", L"Speakers", L"", DEVICE);
	engine.initialize((float) rate, 2, 2, 2, 0, BLOCK, config);
}

// Interleaved stereo response to an impulse on both channels
static vector<float> impulseResponse(FilterEngine& engine)
{
	vector<float> buf(2 * 100 * BLOCK);
	buf[0] = buf[1] = 1.0f;
	for (size_t i = 0; i < buf.size(); i += 2 * BLOCK)
		engine.process(&buf[i], &buf[i], BLOCK);
	return buf;
}

static vector<float> impulseResponse(const string& config, bool capture = false, bool preMix = false)
{
	FilterEngine engine;
	start(engine, writeConfig(config), capture, preMix);
	return impulseResponse(engine);
}

static double gainDb(const vector<float>& response, double freq, unsigned channel = 0)
{
	double re = 0, im = 0;
	for (size_t i = 0; i < response.size() / 2; i++)
	{
		double w = 2 * M_PI * freq * i / RATE;
		re += response[2 * i + channel] * cos(w);
		im -= response[2 * i + channel] * sin(w);
	}
	return 10 * log10(re * re + im * im);
}

static bool isUnchanged(const vector<float>& response)
{
	for (size_t i = 0; i < response.size(); i++)
		if (response[i] != (i < 2 ? 1.0f : 0.0f))
			return false;
	return true;
}

static void checkFilters()
{
	auto r = impulseResponse("Preamp: -6 dB\r\nFilter 1: ON PK Fc 1000 Hz Gain -9 dB Q 1.41\r\n");
	checkDb(gainDb(r, 1000), -15, 0.05, "preamp and peak at 1 kHz");
	checkDb(gainDb(r, 20), -6, 0.05, "preamp only at 20 Hz");

	r = impulseResponse("Filter: ON HPQ Fc 80 Hz Q 0.7071\n");
	checkDb(gainDb(r, 80), -3.01, 0.05, "high-pass at its corner");
	checkDb(gainDb(r, 20), -24.1, 0.2, "high-pass two octaves below");

	r = impulseResponse("Filter: ON LSC Fc 105 Hz Gain 6 dB Q 0.7\nFilter: ON HSC Fc 8000 Hz Gain -4 dB Q 0.7\n");
	checkDb(gainDb(r, 105), 3, 0.1, "low shelf at its centre");
	checkDb(gainDb(r, 20000), -4, 0.2, "high shelf above");

	r = impulseResponse("GraphicEQ: 20 0; 100 0; 1000 -10; 10000 5; 20000 5\n");
	checkDb(gainDb(r, 1000), -10, 0.2, "graphic EQ at 1 kHz");
	checkDb(gainDb(r, 12000), 5, 0.2, "graphic EQ at 12 kHz");

	r = impulseResponse("Channel: L\nPreamp: -10 dB\n");
	checkDb(gainDb(r, 1000, 0), -10, 0.01, "left channel changed");
	checkDb(gainDb(r, 1000, 1), 0, 0.01, "right channel untouched");
}

// Bluetooth hands-free runs at 16 kHz, so common filters lie above half the sample rate there.
static void checkLowSampleRate()
{
	FilterEngine engine;
	start(engine, writeConfig("Filter: ON PK Fc 10000 Hz Gain 6 dB Q 1\nFilter: ON HSC Fc 12000 Hz Gain 6 dB Q 0.7\n"),
		false, false, 16000);
	auto r = impulseResponse(engine);
	check(fabs(r[r.size() - 2]) < 1e-6f, "filters above half the sample rate stay stable");
}

static void checkSelection()
{
	auto r = impulseResponse("Device: Other Speakers\nPreamp: -20 dB\nDevice: Test Headset\nPreamp: -3 dB\n");
	checkDb(gainDb(r, 1000), -3, 0.01, "only the matching device block applies");

	writeConfig("Preamp: -7 dB\n", L"monoeq-benchmark-profile.txt");
	r = impulseResponse("Include: monoeq-benchmark-profile.txt\n");
	checkDb(gainDb(r, 1000), -7, 0.01, "included profile applies");

	check(isUnchanged(impulseResponse("Preamp: -7 dB\n", false, true)), "headset EQ is not applied twice (pre-mix)");
	r = impulseResponse("Stage: capture\nPreamp: -5 dB\n", true, true);
	checkDb(gainDb(r, 1000), -5, 0.01, "capture stage applies to a microphone");
}

static void checkPassThrough()
{
	check(isUnchanged(impulseResponse("")), "empty config changes nothing");
	check(isUnchanged(impulseResponse("VSTPlugin: Library evil.dll\nConvolution: ir.wav\nCopy: L=R\nIf: true\n"
									  "Eval: x=1\nDelay: 10 ms\nLoudnessCorrection: State 1\n")),
		"removed commands are ignored");

	FilterEngine engine;
	start(engine, tempFile(L"monoeq-benchmark-does-not-exist.txt"));
	check(isUnchanged(impulseResponse(engine)), "missing config changes nothing");
}

static void checkReload()
{
	FilterEngine engine;
	start(engine, writeConfig("Preamp: 0 dB\n"));
	vector<float> block(2 * BLOCK);
	float last = 1.0f, biggestStep = 0;
	for (unsigned b = 0; b < 10; b++)
	{
		if (b == 2)
			engine.loadConfig(writeConfig("Preamp: -20 dB\n"));
		fill(block.begin(), block.end(), 1.0f);
		engine.process(block.data(), block.data(), BLOCK);
		for (unsigned i = 0; i < BLOCK; i++)
		{
			biggestStep = max(biggestStep, fabs(block[2 * i] - last));
			last = block[2 * i];
		}
	}
	checkDb(20 * log10(last), -20, 0.01, "reloaded profile applies");
	check(biggestStep < 0.01f, "switching profiles fades without a jump");
}

static double levelDb(const vector<float>& sound, double from, double to)
{
	double sum = 0;
	size_t first = (size_t) (from * RATE) * 2, last = (size_t) (to * RATE) * 2;
	for (size_t i = first; i < last; i++)
		sum += sound[i] * sound[i];
	return 10 * log10(sum / (last - first) + 1e-12);
}

// Plays noise on a headset, whose echo reaches the microphone 50 ms later, at real speed as Windows does.
static vector<float> record(FilterEngine& mic, FilterEngine* headset, double seconds, float noise, float echo,
	const vector<pair<double, string>>& switches = {})
{
	size_t blocks = (size_t) (seconds * 100), next = 0;
	vector<float> played(blocks * BLOCK + 1), out;
	for (float& f : played)
		f = (rand() / (float) RAND_MAX - 0.5f) * 0.4f;
	timeBeginPeriod(1);
	PrecisionTimer timer;
	timer.start();
	for (size_t b = 0; b < blocks; b++)
	{
		if (next < switches.size() && b * 0.01 >= switches[next].first)
			mic.loadConfig(writeConfig(switches[next++].second));
		vector<float> block(2 * BLOCK);
		if (headset != NULL)
		{
			for (unsigned i = 0; i < 2 * BLOCK; i++)
				block[i] = played[b * BLOCK + i / 2];
			headset->process(block.data(), block.data(), BLOCK);
		}
		for (unsigned i = 0; i < BLOCK; i++)
		{
			size_t at = b * BLOCK + i;
			block[2 * i] = block[2 * i + 1]
				= (at >= 2400 ? echo * played[at - 2400] : 0) + noise * (rand() / (float) RAND_MAX - 0.5f);
		}
		mic.process(block.data(), block.data(), BLOCK);
		out.insert(out.end(), block.begin(), block.end());
		while (timer.stop() < (b + 1) * 0.01)
			Sleep(1);
	}
	timeEndPeriod(1);
	return out;
}

static string mic(const char* settings)
{
	return string("Mic: ") + settings + "\n";
}

static void checkMic()
{
	const string off = "Noise off Echo off Level off", light = "Noise light Echo off Level off";
	check(isUnchanged(impulseResponse(mic(light.c_str()))), "a headset ignores the microphone settings");
	for (const char* bad : {"", "Noise full", "Noise max Echo on Level on", "Noise full Echo on Level on x"})
		check(isUnchanged(impulseResponse(mic(bad), true, true)), "incomplete microphone settings are ignored");
	FilterEngine plain;
	start(plain, writeConfig(mic(off.c_str()) + "Preamp: -6 dB\n"), true, true);
	// The first 10 ms of a recording fade in.
	vector<float> silence(2 * BLOCK);
	plain.process(silence.data(), silence.data(), BLOCK);
	auto r = impulseResponse(plain);
	checkDb(gainDb(r, 1000), -6, 0.05, "the profile's EQ applies between the microphone stages");

	FilterEngine loud;
	start(loud, writeConfig(mic(off.c_str()) + "Preamp: 30 dB\n"), true, true);
	auto sound = record(loud, NULL, 0.5, 1.0f, 0);
	check(*max_element(sound.begin(), sound.end()) <= 1.0f, "the limiter holds what the EQ boosts");

	// Noise is about -29 dB. Bypass and profiles without noise reduction follow, then the same one again.
	FilterEngine engine;
	start(engine, writeConfig(mic(light.c_str())), true, true);
	sound = record(engine, NULL, 5, 0.1f, 0,
		{{1.5, ""}, {2.5, mic(off.c_str()) + "Preamp: -10 dB\n"}, {3.5, mic(light.c_str())}});
	check(levelDb(sound, 1, 1.4) < -55, "noise reduction works in the engine");
	checkDb(levelDb(sound, 2, 2.4), -30.8, 0.5, "bypass gives back the plain sound");
	checkDb(levelDb(sound, 3, 3.4), -40.8, 0.5, "another profile has its own EQ");
	check(levelDb(sound, 4.5, 5) < -55, "noise reduction comes back with its profile");

	FilterEngine headset, listening;
	start(headset, writeConfig("Preamp: -3 dB\n", L"monoeq-benchmark-profile.txt"));
	start(listening, writeConfig(mic("Noise off Echo on Level off")), true, true);
	sound = record(listening, &headset, 6, 0.0001f, 0.3f);
	// Without cancelling it would be at -29 dB.
	printf("      echo after 5 s: %.1f dB\n", levelDb(sound, 5, 6));
	check(levelDb(sound, 5, 6) < -60, "the echo of the headset instance is removed in the microphone instance");
}

// The light model needs a fraction of a millisecond, so this mostly shows whether the full one keeps up.
static void measureMic()
{
	uint64_t numbers[3];
	MonoeqMic* chain = monoeq_mic_new(RATE, 2, 2);
	monoeq_mic_configure(chain, MONOEQ_NOISE_FULL | MONOEQ_ECHO | MONOEQ_LEVEL | MONOEQ_LIMIT);
	vector<float> block(2 * BLOCK);
	double worst = 0, total = 0, lastBlock = -1;
	unsigned bursts = 0;
	const unsigned blocks = 1500;
	timeBeginPeriod(1);
	FILETIME ignored, kernel, user, kernel2, user2;
	PrecisionTimer pace;
	pace.start();
	for (unsigned b = 0; b < blocks; b++)
	{
		if (b == 500)
			GetProcessTimes(GetCurrentProcess(), &ignored, &ignored, &kernel, &user);
		for (float& f : block)
			f = (rand() / (float) RAND_MAX - 0.5f) * 0.1f;
		bursts += pace.stop() - lastBlock < 0.002;
		lastBlock = pace.stop();
		PrecisionTimer timer;
		timer.start();
		monoeq_mic_front(chain, block.data(), BLOCK);
		monoeq_mic_back(chain, block.data(), BLOCK);
		double t = timer.stop();
		total += t;
		worst = max(worst, t);
		while (pace.stop() < (b + 1) * 0.01)
			Sleep(1);
	}
	GetProcessTimes(GetCurrentProcess(), &ignored, &ignored, &kernel2, &user2);
	timeEndPeriod(1);
	monoeq_mic_statistics(chain, numbers);
	monoeq_mic_free(chain);
	auto ticks = [](FILETIME t) { return ((uint64_t) t.dwHighDateTime << 32) + t.dwLowDateTime; };
	double used = (ticks(kernel2) - ticks(kernel) + ticks(user2) - ticks(user)) / 1e7;
	printf("      full microphone chain: %.1f %% of one core, callback %.3f ms, worst %.3f ms, %llu of %llu blocks late, %u sent in a burst\n",
		used / 10 * 100, total / blocks * 1000, worst * 1000, numbers[1], numbers[0], bursts);
}

static void checkDll()
{
	// Loaded from the folder of this program, not registered
	wchar_t path[MAX_PATH];
	GetModuleFileNameW(NULL, path, MAX_PATH);
	PathRemoveFileSpecW(path);
	PathAppendW(path, L"monoeq-engine.dll");
	HMODULE dll = LoadLibraryW(path);
	check(dll != NULL, "engine DLL loads");
	if (dll == NULL)
		return;

	typedef HRESULT(__stdcall * GetClassObject)(const CLSID&, const IID&, void**);
	GetClassObject getClassObject = (GetClassObject) GetProcAddress(dll, "DllGetClassObject");
	const GUID guids[] = {MONOEQ_PRE_MIX_GUID, MONOEQ_POST_MIX_GUID};
	for (const GUID& guid : guids)
	{
		IClassFactory* factory = NULL;
		IUnknown* unknown = NULL;
		IAudioProcessingObjectRT* rt = NULL;
		bool ok = getClassObject != NULL && SUCCEEDED(getClassObject(guid, __uuidof(IClassFactory), (void**) &factory))
			&& SUCCEEDED(factory->CreateInstance(NULL, __uuidof(IUnknown), (void**) &unknown))
			&& SUCCEEDED(unknown->QueryInterface(__uuidof(IAudioProcessingObjectRT), (void**) &rt));
		check(ok, "engine DLL creates its audio object");
		if (rt)
			rt->Release();
		if (unknown)
			unknown->Release();
		if (factory)
			factory->Release();
	}

	// The post-mix id of official Equalizer APO
	const GUID official = {0xec1cc9ce, 0xfaed, 0x4822, {0x82, 0x8a, 0x82, 0xa8, 0x1a, 0x6f, 0x01, 0x8f}};
	void* object = NULL;
	check(getClassObject != NULL && FAILED(getClassObject(official, __uuidof(IClassFactory), &object)),
		"engine DLL refuses the official Equalizer APO id");
	FreeLibrary(dll);
}

static void measure(const char* name, const string& config)
{
	FilterEngine engine;
	start(engine, writeConfig(config));
	const unsigned blocks = 6000; // 60 seconds
	vector<float> noise(2 * BLOCK), out(2 * BLOCK);
	for (float& f : noise)
		f = rand() / (float) RAND_MAX - 0.5f;
	double total = 0, worst = 0;
	for (unsigned b = 0; b < blocks; b++)
	{
		PrecisionTimer timer;
		timer.start();
		engine.process(out.data(), noise.data(), BLOCK);
		double t = timer.stop();
		total += t;
		worst = max(worst, t);
	}
	printf("      %s: %.3f %% of one core, worst block %.3f ms of 10 ms\n", name, total / 60 * 100, worst * 1000);
}

int wmain(int argc, wchar_t** argv)
{
	LogHelper::set(stderr, false, true, false);
	// Windows 11 gives programs without a visible window a coarse timer. Sound would then arrive in bursts of two blocks,
	// which no audio device does, and the second one would always count as late.
	PROCESS_POWER_THROTTLING_STATE exact = {PROCESS_POWER_THROTTLING_CURRENT_VERSION,
		PROCESS_POWER_THROTTLING_EXECUTION_SPEED | PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION, 0};
	SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, &exact, sizeof(exact));

	// Prints "frequency left right" in dB for a config file. tests/Monoeq.Tests compares its own curve with this.
	if (argc == 3 && wcscmp(argv[1], L"--response") == 0)
	{
		FilterEngine engine;
		start(engine, argv[2]);
		auto r = impulseResponse(engine);
		for (double freq = 20; freq < 20000; freq *= 1.1)
			printf("%.6f %.4f %.4f\n", freq, gainDb(r, freq, 0), gainDb(r, freq, 1));
		return 0;
	}

	checkFilters();
	checkLowSampleRate();
	checkSelection();
	checkPassThrough();
	checkReload();
	checkMic();
	checkDll();

	string tenBands = "Preamp: -6 dB\n";
	for (int i = 0; i < 10; i++)
		tenBands += "Filter: ON PK Fc " + to_string(31 << i) + " Hz Gain 3 dB Q 1.41\n";
	measure("10 bands, stereo", tenBands);
	measure("graphic EQ, stereo", "GraphicEQ: 20 0; 1000 -10; 20000 5\n");
	measureMic();

	DeleteFileW(tempFile(L"monoeq-benchmark.txt").c_str());
	DeleteFileW(tempFile(L"monoeq-benchmark-profile.txt").c_str());
	printf(failures ? "%d checks failed\n" : "all checks passed\n", failures);
	return failures ? 1 : 0;
}
