# SDL GPU 内置着色器

运行库嵌入同目录的 `.spv`，应用构建时无需安装 Slang。修改 `.slang` 后在本目录运行下列 PowerShell 命令。仓库内的二进制使用 Slangc.NET 2026.19.0 生成。实例化网格与普通网格共用源文件，选择不同的入口。

```powershell
$flags = @('-target', 'spirv', '-profile', 'spirv_1_0', '-matrix-layout-row-major', '-O3')
foreach ($source in Get-ChildItem *.slang) {
    $stage = if ($source.Name.EndsWith('.vert.slang')) { 'vertex' } else { 'fragment' }
    slangc $source.Name -entry main -stage $stage @flags -o ($source.BaseName + '.spv')
    if ($LASTEXITCODE) { throw $source.Name }
}
slangc Mesh.vert.slang -entry instancedMain -stage vertex @flags -o InstancedMesh.vert.spv
```
