$ErrorActionPreference = 'Stop'
$revision = '5181aeb2b0c90f7dfcec426797517d5169371d6b'
$repository = 'https://github.com/YingFengTingYu/ManagedILInterpreter.git'
$feed = [IO.Directory]::CreateDirectory((Join-Path $PSScriptRoot '../artifacts/packages')).FullName
$archive = Join-Path $feed 'ManagedILInterpreter.0.1.0.nupkg'

function Assert-PinnedPackage([string]$Path) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $reader = [IO.StreamReader]::new($zip.GetEntry('ManagedILInterpreter.nuspec').Open())
        try { [xml]$spec = $reader.ReadToEnd() } finally { $reader.Dispose() }
        $metadata = $spec.package.metadata
        if ($metadata.id -cne 'ManagedILInterpreter' -or $metadata.version -cne '0.1.0' -or
            $metadata.repository.commit -cne $revision) {
            throw "Expected ManagedILInterpreter 0.1.0 from $revision in $Path."
        }
    } finally { $zip.Dispose() }
}

if (Test-Path -LiteralPath $archive) {
    Assert-PinnedPackage $archive
    return
}

$id = [Guid]::NewGuid().ToString('N')
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$source = [IO.Directory]::CreateDirectory((Join-Path $tempRoot "managed-il-$id")).FullName
$staged = Join-Path $feed "$id.tmp"
try {
    Push-Location -LiteralPath $source
    try {
        git init --quiet
        if ($LASTEXITCODE) { throw 'git init failed.' }
        git remote add origin $repository
        if ($LASTEXITCODE) { throw "Could not configure $repository." }
        git fetch --quiet --depth=1 origin $revision
        if ($LASTEXITCODE) { throw "Could not fetch $revision from $repository." }
        git checkout --quiet --detach FETCH_HEAD
        if ($LASTEXITCODE) { throw "Could not check out $revision." }
        $output = Join-Path $source 'artifacts/packages'
        dotnet pack src/ManagedILInterpreter -c Release -o $output
        if ($LASTEXITCODE) { throw 'Packing ManagedILInterpreter failed.' }
        $built = Join-Path $output ([IO.Path]::GetFileName($archive))
        Assert-PinnedPackage $built
        [IO.File]::Copy($built, $staged)
        try { [IO.File]::Move($staged, $archive) }
        catch [IO.IOException] {
            if (!(Test-Path -LiteralPath $archive)) { throw }
            Assert-PinnedPackage $archive
        }
    } finally { Pop-Location }
} finally {
    if (Test-Path -LiteralPath $staged) { Remove-Item -LiteralPath $staged }
    if ([IO.Path]::GetFullPath($source) -eq [IO.Path]::Combine($tempRoot, "managed-il-$id")) {
        Remove-Item -LiteralPath $source -Force -Recurse
    }
}
Write-Output "Packed $archive"
