# Validate shadPS4's actual interleaved stereo output, after the guest mixer,
# the SceAudioOut port and the host float conversion. No speaker or microphone I/O.
function Confirm-PS4Tone([string]$Directory) {
    $path = "$Directory/output.pcm"
    $bytes = [IO.File]::ReadAllBytes($path)
    if ($bytes.Length % 8) { throw 'Misaligned SDL float stereo capture.' }
    $samples = [float[]]::new($bytes.Length / 4)
    [Buffer]::BlockCopy($bytes, 0, $samples, 0, $bytes.Length)
    $frames = $samples.Length / 2
    $bursts = @()
    $run = 0
    $silence = 0
    $gap = 0
    $longestSilence = 0
    for ($i = 0; $i -lt $frames; ++$i) {
        $left = $samples[$i * 2]
        $right = $samples[$i * 2 + 1]
        if ($left -and $right) {
            if (!$run) { $gap = $longestSilence }
            # The submitted blocks are multiples of both periods. A dropped
            # channel, swapped channels or a wrong gain must fail the comparison.
            $l = if ($run -band 64) { -0.0625 } else { 0.0625 }
            $r = if ($run -band 32) { -0.03125 } else { 0.03125 }
            if ($left -ne $l -or $right -ne $r) { throw "Unexpected stereo samples at frame $i ($left/$right)." }
            ++$run
            $silence = 0
        } else {
            if ($run -ge 8192) {
                $bursts += @{ frames = $run; start = $i - $run; precedingSilence = $gap }
                $longestSilence = 0
            }
            $run = 0
            # The music bus is fed by a decoder worker and can start one block later.
            if (!$left -and !$right) {
                ++$silence
                if ($silence -gt $longestSilence) { $longestSilence = $silence }
            } else { $silence = 0 }
        }
    }
    if ($bursts.Count -ne 2 -or $bursts[1].precedingSilence -lt 4096) {
        throw "Expected two stereo bursts separated by silence, got $($bursts | ConvertTo-Json -Compress)"
    }
    [ordered]@{
        driver = 'SDL disk'; format = 'F32LE'; sampleRate = 48000; frames = $frames
        frequencyHz = @(375,750); peak = @(0.0625,0.03125); exactStereoBursts = $bursts
        captureSha256 = (Get-FileHash -LiteralPath $path).Hash.ToLowerInvariant()
    } | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath "$Directory/tone.json" -Encoding utf8NoBOM
    Write-Host "PASS stereo 375/750 Hz, frames $($bursts[0].frames)/$($bursts[1].frames), silent gap $($bursts[1].precedingSilence)"
}

function Invoke-PS4Tone([string]$Runner, [string]$Image, [string]$Directory, [switch]$Managed) {
    $audio = @{
        SDL_AUDIO_DRIVER = 'disk'
        SDL_AUDIO_DISK_OUTPUT_FILE = 'output.pcm'
        SDL_AUDIO_FREQUENCY = '48000'
        SDL_AUDIO_FORMAT = 'F32LE'
        SDL_AUDIO_CHANNELS = '2'
    }
    $previous = @{}
    try {
        foreach ($key in $audio.Keys) {
            $previous[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $audio[$key])
        }
        $extra = @{}
        if ($Managed) { $extra.GameArguments = 'tone' }
        & $Runner $Image -Output $Directory -Expect 'TONE PASS exit=0' @extra
    }
    finally {
        foreach ($key in $previous.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
    }
    Confirm-PS4Tone $Directory
}
