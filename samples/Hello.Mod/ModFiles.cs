using WindEngine.Mod;

namespace Hello.Mod
{

    // The player chooses exactly which files each backend can see.
    internal sealed class ModFiles(string directory)
    {
        public ModPackage Text(string name) => ModPackage.FromText(name, File.ReadAllText(Path.Combine(directory, name)));

        public ModPackage Assembly(string name, params string[] dependencies)
        {
            var entryPoint = name + ".dll";
            var files = new Dictionary<string, byte[]>();
            foreach (var file in dependencies.Prepend(entryPoint))
            {
                files.Add(file, File.ReadAllBytes(Path.Combine(directory, name, file)));
            }

            return new ModPackage(entryPoint, files);
        }
    }
}
