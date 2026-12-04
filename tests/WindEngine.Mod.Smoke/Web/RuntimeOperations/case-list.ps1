function Read-ContractCaseList([string]$Manifest) {
    $list = (Resolve-Path -LiteralPath $Manifest -ErrorAction Stop).Path
    $directory = Split-Path -LiteralPath $list
    $hashes = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)

    function Read-CaseInput([string]$File) {
        $path = (Resolve-Path -LiteralPath ([IO.Path]::GetFullPath($File, $directory)) -ErrorAction Stop).Path
        if (!$hashes.ContainsKey($path)) { $hashes[$path] = (Get-FileHash -LiteralPath $path).Hash }
        [ordered]@{ path = $path; sha256 = $hashes[$path] }
    }

    foreach ($line in (Get-Content -LiteralPath $list)) {
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $columns = $line.Split("`t")
        if ($columns.Count -lt 5 -or $columns[3] -cnotin 'default', 'gc', 'framework-il' -or
            ($columns[0..4] | Where-Object { [string]::IsNullOrWhiteSpace($_) })) {
            throw "Invalid contract case row in $list."
        }
        $guest = Read-CaseInput $columns[1]
        $packagePaths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
        $null = $packagePaths.Add('Adapter.dll')
        $frameworkLibrary = $null
        $packageFiles = @(for ($index = 0; $index -lt $columns.Count - 4; $index++) {
            if ($index -eq 0) {
                $packagePath = [IO.Path]::GetFileName($guest.path)
                $source = $guest
            } else {
                $parts = $columns[$index + 4] -split '=', 2
                if ($parts.Count -ne 2 -or !$parts[1]) { throw "Expected package-path=fixture-path in $list." }
                $packagePath = $parts[0]
                if ($packagePath -ceq 'game-library') {
                    if ($columns[3] -cne 'framework-il' -or $frameworkLibrary) {
                        throw "Expected one game-library column for a framework-il case in $list."
                    }
                    $frameworkLibrary = Read-CaseInput $parts[1]
                    continue
                }
                $source = Read-CaseInput $parts[1]
            }
            if ([string]::IsNullOrWhiteSpace($packagePath) -or $packagePath -match '[\\:\p{Cc}]' -or
                @($packagePath.Split('/') -cmatch '^(\.{1,2})?$').Count -gt 0 -or
                !$packagePaths.Add($packagePath)) {
                throw "Invalid or repeated package path '$packagePath' in $list."
            }
            [ordered]@{ packagePath = $packagePath; path = $source.path; sha256 = $source.sha256 }
        })
        $row = [ordered]@{
            name = $columns[0]; profile = $columns[3]; packageFiles = $packageFiles
            adapter = Read-CaseInput $columns[2]; expected = Read-CaseInput $columns[4]
        }
        if ($row.profile -ceq 'framework-il') {
            $row.frameworkLibrary = $frameworkLibrary ?? (Read-CaseInput 'game-libraries/System.Collections.dll')
        }
        $row
    }
}
