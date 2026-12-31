/*
    This file is part of monoeq. Licence: GPL-2.0-or-later, see ../License.txt.
*/

#include "stdafx.h"

#include "MicFilterFactory.h"

#include "dsp/monoeq_dsp.h"
#include "helpers/LogHelper.h"
#include "helpers/StringHelper.h"
#include "FilterEngine.h"

using namespace std;

void MicFilterFactory::initialize(FilterEngine* engine)
{
	this->engine = engine;
}

vector<IFilter*> MicFilterFactory::startOfConfiguration()
{
	engine->setMicSettings(0);
	return vector<IFilter*>();
}

vector<IFilter*> MicFilterFactory::createFilter(const wstring& configPath, wstring& command, wstring& parameters)
{
	if (command != L"Mic")
		return vector<IFilter*>();

	// Every accepted text is written out, so that nothing half understood takes effect.
	static const pair<const wchar_t*, unsigned> noises[]
		= {{L"off", 0}, {L"light", MONOEQ_NOISE_LIGHT}, {L"full", MONOEQ_NOISE_FULL}};
	wstring text = StringHelper::trim(parameters);
	for (const auto& noise : noises)
		for (unsigned echo : {0u, MONOEQ_ECHO})
			for (unsigned level : {0u, MONOEQ_LEVEL})
				if (text == wstring(L"Noise ") + noise.first + L" Echo " + (echo ? L"on" : L"off") + L" Level "
						+ (level ? L"on" : L"off"))
				{
					TraceF(L"Microphone chain: %s", text.c_str());
					engine->setMicSettings(noise.second | echo | level | MONOEQ_LIMIT);
					return vector<IFilter*>();
				}

	LogF(L"Unknown microphone settings \"%s\"", text.c_str());
	return vector<IFilter*>();
}
