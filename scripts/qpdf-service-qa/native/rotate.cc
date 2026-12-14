#include "rotate.hh"
#include <qpdf/Pipeline.hh>
#include <qpdf/QPDF.hh>
#include <qpdf/QPDFPageDocumentHelper.hh>
#include <qpdf/QPDFWriter.hh>
#include <cerrno>
#include <cmath>
#include <fcntl.h>
#include <stdexcept>
#include <sys/stat.h>
#include <unistd.h>
#include <vector>

namespace
{
constexpr size_t input_limit = 2 * 1024 * 1024, output_limit = 4 * 1024 * 1024;
constexpr size_t object_limit = 10000, walk_limit = 50000;

void require(bool valid)
{
    if (!valid) throw std::runtime_error("diagnostic policy refused");
}

class CappedWriter : public Pipeline
{
    int fd;
    size_t offset = 0;

  public:
    explicit CappedWriter(int fd) : Pipeline("diagnostic bounded writer", nullptr), fd(fd) {}

    void write(unsigned char const* data, size_t length) override
    {
        require(length <= output_limit - offset);
        while (length) {
            auto n = pwrite(fd, data, length, static_cast<off_t>(offset));
            if (n < 0 && errno == EINTR) continue;
            require(n > 0);
            data += n;
            length -= n;
            offset += n;
        }
    }

    void finish() override { require(offset > 0 && fsync(fd) == 0); }
};

void preflight(QPDF& pdf)
{
    require(!pdf.isEncrypted() && !pdf.anyWarnings());
    auto root = pdf.getRoot();
    for (auto key : {"/AcroForm", "/Perms", "/Collection", "/OpenAction"})
        require(!root.hasKey(key));

    auto pending = pdf.getAllObjects();
    require(pending.size() <= object_limit);
    size_t visits = 0;
    auto push_direct = [&](QPDFObjectHandle value) {
        if (!value.isIndirect() && (value.isArray() || value.isDictionary() || value.isStream())) {
            require(pending.size() < walk_limit);
            pending.push_back(value);
        }
    };
    while (!pending.empty()) {
        require(++visits <= walk_limit);
        auto value = pending.back();
        pending.pop_back();
        if (value.isStream()) value = value.getDict();
        if (value.isDictionary()) {
            auto type = value.getKey("/Type");
            auto action = value.getKey("/S");
            require(!type.isNameAndEquals("/Sig") && !type.isNameAndEquals("/DocTimeStamp"));
            require(!value.getKey("/FT").isNameAndEquals("/Sig")
                    && !value.getKey("/Subtype").isNameAndEquals("/Widget"));
            for (auto key : {"/ByteRange", "/XFA", "/JS", "/AA", "/EmbeddedFiles"})
                require(!value.hasKey(key));
            for (auto name : {"/JavaScript", "/Launch", "/SubmitForm", "/ImportData", "/Rendition"})
                require(!action.isNameAndEquals(name));
            for (auto const& key : value.getKeys()) push_direct(value.getKey(key));
        } else if (value.isArray()) {
            int count = value.getArrayNItems();
            require(count >= 0 && static_cast<size_t>(count) <= walk_limit);
            for (int i = 0; i < count; ++i) push_direct(value.getArrayItem(i));
        }
    }
    require(!pdf.anyWarnings());
}
}

int rotate_fixture(int input_fd, int output_fd, int page, int delta) noexcept
{
    bool write_started = false;
    try {
        require(page >= 0 && (delta == 90 || delta == -90));
        auto in_flags = fcntl(input_fd, F_GETFL);
        auto out_flags = fcntl(output_fd, F_GETFL);
        struct stat in{}, out{};
        require(in_flags >= 0 && (in_flags & O_ACCMODE) == O_RDONLY);
        require(out_flags >= 0 && (out_flags & O_ACCMODE) == O_WRONLY && !(out_flags & O_APPEND));
        require(fstat(input_fd, &in) == 0 && fstat(output_fd, &out) == 0
                && S_ISREG(in.st_mode) && S_ISREG(out.st_mode)
                && (in.st_dev != out.st_dev || in.st_ino != out.st_ino));
        require(in.st_size >= 8 && static_cast<unsigned long long>(in.st_size) <= input_limit && out.st_size == 0);

        std::vector<char> source(static_cast<size_t>(in.st_size));
        size_t offset = 0;
        while (offset < source.size()) {
            auto n = pread(input_fd, source.data() + offset, source.size() - offset, static_cast<off_t>(offset));
            if (n < 0 && errno == EINTR) continue;
            require(n > 0);
            offset += static_cast<size_t>(n);
        }
        char extra{};
        require(pread(input_fd, &extra, 1, static_cast<off_t>(offset)) == 0);

        QPDF doc;
        doc.setSuppressWarnings(true);
        doc.setAttemptRecovery(false);
        doc.setMaxWarnings(1);
        doc.processMemoryFile("trusted diagnostic fixture", source.data(), source.size());
        preflight(doc);
        auto pages = QPDFPageDocumentHelper(doc).getAllPages();
        require(pages.size() <= 16 && static_cast<size_t>(page) < pages.size() && !doc.anyWarnings());
        auto rotation = pages[page].getAttribute("/Rotate", false);
        auto old = rotation.isInteger() ? rotation.getIntValue() : 0;
        require(rotation.isNull() || (rotation.isInteger() && old >= -360 && old <= 360 && old % 90 == 0));
        auto media = pages[page].getMediaBox();
        require(media.isRectangle());
        auto box = media.getArrayAsRectangle();
        for (double coordinate : {box.llx, box.lly, box.urx, box.ury})
            require(std::isfinite(coordinate) && std::abs(coordinate) <= 1e6);
        require(box.llx < box.urx && box.lly < box.ury && !doc.anyWarnings());
        pages[page].rotatePage(delta, true);
        CappedWriter sink(output_fd);
        QPDFWriter writer(doc);
        writer.setOutputPipeline(&sink);
        writer.setStreamDataMode(qpdf_s_preserve);
        write_started = true;
        writer.write();
        require(!doc.anyWarnings());
        return 0;
    } catch (...) {
        if (write_started) (void)ftruncate(output_fd, 0);
        return 1;
    }
}
