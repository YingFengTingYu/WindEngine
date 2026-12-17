using System;
using WindEngine.Platforms.Vita.Homebrew;
using WindEngine.Samples;

try
{
    using var host = new VitaHost(services => new HelloApp(services));
    host.Run();
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine(error);
    return 1;
}
