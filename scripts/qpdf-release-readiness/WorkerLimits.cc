#include "WorkerLimits.hh"
#include <qpdf/QPDF.hh>
#include <qpdf/qpdf-c.h>

namespace camlab_pdf_qa {

bool configureQpdfLimits()
{
    if (QPDF::QPDFVersion() != "12.4.3") return false;
    // These are representative per-container/decoder limits, NOT total process memory.
    const struct { qpdf_param_e parameter; std::uint32_t value; } limits[] = {
        {qpdf_p_doc_max_warnings, 1},
        {qpdf_p_parser_max_nesting, 48},
        {qpdf_p_parser_max_errors, 1},
        {qpdf_p_parser_max_container_size, 2048},
        {qpdf_p_parser_max_container_size_damaged, 512},
        {qpdf_p_max_stream_filters, 4},
        {qpdf_p_dct_throw_on_corrupt_data, 1},
        {qpdf_p_dct_max_memory, 16 * 1024 * 1024},
        {qpdf_p_dct_max_progressive_scans, 16},
        {qpdf_p_flate_max_memory, kFlateDecodedBytes},
        {qpdf_p_png_max_memory, 1024 * 1024},
        {qpdf_p_run_length_max_memory, 2 * 1024 * 1024},
        {qpdf_p_tiff_max_memory, 1024 * 1024},
    };
    for (auto part : limits) {
        std::uint32_t actual = 0;
        if (qpdf_global_set_uint32(part.parameter, part.value) != qpdf_r_ok ||
            qpdf_global_get_uint32(part.parameter, &actual) != qpdf_r_ok ||
            actual != part.value) return false;
    }
    return true;
}
}
