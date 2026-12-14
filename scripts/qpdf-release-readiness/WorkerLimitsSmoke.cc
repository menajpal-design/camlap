#include "WorkerLimits.hh"
#include <qpdf/Pl_Discard.hh>
#include <qpdf/Pl_Flate.hh>
#include <iostream>
#include <stdexcept>
#include <string>
#include <vector>
#include <zlib.h>

// Only standalone, valid zlib data. This is not an arbitrary PDF or an exploit fixture.
static void decode(std::size_t decoded_size)
{
    std::vector<unsigned char> source(decoded_size, 'Q');
    uLongf size = compressBound(static_cast<uLong>(source.size()));
    std::vector<unsigned char> compressed(size);
    if (compress(compressed.data(), &size, source.data(), source.size()) != Z_OK)
        throw std::logic_error("Cannot build QA fixture");
    Pl_Discard sink;
    Pl_Flate inflater("benign QA Flate stream", &sink, Pl_Flate::a_inflate);
    inflater.write(compressed.data(), size);
    inflater.finish();
}

int main()
{
    if (!camlab_pdf_qa::configureQpdfLimits()) return 2;
    decode(camlab_pdf_qa::kFlateDecodedBytes);
    try {
        decode(camlab_pdf_qa::kFlateDecodedBytes + 32768);
    } catch (std::runtime_error const& error) {
        if (std::string(error.what()).find("memory limit exceeded") == std::string::npos) throw;
        std::cout << "Pinned qpdf accepted the exact Flate ceiling and stopped the next larger valid stream.\n";
        return 0;
    }
    throw std::logic_error("Pinned qpdf accepted bytes over the Flate limit");
}
