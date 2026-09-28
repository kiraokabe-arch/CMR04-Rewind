#include "log.h"

#include <cstdarg>

namespace rw {

Log::~Log() {
    if (own_ && out_) fclose(out_);
}

bool Log::openFile(const std::wstring& path) {
    FILE* f = nullptr;
    if (_wfopen_s(&f, path.c_str(), L"w") != 0 || !f) return false;
    out_ = f;
    own_ = true;
    return true;
}

void Log::line(const char* fmt, ...) {
    char buf[1024];
    va_list ap;
    va_start(ap, fmt);
    vsnprintf(buf, sizeof buf, fmt, ap);
    va_end(ap);
    if (out_) {
        fputs(buf, out_);
        fputc('\n', out_);
        fflush(out_);
    }
    if (sink_) {
        *sink_ += buf;
        *sink_ += '\n';
    }
}

}  // namespace rw
