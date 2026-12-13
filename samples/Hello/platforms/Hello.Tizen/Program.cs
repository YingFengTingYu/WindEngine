using WindEngine.Platforms.Tizen;
using WindEngine.Samples;

bool es2 = args.Contains("--gles2", StringComparer.Ordinal);
using var host = new TizenHost(services => new HelloApp(services),
    new TizenHostOptions { PreferredGlesVersion = es2 ? 2 : 3 });
host.Run(args);
