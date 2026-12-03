param([string]$OutputDirectory)
$ErrorActionPreference = 'Stop'
$repo = (Get-Item $PSScriptRoot).Parent.Parent.Parent.Parent.FullName
if (!$OutputDirectory) { $OutputDirectory = Join-Path $repo 'artifacts/exception-dispatch-host' }
$output = [IO.Path]::GetFullPath($OutputDirectory)

dotnet build (Join-Path $PSScriptRoot 'ExceptionDispatchHost.csproj') --artifacts-path $output -c Release -m:1 --nologo -v:q
if ($LASTEXITCODE) { throw 'Building the exception dispatch host and callback failed.' }

$hostImage = Join-Path $output 'bin/ExceptionDispatchHost/release/ExceptionDispatchHost.dll'
$callback = Join-Path $output 'bin/ExceptionDispatchCallback/release/ExceptionDispatchCallback.dll'
$rules = Join-Path $output 'bin/ExceptionDispatch/release/ExceptionDispatch.dll'
dotnet $hostImage $callback $rules
if ($LASTEXITCODE) { throw 'The exception dispatch host verification failed.' }
