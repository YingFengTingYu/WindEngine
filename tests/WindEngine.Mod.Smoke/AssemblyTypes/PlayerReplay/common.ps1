function Get-ReplayDigest([string]$File) {
    (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash
}

function Invoke-ReplayProcess([string]$Program, [string[]]$Arguments, [string]$WorkingDirectory, [string]$Log, [int]$TimeoutMilliseconds = 20000) {
    $start = [Diagnostics.ProcessStartInfo]::new($Program)
    $start.WorkingDirectory = $WorkingDirectory
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $Arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        $timeout = !$process.WaitForExit($TimeoutMilliseconds)
        if ($timeout) { $process.Kill($true); $process.WaitForExit() }
        $output = $stdout.GetAwaiter().GetResult()
        $errorText = $stderr.GetAwaiter().GetResult()
        [IO.File]::WriteAllText("$Log.stdout.log", $output)
        [IO.File]::WriteAllText("$Log.stderr.log", $errorText)
        if ($timeout) { throw "Replay timed out. See $Log.stderr.log." }
        @{ exit = $process.ExitCode; lines = @($output.Trim() -split '\r?\n'); errorText = $errorText }
    }
    finally { $process.Dispose() }
}
