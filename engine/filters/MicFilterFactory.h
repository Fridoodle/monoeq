/*
    This file is part of monoeq. Licence: GPL-2.0-or-later, see ../License.txt.
*/

#pragma once

#include "IFilterFactory.h"

// Reads the settings of the microphone chain: "Mic: Noise off|light|full Echo off|on Level off|on". The chain is not a
// filter of one configuration, because it keeps its state when the profile changes.
#pragma AVRT_VTABLES_BEGIN
class MicFilterFactory : public IFilterFactory
{
public:
	virtual void initialize(FilterEngine* engine) override;
	virtual std::vector<IFilter*> startOfConfiguration() override;
	virtual std::vector<IFilter*> createFilter(
		const std::wstring& configPath, std::wstring& command, std::wstring& parameters) override;

private:
	FilterEngine* engine = nullptr;
};
#pragma AVRT_VTABLES_END
