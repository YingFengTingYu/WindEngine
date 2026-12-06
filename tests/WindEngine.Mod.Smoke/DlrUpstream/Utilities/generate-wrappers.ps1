param(
    [Parameter(Mandatory)][string] $DlrSource,
    [Parameter(Mandatory)][string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$fixtureRoot = Join-Path $DlrSource 'Tests'
$fixtures = @{
    Dynamic = @(
        @{ File = 'Microsoft.Dynamic.Test/TestReflectionServices.cs'; Type = 'Microsoft.Dynamic.Test.TestReflectionServices' }
        @{ File = 'Microsoft.Dynamic.Test/TestTuple.cs'; Type = 'Microsoft.Dynamic.Test.TestTuple' }
        @{ File = 'Microsoft.Dynamic.Test/Utils/MathUtilsTest.cs'; Type = 'Microsoft.Dynamic.Test.Utils.MathUtilsTest' }
    )
    Scripting = @(
        @{ File = 'Microsoft.Scripting.Test/Utils/ArrayUtilsTest.cs'; Type = 'Microsoft.Scripting.Test.Utils.ArrayUtilsTest' }
    )
}

foreach ($suite in $fixtures.Keys) {
    $selectors = [Collections.Generic.List[string]]::new()
    $wrappers = [Collections.Generic.List[string]]::new()
    $counts = [ordered]@{}
    foreach ($fixture in $fixtures[$suite]) {
        $type = $fixture.Type
        $typeName = $type.Split('.')[-1]
        $source = Get-Content -LiteralPath (Join-Path $fixtureRoot $fixture.File) -Raw
        $methods = [regex]::Matches($source,
            '(?m)(?<attributes>(?:^[ \t]*\[Test(?:Case\([^\r\n]*\))?\][ \t]*\r?\n)+)\s*public\s+(?<return>\w+)\s+(?<name>\w+)\((?<parameters>[^)]*)\)')
        foreach ($method in $methods) {
            $name = $method.Groups['name'].Value
            $caseName = $typeName + '_' + $name
            if ($name -in 'RoundToEvenTest', 'RoundAwayFromZeroTest') {
                $caseName += if ($method.Groups['parameters'].Value.Contains(',')) { '_WithPrecision' } else { '_DefaultPrecision' }
            }
            $selectors.Add($caseName)
            $wrappers.Add("    public static void $caseName()")
            $wrappers.Add('    {')
            $wrappers.Add("        var test = new $type();")
            $arguments = [regex]::Matches($method.Groups['attributes'].Value, '\[TestCase\((?<args>[^\r\n]*)\)\]')
            if ($arguments.Count -eq 0) {
                $wrappers.Add("        test.$name();")
                $wrappers.Add(('        Console.WriteLine("{0}: PASS");' -f $caseName))
                $counts[$caseName] = 1
            } else {
                $counts[$caseName] = $arguments.Count
                $caseIndex = 0
                foreach ($argument in $arguments) {
                    $caseIndex++
                    $argsText, $result = $argument.Groups['args'].Value -split ', *ExpectedResult *= *', 2
                    if ($result) {
                        $wrappers.Add("        Assert.AreEqual($result, test.$name($argsText));")
                    } else {
                        $wrappers.Add("        test.$name($argsText);")
                    }
                    $wrappers.Add(('        Console.WriteLine("{0}[{1}]: PASS");' -f $caseName, $caseIndex))
                }
            }
            $wrappers.Add('    }')
            $wrappers.Add('')
        }
    }

    $output = [Collections.Generic.List[string]]::new()
    $output.AddRange([string[]]@(
        'using System;', 'using NUnit.Framework;', '', 'public static class Cases', '{',
        '    private static void Main(string[] args)', '    {', '        switch (args[0])', '        {'
    ))
    foreach ($selector in $selectors) {
        $output.Add("            case ""$selector"": $selector(); break;")
    }
    $output.AddRange([string[]]@(
        '            default: throw new ArgumentException(args[0]);', '        }', '    }', ''
    ))
    $output.AddRange($wrappers)
    $output.Add('}')
    [IO.File]::WriteAllLines((Join-Path $OutputDirectory "$($suite)Cases.g.cs"), $output)
    [IO.File]::WriteAllText((Join-Path $OutputDirectory "$($suite)Cases.json"), ($counts | ConvertTo-Json))
}
