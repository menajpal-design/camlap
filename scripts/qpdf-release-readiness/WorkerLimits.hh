#pragma once
#include <cstdint>

namespace camlab_pdf_qa {
inline constexpr std::uint32_t kFlateDecodedBytes = 4 * 1024 * 1024;
// Prototype only: call once before parsing in a serialized, dedicated, one-shot qpdf process.
// The qpdf C settings are process-global and must never be applied to the Cam Lab UI process.
bool configureQpdfLimits();
}
