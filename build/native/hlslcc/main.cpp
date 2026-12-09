#include "hlslcc.h"

#include <fstream>
#include <iostream>
#include <iterator>
#include <stdexcept>
#include <string>
#include <vector>

namespace
{
    class DiagnosticReflection final : public HLSLccReflection
    {
    public:
        void OnDiagnostics(const std::string& message, int line, bool isError) override
        {
            std::cerr << (isError ? "error" : "warning");
            if (line > 0)
            {
                std::cerr << "(" << line << ")";
            }

            std::cerr << ": " << message << '\n';
        }
    };

    GLLang ParseLanguage(const std::string& profile)
    {
        if (profile == "glsl_150")
        {
            return LANG_150;
        }

        if (profile == "essl_100")
        {
            return LANG_ES_100;
        }

        if (profile == "essl_300")
        {
            return LANG_ES_300;
        }

        throw std::invalid_argument("unsupported output profile: " + profile);
    }

    std::vector<char> ReadAllBytes(const std::string& path)
    {
        std::ifstream stream(path, std::ios::binary);
        if (!stream)
        {
            throw std::runtime_error("could not open input file: " + path);
        }

        std::vector<char> bytes(
            (std::istreambuf_iterator<char>(stream)),
            std::istreambuf_iterator<char>());
        if (bytes.empty())
        {
            throw std::runtime_error("input bytecode is empty: " + path);
        }

        bytes.resize(bytes.size() + sizeof(uint32_t), 0);
        return bytes;
    }

    void WriteAllText(const std::string& path, const std::string& source)
    {
        std::ofstream stream(path, std::ios::binary | std::ios::trunc);
        if (!stream)
        {
            throw std::runtime_error("could not open output file: " + path);
        }

        stream.write(source.data(), static_cast<std::streamsize>(source.size()));
        if (!stream)
        {
            throw std::runtime_error("could not write output file: " + path);
        }
    }
}

int main(int argc, char** argv)
{
    if (argc != 4)
    {
        std::cerr << "Usage: Hlslcc <glsl_150|essl_100|essl_300> <input.dxbc> <output.glsl>\n";
        return 2;
    }

    try
    {
        const std::string profile = argv[1];
        const GLLang language = ParseLanguage(profile);
        std::vector<char> bytecode = ReadAllBytes(argv[2]);
        GlExtensions extensions = {};
        GLSLCrossDependencyData dependencies;
        dependencies.ui32ProgramStages = PS_FLAG_VERTEX_SHADER | PS_FLAG_PIXEL_SHADER;
        dependencies.SetupGLSLResourceBindingSlotsIndices();
        HLSLccSamplerPrecisionInfo samplerPrecisions;
        DiagnosticReflection reflection;
        GLSLShader result;
        unsigned int flags = HLSLCC_FLAG_INOUT_SEMANTIC_NAMES |
            HLSLCC_FLAG_COMBINE_TEXTURE_SAMPLERS |
            HLSLCC_FLAG_DISABLE_EXPLICIT_LOCATIONS |
            HLSLCC_FLAG_DISABLE_GLOBALS_STRUCT;
        if (language == LANG_ES_100 || language == LANG_ES_300)
        {
            flags |= HLSLCC_FLAG_MOBILE_TARGET;
        }

        const int success = TranslateHLSLFromMem(
            bytecode.data(),
            flags,
            language,
            &extensions,
            &dependencies,
            samplerPrecisions,
            reflection,
            &result);
        if (success == 0 || result.sourceCode.empty())
        {
            std::cerr << "error: HLSLcc could not translate the DXBC input\n";
            return 1;
        }

        WriteAllText(argv[3], result.sourceCode);
        return 0;
    }
    catch (const std::exception& exception)
    {
        std::cerr << "error: " << exception.what() << '\n';
        return 1;
    }
}
