$ErrorActionPreference = 'Stop'
$mapping = Get-Content -Raw (Join-Path $PSScriptRoot 'upstream-catalog.json') | ConvertFrom-Json -AsHashtable

foreach ($revision in $mapping.revision, $mapping.legacyRevision) {
    $url = "https://raw.githubusercontent.com/focus-creative-games/leanclr/$revision/$($mapping.catalogPath)"
    $response = Invoke-WebRequest $url
    $bytes = $response.RawContentStream.ToArray()
    $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($bytes))
    if ($hash -cne $mapping.catalogSha256) { throw "Unexpected upstream catalog digest at $revision." }
    $upstream = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json
    if ($mapping.schemaVersion -ne $upstream.schemaVersion) { throw "Unexpected upstream catalog schema at $revision." }
    foreach ($comparison in @(
        @{ group = 'assemblyNames'; local = $mapping.validatedAssemblyNames },
        @{ group = 'typeNames'; local = $mapping.validatedTypeNames },
        @{ group = 'memberNames'; local = @($mapping.validatedMembers.Values) }
    )) {
        if (Compare-Object $upstream.validated.($comparison.group) $comparison.local -CaseSensitive) {
            throw "Local $($comparison.group) differ from the upstream rules at $revision."
        }
    }
    Write-Output "Verified $($upstream.validated.assemblyNames.Count) assemblies, $($upstream.validated.typeNames.Count) types and $($upstream.validated.memberNames.Count) exact member signatures at $revision."
}
