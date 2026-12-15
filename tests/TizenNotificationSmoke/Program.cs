using WindEngine.Platforms.Tizen;

string root = Path.Combine(Path.GetTempPath(), "windengine-tizen-notifications-" + Guid.NewGuid().ToString("N"));
try
{
    var warm = new NotificationLaunchStore(root);
    Check(warm.TryRecord("中文 launch", out string launch));
    var cold = new NotificationLaunchStore(root);
    Check(cold.TryTake(launch, out string payload) && payload == "中文 launch");
    Check(!warm.TryTake(launch, out _) && !warm.TryTake("../not-a-token", out _));
    Check(!warm.TryRecord(new string('中', 5600), out _));
    Check(warm.TryRecord("expired", out string expired));
    string folder = Path.Combine(root, "windengine-notification-activation");
    File.SetLastWriteTimeUtc(Path.Combine(folder, expired + ".payload"), DateTime.UtcNow.AddDays(-8));
    Check(!cold.TryTake(expired, out _));
    Check(warm.TryRecord("racing callback", out string race));
    bool first = false, second = false;
    Parallel.Invoke(() => first = warm.TryTake(race, out _), () => second = cold.TryTake(race, out _));
    Check(first ^ second);
    for (int i = 0; i < 70; i++) Check(warm.TryRecord(i.ToString(), out _));
    Check(Directory.GetFiles(folder, "*.payload").Length == 64);
    Console.WriteLine("PASS Tizen activation storage: restart, duplicate callbacks, expiry, bounds and Unicode");
}
finally
{
    if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
}

static void Check(bool value)
{
    if (!value) throw new InvalidOperationException("Activation storage assertion failed.");
}
