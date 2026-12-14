#include "rotate.hh"
#include <cstdlib>
#include <string_view>
#include <fcntl.h>
#include <unistd.h>

int main(int argc, char** argv)
{
    if (argc != 5) return 2;
    std::string_view mode = argv[4];
    if (mode == "alias" || mode == "rw-input") {
        int original = open(argv[1], (mode == "alias" ? O_RDONLY : O_RDWR) | O_CLOEXEC);
        if (original < 0) return 2;
        int target = mode == "alias" ? open(argv[1], O_WRONLY | O_CLOEXEC) :
            open(argv[2], O_CREAT | O_EXCL | O_WRONLY | O_CLOEXEC, 0600);
        if (target < 0) { close(original); return 2; }
        int rc = rotate_fixture(original, target, 1, 90);
        close(target);
        close(original);
        return rc;
    }
    int in = open(argv[1], O_RDONLY | O_CLOEXEC);
    if (in < 0) return 2;
    int out = open(argv[2], O_CREAT | O_EXCL | O_WRONLY | O_CLOEXEC, 0600);
    if (out < 0) { close(in); return 2; }
    int rc = rotate_fixture(in, out, std::atoi(argv[3]), std::atoi(argv[4]));
    close(out);
    close(in);
    return rc;
}
