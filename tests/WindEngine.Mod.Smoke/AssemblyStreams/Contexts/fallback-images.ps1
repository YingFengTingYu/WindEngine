param([Parameter(Mandatory)][string]$CecilPath, [Parameter(Mandatory)][string]$OutputFile)
$ErrorActionPreference = 'Stop'
Add-Type -Path (Resolve-Path -LiteralPath $CecilPath)

function New-FixtureAssembly([string]$Name) {
    [Mono.Cecil.AssemblyDefinition]::CreateAssembly([Mono.Cecil.AssemblyNameDefinition]::new($Name, [Version]'1.0.0.0'),
        "$Name.dll", [Mono.Cecil.ModuleKind]::Dll)
}

function New-FixtureType($Module, [string]$Name) {
    $type = [Mono.Cecil.TypeDefinition]::new('FallbackFixture', $Name,
        [Mono.Cecil.TypeAttributes]'Public,Abstract,Sealed', $Module.TypeSystem.Object)
    $Module.Types.Add($type)
    $type
}

function New-FixtureMethod($Module, $Owner, [string]$Name) {
    $method = [Mono.Cecil.MethodDefinition]::new($Name, [Mono.Cecil.MethodAttributes]'Public,Static', $Module.TypeSystem.Int32)
    $Owner.Methods.Add($method)
    $method.Body.GetILProcessor()
}

function Format-Image($Assembly, [string]$Accessor) {
    $stream = [IO.MemoryStream]::new()
    try {
        $Assembly.Write($stream)
        $base64 = [Convert]::ToBase64String($stream.ToArray())
        "    public static byte[] $Accessor() => System.Convert.FromBase64String(`"$base64`");"
    } finally {
        $stream.Dispose()
        $Assembly.Dispose()
    }
}

function New-Dependency([string]$Accessor, [int]$Answer) {
    $assembly = New-FixtureAssembly 'FallbackBindingDependency'
    $module = $assembly.MainModule
    foreach ($name in 'First', 'Second') {
        $il = New-FixtureMethod $module (New-FixtureType $module $name) 'Answer'
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ldc_I4, $Answer)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    }
    Format-Image $assembly $Accessor
}

function New-Consumer([string]$Name) {
    $assembly = New-FixtureAssembly "FallbackBinding$Name"
    $module = $assembly.MainModule
    $entry = New-FixtureType $module 'Entry'
    $reference = [Mono.Cecil.AssemblyNameReference]::new('FallbackBindingDependency', [Version]'1.0.0.0')
    $module.AssemblyReferences.Add($reference)
    foreach ($member in 'First', 'Second') {
        $type = [Mono.Cecil.TypeReference]::new('FallbackFixture', $member, $module, $reference)
        $target = [Mono.Cecil.MethodReference]::new('Answer', $module.TypeSystem.Int32, $type)
        $il = New-FixtureMethod $module $entry $member
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Call, $target)
        $il.Emit([Mono.Cecil.Cil.OpCodes]::Ret)
    }
    Format-Image $assembly $Name
}

@(
    'public static class FallbackData'
    '{'
    New-Dependency 'DefaultDependency' 42
    New-Dependency 'LocalDependency' 99
    New-Consumer 'FirstConsumer'
    New-Consumer 'SecondConsumer'
    '}'
) | Set-Content -LiteralPath $OutputFile -Encoding utf8
