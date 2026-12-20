namespace WindEngine.App.Storage;

internal static class XdgProfile
{
    internal static (GameStorage Storage, IRegistry Registry) Create(string applicationId, string? directory, string? cache)
    {
        // An explicit game directory keeps portable installations self-contained.
        if (!string.IsNullOrWhiteSpace(directory))
        {
            var local = GameStorage.FromRoots(directory, string.IsNullOrWhiteSpace(cache) ? directory : cache, directory);
            return (local, new UserDataRegistry(local.UserData));
        }

        BclCompat.ThrowIfNullOrWhiteSpace(applicationId);
        if (applicationId is "." or ".." || applicationId.Any(c => !BclCompat.IsAsciiLetterOrDigit(c) && c is not ('-' or '_' or '.')))
            throw new ArgumentException("ApplicationId must be a simple name.", nameof(applicationId));

        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string Root(string variable, string fallback)
        {
            string candidate = Environment.GetEnvironmentVariable(variable);
            return Path.Combine(!string.IsNullOrEmpty(candidate) && Path.IsPathFullyQualified(candidate)
                ? candidate : Path.Combine(home, fallback), applicationId);
        }

        string data = Root("XDG_DATA_HOME", ".local/share");
        if (string.IsNullOrWhiteSpace(cache)) cache = Root("XDG_CACHE_HOME", ".cache");
        var config = new DirectoryUserData(Root("XDG_CONFIG_HOME", ".config"));
        return (GameStorage.FromRoots(data, cache, data), new UserDataRegistry(config));
    }
}
