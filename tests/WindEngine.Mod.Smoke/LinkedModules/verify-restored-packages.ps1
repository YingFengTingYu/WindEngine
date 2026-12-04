function Get-VerifiedModPackageHashes([string[]]$AssetsFiles, [string]$Version, $Packages) {
    $restored = [ordered]@{}
    foreach ($file in $AssetsFiles) {
        $assets = Get-Content -LiteralPath $file -Raw -ErrorAction Stop | ConvertFrom-Json -AsHashtable
        foreach ($key in $assets.libraries.Keys) {
            $id, $restoredVersion = $key -split '/', 2
            if ($id -notin $Packages.Keys) { continue }
            $library = $assets.libraries[$key]
            if ($restoredVersion -cne $Version -or $library.type -ne 'package') {
                throw "Expected package $id/$Version in $file, found $key ($($library.type))."
            }
            $filename = "$($id.ToLowerInvariant()).$($Version.ToLowerInvariant()).nupkg"
            $archive = $assets.packageFolders.Keys | ForEach-Object { Join-Path $_ "$($library.path)/$filename" } |
                Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
            if (!$archive) { throw "The archive for $id/$Version from $file is missing." }
            $hash = (Get-FileHash -LiteralPath $archive -ErrorAction Stop).Hash
            if ($hash -cne $Packages[$id]) { throw "Restored $id from $file differs from the frozen SDK archive." }
            $restored[$id] = $hash
        }
    }
    foreach ($id in $Packages.Keys) {
        if (!$restored.Contains($id)) { throw "The player did not restore $id/$Version." }
    }
    return $restored
}
