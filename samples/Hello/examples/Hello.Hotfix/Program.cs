using WindEngine.Assets.Storage;
using WindEngine.Assets.Delivery;
using WindEngine.Resources.Loaders;
using WindEngine.App.Storage;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Hello.Hotfix;
using WindEngine;
using WindEngine.Resources;
using WindEngine.Hotfix.ILRuntime;

const string package = "hotfix";
const string catalog = "Hello.Hotfix.catalog";
const string activeReleaseFile = "active-release";
const NumberStyles releaseFormat = NumberStyles.None;
CultureInfo invariant = CultureInfo.InvariantCulture;

int offeredRelease = 0;
if (args.Length is not (1 or 3) || args.Length == 3 &&
    (!int.TryParse(args[1], releaseFormat, invariant, out offeredRelease) || offeredRelease < 2))
{
    Console.Error.WriteLine("Usage: Hello.Hotfix <storage> [<release-number> <trusted-release-directory>]");
    return 2;
}

var storage = GameStorage.InDirectory(args[0]);
byte[] activeBytes = storage.UserData.Read(activeReleaseFile);
int activeRelease = 0;
if (activeBytes != null)
    int.TryParse(Encoding.UTF8.GetString(activeBytes), releaseFormat, invariant, out activeRelease);

using var installedResources = new ResourceManager();
using var hotfix = new HotfixSession();

bool startedWithBuiltIn = activeRelease < 2;
if (startedWithBuiltIn)
    PlayBuiltIn();

if (offeredRelease > Math.Max(activeRelease, 1))
{
    // A local fixture serves trusted release files through AssetDelivery's HTTP path.
    using var client = new HttpClient(new DirectoryFeed(args[2]));
    if (TryActivate(offeredRelease, client, out Scenario updated))
    {
        int score = ScoreRules.Calculate(updated.BaseScore);
        storage.UserData.Write(activeReleaseFile, Encoding.UTF8.GetBytes(offeredRelease.ToString(invariant)));
        Show($"Release {offeredRelease}", updated, score);
        return 0;
    }
}

if (activeRelease >= 2 && TryActivate(activeRelease, null, out Scenario cached))
{
    Show($"Release {activeRelease}", cached, ScoreRules.Calculate(cached.BaseScore));
    return 0;
}

if (!startedWithBuiltIn)
    PlayBuiltIn();
return 0;

void PlayBuiltIn()
{
    Scenario builtIn = ReadScenario(installedResources.InstalledAssets, false);
    Show("Built-in", builtIn, ScoreRules.Calculate(builtIn.BaseScore));
}

bool TryActivate(int release, HttpClient client, out Scenario scenario)
{
    scenario = null;
    string cache = Path.Combine(storage.ContentDirectory, release.ToString(invariant));
    try
    {
        var policy = client == null ? AssetNetworkPolicy.Offline : AssetNetworkPolicy.CheckForUpdates;
        // The console host has no application synchronization context. Read and dispose
        // resource leases on this thread after the download completes.
        using var delivery = AssetDelivery.OpenAsync(package, catalog, installedResources.InstalledAssets, cache,
            policy, client, new Uri("https://hotfix.example/")).GetAwaiter().GetResult();
        scenario = ReadScenario(delivery, true);
    }
    catch (Exception e) when (e is HttpRequestException or IOException or InvalidDataException or JsonException or KeyNotFoundException)
    {
        Console.Error.WriteLine($"Release {release} unavailable: {e.Message}");
        return false;
    }

    // Apply before running gameplay. If application throws, stop this process and
    // leave the previously committed release selected for the next launch.
    using var patch = new MemoryStream(scenario.Patch, writable: false);
    if (hotfix.TryApply(typeof(ScoreRules).Assembly, patch))
        return true;

    Console.Error.WriteLine($"Release {release} targets a different client baseline.");
    return false;
}

Scenario ReadScenario(IAssetStorage source, bool loadPatch)
{
    using var resources = new ResourceManager();
    resources.Register(new BinaryResourceLoader());
    resources.MountAssetCatalog(package, catalog, source);
    using var config = new GameResources(resources).Scenario.Load();
    using var json = JsonDocument.Parse(config.Value.Bytes);
    JsonElement data = json.RootElement;
    if (data.ValueKind != JsonValueKind.Object ||
        !data.TryGetProperty("title", out JsonElement title) || title.ValueKind != JsonValueKind.String ||
        !data.TryGetProperty("baseScore", out JsonElement baseScore) || baseScore.ValueKind != JsonValueKind.Number ||
        !baseScore.TryGetInt32(out int score))
        throw new InvalidDataException("Expected a title and an integer baseScore.");

    if (!loadPatch)
        return new Scenario(title.GetString(), score, null);

    using var patch = resources.Get<BinaryResource>(new ResourceId(package, "GameplayPatch")).Load();
    return new Scenario(title.GetString(), score, patch.Value.Bytes.ToArray());
}

static void Show(string version, Scenario scenario, int score) =>
    Console.WriteLine($"{version} | {scenario.Title} | base={scenario.BaseScore} | score={score}");

sealed record Scenario(string Title, int BaseScore, byte[] Patch);

sealed class DirectoryFeed(string directory) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string path = Path.Combine(directory, Path.GetFileName(request.RequestUri!.AbsolutePath));
        try
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(File.OpenRead(path))
            });
        }
        catch (IOException)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
