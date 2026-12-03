if (args is ["--runtime-async-contracts", var contractsDirectory])
{
    RuntimeAsyncReplay.Verify(contractsDirectory, typeof(Program).Assembly);
    return;
}

if (args.Length != 0 && args is not ["--replay", _])
{
    throw new ArgumentException("Usage: GameFrames [--replay directory | --runtime-async-contracts directory]");
}

var modDir = Path.Combine(AppContext.BaseDirectory, "mods");
FrameScenario.Run(File.ReadAllBytes(Path.Combine(modDir, "FrameGuest.dll")),
    File.ReadAllBytes(Path.Combine(modDir, "FrameGuest.pdb")), Console.WriteLine);

if (args is ["--replay", var directory])
{
    Replay.Verify(directory);
}
