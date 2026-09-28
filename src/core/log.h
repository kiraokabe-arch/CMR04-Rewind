#pragma once
#include <cstdio>
#include <string>

namespace rw {

// Plain-text log: CMR04Rewind.log in the game folder, or stdout for the test tool.
class Log {
public:
    Log() = default;
    ~Log();
    bool openFile(const std::wstring& path);
    void toStdout() { out_ = stdout; }
    void toString(std::string* sink) { sink_ = sink; }
    void line(const char* fmt, ...);

private:
    FILE* out_ = nullptr;
    bool own_ = false;
    std::string* sink_ = nullptr;
};

}  // namespace rw
