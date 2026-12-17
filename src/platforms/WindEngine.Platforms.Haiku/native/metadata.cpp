// Run on Haiku when assembling a distribution, never from the game process.
#include <AppFileInfo.h>
#include <Application.h>
#include <Bitmap.h>
#include <File.h>

#include <algorithm>
#include <cstdio>
#include <fstream>
#include <string>
#include <vector>

int main(int argc, char** argv)
{
    if (argc != 3) return 2;
    BApplication app("application/x-vnd.WindEngine-Metadata");
    BFile target(argv[1], B_READ_WRITE);
    BAppFileInfo info(&target);
    std::string root = std::string(argv[2]) + "/";
    std::ifstream input(root + "application.info");
    std::string signature, version, title;
    version_info value{};
    if (!std::getline(input, signature) || !std::getline(input, version) || !std::getline(input, title) ||
        std::sscanf(version.c_str(), "%u.%u.%u", &value.major, &value.middle, &value.minor) != 3)
        return 2;
    std::snprintf(value.short_info, sizeof(value.short_info), "%s", version.c_str());
    std::snprintf(value.long_info, sizeof(value.long_info), "%s", title.c_str());
    if (info.InitCheck() != B_OK || info.SetSignature(signature.c_str()) != B_OK ||
        info.SetVersionInfo(&value, B_APP_VERSION_KIND) != B_OK) return 1;
    for (int side : {16, 32}) {
        std::ifstream image(root + "icon-" + std::to_string(side) + ".rgba", std::ios::binary);
        if (!image) continue;
        std::vector<unsigned char> pixels(side * side * 4);
        if (!image.read(reinterpret_cast<char*>(pixels.data()), pixels.size())) return 1;
        for (size_t i = 0; i < pixels.size(); i += 4) std::swap(pixels[i], pixels[i + 2]);
        BBitmap bitmap(BRect(0, 0, side - 1, side - 1), B_CMAP8);
        if (bitmap.ImportBits(pixels.data(), pixels.size(), side * 4, 0, B_RGBA32) != B_OK ||
            info.SetIcon(&bitmap, side == 16 ? B_MINI_ICON : B_LARGE_ICON) != B_OK) return 1;
    }
    return 0;
}
